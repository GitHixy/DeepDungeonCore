using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Game;
using AutoPalace.Ipc;
using AutoPalace.Learning;
using AutoPalace.Models;

namespace AutoPalace.Engine;

public enum Phase
{
    Idle,
    Travelling,
    Captain,
    Queued,
    Exploring,
    Boss,
    Exiting,
    Dead,
    Finished,
    Error,
}

/// <summary>
/// The conductor. Every frame it looks at where the character is (Quarrymill, the captain's
/// menus, a floor, a boss arena, the way out) and does the next step; VBM does the fighting.
/// </summary>
public sealed partial class Runner : IDisposable
{
    private readonly Plugin plugin;

    public Vbm Vbm { get; } = new();
    public Navmesh Navmesh { get; } = new();
    public Dependencies Deps { get; }
    public Brain Brain { get; }
    public Telemetry Telemetry { get; }
    public PalaceSnapshot Snap { get; } = new();

    public bool Running { get; private set; }
    public Phase Phase { get; private set; } = Phase.Idle;
    public string Step { get; private set; } = "Press Start";
    public string? ErrorText { get; private set; }
    public PlannedRun? Run { get; private set; }
    public FloorPlan? Plan { get; private set; }
    public DateTime StartedAt { get; private set; }

    /// <summary>Things worth telling the user about, newest last.</summary>
    public List<(DateTime Time, string Text)> Events { get; } = [];

    // Session numbers for the Run tab.
    public int SessionFloors { get; private set; }
    public int SessionSets { get; private set; }
    public int SessionDeaths { get; private set; }

    private Configuration Config => plugin.Configuration;

    /// <summary>The campaign's goal: last floor and title.</summary>
    public (int Floor, string Title) Goal => Configuration.GoalOf(Config.Goal);

    /// <summary>The title attempt's state, for the overlay.</summary>
    public TitleRunState TitleState => Config.TitleRun;
    public CommunityReporter Community { get; }
    private readonly RunPresence presence;
    public FightSender Fights { get; }
    private readonly FightRecorder fightRecorder;
    public EchoAI Echo { get; }

    /// <summary>Recordings are part of the anonymous stats: with those off there are none.</summary>
    private bool SharesFights => Config.ShareAnonymousStats && Config.ShareFights;

    private DateTime lastTick = DateTime.MinValue;
    private DateTime nextAction = DateTime.MinValue;
    private bool wasInPalace;
    private bool stopWhenOutside;

    public Runner(Plugin plugin)
    {
        this.plugin = plugin;
        var dir = Plugin.PluginInterface.ConfigDirectory.FullName;
        Brain = new Brain(dir);
        fightRecorder = new FightRecorder(Struck);
        Echo = new EchoAI(dir, Note);
        CommunityKnowledge.Start(dir);
        Atlas.Start(dir);
        TrapMap.Start(dir);
        Learning.Bestiary.Load(dir);
        Telemetry = new Telemetry(dir);
        if (!Guid.TryParse(Config.InstallId, out _))
        {
            Config.InstallId = Guid.NewGuid().ToString();
            plugin.ConfigService.Save();
        }
        Community = new CommunityReporter(dir, Config.InstallId, () => Config.ShareAnonymousStats);
        Fights = new FightSender(dir, Config.InstallId, () => SharesFights);
        presence = new RunPresence(Config.InstallId, () => Running && Config.ShareAnonymousStats);
        Deps = new Dependencies(Vbm, Navmesh, Knightshopper);
        Navmesh.Direct = StraightTo;
        Navmesh.DontWait = DontWaitForRoute;
        HookPomanderFeedback();
    }

    public void Dispose()
    {
        UnhookPomanderFeedback();
        Deps.Dispose();
        presence.Dispose();
        Community.Dispose();
        CommunityKnowledge.Stop();
        // Reloaded on the Cairn (a dev update lands while we wait there): the floor is done, keep its record and map
        // (floors 32, 34 and 36 went missing from runs.jsonl and the atlas this way).
        if (Running && Step.Contains("waiting for transference", StringComparison.Ordinal))
        {
            try { FinishFloor(died: false); }
            catch (Exception ex) { Plugin.Log.Debug(ex, "Couldn't keep the floor on unload"); }
        }
        if (Running)
        {
            // An update reloads the plugin: carry on afterwards instead of waiting for Start.
            Config.ResumeAfterReload = true;
            plugin.ConfigService.Save();
            Stop("plugin unloading", quiet: true);
        }
        fightRecorder.Dispose();
        Fights.Dispose();
        Brain.SaveIfDue(force: true);
    }

