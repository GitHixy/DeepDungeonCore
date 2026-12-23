using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>Where to end a dodge around a caster without crossing a possible trap on the way.</summary>
public static class DodgeSpot
{
    private static readonly float[] Offsets = [0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75];

    /// <summary>
    /// The spot <paramref name="radius"/> from the caster, closest to <paramref name="toward"/> and within 75 degrees of
    /// it, that <paramref name="walkable"/> accepts and whose straight walk crosses no trap. Null when there's none.
    /// </summary>
    public static Vector3? Around(Vector3 from, Vector3 caster, Vector3 toward, float radius,
        IReadOnlyCollection<Vector3> traps, float clearance, Func<Vector3, bool> walkable)
    {
        foreach (var degrees in Offsets)
        {
            var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180f);
            var dir = new Vector3(toward.X * cos - toward.Z * sin, 0, toward.X * sin + toward.Z * cos);
            var spot = caster + dir * radius;
            if (!Crosses(from, spot, traps, clearance) && walkable(spot)) return spot;
        }
        return null;
    }

    /// <summary>The walk comes too close to a trap. One we already stand next to only counts if the walk gets closer to it.</summary>
    public static bool Crosses(Vector3 from, Vector3 to, IEnumerable<Vector3> traps, float clearance)
        => traps.Any(t => SegmentDistance(t, from, to) is var d && d < clearance && d < Flat(t, from) - 0.1f);

    /// <summary>Distance on the ground from a point to a straight walk.</summary>
    public static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
    {
        var p2 = new Vector2(p.X, p.Z);
        var a2 = new Vector2(a.X, a.Z);
        var ab = new Vector2(b.X, b.Z) - a2;
        var len = ab.LengthSquared();
        var t = len < 1e-4f ? 0 : Math.Clamp(Vector2.Dot(p2 - a2, ab) / len, 0, 1);
        return Vector2.Distance(p2, a2 + ab * t);
    }

    private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
}
