using System;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Learning;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace AutoPalace.Game;

/// <summary>
/// The game's own collision, ray by ray: how far the walls are around the character. vnavmesh's mesh is built with a
/// margin, but the waypoints we hand it (a step back, a point off to the side, the way round a trap circle) are ours,
/// and some of them sat inside a wall or a pillar: the character ran into it for minutes.
/// </summary>
public static class Walls
{
    /// <summary>Rays start this high above the feet: under it the floor's own bumps count as walls.</summary>
    private const float Chest = 1.2f;

    /// <summary>What stops a line of sight, and the filter of the game wrapper's own rays.</summary>
    private const int Sight = 0x4000;
    /// <summary>What stops the character: some walls have this one only, and a sight ray goes through them.</summary>
    private const int Body = 0x2000;

    /// <summary>The first thing of any of these materials that way, as a thin ray or a swept sphere.</summary>
    private static unsafe bool Cast(Vector3 origin, Vector3 dir, float max, int materials, bool sweep, out Vector3 point)
    {
        point = default;
        var module = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->BGCollisionModule;
        if (module == null) return false;
        // Mask, then value (64 bits each): with no value, any bit of the mask will do.
        var filter = stackalloc int[] { materials, 0, 0, 0 };
        var hit = new RaycastHit();
        var found = sweep
            ? module->SweepSphereMaterialFilter(&hit, &origin, &dir, max, 1, filter)
            : module->RaycastMaterialFilter(&hit, &origin, &dir, max, 1, filter);
        point = hit.Point;
        return found;
    }

    /// <summary>Distance to the first wall from <paramref name="from"/> towards <paramref name="dir"/> (flat), up to <paramref name="max"/>.</summary>
    public static float Clearance(Vector3 from, Vector3 dir, float max)
    {
        dir.Y = 0;
        if (dir.LengthSquared() < 1e-6f) return max;
        dir = Vector3.Normalize(dir);
        max = ClosedCorridors.Room(from, dir, max, ClosedCorridors.Current);
        try
        {
            var origin = from + new Vector3(0, Chest, 0);
            if (Cast(origin, dir, max, Sight | Body, sweep: false, out var point))
            {
                var d = point - origin;
                d.Y = 0;
                return Math.Min(max, d.Length());
            }
        }
        catch
        {
            // No collision data (loading screen): nothing known, nothing blocked.
        }
        return max;
    }

    /// <summary>How far a straight line gets from one point towards another before something stops the sight, at any angle.</summary>
    public static float Free(Vector3 from, Vector3 to)
    {
        var way = to - from;
        var length = way.Length();
        if (length < 0.01f) return length;
        try
        {
            return Cast(from, way / length, length, Sight | Body, sweep: false, out var point) ? Vector3.Distance(from, point) : length;
        }
        catch
        {
            return length;
        }
    }

