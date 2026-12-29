using System;

namespace AutoPalace.Engine;

/// <summary>The time a run has taken inside the dungeon, over all its sets: waits outside and days between sessions don't count.</summary>
public sealed class RunClock
{
    /// <summary>Seconds of the sets before this one.</summary>
    public double Banked { get; set; }
    /// <summary>The set being played, 1 for floors 1-10; 0 before the first.</summary>
    public int Set { get; set; }
    public double InSet { get; set; }

    public TimeSpan Total => TimeSpan.FromSeconds(Banked + InSet);

    public static int SetOf(int floor) => floor <= 0 ? 0 : (floor - 1) / 10 + 1;

    /// <summary>True when a set was finished and its time put aside.</summary>
    public bool Update(int floor, double secondsInSet)
    {
        var set = SetOf(floor);
        if (set == 0) return false;
        if (set == Set)
        {
            // Until the game's timer can be read again after a reload, the time seems to start over.
            InSet = Math.Max(InSet, secondsInSet);
            return false;
        }
        Banked += InSet;
        Set = set;
        InSet = secondsInSet;
        return true;
    }

    public static string Text(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";
}
