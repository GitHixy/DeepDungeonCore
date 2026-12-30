using System;

namespace AutoPalace.Engine;

/// <summary>Where a set of ten floors really ends. Not always with its boss: some dungeons have the last one on 99.</summary>
public static class SetEnd
{
    /// <summary>Leaving the duty from this floor keeps the set. From 99, boss down or not, it would throw it away.</summary>
    public static bool Banks(int floor) => floor > 0 && floor % 10 == 0;

    /// <summary>Whether an exit in sight says the boss is down. Elsewhere it only appears then; on 99 it can stand there before the fight.</summary>
    public static bool ExitMeansDown(int floor, bool engaged, bool bossAlive) => Banks(floor) || (engaged && !bossAlive);

    /// <summary>How long nobody to fight in the arena means the boss is gone. Longer on 99, where taking it for gone skips the fight's preparation.</summary>
    public static TimeSpan EmptyArena(int floor) => TimeSpan.FromSeconds(Banks(floor) ? 8 : 30);

    /// <summary>
    /// Seconds outside a readable floor before leaving the duty by ourselves. After a floor that kept nothing it may only
    /// be the next one loading, and leaving would throw the set away.
    /// </summary>
    public static int LeaveAfter(bool nothingKept) => nothingKept ? 60 : 4;

    /// <summary>
    /// A run knocked out here has earned the goal's title. Only for a goal short of the last floor: the Palace gives
    /// Lonely Explorer for a score recorded past 100, which takes the run's end, not the boss of 100.
    /// </summary>
    public static bool EarnedByEnding(int floor, int goal, int lastFloor) => goal < lastFloor && floor > goal;

    /// <summary>The boss ahead in this floor's set, or the set's last floor when it has none.</summary>
    public static int BossFloor(int floor, Func<int, bool> isBossFloor)
    {
        var last = (floor - 1) / 10 * 10 + 10;
        for (var f = floor; f < last; f++)
            if (isBossFloor(f)) return f;
        return last;
    }
}
