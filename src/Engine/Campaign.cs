using System;
using AutoPalace.Dungeons;
using AutoPalace.Learning;
using AutoPalace.Models;

namespace AutoPalace.Engine;

public enum RunKind
{
    /// <summary>A throw-away set in the farm slot: aetherpool and experience for the brain.</summary>
    Practice,

    /// <summary>The solo 1-200 run the title is for. Dying here costs everything.</summary>
    Title,
}

/// <summary>The set AutoPalace is going to play next, decided while outside.</summary>
public sealed record PlannedRun(RunKind Kind, int Slot, int StartFloor, bool ResetFirst, string Reason);

/// <summary>How a floor is going to be played: what VBM is told, plus AutoPalace's own caution.</summary>
public sealed record FloorPlan(Arm Arm, ClearMode Clear, int MaxPull, bool OpenChests, bool FullClear, bool Caution, double EmergencyHp, string Why);

/// <summary>What starting as a job does to the title runs saved in the two slots.</summary>
public enum JobSwitch
{
    /// <summary>The current run is this job's, or there's none.</summary>
    None,
    /// <summary>This job's run is the parked one: the two change places.</summary>
    Resume,
    /// <summary>The current run is parked, and this job starts in the other slot.</summary>
    OtherSlot,
    /// <summary>Both slots hold other jobs' runs: the one on the lower floor makes room.</summary>
    Replace,
}

/// <summary>Decides which title run is played, and in which slot.</summary>
public static class Campaign
{
    public static JobSwitch SwitchFor(Configuration c, uint job)
    {
        if (job == 0 || (c.TitleRun.Active && (c.TitleRun.JobId == 0 || c.TitleRun.JobId == job))) return JobSwitch.None;
        if (c.ParkedRun.Active && c.ParkedRun.JobId == job) return JobSwitch.Resume;
        if (!c.TitleRun.Active) return JobSwitch.None;
        return c.ParkedRun.Active ? JobSwitch.Replace : JobSwitch.OtherSlot;
    }

    /// <summary>The run <see cref="JobSwitch.Replace"/> gives up.</summary>
    public static TitleRunState Replaced(Configuration c)
        => c.ParkedRun.NextFloor < c.TitleRun.NextFloor ? c.ParkedRun : c.TitleRun;

    /// <summary>Makes <paramref name="job"/>'s run the current one, its slot with it.</summary>
    public static void SwitchTo(Configuration c, uint job)
    {
        var what = SwitchFor(c, job);
        if (what == JobSwitch.None) return;
        if (what != JobSwitch.Replace || Replaced(c) == c.ParkedRun) SwapRuns(c);
        if (what == JobSwitch.Resume) return;
        c.TitleRun = new TitleRunState { Attempts = c.TitleRun.Attempts, BestFloor = c.TitleRun.BestFloor };
    }

    /// <summary>The current and the parked run change places. Each stays in the slot it's saved in.</summary>
    public static void SwapRuns(Configuration c)
    {
        (c.TitleRun, c.ParkedRun) = (c.ParkedRun, c.TitleRun);
        (c.TitleSlot, c.FarmSlot) = (c.FarmSlot, c.TitleSlot);
        // Both count for the character, not for one run.
        c.TitleRun.Attempts = Math.Max(c.TitleRun.Attempts, c.ParkedRun.Attempts);
        c.TitleRun.BestFloor = Math.Max(c.TitleRun.BestFloor, c.ParkedRun.BestFloor);
    }

    /// <summary>
    /// Makes a run the player started by hand the title run, from the set that floor is in. Only with none of ours going:
    /// that one would be lost. False when nothing changed.
    /// </summary>
    public static bool TakeOver(Configuration c, uint job, int floor, int slot, DateTime now, bool seen = false)
    {
        if (c.TitleRun.Active || job == 0 || floor < 1 || floor > Dungeon.Current.LastFloor || slot is < 0 or > 1) return false;
        // The other slot holds a run of ours.
        if (slot != c.TitleSlot && c.ParkedRun.Active) return false;
        if (slot != c.TitleSlot) (c.TitleSlot, c.FarmSlot) = (c.FarmSlot, c.TitleSlot);
        c.TitleRun = new TitleRunState
        {
            Active = true, Unproven = !seen, JobId = job, NextFloor = (floor - 1) / 10 * 10 + 1, StartedAt = now,
            Attempts = c.TitleRun.Attempts + 1, BestFloor = Math.Max(c.TitleRun.BestFloor, floor),
        };
        return true;
    }

    /// <summary>
    /// The slot a run started by hand is likely in: the one ours isn't in. A run of ours that just ended leaves its save behind, and the game
    /// won't open that one again.
    /// </summary>
    public static int OwnRunSlot(Configuration c)
        => c.ParkedRun.Active || c.TitleRun.Attempts == 0 ? c.TitleSlot : c.FarmSlot;

    /// <summary>The game didn't open the slot of a run taken over: it isn't there. Gives it up, so the other slot can be picked. False for our own runs.</summary>
    public static bool NotThere(Configuration c)
    {
        if (c.TitleRun is not { Active: true, Unproven: true } run) return false;
        c.TitleRun = new TitleRunState { Attempts = Math.Max(0, run.Attempts - 1), BestFloor = run.BestFloor };
        return true;
    }

    /// <summary>Inside with the title run: it's real, and it's on this floor, whatever we were told. True when that changed something.</summary>
    public static bool Seen(TitleRunState run, int floor)
    {
        var set = (floor - 1) / 10 * 10 + 1;
        if (!run.Active || !run.Unproven) return false;
        run.Unproven = false;
        run.NextFloor = set;
        return true;
    }

    public static int Aetherpool(Configuration c) => Math.Min(c.AetherpoolArm, c.AetherpoolArmor);

    /// <summary>Null when the campaign is over.</summary>
    public static PlannedRun? Next(Configuration c)
    {
        var title = c.TitleRun;
        if (title.Active && title.NextFloor > Dungeon.Current.LastFloor)
            return null;

        // Only the title run: no warm-up sets, no aetherpool or potsherd farming. The aetherpool grows on the way.
        return title.Active
            ? new PlannedRun(RunKind.Title, c.TitleSlot, title.NextFloor, ResetFirst: false, $"Title run: continuing from floor {title.NextFloor}")
            : new PlannedRun(RunKind.Title, c.TitleSlot, 1, ResetFirst: true, $"Title run: attempt {title.Attempts + 1}, starting from floor 1");
    }
}
