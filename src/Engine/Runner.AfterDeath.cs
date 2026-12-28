using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AutoPalace.Game;
using AutoPalace.Models;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace AutoPalace.Engine;

/// <summary>What happens once a title run is lost (knocked out, or the set's clock ran out) and we're back outside.</summary>
public sealed partial class Runner
{
    /// <summary>A title run was lost this session and the follow-up hasn't been carried out yet.</summary>
    private bool titleLostPending;

    /// <summary>When the game closes itself (close-the-game and shut-down choices). MinValue: nothing pending.</summary>
    public DateTime ClosingAt { get; private set; } = DateTime.MinValue;
    public bool ShuttingDownPc { get; private set; }

    private DateTime gearsetTriedAt = DateTime.MinValue;
    private int gearsetTries;

    /// <summary>The jobs that can enter the Palace, as ClassJob ids.</summary>
    public static readonly uint[] PalaceJobs = [19, 21, 32, 37, 24, 28, 33, 40, 20, 22, 30, 34, 39, 41, 23, 31, 38, 25, 27, 35, 42];

    /// <summary>The run that just ended got far enough for its title: no new attempt.</summary>
    private bool titleEarned;

    private string CampaignTitle => Configuration.GoalOf(Config.Goal).Title;

    /// <summary>Called from RecordDeath on a title run.</summary>
    private void OnTitleLost()
    {
        titleLostPending = true;
        planCounted = false;
    }

    /// <summary>The lost run has been counted against the plan (once per loss).</summary>
    private bool planCounted;

    /// <summary>For the settings and the overlay: "run 2 of 5 · WAR 1 of 2", or null without a plan.</summary>
    public string? PlanProgress
    {
        get
        {
            var plan = Config.RunPlan;
            if (Config.AfterDeath != AfterDeathAction.FollowPlan || plan.Count == 0) return null;
            var total = plan.Sum(p => Math.Max(1, p.Runs));
            var done = plan.Take(Config.PlanStepIndex).Sum(p => Math.Max(1, p.Runs)) + Config.PlanRunsDone;
            if (Config.PlanStepIndex >= plan.Count) return $"plan done ({total} runs)";
            var step = plan[Config.PlanStepIndex];
            return $"run {Math.Min(done + 1, total)} of {total} · {JobName(step.JobId)} {Config.PlanRunsDone + 1} of {Math.Max(1, step.Runs)}";
        }
    }

    /// <summary>Outside after a lost run with a plan: count it, change job when the line is done, or end the plan.</summary>
    private bool FollowPlan(DateTime now)
    {
        var plan = Config.RunPlan;
        if (!planCounted)
        {
            planCounted = true;
            Config.PlanRunsDone++;
            while (Config.PlanStepIndex < plan.Count && Config.PlanRunsDone >= Math.Max(1, plan[Config.PlanStepIndex].Runs))
            {
                Config.PlanStepIndex++;
                Config.PlanRunsDone = 0;
            }
            plugin.ConfigService.Save();
        }
        if (Config.PlanStepIndex >= plan.Count)
        {
            // Every run played: the plan's last step, and the plan starts over next time.
            titleLostPending = false;
            Config.PlanStepIndex = 0;
            Config.PlanRunsDone = 0;
            plugin.ConfigService.Save();
            Note($"Run plan done ({plan.Sum(p => Math.Max(1, p.Runs))} runs).");
            if (Config.PlanEnd is AfterDeathAction.CloseGame or AfterDeathAction.ShutDownPc)
                BeginClosing(Config.PlanEnd == AfterDeathAction.ShutDownPc);
            else
            {
                if (!IsTrip(Config.PlanEnd)) Say($"Run plan done: staying outside {Dungeon.Current.Inside}.");
                Stop("run plan done, waiting outside", quiet: true);
                BeginTrip(Config.PlanEnd);
            }
            return true;
        }
        var job = plan[Config.PlanStepIndex].JobId;
        if (job != 0 && GameActions.JobId != job) return SwitchJob(now, job);
        titleLostPending = false;
        gearsetTries = 0;
        Note($"Run plan: {PlanProgress}.");
        return false;
    }

    /// <summary>Outside, after a lost title run: carry out the chosen follow-up. True while it holds the runner.</summary>
    private bool UpdateAfterDeath(DateTime now)
    {
        if (!titleLostPending) return false;
        var earned = titleEarned;
        titleEarned = false;
        if (earned && Config.AfterDeath is not (AfterDeathAction.CloseGame or AfterDeathAction.ShutDownPc or AfterDeathAction.FollowPlan))
        {
            titleLostPending = false;
            Say($"Campaign complete: the run ended past floor {Config.GoalFloor}.");
            Stop("campaign complete", quiet: true);
            BeginTrip(Config.AfterDeath);
            return true;
        }
        switch (Config.AfterDeath)
        {
            case AfterDeathAction.StayOutside:
                titleLostPending = false;
                Say($"Title run lost: staying outside {Dungeon.Current.Inside}, as set.");
                Stop("title run lost, waiting outside", quiet: true);
                return true;

            case AfterDeathAction.GoHome:
            case AfterDeathAction.GoToInn:
            case AfterDeathAction.GoToFcHouse:
                titleLostPending = false;
                Stop("title run lost, leaving", quiet: true);
                BeginTrip(Config.AfterDeath);
                return true;

            case AfterDeathAction.CloseGame:
            case AfterDeathAction.ShutDownPc:
                titleLostPending = false;
                BeginClosing(Config.AfterDeath == AfterDeathAction.ShutDownPc);
                return true;

            case AfterDeathAction.FollowPlan when Config.RunPlan.Count > 0:
                return FollowPlan(now);

            case AfterDeathAction.RetryOtherJob when Config.AfterDeathJobId != 0 && GameActions.JobId != Config.AfterDeathJobId:
                return SwitchJob(now, Config.AfterDeathJobId);

            default:
                titleLostPending = false;
                gearsetTries = 0;
                return false;
        }
    }

