using System;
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

/// <summary>Decides between farming, practising and the title run.</summary>
public static class Campaign
{
    public static int Aetherpool(Configuration c) => Math.Min(c.AetherpoolArm, c.AetherpoolArmor);

    /// <summary>Null when the campaign is over.</summary>
    public static PlannedRun? Next(Configuration c)
    {
        var title = c.TitleRun;
        if (title.Active && title.NextFloor > c.GoalFloor)
            return null;

        // Only the title run: no warm-up sets, no aetherpool or potsherd farming. The aetherpool grows on the way.
        return title.Active
            ? new PlannedRun(RunKind.Title, c.TitleSlot, title.NextFloor, ResetFirst: false, $"Title run: continuing from floor {title.NextFloor}")
            : new PlannedRun(RunKind.Title, c.TitleSlot, 1, ResetFirst: true, $"Title run: attempt {title.Attempts + 1}, starting from floor 1");
    }
}
