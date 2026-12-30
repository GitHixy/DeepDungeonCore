using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Numerics;
using System.Text;
using AutoPalace.Engine;
using AutoPalace.Game;
using AutoPalace.Learning;
using AutoPalace.Models;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AutoPalace.Windows;

/// <summary>Everything in one window: the run, what the brain knows, settings and diagnostics.</summary>
public sealed partial class MainWindow : Window
{
    private readonly Plugin plugin;
    private int tab;
    private bool confirmSlots;
    private bool confirmResetTitle;
    private bool confirmJobSwitch;
    private bool confirmResetBrain;
    private DateTime lastEdit = DateTime.MinValue;

    private Configuration Config => plugin.Configuration;
    private Runner Runner => plugin.Runner;

    public MainWindow(Plugin plugin) : base($"{Dungeon.Current.PluginName}###{Dungeon.Current.PluginName}Main")
    {
        this.plugin = plugin;
        Size = new Vector2(640, 620);
        SizeConstraintMin = new Vector2(520, 420);
        SizeConstraintMax = new Vector2(1200, 1400);
    }

    /// <summary>Start, after the one-time agreement about save slots.</summary>
    public void RequestStart()
    {
        // The guide first: before the very first run, and whenever a plugin is missing or in the way.
        Runner.Deps.Refresh(force: true);
        if (!Config.SetupDone || !Runner.Deps.ReadyToStart)
        {
            plugin.SetupWindow.IsOpen = true;
            return;
        }
        if (!Config.SlotsConfirmed)
        {
            IsOpen = true;
            tab = 0;
            confirmSlots = true;
            return;
        }
        if (Runner.JobSwitchQuestion() != null)
        {
            IsOpen = true;
            tab = 0;
            confirmJobSwitch = true;
            return;
        }
        Runner.Start();
        if (Runner.Running && Config.HideWindowWhileRunning) IsOpen = false;
    }

    protected override void DrawContents()
    {
        Theme.WindowHeader(FontAwesomeIcon.Dungeon, Dungeon.Current.PluginName, Dungeon.Current.Tagline);
        Theme.TabStrip("tabs", ref tab,
            (FontAwesomeIcon.Play, "Run"),
            (FontAwesomeIcon.Brain, "Brain"),
            (FontAwesomeIcon.Cog, "Settings"),
            (FontAwesomeIcon.Stethoscope, "Diagnostics"),
            (FontAwesomeIcon.Dungeon, "More plugins"));
        ImGui.Spacing();

        using var region = Theme.Region("body", Vector2.Zero);
        if (!region) return;
        switch (tab)
        {
            case 0: DrawRun(); break;
            case 1: DrawBrain(); break;
            case 2: DrawSettings(); break;
            case 3: DrawDiagnostics(); break;
            case 4: FamilyPage.Draw(); break;
        }

        if (lastEdit != DateTime.MinValue && DateTime.UtcNow - lastEdit > TimeSpan.FromSeconds(1))
        {
            Config.Sanitize();
            plugin.ConfigService.Save();
            lastEdit = DateTime.MinValue;
        }
    }

    private void Changed() => lastEdit = DateTime.UtcNow;

    private int takeOverFloor = 11;
    private int takeOverSlot = -1;

    /// <summary>A solo run started without the plugin, to go on with as the title run.</summary>
    private void DrawTakeOver()
    {
        if (!ImGui.CollapsingHeader("Continue a run you started yourself") || GameActions.Player == null) return;
        var inside = Runner.Snap.InPalace && Runner.Snap.Floor > 0;
        ImGui.TextWrapped($"For a solo run on this job that was started without {Dungeon.Current.PluginName}. Pick the save slot it's in: the game shows both at the entrance.");
        if (inside) ImGui.TextColored(Theme.Text, $"You're on floor {Runner.Snap.Floor} of it.");
        else
        {
            ImGui.SetNextItemWidth(140);
            if (ImGui.BeginCombo("Next floor", takeOverFloor.ToString()))
            {
                for (var f = 1; f <= Dungeon.Current.LastFloor; f += 10)
                    if (ImGui.Selectable(f.ToString(), f == takeOverFloor)) takeOverFloor = f;
                ImGui.EndCombo();
            }
        }
        // The other slot holds a run of ours: only this one can be the player's.
        if (takeOverSlot < 0 || Config.ParkedRun.Active) takeOverSlot = Campaign.OwnRunSlot(Config);
        if (Config.ParkedRun.Active) ImGui.TextColored(Theme.TextMuted, $"In slot {takeOverSlot + 1}: the other one holds {Runner.JobLabel(Config.ParkedRun.JobId)}'s run.");
        else
        {
            Theme.SegmentedControl("takeover", ref takeOverSlot, "Slot 1", "Slot 2");
            if (Config.TitleRun.Attempts > 0 && takeOverSlot == Config.TitleSlot)
                ImGui.TextColored(Theme.Warn, $"{Dungeon.Current.PluginName}'s last run was in slot {Config.TitleSlot + 1}: if it's over, yours is in the other one.");
        }
        if (Theme.GhostButton("Make it the title run"))
        {
            Runner.TakeOver(inside ? Runner.Snap.Floor : takeOverFloor, takeOverSlot);
            takeOverSlot = -1;
        }
    }

    // ------------------------------------------------------------------ Run