    /// <summary>Something low right ahead (a step, the foot of a staircase) with nothing at chest height: a jump gets over it.</summary>
    public static bool LowObstacle(Vector3 from, Vector3 dir)
    {
        try
        {
            return new[] { 0.2f, 0.4f, 0.7f }.Any(h => Cast(from + new Vector3(0, h, 0), dir, 1.2f, Sight | Body, sweep: false, out _))
                   && Clearance(from, dir, 2.5f) >= 2.5f;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Like <see cref="Clearance"/>, but a sphere swept along the way instead of a thin ray: it also catches the
    /// edge of a pillar or a door frame the ray slips past while the character's body doesn't. Falls back to the ray.
    /// </summary>
    public static float SweepClearance(Vector3 from, Vector3 dir, float max)
    {
        dir.Y = 0;
        if (dir.LengthSquared() < 1e-6f) return max;
        dir = Vector3.Normalize(dir);
        max = ClosedCorridors.Room(from, dir, max, ClosedCorridors.Current);
        try
        {
            var origin = from + new Vector3(0, Chest, 0);
            if (Cast(origin, dir, max, Sight | Body, sweep: true, out var point))
            {
                var d = point - origin;
                d.Y = 0;
                return Math.Min(max, d.Length());
            }
            return max;
        }
        catch
        {
            return Clearance(from, dir, max);
        }
    }

    /// <summary>
    /// The spot on the surface the character stands on there, found from above. The navmesh can have a floor yalms under
    /// a mound, and seen from inside the mound everything is covered. As given when nothing is found.
    /// </summary>
    public static Vector3 Standing(Vector3 spot, float above)
    {
        try
        {
            if (Cast(spot + new Vector3(0, above, 0), -Vector3.UnitY, above + 1f, Sight | Body, sweep: false, out var point))
                return spot with { Y = point.Y };
        }
        catch
        {
            // No collision data: the height as given.
        }
        return spot;
    }

    /// <summary>
    /// A wall stands between two spots: rays from one to the other (not flattened, so a slope between them isn't a
    /// wall) at chest height and again higher up. A step or a low ledge stops only the first; a wall stops both.
    /// </summary>
    public static bool SightBlocked(Vector3 from, Vector3 to) => Between(from, to, Sight);

    private static bool Between(Vector3 from, Vector3 to, int materials)
    {
        foreach (var h in new[] { Chest, Chest + 1.5f })
        {
            var a = from + new Vector3(0, h, 0);
            var d = to + new Vector3(0, h, 0) - a;
            var len = d.Length();
            if (len < 1f) return false;
            try
            {
                if (!Cast(a, d / len, len, materials, sweep: false, out var point)
                    || Vector3.Distance(point, a) >= len - 1f) return false;
            }
            catch
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// For the log: whatever is solid that way, of any material and layer, when something the other checks don't see
    /// stops the character.
    /// </summary>
    public static unsafe string Describe(Vector3 from, Vector3 dir, float max)
    {
        var found = new List<string>();
        try
        {
            var module = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->BGCollisionModule;
            if (module == null) return "no data";
            var any = stackalloc int[] { -1, -1, 0, 0 };
            foreach (var height in new[] { 0.4f, Chest })
            {
                var origin = from + new Vector3(0, height, 0);
                var walked = 0f;
                for (var i = 0; i < 3 && walked < max; i++)
                {
                    var hit = new RaycastHit();
                    if (!module->RaycastMaterialFilter(&hit, &origin, &dir, max - walked, -1, any)) break;
                    walked += hit.Distance;
                    var o = hit.Object;
                    found.Add($"{walked:F1} y at {height:F1} up, material {hit.Material:X}"
                              + (o == null ? "" : $", {o->GetColliderType()} {o->ObjectMaterialValue:X}/{o->ObjectMaterialMask:X} layer {o->LayerMask:X} flags {o->VisibilityFlags:X}"));
                    origin = hit.Point + dir * 0.05f;
                    walked += 0.05f;
                }
            }
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
        return found.Count == 0 ? "nothing" : string.Join("; ", found);
    }

    /// <summary>A walk from one spot to the other goes through a wall: one that stops the character, or a closed corridor.</summary>
    public static bool WalkBlocked(Vector3 from, Vector3 to) => Between(from, to, Sight | Body) || ClosedCorridors.Between(from, to, ClosedCorridors.Current);

    /// <summary>
    /// What a short step costs per yalm: 1, or 3 where the character's shoulders or knees touch something. Null when
    /// something solid is in the way anywhere on it, up to just past its end.
    /// </summary>
    public static float? StepCost(Vector3 from, Vector3 to)
    {
        const float Shoulder = 0.4f, Knee = 0.5f;
        if (ClosedCorridors.Between(from, to, ClosedCorridors.Current)) return null;
        var d = to - from;
        var len = d.Length();
        if (len < 0.01f) return 1f;
        d /= len;
        var side = new Vector3(-d.Z, 0, d.X) * Shoulder;
        try
        {
            if (Hits(Vector3.Zero, Chest)) return null;
            return Hits(side, Chest) || Hits(-side, Chest) || Hits(Vector3.Zero, Knee) ? 3f : 1f;
        }
        catch
        {
            // No collision data: nothing known, nothing blocked.
            return 1f;
        }

        bool Hits(Vector3 aside, float height)
            => Cast(from + aside + new Vector3(0, height, 0), d, len + Shoulder, Sight | Body, sweep: false, out _);
    }

    /// <summary>The tighter of the ray and the sweep.</summary>
    public static float BodyClearance(Vector3 from, Vector3 dir, float max) => Math.Min(Clearance(from, dir, max), SweepClearance(from, dir, max));

    /// <summary>
    /// Sixteen rays around <paramref name="from"/>, best first: the room in each direction (up to <paramref name="max"/>),
    /// plus a bonus for pointing the way of <paramref name="prefer"/>.
    /// </summary>
    public static List<(Vector3 Dir, float Room)> Around(Vector3 from, Vector3? prefer, float max)
    {
        var want = prefer is { } p && new Vector2(p.X, p.Z).LengthSquared() > 1e-6f ? Vector3.Normalize(new Vector3(p.X, 0, p.Z)) : Vector3.Zero;
        var list = new List<(Vector3 Dir, float Room, float Score)>(16);
        for (var i = 0; i < 16; i++)
        {
            var a = i * MathF.PI / 8f;
            var dir = new Vector3(MathF.Sin(a), 0, MathF.Cos(a));
            var room = Clearance(from, dir, max);
            list.Add((dir, room, room + 3f * Vector3.Dot(dir, want)));
        }
        return list.OrderByDescending(x => x.Score).Select(x => (x.Dir, x.Room)).ToList();
    }

    /// <summary>The most open direction (see <see cref="Around"/>).</summary>
    public static (Vector3 Dir, float Room) Openest(Vector3 from, Vector3? prefer, float max) => Around(from, prefer, max)[0];

    /// <summary>A straight walk from <paramref name="from"/> to <paramref name="to"/> hits no wall (with <paramref name="margin"/> to spare).</summary>
    public static bool Clear(Vector3 from, Vector3 to, float margin = 0.6f)
    {
        var d = to - from;
        d.Y = 0;
        var len = d.Length();
        return len < 0.1f || BodyClearance(from, d, len + margin) >= len + margin - 0.01f;
    }
}
