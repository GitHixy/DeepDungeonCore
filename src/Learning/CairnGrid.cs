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
    public static Vector2 Estimate(Vector2 me, int to, int from, int floor = 1)
    {
        var pitch = AutoPalace.Dungeons.Dungeon.Current.RoomPitchAt(floor);
        return new(me.X + (to % 5 - from % 5) * pitch.X, me.Y + (to / 5 - from / 5) * pitch.Y);
    }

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

    /// <summary>
    /// The room to look in when the one we're in has nothing left: the fewest doors away among those never seen, or, with
    /// all of them seen, the farthest. Null when every room we can get to is in <paramref name="skip"/>.
    /// </summary>
    /// <param name="rooms">The 25 rooms' flags as the director has them: doors N 1, S 2, W 4, E 8; 128 once seen.</param>
    public static int? NextRoom(IReadOnlyList<int> rooms, int from, IReadOnlySet<int> skip)
    {
        var order = new List<int> { from };
        for (var i = 0; i < order.Count; i++)
            order.AddRange(NextDoor(rooms, order[i]).Where(to => !order.Contains(to)));
        var left = order.Skip(1).Where(r => !skip.Contains(r)).ToList();
        if (left.Count == 0) return null;
        var unseen = left.Where(r => (rooms[r] & 128) == 0).ToList();
        return unseen.Count > 0 ? unseen[0] : left[^1];
    }

    /// <summary>The rooms to walk through, the last one <paramref name="to"/>, by the fewest open doors. Empty when there's no way.</summary>
    /// <param name="rooms">As in <see cref="NextRoom"/>.</param>
    public static List<int> Way(IReadOnlyList<int> rooms, int from, int to)
    {
        var cameFrom = new Dictionary<int, int> { [from] = from };
        var queue = new Queue<int>([from]);
        while (queue.TryDequeue(out var r) && r != to)
            foreach (var next in NextDoor(rooms, r))
                if (cameFrom.TryAdd(next, r)) queue.Enqueue(next);
        var way = new List<int>();
        if (!cameFrom.ContainsKey(to)) return way;
        for (var r = to; r != from; r = cameFrom[r]) way.Insert(0, r);
        return way;
    }

    /// <summary>The rooms an open door leads to.</summary>
    private static IEnumerable<int> NextDoor(IReadOnlyList<int> rooms, int r)
    {
        foreach (var (door, open, to) in new[] { (1, r >= 5, r - 5), (2, r < 20, r + 5), (4, r % 5 > 0, r - 1), (8, r % 5 < 4, r + 1) })
            if ((rooms[r] & door) != 0 && open && rooms[to] != 0) yield return to;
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
