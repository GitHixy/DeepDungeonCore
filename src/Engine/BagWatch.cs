using System;
using System.Collections.Generic;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Pomanders spent by someone else: by hand, or by VBM, whose own setting uses one of three for the coffer's. They have done
/// their work on the floor all the same.
/// </summary>
public sealed class BagWatch
{
    /// <summary>Longer than this without a look and the bag may be another run's.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(2);

    private readonly int[] counts;
    private int floor = -1;
    private DateTime seen;

    public BagWatch(int kinds) => counts = new int[kinds];

    /// <summary>Those gone since the last look that weren't asked for by us.</summary>
    public List<Pomander> SpentByOthers(IReadOnlyList<int> bag, int onFloor, DateTime now, Predicate<Pomander> ours)
    {
        List<Pomander> gone = [];
        var known = floor == onFloor && now - seen < Fresh;
        for (var i = 0; i < counts.Length; i++)
        {
            if (known && counts[i] - bag[i] == 1 && !ours((Pomander)i)) gone.Add((Pomander)i);
            counts[i] = bag[i];
        }
        floor = onFloor;
        seen = now;
        // Several at once is a bag read half empty, not a pomander used.
        return gone.Count == 1 ? gone : [];
    }
}
