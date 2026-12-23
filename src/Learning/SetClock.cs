using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Learning;

/// <summary>How long the nine floors before a boss may take, going by how long the boss took us before.</summary>
public static class SetClock
{
    /// <summary>The hour less a few minutes to spare.</summary>
    private const double UsableSeconds = 57 * 60;

    /// <summary>A floor can't be hurried past this.</summary>
    private const double LeastPerFloor = 3.5 * 60;

    /// <summary>The longest of this job's last three fights with that boss, 0 when it has none that ended well.</summary>
    public static double BossSeconds(IEnumerable<FloorRecord> history, string job, int bossFloor)
        => history.Where(r => r.Floor == bossFloor && r.Job == job && !r.Died && !r.TimedOut)
            .TakeLast(3).Select(r => r.Seconds).DefaultIfEmpty(0).Max();

    /// <summary>Time for each floor: the usual, or less when the boss needs more of the hour than that leaves.</summary>
    public static TimeSpan PerFloor(TimeSpan usual, double bossSeconds)
        => TimeSpan.FromSeconds(Math.Min(usual.TotalSeconds, Math.Max(LeastPerFloor, (UsableSeconds - bossSeconds) / 9)));
}
