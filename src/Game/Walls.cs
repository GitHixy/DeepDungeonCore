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
    public static Vector3 Standing(Vector3 spot)
    {
        const float Above = 5f;
        try
        {
            if (Cast(spot + new Vector3(0, Above, 0), -Vector3.UnitY, Above + 1f, Sight | Body, sweep: false, out var point))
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
    /// A straight walk that follows the ground: a mound the navmesh runs under blocks the straight line and not the
    /// character. Steps of 3 y, each no steeper than the character climbs and with no wall in it.
    /// </summary>
    public static bool ClearOverGround(Vector3 from, Vector3 to)
    {
        if (ClosedCorridors.Between(from, to, ClosedCorridors.Current)) return false;
        var steps = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(from, to) / 3f));
        var at = Standing(from);
        for (var i = 1; i <= steps; i++)
        {
            var next = Standing(Vector3.Lerp(from, to, i / (float)steps));
            if (Math.Abs(next.Y - at.Y) > 1.8f || (Hits(at, next, Chest) && Hits(at, next, Chest + 1.5f))) return false;
            at = next;
        }
        return true;

        // Anything at all on the way: a step that ends inside a wall would start the next one behind it.
        static bool Hits(Vector3 a, Vector3 b, float height)
        {
            var d = b - a;
            var len = d.Length();
            if (len < 0.01f) return false;
            try
            {
                return Cast(a + new Vector3(0, height, 0), d / len, len, Sight | Body, sweep: false, out _);
            }
            catch
            {
                return false;
            }
        }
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
