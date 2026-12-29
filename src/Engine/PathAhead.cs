using System.Collections.Generic;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>What the rest of a planned walk goes past.</summary>
public static class PathAhead
{
    /// <summary>What we were walking to isn't there any more: taken if we were next to it, out of sight if not.</summary>
    public static bool GoneMeansTaken(float lastDistance) => lastDistance < 5f;

    /// <summary>Whether the way still to go comes within <paramref name="reach"/> of a spot. What's behind us doesn't count.</summary>
    /// <param name="path">The corners of the walk, without the start.</param>
    public static bool Passes(IReadOnlyList<Vector3> path, Vector3 at, Vector3 spot, float reach)
    {
        if (path.Count == 0) return false;
        // The leg we're on: the one nearest to us.
        var leg = 0;
        var best = float.MaxValue;
        for (var i = 1; i < path.Count; i++)
        {
            var d = DodgeSpot.SegmentDistance(at, path[i - 1], path[i]);
            if (d >= best) continue;
            best = d;
            leg = i;
        }
        // Not on it yet: from here to its first corner.
        if (best > 3f) leg = 0;
        var from = at;
        for (var i = leg; i < path.Count; i++)
        {
            if (DodgeSpot.SegmentDistance(spot, from, path[i]) < reach) return true;
            from = path[i];
        }
        return false;
    }
}
