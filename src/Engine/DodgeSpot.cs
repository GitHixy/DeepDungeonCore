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

    /// <summary>
    /// <see cref="Around"/> at each radius in turn. When every one of those walks passes a possible trap: the spot whose
    /// walk passes the fewest, the first radius and the straightest way first. Null when none is walkable.
    /// </summary>
    public static Vector3? AroundOrFewestTraps(Vector3 from, Vector3 caster, Vector3 toward, IReadOnlyList<float> radii,
        IReadOnlyCollection<Vector3> traps, float clearance, Func<Vector3, bool> walkable)
    {
        foreach (var radius in radii)
        {
            if (Around(from, caster, toward, radius, traps, clearance, walkable) is { } clean) return clean;
        }
        // One spot at a time with nothing in its way: only the walkable ones are left to compare.
        var open = new List<Vector3>();
        foreach (var radius in radii)
        {
            Around(from, caster, toward, radius, [], clearance, spot =>
            {
                if (walkable(spot)) open.Add(spot);
                return false;
            });
        }
        return open.Count == 0 ? null : open.MinBy(spot => traps.Count(t => Crosses(from, spot, [t], clearance)));
    }

    /// <summary>
    /// The area of a cast: stay out of it (a blast) or in it (the safe middle of a donut). Round, unless
    /// <see cref="Line"/> or <see cref="Cone"/> made it.
    /// </summary>
    public readonly record struct Zone(Vector3 Center, float Radius, bool StayIn)
    {
        private float Facing { get; init; }
        private float HalfWidth { get; init; }
        private float HalfAngle { get; init; }
        private float Behind { get; init; }

        /// <summary>A straight line forward from the caster, <paramref name="margin"/> wider on every side.</summary>
        public static Zone Line(Vector3 from, float facing, float length, float width, float margin)
            => new(from, length + margin, StayIn: false) { Facing = facing, HalfWidth = width / 2 + margin, Behind = margin };

        /// <summary>A cone in front of the caster, its edges <paramref name="margin"/> farther out.</summary>
        public static Zone Cone(Vector3 from, float facing, float length, float degrees, float margin)
        {
            var half = degrees * MathF.PI / 360f;
            // Moving the tip back moves both edges out by the margin.
            var back = margin / MathF.Sin(Math.Min(half, MathF.PI / 2));
            return new(from - new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing)) * back, length + back + margin, StayIn: false)
                { Facing = facing, HalfAngle = half };
        }

        public bool Safe(Vector3 p)
        {
            var distance = Flat(Center, p);
            if (StayIn) return distance <= Radius;
            if (HalfWidth == 0 && (HalfAngle == 0 || distance >= Radius)) return distance >= Radius;
            var (sin, cos) = MathF.SinCos(Facing);
            var ahead = (p.X - Center.X) * sin + (p.Z - Center.Z) * cos;
            var aside = MathF.Abs((p.X - Center.X) * cos - (p.Z - Center.Z) * sin);
            return HalfWidth > 0
                ? ahead < -Behind || ahead > Radius || aside >= HalfWidth
                : MathF.Atan2(aside, ahead) >= HalfAngle;
        }
    }

    /// <summary>
    /// The nearest spot that is safe from every one of several casts at once, reachable in a straight walk past no trap:
    /// where we stand if that's safe already. Null when no spot is.
    /// </summary>
    public static Vector3? Among(Vector3 from, IReadOnlyCollection<Zone> zones,
        IReadOnlyCollection<Vector3> traps, float clearance, Func<Vector3, bool> walkable)
    {
        bool Safe(Vector3 p) => zones.All(z => z.Safe(p));
        return Safe(from) ? from : Nearest(from, 24f, spot => Safe(spot) && !Crosses(from, spot, traps, clearance) && walkable(spot));
    }

    /// <summary>The nearest spot within <paramref name="reach"/> yalms that <paramref name="good"/> accepts, starting from where we stand.</summary>
    public static Vector3? Nearest(Vector3 from, float reach, Func<Vector3, bool> good)
    {
        if (good(from)) return from;
        for (var r = 1f; r <= reach; r += 1f)
            for (var i = 0; i < 36; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.PI / 18f);
                var spot = from + new Vector3(sin, 0, cos) * r;
                if (good(spot)) return spot;
            }
        return null;
    }

    /// <summary>
    /// The walk, within <paramref name="reach"/> yalms, to the nearest good spot through no hazard: straight, or with one
    /// turn to a spot up to <paramref name="around"/> yalms from the middle. One we already stand in doesn't stop us leaving
    /// it. Null when there's none.
    /// </summary>
    public static List<Vector3>? WayTo(Vector3 from, Vector3 middle, float around, float reach, Func<Vector3, bool> good, IReadOnlyCollection<Zone> hazards)
    {
        bool Clean(Vector3 a, Vector3 b) => hazards.All(h => SegmentDistance(h.Center, a, b) >= Math.Min(h.Radius, Flat(h.Center, a)) - 0.01f);
        if (Nearest(from, reach, s => good(s) && Clean(from, s)) is { } straight) return [straight];
        var goals = new List<Vector3>();
        Nearest(middle with { Y = from.Y }, around, s => { if (good(s)) goals.Add(s); return false; });
        List<Vector3>? best = null;
        var shortest = reach;
        Nearest(from, reach, turn =>
        {
            var first = Flat(from, turn);
            if (first >= shortest || !Clean(from, turn)) return false;
            foreach (var goal in goals)
            {
                var length = first + Flat(turn, goal);
                if (length >= shortest || !Clean(turn, goal)) continue;
                shortest = length;
                best = [turn, goal];
            }
            return false;
        });
        return best;
    }

    /// <summary>
    /// Thrown from here straight away from the middle, we stay half a yalm inside the arena and pass through no hazard.
    /// A yalm from the middle at least: on top of it the direction is anyone's guess.
    /// </summary>
    public static bool LandsWell(Vector3 spot, Vector3 middle, float yalms, float arena, IEnumerable<Zone> hazards)
    {
        var away = new Vector3(spot.X - middle.X, 0, spot.Z - middle.Z);
        var length = away.Length();
        if (length < 1f || length + yalms > arena - 0.5f) return false;
        var landing = spot + away * (yalms / length);
        return hazards.All(h => SegmentDistance(h.Center, spot, landing) >= h.Radius);
    }

    /// <summary>The walk ends in the area, or passes through it from outside. Out of it from inside is fine.</summary>
    public static bool WalksInto(Zone area, Vector3 from, Vector3 to)
    {
        if (!area.Safe(to)) return true;
        if (!area.Safe(from)) return false;
        var steps = (int)MathF.Ceiling(Flat(from, to));
        return Enumerable.Range(1, Math.Max(0, steps - 1)).Any(i => !area.Safe(Vector3.Lerp(from, to, i / (float)steps)));
    }

    /// <summary>
    /// The shortest walk with one turn, within <paramref name="reach"/> yalms, to any of the goals: past no trap, and with
    /// both legs <paramref name="open"/>. Null when there's none.
    /// </summary>
    public static (Vector3 Turn, Vector3 Goal)? OneTurn(Vector3 from, IReadOnlyCollection<Vector3> goals, float reach,
        IReadOnlyCollection<Vector3> traps, float clearance, Func<Vector3, Vector3, bool> open)
    {
        var turns = new List<Vector3>();
        foreach (var r in new[] { 3f, 6f, 9f, 13f })
            for (var i = 0; i < 24; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.PI / 12f);
                turns.Add(from + new Vector3(sin, 0, cos) * r);
            }
        // Asking about the walls costs far more than the distances: the first leg once per turn, the second only for the shortest.
        var firstLeg = new Dictionary<Vector3, bool>();
        foreach (var (turn, goal, _) in turns.Where(t => !Crosses(from, t, traps, clearance))
                     .SelectMany(t => goals.Select(g => (Turn: t, Goal: g, Length: Flat(from, t) + Flat(t, g))))
                     .Where(w => w.Length <= reach).OrderBy(w => w.Length))
        {
            if (Crosses(turn, goal, traps, clearance)) continue;
            if (!firstLeg.TryGetValue(turn, out var clear)) firstLeg[turn] = clear = open(from, turn);
            if (clear && open(turn, goal)) return (turn, goal);
        }
        return null;
    }

    /// <summary>
    /// The navmesh's path goes to the spot, and about straight. One that stops short or makes a detour means a wall
    /// between, whatever the rays say: some block the character and no ray.
    /// </summary>
    public static bool Straight(Vector3 from, Vector3 spot, IReadOnlyList<Vector3> path)
    {
        if (path.Count == 0 || Flat(path[^1], spot) > 1f) return false;
        var length = 0f;
        var at = from;
        foreach (var next in path)
        {
            length += Flat(at, next);
            at = next;
        }
        return length <= Flat(from, spot) * 1.3f + 1f;
    }

    /// <summary>
    /// The spot with the shortest walk among those whose every leg <paramref name="open"/> accepts: the navmesh has no idea
    /// of some walls, and its path to a spot behind one goes straight through. Null when no walk holds, or none is under
    /// <paramref name="reach"/> yalms.
    /// </summary>
    public static Vector3? Reachable(Vector3 from, IEnumerable<(Vector3 Spot, IReadOnlyList<Vector3> Path)> walks, float reach, Func<Vector3, Vector3, bool> open)
    {
        Vector3? best = null;
        var shortest = reach;
        foreach (var (spot, path) in walks)
        {
            if (path.Count == 0 || Flat(path[^1], spot) > 1.5f) continue;
            var length = 0f;
            var at = from;
            var holds = true;
            foreach (var next in path)
            {
                length += Vector3.Distance(at, next);
                if (length >= shortest || !open(at, next)) { holds = false; break; }
                at = next;
            }
            if (!holds) continue;
            shortest = length;
            best = spot;
        }
        return best;
    }

    /// <summary>The angle in a cone marker's name ("gl_fan120_1bxf"). Null when it's no cone's.</summary>
    public static int? FanDegrees(string? marker)
        => System.Text.RegularExpressions.Regex.Match(marker ?? "", @"fan(\d{2,3})") is { Success: true } m && int.Parse(m.Groups[1].Value) is > 0 and <= 360 and var degrees ? degrees : null;

    /// <summary>Walking to the spot keeps our back to the caster (within 80 degrees of straight away from it).</summary>
    public static bool BackTo(Vector3 caster, Vector3 from, Vector3 spot)
    {
        var away = new Vector2(from.X - caster.X, from.Z - caster.Z);
        var way = new Vector2(spot.X - from.X, spot.Z - from.Z);
        return away.LengthSquared() > 1e-4f && way.LengthSquared() > 1e-4f
               && Vector2.Dot(Vector2.Normalize(away), Vector2.Normalize(way)) > 0.17f;
    }

    /// <summary>A place where something solid stopped a walk, and the way it was heading.</summary>
    public readonly record struct Bump(Vector3 At, Vector3 Heading);

    /// <summary>A straight walk that passes a known bump going about the same way, and on past it.</summary>
    public static bool IntoBump(Vector3 from, Vector3 to, IEnumerable<Bump> bumps)
    {
        var way = new Vector3(to.X - from.X, 0, to.Z - from.Z);
        if (way.LengthSquared() < 0.01f) return false;
        way = Vector3.Normalize(way);
        return bumps.Any(b => Vector3.Dot(way, b.Heading) > 0.7f && SegmentDistance(b.At, from, to) < 1f
                              && Vector3.Dot(to - b.At, way) > 1f);
    }

    /// <summary>The way a walk along the path heads at this point, from the leg nearest to it. Zero without a path.</summary>
    public static Vector3 Heading(Vector3 at, IReadOnlyList<Vector3> path)
    {
        var heading = Vector3.Zero;
        var nearest = float.MaxValue;
        for (var i = 1; i < path.Count; i++)
        {
            var leg = new Vector3(path[i].X - path[i - 1].X, 0, path[i].Z - path[i - 1].Z);
            var d = SegmentDistance(at, path[i - 1], path[i]);
            if (leg.LengthSquared() < 0.01f || d >= nearest) continue;
            nearest = d;
            heading = Vector3.Normalize(leg);
        }
        return heading;
    }

    /// <summary>Where a straight walk has got to after <paramref name="yalms"/>: on the way, or there.</summary>
    public static Vector3 Along(Vector3 from, Vector3 to, float yalms)
    {
        var length = Vector3.Distance(from, to);
        return length <= yalms ? to : from + (to - from) * (Math.Max(0f, yalms) / length);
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
