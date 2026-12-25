using System;

namespace AutoPalace.Engine;

/// <summary>Where a set of ten floors really ends. Not always with its boss: some dungeons have the last one on 99.</summary>
public static class SetEnd
{
    /// <summary>Leaving the duty from this floor keeps the set. From 99, boss down or not, it would throw it away.</summary>
    public static bool Banks(int floor) => floor > 0 && floor % 10 == 0;

    /// <summary>The boss ahead in this floor's set, or the set's last floor when it has none.</summary>
    public static int BossFloor(int floor, Func<int, bool> isBossFloor)
    {
        var last = (floor - 1) / 10 * 10 + 10;
        for (var f = floor; f < last; f++)
            if (isBossFloor(f)) return f;
        return last;
    }
}