    private bool SwitchJob(DateTime now, uint jobId)
    {
        SetStep(Phase.Travelling, $"Switching to {JobName(jobId)} for the next attempt");
        if (GameActions.Occupied || !GameActions.Ready || GameActions.InCombat) return true;
        if (now - gearsetTriedAt < TimeSpan.FromSeconds(4)) return true;
        gearsetTriedAt = now;

        var set = GearsetFor(jobId);
        if (set < 0 || gearsetTries >= 3)
        {
            titleLostPending = false;
            Fail(set < 0
                ? $"No gear set for {JobName(jobId)}: make one, or pick another job in Settings > After a lost title run."
                : $"Couldn't change to {JobName(jobId)} with gear set {set + 1}.");
            return true;
        }
        gearsetTries++;
        Note($"Title run lost: changing to {JobName(jobId)} (gear set {set + 1}) for the next attempt.");
        EquipGearset(set);
        return true;
    }

    private static unsafe int GearsetFor(uint jobId)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null) return -1;
        var best = -1;
        var bestLevel = -1;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i)) continue;
            var entry = module->GetGearset(i);
            if (entry == null || entry->ClassJob != jobId) continue;
            if (entry->ItemLevel > bestLevel) { best = i; bestLevel = entry->ItemLevel; }
        }
        return best;
    }

    private static unsafe void EquipGearset(int index)
    {
        var module = RaptureGearsetModule.Instance();
        if (module != null) module->EquipGearset(index);
    }

    /// <summary>Jobs with a gear set on this character, for the settings list.</summary>
    public static List<uint> JobsWithGearsets()
    {
        var jobs = new List<uint>();
        foreach (var j in PalaceJobs)
            if (GearsetFor(j) >= 0) jobs.Add(j);
        return jobs;
    }

    public static string JobLabel(uint jobId) => JobName(jobId);

    /// <summary>The job the character is on now (0 when unknown).</summary>
    public static uint CurrentJobId => GameActions.JobId;

    // ------------------------------------------------------------------ closing the game / the PC

    private const int CloseDelaySeconds = 30;
    private const int ShutdownDelaySeconds = 90;

    private void BeginClosing(bool pc)
    {
        Stop("title run lost", quiet: true);
        plugin.ConfigService.Save();
        Brain.SaveIfDue(force: true);
        ShuttingDownPc = pc;
        plugin.MainWindow.ShowDependencies(); // the run tab, where the Cancel button is
        ClosingAt = DateTime.UtcNow.AddSeconds(CloseDelaySeconds);
        if (pc)
        {
            RunShutdown($"/s /t {ShutdownDelaySeconds} /c \"{Dungeon.Current.PluginName}: title run lost, shutting down.\"");
            Say($"Title run lost: the game closes in {CloseDelaySeconds}s and the PC shuts down in {ShutdownDelaySeconds}s. Cancel in the {Dungeon.Current.PluginName} window.", error: true);
        }
        else
        {
            Say($"Title run lost: the game closes in {CloseDelaySeconds}s. Cancel in the {Dungeon.Current.PluginName} window.", error: true);
        }
        Plugin.Log.Info("After the lost title run: {What} scheduled", pc ? "PC shutdown" : "game close");
    }

    public void CancelClosing()
    {
        if (ClosingAt == DateTime.MinValue) return;
        if (ShuttingDownPc) RunShutdown("/a");
        ClosingAt = DateTime.MinValue;
        ShuttingDownPc = false;
        Say("Closing cancelled.");
    }

    private uint startAfterJob;
    private DateTime startAfterJobUntil;

    /// <summary>Every frame, running or not.</summary>
    public void TickClosing()
    {
        if (startAfterJob != 0 && !Running)
        {
            if (GameActions.JobId == startAfterJob && GameActions.Ready && !GameActions.Occupied)
            {
                startAfterJob = 0;
                Start(resuming: true);
            }
            else if (DateTime.UtcNow > startAfterJobUntil)
            {
                startAfterJob = 0;
                Say($"Couldn't change back to {JobName(Config.TitleRun.JobId)}: change job and press Start.", error: true);
            }
        }
        if (ClosingAt == DateTime.MinValue || DateTime.UtcNow < ClosingAt) return;
        ClosingAt = DateTime.MinValue;
        Plugin.Log.Info("Closing the game after the lost title run");
        plugin.ConfigService.Save();
        Process.GetCurrentProcess().Kill();
    }

    private static void RunShutdown(string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "shutdown {Args} failed", args);
        }
    }
}