    private void DrawRun()
    {
        var running = Runner.Running;
        Theme.UpdateBanner(plugin.Updates.NewerVersion);
        plugin.BugAnswersWindow.Badge();

        if (confirmSlots && !Config.SlotsConfirmed)
        {
            Theme.Callout(FontAwesomeIcon.ExclamationTriangle, $"Save slot {Config.TitleSlot + 1} is {Dungeon.Current.PluginName}'s",
                $"Slot {Config.TitleSlot + 1} holds the title run. {Dungeon.Current.PluginName} resets it when a new attempt starts, so anything "
                + "saved there now will be lost. You can pick the other slot in Settings.", Theme.Warn);
            if (Theme.PrimaryButton("I understand, start"))
            {
                Config.SlotsConfirmed = true;
                plugin.ConfigService.Save();
                confirmSlots = false;
                RequestStart();
            }
            ImGui.SameLine();
            if (Theme.GhostButton("Not now")) confirmSlots = false;
            Theme.Rule();
        }

        // Another job starts in a slot that gets reset: ask first.
        if (confirmJobSwitch)
        {
            var question = Runner.JobSwitchQuestion();
            if (question == null)
                confirmJobSwitch = false;
            else
            {
                var deletes = Runner.JobSwitchDeletes;
                Theme.Callout(FontAwesomeIcon.ExclamationTriangle, deletes ? "Delete a title run to make room?" : "Start in the other save slot?", question, Theme.Warn);
                if (Theme.DangerButton($"{(deletes ? "Delete it and start" : "Reset that slot and start")} as {Game.GameActions.JobAbbreviation}"))
                {
                    confirmJobSwitch = false;
                    Runner.Start(jobSwitchConfirmed: true);
                    if (Runner.Running && Config.HideWindowWhileRunning) IsOpen = false;
                }
                ImGui.SameLine();
                if (Theme.GhostButton("Not now")) confirmJobSwitch = false;
                Theme.Rule();
            }
        }

        var deps = Runner.Deps;
        deps.Refresh();
        if (!deps.RequiredOk)
        {
            Theme.Callout(FontAwesomeIcon.PuzzlePiece, "Missing plugins",
                $"{Dungeon.Current.PluginName} can't start without: {deps.MissingSummary}. Install or enable them below, then come back.", Theme.Bad);
            ImGui.Spacing();
        }

        if (Runner.ClosingAt != DateTime.MinValue)
        {
            var left = Math.Max(0, (int)(Runner.ClosingAt - DateTime.UtcNow).TotalSeconds);
            Theme.Callout(FontAwesomeIcon.PowerOff, "Title run lost",
                Runner.ShuttingDownPc ? $"The game closes in {left}s, then the PC shuts down." : $"The game closes in {left}s.", Theme.Bad);
            if (Theme.DangerButton("Cancel", new Vector2(120, 30))) Runner.CancelClosing();
            Theme.Rule();
        }

        if (Runner.TripGoal is { } goal)
        {
            Theme.Callout(FontAwesomeIcon.Home, "Done here", $"On the way: {goal}.", Theme.Crystal);
            if (Theme.DangerButton("Cancel the trip", new Vector2(150, 30))) Runner.CancelTrip();
            Theme.Rule();
        }

        // Big button and state.
        if (running)
        {
            if (Theme.DangerButton("Stop", new Vector2(120, 34))) Runner.Stop("you pressed Stop");
            ImGui.SameLine();
            if (Runner.StopPending)
            {
                if (Theme.GhostButton("Keep going", new Vector2(160, 34))) Runner.CancelStopAfterSet();
            }
            else if (Theme.GhostButton("Stop after this set", new Vector2(160, 34))) Runner.StopAfterSet();
        }
        else
        {
            ImGui.BeginDisabled(!deps.RequiredOk);
            if (Theme.PrimaryButton("Start", new Vector2(120, 34)))
                RequestStart();
            ImGui.EndDisabled();
        }
        ImGui.SameLine();
        var (label, color) = Runner.Phase switch
        {
            Phase.Error => ("Error", Theme.Bad),
            Phase.Finished => ("Done", Theme.Good),
            Phase.Dead => ("Knocked out", Theme.Bad),
            _ when running => (Runner.Phase.ToString(), Theme.Crystal),
            _ => ("Idle", Theme.TextMuted),
        };
        ImGui.AlignTextToFramePadding();
        Theme.Badge(label, color, filled: running);
        if (running && Runner.StopPending)
        {
            ImGui.SameLine();
            Theme.Badge(Runner.StopAtFloor > 0 ? $"Stops after floor {Runner.StopAtFloor}" : "Stops after this set", Theme.Warn, filled: true);
        }
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, Runner.Step);

        if (Runner.ErrorText is { } err && !running)
            Theme.Callout(FontAwesomeIcon.TimesCircle, "Stopped", err, Theme.Bad);

        Theme.Rule();

