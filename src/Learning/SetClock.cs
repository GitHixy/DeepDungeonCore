using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Game;

namespace AutoPalace.Learning;

/// <summary>How long the nine floors before a boss may take, going by how long the boss took us before.</summary>
public static class SetClock
{
    /// <summary>The hour less a few minutes to spare.</summary>
    private const double UsableSeconds = 57 * 60;

    /// <summary>A floor can't be hurried past this.</summary>
    private const double LeastPerFloor = 3.5 * 60;

    /// <summary>A boss takes this much longer without a Strength: it adds 30% to our damage.</summary>
    private const double WithoutStrength = 1.3;

    /// <summary>
    /// The longest of this job's last three fights with that boss, 0 when it has none that ended well. One fought with a
    /// Strength counts for longer when there's none for the next.
    /// </summary>
    public static double BossSeconds(IEnumerable<FloorRecord> history, string job, int bossFloor, bool strength)
        => history.Where(r => r.Floor == bossFloor && r.Job == job && !r.Died && !r.TimedOut)
            .TakeLast(3).Select(r => r.Seconds * (!strength && r.Pomanders.Contains(nameof(Pomander.Strength)) ? WithoutStrength : 1)).DefaultIfEmpty(0).Max();

    /// <summary>What's left of the hour once the floors after this one and the boss are done at their usual pace.</summary>
    public static TimeSpan ToSpare(TimeSpan setTime, int floorsAfter, double floorSeconds, double bossSeconds)
        => TimeSpan.FromMinutes(58) - setTime - TimeSpan.FromSeconds(floorsAfter * floorSeconds + bossSeconds);

    /// <summary>
    /// The rest won't fit in the hour at the others' pace. Where that pace alone fills it (81-90 of Pilgrim's Traverse), not from the
    /// first second: only once this floor has taken longer than theirs do.
    /// </summary>
    /// <param name="floorsBefore">Floors of this set done.</param>
    public static bool Late(TimeSpan setTime, int floorsBefore, double floorSeconds, double bossSeconds)
        => ToSpare(setTime, 9 - floorsBefore, floorSeconds, bossSeconds) < TimeSpan.Zero && setTime.TotalSeconds > (floorsBefore + 1) * floorSeconds;

    /// <summary>Time for each floor: the usual, or less when the boss needs more of the hour than that leaves.</summary>
    public static TimeSpan PerFloor(TimeSpan usual, double bossSeconds)
        => TimeSpan.FromSeconds(Math.Min(usual.TotalSeconds, Math.Max(LeastPerFloor, (UsableSeconds - bossSeconds) / 9)));
}