    // ------------------------------------------------------------------ start / stop

    /// <summary>Problems that keep AutoPalace from starting, or an empty list.</summary>
    public List<string> Preflight()
    {
        var issues = new List<string>();
        Deps.Refresh(force: true);
        foreach (var d in Deps.Missing)
            issues.Add(d.State == DependencyState.NotResponding
                ? Dependencies.RealmSilent(d) ? $"{d.Name}: {Dependencies.RealmHelp}."
                : Deps.VbmRobbed(d) ? $"{d.Name}: {Dependencies.VbmHelp}."
                : $"{d.Name} is loaded but isn't answering (still starting, or a version {Dungeon.Current.PluginName} doesn't know)."
                : $"{d.Name} isn't installed or is disabled.");
        foreach (var c in Deps.BlockingConflicts)
            issues.Add($"{c.Name} is in the way: {c.Why}");
        if (!Plugin.ClientState.IsLoggedIn || GameActions.Player == null)
            issues.Add("Log in first.");
        else if (!GameActions.IsCombatJob)
            issues.Add("Switch to a combat job.");
        else if (GameActions.Player.ClassJob.Value.IsLimitedJob)
            issues.Add($"{GameActions.JobAbbreviation} is a limited job and can't enter {Dungeon.Current.Name}: switch to another job.");
        return issues;
    }

    private readonly DateTime loadedAt = DateTime.UtcNow;

