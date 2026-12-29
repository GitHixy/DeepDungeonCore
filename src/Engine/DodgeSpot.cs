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
        public bool FourWays { get; init; }
        /// <summary>A donut's outer edge, past which it's safe again. 0 when it isn't known.</summary>
        private float Outer { get; init; }

        /// <summary>Everything between two circles, <paramref name="margin"/> wider both ways.</summary>
        public static Zone Donut(Vector3 from, float hole, float outer, float margin)
            => new(from, MathF.Max(1f, hole - margin), StayIn: true) { Outer = outer + margin };

        /// <summary>A straight line forward from the caster, <paramref name="margin"/> wider on every side.</summary>
        public static Zone Line(Vector3 from, float facing, float length, float width, float margin)
            => new(from, length + margin, StayIn: false) { Facing = facing, HalfWidth = width / 2 + margin, Behind = margin };

        /// <summary>Four straight arms from the caster: ahead, behind and to both sides.</summary>
        public static Zone Cross(Vector3 from, float facing, float length, float width, float margin)
            => Line(from, facing, length, width, margin) with { FourWays = true };

        /// <summary>A cone in front of the caster, its edges <paramref name="margin"/> farther out.</summary>
        public static Zone Cone(Vector3 from, float facing, float length, float degrees, float margin)
        {
            var half = degrees * MathF.PI / 360f;
            // Moving the tip back moves both edges out by the margin.
            var back = margin / MathF.Sin(Math.Min(half, MathF.PI / 2));
            return new(from - new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing)) * back, length + back + margin, StayIn: false)
                { Facing = facing, HalfAngle = half };
        }

        /// <summary>A straight walk from outside it back through it.</summary>
        public bool Crosses(Vector3 from, Vector3 to)
        {
            if (!Safe(from)) return false;
            for (var i = 1; i < 10; i++)
                if (!Safe(Vector3.Lerp(from, to, i / 10f))) return true;
            return false;
        }

        public bool Safe(Vector3 p)
        {
            var distance = Flat(Center, p);
            if (StayIn) return distance <= Radius || Outer > 0 && distance >= Outer;
            if (HalfWidth == 0 && (HalfAngle == 0 || distance >= Radius)) return distance >= Radius;
            var (sin, cos) = MathF.SinCos(Facing);
            var ahead = (p.X - Center.X) * sin + (p.Z - Center.Z) * cos;
            var aside = MathF.Abs((p.X - Center.X) * cos - (p.Z - Center.Z) * sin);
            if (FourWays) return (MathF.Abs(ahead) > Radius || aside >= HalfWidth) && (aside > Radius || MathF.Abs(ahead) >= HalfWidth);
            return HalfWidth > 0
                ? ahead < -Behind || ahead > Radius || aside >= HalfWidth
                : MathF.Atan2(aside, ahead) >= HalfAngle;
        }
    }

    /// <summary>
    /// The way to <paramref name="goal"/> is longer than there's time to run, less the moment it takes to set off: a walk
    /// round to a monster's back would still be in front of it as its cone lands.
    /// </summary>
    public static bool OutOfTime(Vector3 at, Vector3 goal, float left, float speed) => Flat(at, goal) > (left - 0.4f) * speed;

    /// <summary>
    /// What a dodge under way keeps to: the spot it's walking to when that's out of the area, else where we stand when that
    /// is. Null when neither is: a new spot is needed.
    /// </summary>
    public static Vector3? KeepTo(Zone area, Vector3 at, Vector3? walkingTo)
        => walkingTo is { } goal && area.Safe(goal) && !area.Crosses(at, goal) ? goal : area.Safe(at) ? at : null;

    /// <summary>
    /// The straight walk goes through one of the zones, past its first yalm and a half: right next to a monster we stand on the
    /// edge of its cone, whichever way we leave.
    /// </summary>
    public static bool Through(Vector3 from, Vector3 to, IReadOnlyCollection<Zone> zones)
    {
        var length = Flat(from, to);
        for (var d = 1.5f; d < length; d += 0.5f)
        {
            var step = Vector3.Lerp(from, to, d / length);
            if (zones.Any(z => !z.Safe(step))) return true;
        }
        return false;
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

    /// <summary>
    /// <see cref="Among"/>, on the side without sleeping monsters when a spot there is within <paramref name="reach"/>
    /// yalms: waking a group costs more than a few steps. Any side when there's none.
    /// </summary>
    public static Vector3? AmongQuiet(Vector3 from, IReadOnlyCollection<Zone> zones, IReadOnlyCollection<Vector3> traps, float clearance,
        Func<Vector3, bool> walkable, IReadOnlyCollection<Sleeper> sleepers, float reach)
        => (sleepers.Count == 0 ? null
               : Among(from, zones, traps, clearance, s => Flat(from, s) <= reach && !Wakes(from, s, sleepers) && walkable(s)))
           ?? Among(from, zones, traps, clearance, walkable);

    /// <summary>
    /// Where to run with monsters on our heels: a long straight walk that gives them a wide berth, among those
    /// <paramref name="good"/> accepts. Null when there's none of 8 yalms or more.
    /// </summary>
    public static Vector3? RunFrom(Vector3 from, IReadOnlyCollection<Vector3> monsters, Func<Vector3, bool> good)
    {
        var tries = new List<(Vector3 Spot, float Score)>();
        for (var i = 0; i < 36; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.PI / 18f);
            var dir = new Vector3(sin, 0, cos);
            for (var r = 24f; r >= 8f; r -= 4f)
            {
                var spot = from + dir * r;
                // From two yalms on: right next to us they're as close to every way out.
                var berth = monsters.Count == 0 ? 6f : monsters.Min(m => SegmentDistance(m, from + dir * 2f, spot));
                tries.Add((spot, Math.Min(berth, 6f) * 5f + r));
            }
        }
        return tries.OrderByDescending(t => t.Score).Select(t => (Vector3?)t.Spot).FirstOrDefault(s => good(s!.Value));
    }

    /// <summary>A monster out of the fight, and how near it notices us.</summary>
    public readonly record struct Sleeper(Vector3 At, float Reach);

    /// <summary>The walk comes within a sleeper's reach. One whose reach we're already in only counts if the walk gets closer to it.</summary>
    public static bool Wakes(Vector3 from, Vector3 to, IEnumerable<Sleeper> sleepers)
        => sleepers.Any(s => Crosses(from, to, [s.At], s.Reach));

    /// <summary>
    /// The nearest spot within <paramref name="reach"/> yalms that <paramref name="good"/> accepts, starting from where we stand.
    /// Farther out more directions are tried, a yalm and a half apart: between two attacks the safe wedge can be narrower
    /// than ten degrees.
    /// </summary>
    public static Vector3? Nearest(Vector3 from, float reach, Func<Vector3, bool> good)
    {
        if (good(from)) return from;
        for (var r = 1f; r <= reach; r += 1f)
        {
            var ways = Math.Max(36, (int)MathF.Ceiling(MathF.Tau * r / 1.5f));
            for (var i = 0; i < ways; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / ways);
                var spot = from + new Vector3(sin, 0, cos) * r;
                if (good(spot)) return spot;
            }
        }
        return null;
    }

    /// <summary>
    /// Where to end a walk that isn't to anything in particular, a room's middle say: the goal, or next to it when it lies on a
    /// possible trap. The goal itself when there's no such spot.
    /// </summary>
    public static Vector3 OffTraps(Vector3 goal, IReadOnlyCollection<Vector3> traps, float clearance, Func<Vector3, bool> walkable)
        => traps.All(t => Flat(t, goal) >= clearance) ? goal
            : Nearest(goal, 10f, spot => traps.All(t => Flat(t, spot) >= clearance) && walkable(spot)) ?? goal;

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
    /// The nearest good spot around the middle that a straight walk through no hazard reaches, with as much room to stop
    /// short as there is: the good places are often a yalm across.
    /// </summary>
    public static Vector3? WithRoom(Vector3 from, Vector3 middle, float around, float reach, Func<Vector3, bool> good, IReadOnlyCollection<Zone> hazards)
    {
        const float grid = 0.25f;
        var steps = (int)(around / grid);
        var spots = new List<Vector3>();
        for (var x = -steps; x <= steps; x++)
            for (var z = -steps; z <= steps; z++)
            {
                var spot = new Vector3(middle.X + x * grid, from.Y, middle.Z + z * grid);
                if (Flat(spot, from) <= reach && good(spot)
                    && hazards.All(h => SegmentDistance(h.Center, from, spot) >= Math.Min(h.Radius, Flat(h.Center, from)) - 0.01f)) spots.Add(spot);
            }
        spots.Sort((a, b) => Flat(a, from).CompareTo(Flat(b, from)));
        foreach (var room in new[] { 0.6f, 0.4f, 0.2f })
            foreach (var s in spots)
                if (good(s with { X = s.X + room }) && good(s with { X = s.X - room }) && good(s with { Z = s.Z + room }) && good(s with { Z = s.Z - room }))
                    return s;
        return null;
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
    /// A cast aimed at the caster's flank (Left Tentacle: half the room on its left): behind the caster is the edge of it,
    /// not out of it. The game turns the cast that way and leaves the caster's body facing us.
    /// </summary>
    public static bool Sideways(float cast, float body) => MathF.Abs(MathF.Cos(cast - body)) < 0.7f;

    /// <summary>The angle in a cone marker's name ("gl_fan120_1bxf"). Null when it's no cone's.</summary>
    public static int? FanDegrees(string? marker)
        => System.Text.RegularExpressions.Regex.Match(marker ?? "", @"fan(\d{2,3})") is { Success: true } m && int.Parse(m.Groups[1].Value) is > 0 and <= 360 and var degrees ? degrees : null;

    /// <summary>
    /// The safe middle from a donut marker's name, outer edge then hole ("gl_dnt_6005ar2": 60 and 5). The marker is drawn to the
    /// attack's own range: a 6010 on a 30 y attack leaves 5 y, not 10. Null when the name doesn't say.
    /// </summary>
    public static float? DonutHole(string? marker, float range)
        => System.Text.RegularExpressions.Regex.Match(marker ?? "", @"(?:dnt|cle)_(\d{2})(\d{2})") is { Success: true } m
           && int.Parse(m.Groups[1].Value) is > 0 and var outer && int.Parse(m.Groups[2].Value) is > 0 and var hole ? hole * range / outer : null;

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

    /// <summary>
    /// Two attacks, and no way out of the second that isn't also in the first: whether to stay clear of the first until it
    /// lands, with the time to walk out of the second after it.
    /// </summary>
    /// <param name="exit">Yalms to the way out of the second, null when none was found.</param>
    public static bool FirstLandsFirst(float firstLeft, float secondLeft, float? exit, float speed)
        => firstLeft + Settle + (exit ?? UnknownExit) / speed + Settle < secondLeft;

    /// <summary>Seconds a hit takes to count after its cast ends, and to spare at the end of a walk out.</summary>
    private const float Settle = 0.4f;
    private const float UnknownExit = 10f;

    /// <summary>A straight walk that passes a known bump going about the same way, and on past it.</summary>
    public static bool IntoBump(Vector3 from, Vector3 to, IEnumerable<Bump> bumps)
    {
        var way = new Vector3(to.X - from.X, 0, to.Z - from.Z);
        if (way.LengthSquared() < 0.01f) return false;
        way = Vector3.Normalize(way);
        return bumps.Any(b => Vector3.Dot(way, b.Heading) > 0.7f && SegmentDistance(b.At, from, to) < 1f
                              && Vector3.Dot(to - b.At, way) > 1f);
    }

    /// <summary>The step goes through what stopped a walk: taken for a wall <paramref name="wide"/> yalms wide, just ahead of the bump.</summary>
    public static bool ThroughBump(Vector3 from, Vector3 to, IEnumerable<Bump> bumps, float wide = 2.4f)
        => bumps.Any(b =>
        {
            var middle = b.At + b.Heading * 0.6f;
            Vector3 along = new(-b.Heading.Z, 0, b.Heading.X);
            float Ahead(Vector3 p) => Vector3.Dot(p - middle, b.Heading);
            float Aside(Vector3 p) => Vector3.Dot(p - middle, along);
            float before = Ahead(from), after = Ahead(to);
            if (before >= 0 || after < 0) return false;
            return MathF.Abs(Aside(Vector3.Lerp(from, to, before / (before - after)))) <= wide / 2;
        });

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

    /// <summary>
    /// A straight step of <paramref name="yalms"/> in any direction <paramref name="good"/> accepts, the one that ends nearest
    /// to <paramref name="ring"/> yalms from the target: a melee job goes on hitting. Null when no direction is good.
    /// </summary>
    public static Vector3? StepOff(Vector3 from, Vector3 target, float ring, float yalms, Func<Vector3, bool> good)
    {
        Vector3? best = null;
        var off = float.MaxValue;
        for (var i = 0; i < 24; i++)
        {
            var (z, x) = MathF.SinCos(i * MathF.PI / 12);
            var spot = from + new Vector3(x, 0, z) * yalms;
            // Nearer than the ring is as good: still in reach.
            var d = MathF.Max(0, Flat(spot, target) - ring);
            if (d >= off || !good(spot)) continue;
            (best, off) = (spot, d);
        }
        return best;
    }

    /// <summary>
    /// A straight walk that goes into none of these: already too near one, it only has to lead away from it.
    /// </summary>
    public static bool ClearOf(Vector3 from, Vector3 to, IEnumerable<Zone> hazards)
        => hazards.All(h => SegmentDistance(h.Center, from, to) >= Math.Min(h.Radius, Flat(h.Center, from)) - 0.01f);

    /// <summary>Someone turned this way has the spot in front of them, or close to it: a gaze from there may take them.</summary>
    public static bool Faces(Vector3 at, float rotation, Vector3 spot)
    {
        var (sin, cos) = MathF.SinCos(rotation);
        var (x, z) = (spot.X - at.X, spot.Z - at.Z);
        return x * sin + z * cos > -0.17f * MathF.Sqrt(x * x + z * z);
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

    public static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
}
