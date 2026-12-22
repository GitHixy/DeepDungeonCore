using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AutoPalace.Learning;

/// <summary>
/// Where a room of the floor's 5x5 grid lies from ours, for guessing the Cairn before it's in sight. Rooms are numbered
/// row by row from the north-west corner: east is +X, south is +Z.
/// </summary>
public static class CairnGrid
{
    /// <summary>Distance between room centres, east-west and north-south (the dungeon's profile).</summary>
    public static float PitchX => AutoPalace.Dungeons.Dungeon.Current.RoomPitch.X;
    public static float PitchZ => AutoPalace.Dungeons.Dungeon.Current.RoomPitch.Y;

    /// <summary>Where room <paramref name="to"/> should be, standing at <paramref name="me"/> (x, z) in room <paramref name="from"/>.</summary>
    public static Vector2 Estimate(Vector2 me, int to, int from)
        => new(me.X + (to % 5 - from % 5) * PitchX, me.Y + (to / 5 - from / 5) * PitchZ);

    /// <summary>
    /// The atlas's Cairn spot for an estimate, when there's one it must be: under 20 y away and the next one at least
    /// 12 y farther. Otherwise the estimate itself.
    /// </summary>
    public static (Vector2 At, bool Snapped) Snap(Vector2 estimate, IEnumerable<Vector2> cairns)
    {
        var near = cairns.OrderBy(c => Vector2.Distance(c, estimate)).Take(2).ToList();
        var snapped = near.Count > 0 && Vector2.Distance(near[0], estimate) < 20f
                      && (near.Count < 2 || Vector2.Distance(near[1], estimate) > Vector2.Distance(near[0], estimate) + 12f);
        return (snapped ? near[0] : estimate, snapped);
    }

    /// <summary>"2 rooms south and 1 room east", or "this room".</summary>
    public static string Describe(int to, int from)
    {
        var rows = to / 5 - from / 5;
        var cols = to % 5 - from % 5;
        var parts = new List<string>();
        if (rows != 0) parts.Add($"{Math.Abs(rows)} room{(Math.Abs(rows) == 1 ? "" : "s")} {(rows > 0 ? "south" : "north")}");
        if (cols != 0) parts.Add($"{Math.Abs(cols)} room{(Math.Abs(cols) == 1 ? "" : "s")} {(cols > 0 ? "east" : "west")}");
        return parts.Count == 0 ? "this room" : string.Join(" and ", parts);
    }
}