    /// <summary>Each frame while stopped: picks a run back up after a plugin reload.</summary>
    public void ResumeIfReloaded()
    {
        if (Running) return;
        // A "resume.flag" file in the config folder works too: set from outside before an update.
        var flag = System.IO.Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "resume.flag");
        var fromFile = System.IO.File.Exists(flag);
        if (!Config.ResumeAfterReload && !fromFile) return;
        if (DateTime.UtcNow - loadedAt < TimeSpan.FromSeconds(5)) return;
        if (!Plugin.ClientState.IsLoggedIn || GameActions.Player == null || GameActions.BetweenAreas) return;
        Config.ResumeAfterReload = false;
        plugin.ConfigService.Save();
        if (fromFile)
            try { System.IO.File.Delete(flag); } catch { /* next load would just resume again */ }
        Note("Picking the run back up after the plugin reloaded.");
        Start(resuming: true);
    }

    /// <summary>A different job while the title run is still in its first set: nothing to lose.</summary>
    private static string JobName(uint jobId)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(jobId)?.Abbreviation.ExtractText() is { Length: > 0 } a
            ? a : $"job {jobId}";

    /// <summary>
    /// The question to ask before starting on another job than the title run's, when that resets a save slot.
    /// Null when there's nothing to lose.
    /// </summary>
    public string? JobSwitchQuestion()
    {
        var t = Config.TitleRun;
        if (GameActions.Player == null) return null;
        var me = GameActions.JobAbbreviation;
        switch (Campaign.SwitchFor(Config, GameActions.JobId))
        {
            case JobSwitch.OtherSlot:
                return $"{JobName(t.JobId)}'s title run ({Where(t)}) stays saved in slot {Config.TitleSlot + 1}. {me} starts from floor 1 in "
                       + $"slot {Config.FarmSlot + 1}, which is reset: anything saved there is lost.";
            case JobSwitch.Replace:
                var lost = Campaign.Replaced(Config);
                var kept = lost == t ? Config.ParkedRun : t;
                return $"Both save slots are taken: {JobName(lost.JobId)} ({Where(lost)}) and {JobName(kept.JobId)} ({Where(kept)}). Starting as {me} "
                       + $"deletes {JobName(lost.JobId)}'s run and starts from floor 1 in its slot. {JobName(kept.JobId)}'s is kept.";
            default:
                return null;
        }

        static string Where(TitleRunState run) => run.NextFloor > 1 ? $"floor {run.NextFloor}" : "just started";
    }

    /// <summary>Whether the start <see cref="JobSwitchQuestion"/> asks about deletes a title run.</summary>
    public bool JobSwitchDeletes => Campaign.SwitchFor(Config, GameActions.JobId) == JobSwitch.Replace;

    /// <summary>The fewest potions with regen a damage dealer has beaten an Orthos floor 10 boss with (13 recorded wins).</summary>
    private const int BossPotions = 3;

    /// <param name="jobSwitchConfirmed">The player agreed to the slot being reset (see <see cref="JobSwitchQuestion"/>).</param>
    /// <param name="resuming">Started by itself after a reload: on the wrong job, it changes back to the title run's gear set first.</param>
    public bool Start(bool jobSwitchConfirmed = false, bool resuming = false)
    {
        if (Running) return true;
        notOurs = false;
        var issues = Preflight();
        var t = Config.TitleRun;
        var change = GameActions.Player == null ? JobSwitch.None : Campaign.SwitchFor(Config, GameActions.JobId);
        if (issues.Count == 0 && change != JobSwitch.None)
        {
            // Picking the run back up on the wrong job: the title run's job is the one to go back to, not a question
            // for the player.
            if (resuming && t.Active && !jobSwitchConfirmed && GearsetFor(t.JobId) is var set and >= 0)
            {
                startAfterJob = t.JobId;
                startAfterJobUntil = DateTime.UtcNow.AddSeconds(20);
                Note($"Picking the run back up: changing back to {JobName(t.JobId)} (gear set {set + 1}).");
                EquipGearset(set);
                return true;
            }
            // A slot is only reset with the player's say-so.
            if (!jobSwitchConfirmed && JobSwitchQuestion() is { } question)
                issues.Add($"{question} Confirm it in the {Dungeon.Current.PluginName} window.");
            else
            {
                var me = GameActions.JobAbbreviation;
                var deleted = change == JobSwitch.Replace ? JobName(Campaign.Replaced(Config).JobId) : null;
                Campaign.SwitchTo(Config, GameActions.JobId);
                plugin.ConfigService.Save();
                var other = Config.ParkedRun is { Active: true } parked
                    ? $" {JobName(parked.JobId)}'s run (floor {parked.NextFloor}) stays in slot {Config.FarmSlot + 1}." : string.Empty;
                Say(change == JobSwitch.Resume
                    ? $"{me}'s title run picked up from slot {Config.TitleSlot + 1}, floor {Config.TitleRun.NextFloor}.{other}"
                    : $"{me} starts from floor 1 in slot {Config.TitleSlot + 1}.{(deleted != null ? $" {deleted}'s run was deleted." : string.Empty)}{other}");
            }
        }
        if (issues.Count > 0)
        {
            ErrorText = string.Join(" ", issues);
            Phase = Phase.Error;
            Step = "Can't start";
            Say(ErrorText, error: true);
            return false;
        }

        ErrorText = null;
        CancelTrip();
        Running = true;
        stopWhenOutside = false;
        StartedAt = DateTime.UtcNow;
        Vbm.InvalidateCache();
        Plugin.Log.Info("Driving {Backend}", Vbm.BackendName);
        Vbm.Prepare();
        if (!Vbm.EnsurePreset(Config.VbmPreset))
            Note($"{Vbm.BackendName} preset couldn't be set up ({Vbm.LastError}); its own active preset will be used.");

        var potions = GameActions.ItemCount(Dungeon.Current.PotionItem);
        if (potions < Config.MinSustainingPotions)
            Note($"Only {potions} {Dungeon.Current.PotionName}s in your bags: buy more from the vendor in {Dungeon.Current.EntryPlace}.");

        // Potions only a cleared floor 30 pays for: a new installation has none, and doesn't know what that means for its job.
        if (ScarcePotions && GameActions.Role is not ("Tank" or "Healer") && potions < BossPotions)
        {
            var warning = $"{(potions == 0 ? "No" : $"Only {potions}")} {Dungeon.Current.PotionName}s: a boss takes {BossPotions} or more on {GameActions.JobAbbreviation}, "
                          + "and in the shared recordings the first one, on floor 10, killed every damage dealer that came with none. "
                          + "Tanks get past it without: take one to floor 30 first, which gives the fragments they're traded for.";
            Note(warning);
            Plugin.ChatGui.PrintError(warning, Dungeon.Current.PluginName);
        }

        // Found out only when the shopping is refused, the tomestones would sit at the cap meanwhile.
        if (Config.SpendTomestones && Knightshopper.Available && KnightshopperConsent.Missing(Dungeon.Current.PluginName) is { } missing)
            Say($"Tomestones won't be spent yet. In Knightshopper, under Settings > IPC: {missing}.", error: true);

        ResetOutsideState();
        Say("Started. Sit back.");
        return true;
    }

    public void Stop(string why = "stopped", bool quiet = false)
    {
        if (!Running)
        {
            CancelTrip();
            return;
        }
        Running = false;
        Vbm.UntameMultibox();
        EndWitchedFight();
        ClearHealingAoE();
        EndDrainControl();
        EndStandOffShots();
        Navmesh.Stop();
        SetWalking(false);
        Vbm.FloorWalkOff = false;
        ReleaseVbmHolds();
        // Stop means stop: the preset's NormalMovement module would keep walking otherwise.
        Vbm.ClearPreset();
        Vbm.EnableAi(false);
        Brain.SaveIfDue(force: true);
        plugin.ConfigService.Save();
        if (Phase is not (Phase.Finished or Phase.Error))
            Phase = Phase.Idle;
        Step = $"Stopped: {why}";
        if (!quiet) Say($"Stopped: {why}.");

        // Stopped by the player or after a set, not lost and not an update: the site may have a record to announce.
        if (why is not ("plugin unloading" or "campaign complete") && !why.StartsWith("title run lost", StringComparison.Ordinal))
        {
            var kind = Run?.Kind ?? (Config.TitleRun.Active ? RunKind.Title : RunKind.Practice);
            Community.RunStopped(GameActions.JobAbbreviation, kind == RunKind.Title ? "title" : "practice");
        }
    }

    public void Toggle()
    {
        if (Running) Stop("you pressed Stop");
        else Start();
    }

    /// <summary>Finish the set in progress, then stop.</summary>
    public void StopAfterSet()
    {
        stopWhenOutside = true;
        Note(StopAtFloor > 0 ? $"Will stop after floor {StopAtFloor}, once this set is over." : "Will stop once this set is over.");
    }

    /// <summary>"Stop after this set" was pressed and the set isn't over yet.</summary>
    public bool StopPending => stopWhenOutside;

    /// <summary>The boss floor that ends the set in progress (0 when not on a floor).</summary>
    public int StopAtFloor => floor > 0 ? ((floor - 1) / 10 + 1) * 10 : 0;

    /// <summary>Takes back "Stop after this set".</summary>
    public void CancelStopAfterSet()
    {
        if (!stopWhenOutside) return;
        stopWhenOutside = false;
        Note("Carrying on after this set.");
    }

    private void Fail(string why)
    {
        ErrorText = why;
        Phase = Phase.Error;
        Say(why, error: true);
        Stop(why, quiet: true);
        Phase = Phase.Error;
    }

    // ------------------------------------------------------------------ dependencies

    private int announcedRevision = -1;
    private bool announcedOnce;
    private DateTime lastDepCheck = DateTime.MinValue;

    /// <summary>
    /// Runs every frame, running or not: tells the user once after login (and on every change)
    /// when something AutoPalace needs is missing, and stops a run that loses one.
    /// </summary>
    public void WatchDependencies()
    {
        var now = DateTime.UtcNow;
        if (now - lastDepCheck < TimeSpan.FromSeconds(3)) return;
        lastDepCheck = now;
        if (!Plugin.ClientState.IsLoggedIn) return;

        Deps.Refresh(force: true);

        if (Running && !Deps.RequiredOk)
        {
            Navmesh.Stop();
            Fail($"Stopped for safety: {Deps.MissingSummary} went away.");
            return;
        }

        if (Deps.Revision == announcedRevision) return;
        announcedRevision = Deps.Revision;

        if (!Deps.RequiredOk)
        {
            Say($"Missing: {Deps.MissingSummary}. Open {Dungeon.Current.ShortCommand} to install {(Deps.Missing.Count() > 1 ? "them" : "it")}.", error: true);
            DependenciesNeedAttention = true;
        }
        else if (announcedOnce)
        {
            Say($"Everything {Dungeon.Current.PluginName} needs is ready.");
        }

        foreach (var c in Deps.ActiveConflicts.Where(c => c.Blocking || c.Level == Ipc.ConflictLevel.Warn))
            Note($"Heads-up: {c.Name} is loaded. {c.Why}");

        announcedOnce = true;
    }

    /// <summary>Set when the window should open on the dependency list.</summary>
    public bool DependenciesNeedAttention { get; set; }

    // ------------------------------------------------------------------ frame

    public void Update()
    {
        if (!Running) return;
        Navmesh.Tick();
        var now = DateTime.UtcNow;
        if (now - lastTick < TimeSpan.FromMilliseconds(100)) return;
        lastTick = now;

        if (!Plugin.ClientState.IsLoggedIn || GameActions.Player == null)
        {
            Step = "Waiting for the character";
            return;
        }

        Palace.Read(Snap);
        if (Snap.InPalace)
            RememberAetherpool();

        if (Snap.InPalace)
        {
            wasInPalace = true;
            Vbm.FloorWalkOff = pinnedOnCairn || GameActions.BetweenAreas;
            UpdatePalace(now);
        }
        else
        {
            if (wasInPalace)
            {
                wasInPalace = false;
                // What's bought before the next set isn't found.
                potionsSeen = -1;
                OnLeftPalace();
                if (!Running) return;
            }

            if (GameActions.BoundByDuty)
                UpdateDutyExit(now);
            else
                UpdateOutside(now);
        }

        Brain.SaveIfDue();
    }

    private void RememberAetherpool()
    {
        // WeaponLevel/ArmorLevel are the real +N; the synced value only matters inside.
        if (Snap.WeaponLevel == Config.AetherpoolArm && Snap.ArmorLevel == Config.AetherpoolArmor) return;
        if (Snap.WeaponLevel == 0 && Snap.ArmorLevel == 0) return;
        Config.AetherpoolArm = Snap.WeaponLevel;
        Config.AetherpoolArmor = Snap.ArmorLevel;
        plugin.ConfigService.Save();
    }

    /// <summary>True (and starts the cooldown) when the next game action may be sent.</summary>
    private bool ActionReady(double seconds = 0.6)
    {
        var now = DateTime.UtcNow;
        if (now < nextAction) return false;
        nextAction = now.AddSeconds(seconds);
        return true;
    }

    // ------------------------------------------------------------------ feedback

    public void Note(string text)
    {
        Events.Add((DateTime.Now, text));
        if (Events.Count > 200) Events.RemoveRange(0, Events.Count - 200);
        Plugin.Log.Info("{Text}", text);
    }

    /// <summary>What the overlay explains about our latest decisions.</summary>
    public Explanations Explanations { get; } = new();

    /// <summary>Says in the overlay why we do something, in words for the player. By default each place in the code is one kind of decision.</summary>
    private void Explain(string text, string? key = null, [System.Runtime.CompilerServices.CallerFilePath] string file = "",
        [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        => Explanations.Say(key ?? $"{file}:{line}", text, DateTime.UtcNow);

    private void Say(string text, bool error = false)
    {
        Note(text);
        if (!Config.EchoToChat) return;
        if (error) Plugin.ChatGui.PrintError(text, Dungeon.Current.PluginName);
        else Plugin.ChatGui.Print(text, Dungeon.Current.PluginName);
    }

    private string previousStep = "";

    private void SetStep(Phase phase, string step)
    {
        // Two labels taking turns every tick (e.g. walking to / standing on the Cairn) are logged once.
        if ((Phase != phase || Step != step) && step != previousStep)
            Plugin.Log.Debug("[{Phase}] {Step}", phase, step);
        if (Step != step) previousStep = Step;
        Phase = phase;
        Step = step;
    }
}