        // Numbers.
        var w = (ImGui.GetContentRegionAvail().X - 3 * 8) / 4;
        var t = Config.TitleRun;
        Theme.StatCard(FontAwesomeIcon.Flag, "Title run", t.Active ? $"Floor {t.NextFloor}" : "Not started", Theme.Gold, w,
            $"Goal: floor {Config.GoalFloor} · best {t.BestFloor} · attempts {t.Attempts}");
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.Shield, "Aetherpool", $"+{Config.AetherpoolArm}/+{Config.AetherpoolArmor}", Theme.Crystal, w,
            $"Arm / armour, read in {Dungeon.Current.Inside}");
        ImGui.SameLine(0, 8);
        var pots = GameActions.ItemCount(Dungeon.Current.PotionItem);
        var sherds = PotionShop.Offer is { } po ? $"{PotionShop.Currency(po)} {po.CostItemName}" : "no exchange found";
        Theme.StatCard(FontAwesomeIcon.Flask, $"{Dungeon.Current.PotionName}s", pots.ToString(), pots < Config.MinSustainingPotions ? Theme.Warn : Theme.Good, w,
            $"{sherds} to trade · {(Config.AutoBuyPotions ? $"auto-buys up to {Config.PotionTarget}" : "auto-buy off")}");
        ImGui.SameLine(0, 8);
        Theme.StatCard(FontAwesomeIcon.Brain, "Floors learned", Runner.Brain.Data.Floors.ToString(), Theme.GoldBright, w,
            $"{Runner.Brain.Data.Deaths} knock-outs remembered");

        ImGui.Spacing();
        Theme.Meter(Math.Clamp((t.Active ? t.NextFloor - 1 : 0) / (float)Config.GoalFloor, 0, 1), ImGui.GetContentRegionAvail().X, 8, Theme.Gold,
            $"Title progress {(t.Active ? t.NextFloor - 1 : 0)}/{Config.GoalFloor}");
        if (Config.ParkedRun is { Active: true } parked)
            ImGui.TextColored(Theme.TextMuted, $"Also saved: {Runner.JobLabel(parked.JobId)} at floor {parked.NextFloor}, slot {Config.FarmSlot + 1}. Start as {Runner.JobLabel(parked.JobId)} to carry on with it.");

        if (!running && !t.Active) DrawTakeOver();

        Theme.Rule();
        Theme.SectionHeader("Right now", FontAwesomeIcon.Eye);
        if (Runner.Snap.InPalace)
        {
            ImGui.TextColored(Theme.Text, $"Floor {Runner.Floor} · {Runner.FloorTime:mm\\:ss} on this floor · {Runner.SetTime:mm\\:ss} into the set (60:00 max)");
            if (Runner.Plan is { } plan)
                ImGui.TextColored(plan.Caution ? Theme.Warn : Theme.TextMuted,
                    $"Plan: {plan.Arm.Label} · VBM {plan.Clear}, pull {plan.MaxPull} · panic below {plan.EmergencyHp:P0} · {plan.Why}");
            var held = Palace.All().Where(p => Runner.Snap.Count(p) > 0).Select(p => $"{p} {Runner.Snap.Count(p)}");
            ImGui.TextColored(Theme.TextMuted, $"Pomanders: {string.Join(", ", held.DefaultIfEmpty("none"))}");
        }
        else if (Runner.Run is { } run)
        {
            ImGui.TextColored(Theme.Text, run.Reason);
        }
        else
        {
            var next = Campaign.Next(Config);
            ImGui.TextColored(Theme.TextMuted, next == null ? "The campaign is complete." : $"Next: {next.Reason}");
        }
        ImGui.TextColored(Theme.TextFaint, $"This session: {Runner.SessionFloors} floors, {Runner.SessionSets} sets, {Runner.SessionDeaths} knock-outs");

        Theme.Rule();
        Theme.SectionHeader("What happened", FontAwesomeIcon.List);
        // Fixed height, above the plugin list, so it's always on screen.
        var logHeight = Math.Max(140f, ImGui.GetContentRegionAvail().Y - 60f);
        using (var log = Theme.Region("events", new Vector2(0, logHeight)))
        {
            if (log)
            {
                if (Runner.Events.Count == 0)
                    ImGui.TextColored(Theme.TextFaint, "Nothing yet: press Start.");
                for (var i = Runner.Events.Count - 1; i >= 0 && i >= Runner.Events.Count - 80; i--)
                {
                    var (time, text) = Runner.Events[i];
                    ImGui.TextColored(Theme.TextFaint, $"{time:HH:mm:ss}");
                    ImGui.SameLine();
                    ImGui.TextWrapped(text);
                }
            }
        }

        Theme.Rule();
        DrawDependencies();
    }

    /// <summary>Opens the window on the Run tab, where the missing plugins are listed: only when asked, never by itself at login.</summary>
    public void ShowDependencies()
    {
        IsOpen = true;
        tab = 0;
    }

    private bool showPluginDetails;

    private void DrawDependencies()
    {
        var deps = Runner.Deps;
        var conflicts = deps.ActiveConflicts.ToList();

        // All good: one line, details on demand.
        if (deps.RequiredOk && !showPluginDetails)
        {
            Theme.Icon(FontAwesomeIcon.CheckCircle, Theme.Good);
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextMuted, "Plugins ready: " + string.Join(" · ", deps.All.Where(d => d.Ok).Select(d => d.LoadedAs == "MappingTheRealm" ? d.Name : d.LoadedAs ?? d.Name)));
            if (conflicts.Count > 0)
            {
                ImGui.SameLine();
                Theme.Icon(FontAwesomeIcon.InfoCircle, Theme.TextFaint);
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextFaint, $"{conflicts.Count} could interfere");
                if (ImGui.IsItemHovered())
                    Theme.Tooltip(string.Join("\n\n", conflicts.Select(c => $"{c.Name}: {c.Why}")));
            }
            ImGui.SameLine();
            if (Theme.GhostButton("Details")) showPluginDetails = true;
            ImGui.SameLine();
            if (Theme.GhostButton("Setup guide")) plugin.SetupWindow.IsOpen = true;
            return;
        }

        Theme.SectionHeader("Plugins it drives", FontAwesomeIcon.Plug);
        ImGui.SameLine();
        if (Theme.GhostButton("Setup guide")) plugin.SetupWindow.IsOpen = true;
        if (deps.RequiredOk)
        {
            ImGui.SameLine();
            if (Theme.GhostButton("Hide")) showPluginDetails = false;
        }
        foreach (var d in deps.All)
        {
            var (icon, color, state) = d.State switch
            {
                Ipc.DependencyState.Ready => (FontAwesomeIcon.CheckCircle, Theme.Good, d.Version != null ? $"v{d.Version}" : "ready"),
                Ipc.DependencyState.NotResponding => (FontAwesomeIcon.ExclamationCircle, Theme.Warn, "loaded, not answering yet"),
                _ when d.Required => (FontAwesomeIcon.TimesCircle, Theme.Bad, "missing"),
                _ => (FontAwesomeIcon.MinusCircle, Theme.TextFaint, "not installed (optional)"),
            };
            ImGui.PushID(d.Name);
            Theme.Icon(icon, color);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, d.Name);
            ImGui.SameLine();
            ImGui.TextColored(color, state);
            ImGui.Indent(24);
            ImGui.TextColored(Theme.TextFaint, d.Required ? d.Why : $"Optional. {d.Why}");
            if (!d.Ok)
            {
                if (Theme.GhostButton("Find in the plugin installer"))
                    Ipc.Dependencies.OpenInstaller(d.Install);
                if (d.RepoUrl != null)
                {
                    ImGui.SameLine();
                    if (Theme.GhostButton("Copy its repository URL"))
                        ImGui.SetClipboardText(d.RepoUrl);
                    if (ImGui.IsItemHovered())
                        Theme.Tooltip($"{d.RepoUrl}\nAdd it in /xlsettings > Experimental > Custom Plugin Repositories, save, then install from /xlplugins.");
                }
                if (Ipc.Dependencies.RealmSilent(d))
                {
                    if (Theme.GhostButton("Have it answer now")) Ipc.Dependencies.WakeRealm();
                    if (ImGui.IsItemHovered()) Theme.Tooltip("Types /mtr vnavipc on for you. Needed once if vnavmesh was turned off with the game running.");
                }
                else if (plugin.Runner.Deps.VbmRobbed(d))
                {
                    ImGui.PushTextWrapPos();
                    ImGui.TextColored(Theme.Warn, $"{Ipc.Dependencies.VbmHelp}.");
                    ImGui.PopTextWrapPos();
                }
                else if (d.State == Ipc.DependencyState.NotResponding)
                    ImGui.TextColored(Theme.Warn, "If this lasts, disable and re-enable it in /xlplugins or update it.");
            }
            ImGui.Unindent(24);
            ImGui.PopID();
        }

        if (conflicts.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Theme.TextFaint, "Loaded and could interfere (hover for why):");
            foreach (var c in conflicts)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextMuted, c.Name);
                if (ImGui.IsItemHovered()) Theme.Tooltip(c.Why);
            }
        }
    }

    // ------------------------------------------------------------------ Brain

    private void DrawBrain()
    {
        var brain = Runner.Brain;
        ImGui.TextWrapped($"{Dungeon.Current.PluginName} learns from every floor it plays. It keeps to what has proven safe, and tries a faster "
                          + "style only after a clean floor at full health, never on a boss floor. Anonymous figures (floors, deaths, "
                          + "hits) are shared with every player, and recordings of your fights are sent to improve the bot and to train EchoAI, unless you turn that off in Settings.");
        if (Learning.EchoAI.Available)
            ImGui.TextWrapped("EchoAI is the plugin's own model: it runs on this PC and watches every fight for danger. When it warns, a tank's short defensive and a spare instant potion go in sooner. It also follows the monsters that walk about, and moves a fight off the path of one that is coming. "
                              + "The more fights it learns from the better it gets, and the more it will be trusted with.");
        ImGui.Spacing();

        var role = GameActions.Role;
        Theme.SectionHeader($"Play styles for {role}", FontAwesomeIcon.ChessKnight);
        if (ImGui.BeginTable("arms", 2 + Brain.Arms.Length, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("Floors");
            ImGui.TableSetupColumn("Panic HP");
            foreach (var a in Brain.Arms) ImGui.TableSetupColumn(a.Id);
            ImGui.TableHeadersRow();
            for (var b = 0; b < 20; b++)
            {
                var ctx = Brain.Context(role, b);
                var any = Brain.Arms.Any(a => brain.Stats(ctx, a.Id).N > 0);
                if (!any && b > 0 && b != 5) continue;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Text, $"{b * 10 + 1}-{b * 10 + 10}");
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.TextMuted, $"{brain.EmergencyHp(b):P0}");
                foreach (var a in Brain.Arms)
                {
                    ImGui.TableNextColumn();
                    var s = brain.Stats(ctx, a.Id);
                    if (s.N == 0) { ImGui.TextColored(Theme.TextFaint, "-"); continue; }
                    var c = s.Deaths > 0 ? Theme.Bad : s.Mean > 0.6 ? Theme.Good : Theme.Text;
                    ImGui.TextColored(c, $"{s.Mean:+0.00;-0.00} ×{s.N}");
                    if (ImGui.IsItemHovered())
                        Theme.Tooltip($"{a.Label}\n{s.N} floors · {s.Deaths} knock-outs · {s.AvgSeconds:F0}s avg · lowest HP {s.AvgMinHp:P0} avg");
                }
            }
            ImGui.EndTable();
        }

        Theme.Rule();
        Theme.SectionHeader("Monsters to respect", FontAwesomeIcon.Skull);
        var mobs = brain.Data.Mobs.Values.Where(m => m.Encounters > 0).OrderByDescending(m => m.Danger).Take(20).ToList();
        if (mobs.Count == 0)
            ImGui.TextColored(Theme.TextFaint, $"Nothing yet. It fills up as {Dungeon.Current.PluginName} plays.");
        foreach (var m in mobs)
        {
            ImGui.TextColored(m.IsDangerous ? Theme.Bad : Theme.Text, m.Name);
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextFaint, $"met {m.Encounters}× · knocked us out {m.Deaths}× · lowest HP {m.AvgMinHp:P0} avg · up to floor {m.MaxFloor}");
        }

        Theme.Rule();
        Theme.SectionHeader("Last floors", FontAwesomeIcon.History);
        foreach (var r in Runner.Telemetry.Recent.Reverse().Take(15))
        {
            ImGui.TextColored(r.Died ? Theme.Bad : Theme.TextMuted,
                $"{r.Time.ToLocalTime():MM-dd HH:mm} · {r.Kind} · {r.Job} · floor {r.Floor} · {r.Arm} · {r.Seconds:F0}s · min HP {r.MinHp:P0}{(r.Died ? $" · KO {r.KilledBy}" : string.Empty)}");
        }
    }

    // ------------------------------------------------------------------ Settings

    private void DrawTomestones()
    {
        Theme.Rule();
        Theme.SectionHeader("Tomestones", FontAwesomeIcon.Coins);
        var ks = Runner.Knightshopper;
        var spend = Config.SpendTomestones;
        if (Theme.ToggleRow("Spend tomestones with Knightshopper", ref spend,
                $"Between runs, once out of {Dungeon.Current.Inside}, Knightshopper buys your saved tomestone list when Poetics, Mathematics or Mnemonics reach the line below, then {Dungeon.Current.PluginName} goes back. "
                + $"In Knightshopper, under Settings > IPC: turn both switches on and add {Dungeon.Current.PluginName}. Its \"Keep at least\" and IPC minimums still apply."))
        { Config.SpendTomestones = spend; Changed(); }
        if (!ks.Available)
        {
            ImGui.TextColored(Theme.TextFaint, "Knightshopper isn't loaded (puni.sh/api/repository/knightmore).");
            return;
        }
        if (!Config.SpendTomestones) return;
        if (Ipc.KnightshopperConsent.Missing(Dungeon.Current.PluginName) is { } missing)
        {
            Theme.Callout(FontAwesomeIcon.ExclamationTriangle, $"Knightshopper doesn't let {Dungeon.Current.PluginName} buy yet",
                $"It only buys for plugins you've allowed. In Knightshopper, under Settings > IPC: {missing}. This notice goes away once it's done.", Theme.Warn);
            if (Theme.PrimaryButton("Open Knightshopper")) Ipc.Knightshopper.Open();
            ImGui.SameLine();
            if (Theme.GhostButton($"Copy \"{Dungeon.Current.PluginName}\"")) ImGui.SetClipboardText(Dungeon.Current.PluginName);
            ImGui.Spacing();
        }

        var lists = ks.TomestoneLists();
        var current = Array.FindIndex(lists, l => l.Id.ToString() == Config.TomestoneListId);
        var label = current >= 0 ? lists[current].Name : "The list selected in Knightshopper";
        ImGui.TextColored(Theme.TextMuted, "List");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(260);
        if (ImGui.BeginCombo("##tomelist", label))
        {
            if (ImGui.Selectable("The list selected in Knightshopper", current < 0)) { Config.TomestoneListId = string.Empty; Changed(); }
            foreach (var l in lists)
                if (ImGui.Selectable($"{l.Name}##{l.Id}", l.Id.ToString() == Config.TomestoneListId)) { Config.TomestoneListId = l.Id.ToString(); Changed(); }
            ImGui.EndCombo();
        }

        foreach (var (name, have, _) in Runner.Tomestones())
        {
            var line = name switch { "Poetics" => Config.PoeticsSpendAt, "Mathematics" => Config.MathematicsSpendAt, _ => Config.MnemonicsSpendAt };
            if (Theme.SliderInt($"{name}: shop at (have {have:N0}, 0 = never)", ref line, 0, 2000))
            {
                if (name == "Poetics") Config.PoeticsSpendAt = line;
                else if (name == "Mathematics") Config.MathematicsSpendAt = line;
                else Config.MnemonicsSpendAt = line;
                Changed();
            }
        }
    }

    private void DrawSettings()
    {
        Theme.SectionHeader("Campaign", FontAwesomeIcon.Flag);
        var goal = (int)Config.Goal;
        ImGui.TextColored(Theme.TextMuted, "Goal");
        ImGui.SameLine();
        if (Theme.SegmentedControl("goal", ref goal, Dungeon.Current.Goals.Select(g => $"Floor {g.Floor} · {g.Title}").ToArray()))
        {
            Config.Goal = (CampaignGoal)goal;
            Changed();
        }

        var title = Config.TitleSlot;
        ImGui.TextColored(Theme.TextMuted, "Title run slot");
        ImGui.SameLine();
        if (Theme.SegmentedControl("slot", ref title, "Slot 1", "Slot 2"))
        {
            // Each run stays with the slot it's saved in.
            if (title != Config.TitleSlot) Campaign.SwapRuns(Config);
            Changed();
        }

        var dig = Config.DigHoard;
        if (Theme.ToggleRow("Dig up the Accursed Hoard", ref dig,
                $"When a {Palace.Name(Pomander.Intuition)} shows the hoard, walk there (around the traps) and dig it up before the {Dungeon.Current.PassageName}. Skipped with fewer than 3 free inventory slots, on boss floors, and after 45s."))
        { Config.DigHoard = dig; Changed(); }
        var sacks = Config.OpenSacks;
        if (Theme.ToggleRow("Have the hoard sacks appraised", ref sacks,
                $"Between runs, {Dungeon.Current.AppraiserName}, next to {Dungeon.Current.EntryNpcName} in {Dungeon.Current.EntryPlace}, appraises the sacks from the Accursed Hoard (they can't be opened any other way). Needs at least 2 free inventory slots."))
        { Config.OpenSacks = sacks; Changed(); }

        DrawTomestones();

        Theme.Rule();
        Theme.SectionHeader("Safety", FontAwesomeIcon.ShieldAlt);
        var minPots = Config.MinSustainingPotions;
        if (Theme.SliderInt("Warn below this many potions", ref minPots, 0, 99)) { Config.MinSustainingPotions = minPots; Changed(); }
        var reqPots = Config.RequiredSustainingPotions;
        if (Theme.SliderInt("Don't start a title set below", ref reqPots, 0, 99)) { Config.RequiredSustainingPotions = reqPots; Changed(); }
        Toggle($"Buy {Dungeon.Current.PotionName}s automatically", () => Config.AutoBuyPotions, v => Config.AutoBuyPotions = v,
            $"Trades {PotionShop.Offer?.CostItemName ?? "the vendor's currency"} for potions at the vendor next to {Dungeon.Current.EntryNpcName}, between two sets, whenever fewer than {Engine.PotionRule.BuyUnder(Config.MinSustainingPotions)} are left.");
        // The exchange hands them out a stack at a time (20 for one fragment or potsherd): the target goes in whole stacks.
        var stack = (int)(PotionShop.Offer?.PerPurchase ?? 1);
        var target = Config.PotionTarget;
        if (Theme.SliderInt("Buy up to this many potions", ref target, Math.Max(stack, 20), 300))
        {
            Config.PotionTarget = Math.Max(stack, (int)Math.Round(target / (double)stack) * stack);
            Changed();
        }
        var stuck = Config.StuckSeconds;
        if (Theme.SliderInt("Seconds standing still before the watchdog acts", ref stuck, 8, 120)) { Config.StuckSeconds = stuck; Changed(); }
        var stopAfter = Config.StopAfterSet;
        if (Theme.ToggleRow("Stop after every set", ref stopAfter, "Plays one set of ten floors, then stops.")) { Config.StopAfterSet = stopAfter; Changed(); }
        DrawAfterDeath();

        Theme.Rule();
        Theme.SectionHeader("Pomanders", FontAwesomeIcon.Magic);
        Toggle("Use pomanders", () => Config.AutoPomanders, v => Config.AutoPomanders = v, "On: the plugin decides when each one is used. Off: that's left to VBM's own Deep Dungeon settings. Turn the automatic pomanders off there while this is on, or both spend them.");
        Toggle("Raising ready ahead of time (title run)", () => Config.PomanderRaisingOnBoss, v => Config.PomanderRaisingOnBoss = v,
            "On: one is put on early, before bosses too, and stays until a KO or the end of the set. Off: it stays in the bag until HP gets low in a fight.");
        Toggle("Steel and Strength before bosses", () => Config.PomanderBuffsOnBoss, v => Config.PomanderBuffsOnBoss = v);
        Toggle("Serenity against bad enchantments", () => Config.PomanderSerenity, v => Config.PomanderSerenity = v);
        Toggle("Purity against pox", () => Config.PomanderPurity, v => Config.PomanderPurity = v);
        Toggle("Emergencies: Witching, Steel, Lust, Rage", () => Config.PomanderEmergency, v => Config.PomanderEmergency = v,
            "What's used when HP gets low in a fight or too many monsters are on us. That includes a Raising from the bag.");
        Toggle("Eat food (keeps Well Fed up)", () => Config.AutoFood, v => Config.AutoFood = v,
            "Out of combat, when Well Fed is missing or under 5 minutes. HQ Vitality food is +10% HP. Uses the best Vitality meal in the bag unless an item id is set below.");
        var foodId = (int)Config.FoodItemId;
        if (ImGui.InputInt("Food item id (0 = best in the bag)", ref foodId) && foodId >= 0) { Config.FoodItemId = (uint)foodId; Changed(); }

        Theme.Rule();
        Theme.SectionHeader("Bosses the bot fights", FontAwesomeIcon.Dragon);
        ImGui.TextWrapped("Ticked: the bot fights it. Unticked: it buffs up, stops in front of the boss and tells you it's your turn; once the boss is down it carries on by itself.");
        if (ImGui.SmallButton("All")) { Config.ManualBossFloors.Clear(); Changed(); }
        ImGui.SameLine();
        if (ImGui.SmallButton("None")) { foreach (var (f, _) in Dungeon.Current.Bosses) Config.ManualBossFloors.Add(f); Changed(); }
        if (ImGui.BeginTable("##bosses", 2))
        {
            foreach (var (f, name) in Dungeon.Current.Bosses)
            {
                ImGui.TableNextColumn();
                var auto = !Config.ManualBossFloors.Contains(f);
                if (ImGui.Checkbox($"{f}  {name}##boss{f}", ref auto))
                {
                    if (auto) Config.ManualBossFloors.Remove(f); else Config.ManualBossFloors.Add(f);
                    Changed();
                }
            }
            ImGui.EndTable();
        }

        Theme.Rule();
        Theme.SectionHeader("BossMod and feedback", FontAwesomeIcon.Plug);
        Toggle("VBM's Deep Dungeon minimap", () => Config.VbmMinimap, v => Config.VbmMinimap = v);
        Toggle("Close the game's character info window on each floor", () => Config.HideNativeStatus, v => Config.HideNativeStatus = v);
        Toggle("Messages in chat", () => Config.EchoToChat, v => Config.EchoToChat = v);
        Toggle("Status overlay while running", () => Config.ShowOverlay, v => Config.ShowOverlay = v);
        Toggle("Explain decisions in the overlay", () => Config.ExplainInOverlay, v => Config.ExplainInOverlay = v);
        Toggle("Close this window when a run starts", () => Config.HideWindowWhileRunning, v => Config.HideWindowWhileRunning = v);
        Toggle("Lock the overlay", () => Config.OverlayLocked, v => Config.OverlayLocked = v);
        CinemaKeyRow();
        var notice = (int)Config.AfterUpdate;
        ImGui.SetNextItemWidth(260);
        if (ImGui.Combo("After an update", ref notice, UpdateNoticeLabels, UpdateNoticeLabels.Length))
        {
            Config.AfterUpdate = (UpdateNotice)notice;
            Changed();
        }
        Toggle("Share anonymous stats", () => Config.ShareAnonymousStats, v => Config.ShareAnonymousStats = v,
            "Sends each floor (job, floor, time, lowest HP, deaths and what caused them, pomanders, aetherpool, how many trap spots Palantir knows, which plugins known to get in the way are loaded) to the plugin site for the community records "
            + "and to improve the bot, and that a run is going on, for the site's live counter. No character name, world or chat; a random id tells installations apart.");
        ImGui.TextDisabled($"    {Runner.Community.LastResult}");
        if (Config.ShareAnonymousStats)
        {
            Toggle("Share fight recordings", () => Config.ShareFights, v => Config.ShareFights = v,
                "Also sends a small recording of each floor (about 6 KB): where you and the monsters stood, what was cast, HP, the effects on you, the hits you took, the skills and items you used, what you held and what the plugin chose to do. "
                + "It's how dodges, pulls and boss fights get better, and what EchoAI, the plugin's own model, is trained on. No names and no other players. Turned off, whatever is still waiting on your PC is deleted.");
            if (Config.ShareFights) ImGui.TextDisabled($"    {Runner.Fights.LastResult}");
        }

        Theme.Rule();
        Theme.SectionHeader("Start over", FontAwesomeIcon.Undo);
        if (!confirmResetTitle)
        {
            if (Theme.GhostButton("Forget the title run")) confirmResetTitle = true;
        }
        else
        {
            ImGui.TextColored(Theme.Warn, "The next title run will reset its slot and start from floor 1.");
            if (Theme.DangerButton("Forget it")) { Config.TitleRun = new TitleRunState(); confirmResetTitle = false; Changed(); }
            ImGui.SameLine();
            if (Theme.GhostButton("Keep it")) confirmResetTitle = false;
        }
        ImGui.SameLine();
        if (!confirmResetBrain)
        {
            if (Theme.GhostButton("Forget everything learned")) confirmResetBrain = true;
        }
        else
        {
            if (Theme.DangerButton("Wipe the brain")) { Runner.Brain.Reset(); confirmResetBrain = false; }
            ImGui.SameLine();
            if (Theme.GhostButton("Keep it##brain")) confirmResetBrain = false;
        }
        ImGui.SameLine();
        if (Theme.GhostButton("What's new")) plugin.ChangelogWindow.ShowAll();
    }


    private bool pickingCinemaKey;

    private void CinemaKeyRow()
    {
        var key = Config.CinemaKey;
        if (ImGui.Button(pickingCinemaKey ? "Press a key…###cinemakey" : $"{(key == 0 ? "No key" : (Dalamud.Game.ClientState.Keys.VirtualKey)key)}###cinemakey", new Vector2(160, 0)))
            pickingCinemaKey = !pickingCinemaKey;
        ImGui.SameLine();
        ImGui.TextUnformatted("Cinematic camera (during a run)");
        if (key != 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Clear##cinemakey")) { Config.CinemaKey = 0; Changed(); }
        }
        if (!pickingCinemaKey || Cinema.Cinema.Held() is not (> 0 and var held)) return;
        Config.CinemaKey = held;
        pickingCinemaKey = false;
        Changed();
    }

    private void Toggle(string label, Func<bool> get, Action<bool> set, string? help = null)
    {
        var v = get();
        if (Theme.ToggleRow(label, ref v, help))
        {
            set(v);
            Changed();
        }
    }

    // ------------------------------------------------------------------ Diagnostics

    private static readonly string[] UpdateNoticeLabels = ["A small card in the corner", "The full what's new window", "Nothing"];

    private static readonly string[] AfterDeathLabels =
    [
        "Try again with the same job",
        "Try again with another job",
        $"Stop and wait outside {Dungeon.Current.Inside}",
        "Close the game",
        "Close the game and shut down the PC",
        "Follow my run plan",
        "Stop and go home",
        "Stop and go to an inn",
        "Stop and go to the FC house",
    ];

    private static readonly string[] PlanEndLabels = ["Stop and wait outside", "Close the game", "Close the game and shut down the PC",
        "Go home", "Go to an inn", "Go to the FC house"];
    private static readonly AfterDeathAction[] PlanEnds = [AfterDeathAction.StayOutside, AfterDeathAction.CloseGame, AfterDeathAction.ShutDownPc,
        AfterDeathAction.GoHome, AfterDeathAction.GoToInn, AfterDeathAction.GoToFcHouse];

    /// <summary>The run plan: job lines with their number of runs, in order, then what to do at the end.</summary>
    private void DrawRunPlan()
    {
        var plan = Config.RunPlan;
        var jobs = Runner.JobsWithGearsets();
        var remove = -1;
        for (var i = 0; i < plan.Count; i++)
        {
            var step = plan[i];
            ImGui.PushID($"plan{i}");
            var current = i == Config.PlanStepIndex;
            ImGui.TextColored(current ? Theme.Gold : Theme.TextFaint, $"{i + 1}.");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(150);
            if (ImGui.BeginCombo("##job", step.JobId == 0 ? "Pick a job" : Runner.JobLabel(step.JobId)))
            {
                foreach (var j in jobs)
                    if (ImGui.Selectable(Runner.JobLabel(j), j == step.JobId)) { step.JobId = j; Changed(); }
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            var runs = step.Runs;
            ImGui.SetNextItemWidth(90);
            if (ImGui.InputInt("##runs", ref runs)) { step.Runs = Math.Clamp(runs, 1, 99); Changed(); }
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextMuted, step.Runs == 1 ? "run" : "runs");
            ImGui.SameLine();
            if (Theme.GhostButton("Remove")) remove = i;
            if (current && Config.PlanRunsDone > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextFaint, $"{Config.PlanRunsDone} played");
            }
            ImGui.PopID();
        }
        if (remove >= 0)
        {
            plan.RemoveAt(remove);
            if (Config.PlanStepIndex > remove) Config.PlanStepIndex--;
            else if (Config.PlanStepIndex == remove) Config.PlanRunsDone = 0;
            Changed();
        }
        if (Theme.GhostButton("Add a job"))
        {
            plan.Add(new PlanStep { JobId = plan.Count == 0 ? Runner.CurrentJobId : 0, Runs = 1 });
            Changed();
        }
        ImGui.SameLine();
        if (Theme.GhostButton("Start the plan over"))
        {
            Config.PlanStepIndex = 0;
            Config.PlanRunsDone = 0;
            Changed();
        }

        ImGui.TextColored(Theme.TextMuted, "Then");
        ImGui.SameLine();
        var end = Math.Max(0, Array.IndexOf(PlanEnds, Config.PlanEnd));
        ImGui.SetNextItemWidth(280);
        if (ImGui.BeginCombo("##planend", PlanEndLabels[end]))
        {
            for (var i = 0; i < PlanEndLabels.Length; i++)
                if (ImGui.Selectable(PlanEndLabels[i], i == end)) { Config.PlanEnd = PlanEnds[i]; Changed(); }
            ImGui.EndCombo();
        }
        DrawTrip(Config.PlanEnd);
        if (Runner.PlanProgress is { } progress)
            ImGui.TextColored(Theme.Gold, $"Now: {progress}");
        if (jobs.Count == 0) ImGui.TextColored(Theme.Warn, "No gear sets found: each job of the plan needs one.");
    }

    /// <summary>Under a choice that ends with a trip: which inn, and what the trip needs.</summary>
    private void DrawTrip(AfterDeathAction where)
    {
        if (!Runner.IsTrip(where)) return;
        if (where == AfterDeathAction.GoToInn)
        {
            ImGui.TextColored(Theme.TextMuted, "Inn");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(180);
            if (ImGui.BeginCombo("##tripinn", Runner.InnOf(Config).City))
            {
                for (var i = 0; i < TripRule.Inns.Count; i++)
                    if (ImGui.Selectable(TripRule.Inns[i].City, i == Config.TripInn)) { Config.TripInn = i; Changed(); }
                ImGui.EndCombo();
            }
        }
        if (!Runner.Navmesh.CanTravel)
            ImGui.TextColored(Theme.Warn, "Needs Mapping the Realm: without it the bot stays outside.");
    }

    private void DrawAfterDeath()
    {
        ImGui.TextColored(Theme.TextMuted, "After a lost title run");
        ImGui.SameLine();
        var current = (int)Config.AfterDeath;
        ImGui.SetNextItemWidth(280);
        if (ImGui.BeginCombo("##afterdeath", AfterDeathLabels[current]))
        {
            for (var i = 0; i < AfterDeathLabels.Length; i++)
                if (ImGui.Selectable(AfterDeathLabels[i], i == current)) { Config.AfterDeath = (AfterDeathAction)i; Changed(); }
            ImGui.EndCombo();
        }

        if (Config.AfterDeath == AfterDeathAction.FollowPlan) DrawRunPlan();
        else DrawTrip(Config.AfterDeath);

        if (Config.AfterDeath == AfterDeathAction.RetryOtherJob)
        {
            var jobs = Runner.JobsWithGearsets();
            var label = Config.AfterDeathJobId == 0 ? "Pick a job" : Runner.JobLabel(Config.AfterDeathJobId);
            ImGui.TextColored(Theme.TextMuted, "Next job");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(160);
            if (ImGui.BeginCombo("##afterdeathjob", label))
            {
                foreach (var j in jobs)
                    if (ImGui.Selectable(Runner.JobLabel(j), j == Config.AfterDeathJobId)) { Config.AfterDeathJobId = j; Changed(); }
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextFaint, jobs.Count == 0 ? "no gear sets found" : "uses that job's gear set");
        }

        var help = Config.AfterDeath switch
        {
            AfterDeathAction.RetrySameJob => "A new attempt starts from floor 1 right away.",
            AfterDeathAction.RetryOtherJob => "Back outside, changes gear set, then starts a new attempt from floor 1.",
            AfterDeathAction.StayOutside => $"Leaves {Dungeon.Current.Inside} and stops. Press Start for the next attempt.",
            AfterDeathAction.CloseGame => $"Leaves {Dungeon.Current.Inside}, then closes the game after 30 seconds (cancel button in this window).",
            AfterDeathAction.GoHome => "Stops and goes to your private house, or to your apartment if you have no house. Cancel button in this window.",
            AfterDeathAction.GoToInn => "Stops and goes to a room of this inn. You need to have been there. Cancel button in this window.",
            AfterDeathAction.GoToFcHouse => "Stops and goes to your Free Company's house. Cancel button in this window.",
            AfterDeathAction.FollowPlan => "The run in progress is the plan's current one. Each lost run counts one; when a line is done "
                + "it changes to the next job's gear set and starts again from floor 1. After the last run, the step under 'Then'.",
            _ => $"Leaves {Dungeon.Current.Inside}, closes the game after 30 seconds and shuts Windows down after 90 (cancel button in this window, or 'shutdown /a').",
        };
        ImGui.TextColored(Theme.TextFaint, help);
    }

    private void DrawDiagnostics()
    {
        if (Theme.GhostButton("Copy report"))
            ImGui.SetClipboardText(BuildReport());
        ImGui.SameLine();
        if (Theme.GhostButton("Report a bug", tint: Theme.Warn))
            plugin.BugReportWindow.Show();
        ImGui.SameLine();
        if (Theme.GhostButton("Clear log"))
            Plugin.Log.Clear();
        ImGui.SameLine();
        ImGui.TextColored(Theme.TextFaint, $"{plugin.FrameErrors} frame errors · backend: {Runner.Vbm.BackendName} · preset: {Runner.Vbm.ActivePreset ?? (Runner.Vbm.Available ? "none, made at Start" : "VBM isn't answering")} · AI: {(Runner.Vbm.AiEnabled ? "on" : "off")}");

        using var region = Theme.Region("log", Vector2.Zero);
        if (!region) return;
        foreach (var e in Plugin.Log.Snapshot().AsEnumerable().Reverse().Take(400))
        {
            var c = e.Level switch
            {
                Services.LogLevel.Error => Theme.Bad,
                Services.LogLevel.Warning => Theme.Warn,
                Services.LogLevel.Debug => Theme.TextFaint,
                _ => Theme.TextMuted,
            };
            ImGui.TextColored(c, e.Format());
        }
    }

    private string BuildReport()
    {
        var sb = new StringBuilder(StateReport());
        sb.AppendLine("--- log ---");
        foreach (var e in Plugin.Log.Snapshot().TakeLast(300)) sb.AppendLine(e.Format());
        return sb.ToString();
    }

    /// <summary>Where the plugin and the run are: the head of a report.</summary>
    internal string StateReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Dungeon.Current.PluginName} {Changelog.CurrentVersion}");
        sb.AppendLine($"Job {GameActions.JobAbbreviation} ({GameActions.Role}) · territory {GameActions.Territory}");
        sb.AppendLine($"Running {Runner.Running} · {Runner.Phase} · {Runner.Step}");
        sb.AppendLine($"Floor {Runner.Snap.Floor} · passage {Runner.Snap.PassageProgress} · aetherpool +{Config.AetherpoolArm}/+{Config.AetherpoolArmor}");
        sb.AppendLine($"Shared knowledge: {Learning.CommunityKnowledge.Summary}");
        sb.AppendLine($"Title: active {Config.TitleRun.Active}, next {Config.TitleRun.NextFloor}, best {Config.TitleRun.BestFloor}, attempts {Config.TitleRun.Attempts}");
        foreach (var d in Runner.Deps.All) sb.AppendLine($"{d.Name}: {d.State} {d.LoadedAs} {d.Version}");
        foreach (var c in Runner.Deps.ActiveConflicts) sb.AppendLine($"Conflict loaded: {c.Name}");
        if (PotionShop.Offer is { } offer) sb.AppendLine($"Potions: {GameActions.ItemCount(Dungeon.Current.PotionItem)} · {offer.CostItemName}: {PotionShop.Currency(offer)} · shop {offer.ShopName} ({offer.ShopId})");
        return sb.ToString();
    }
}
