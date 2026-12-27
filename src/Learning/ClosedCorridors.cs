using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Newtonsoft.Json.Linq;

namespace AutoPalace.Learning;

/// <summary>
/// The walls across the corridors a floor doesn't have. Every room can open on four sides and the director says which
/// ones do; vnavmesh walks through the closed ones and the rays miss some. Where each wall stands comes from VBM
/// (data/closed-corridors.json).
/// </summary>
public static class ClosedCorridors
{
    /// <summary>A wall across a corridor: its middle, half its thickness, and whether the corridor runs east-west.</summary>
    public readonly record struct Wall(Vector2 Center, float Depth, bool EastWest);

    /// <summary>Half the width of a corridor, with room to spare; past it the room's own wall stands.</summary>
    private const float HalfWidth = 8f;

    private static readonly Lazy<JObject?> Data = new(Load);
    private static (int Dungeon, int Set, int Layout, int Rooms) built;

    /// <summary>The closed corridors of the floor we're on.</summary>
    public static IReadOnlyList<Wall> Current { get; private set; } = [];

    /// <summary>The data covers this floor: a corridor not among <see cref="Current"/> is open.</summary>
    public static bool Known { get; private set; }

    private static Vector2?[] middles = new Vector2?[25];

    /// <summary>The middle of a room of the floor we're on, from where its doors stand. Null where the data doesn't cover it.</summary>
    public static Vector2? Middle(int room) => room is >= 0 and < 25 ? middles[room] : null;

    /// <summary>The room whose middle is nearest, for when the director doesn't say. Null past half a room from all of them.</summary>
    public static int? RoomAt(Vector2 at, IReadOnlyList<Vector2?> middles, IReadOnlyList<int> rooms)
    {
        var (best, gap) = (-1, 60f);
        for (var r = 0; r < middles.Count && r < rooms.Count; r++)
        {
            if (rooms[r] == 0 || middles[r] is not { } m || Vector2.Distance(m, at) is var d && d >= gap) continue;
            (best, gap) = (r, d);
        }
        return best < 0 ? null : best;
    }

    /// <summary>The same on the floor we're on.</summary>
    public static int? RoomAt(Vector2 at, IReadOnlyList<int> rooms) => RoomAt(at, middles, rooms);

    /// <summary>Each tick, from the director: works the walls out again when the floor or its rooms change.</summary>
    public static void Update(int dungeon, int floor, int layout, ReadOnlySpan<int> rooms)
    {
        var hash = new HashCode();
        foreach (var r in rooms) hash.Add(r & 15);
        var key = (dungeon, (floor - 1) / 10, layout, hash.ToHashCode());
        if (key == built) return;
        built = key;
        Current = Of(dungeon, floor, layout, rooms);
        Known = Current.Count > 0;
        middles = Middles(dungeon, floor, layout);
    }

    /// <summary>
    /// The middle of each of the 25 rooms of a map: the doors north and south stand on its x, those west and east on its z.
    /// A room at the edge without such doors takes its row's or column's, or the next one's a room farther.
    /// </summary>
    public static Vector2?[] Middles(int dungeon, int floor, int layout)
    {
        var middles = new Vector2?[25];
        if (Doors(dungeon, floor, layout) is not { } all) return middles;
        var xs = new List<float>[25];
        var zs = new List<float>[25];
        for (var r = 0; r < 25; r++) (xs[r], zs[r]) = ([], []);
        foreach (var w in all)
        {
            var (room, side) = ((int)w[0]!, (int)w[1]!);
            var next = room + side switch { 0 => -5, 1 => 5, 2 => -1, _ => 1 };
            foreach (var r in new[] { room, next })
                if (r is >= 0 and < 25) (side < 2 ? xs : zs)[r].Add((float)w[side < 2 ? 2 : 3]!);
        }
        var columns = Lines(Enumerable.Range(0, 5).Select(c => Enumerable.Range(0, 5).SelectMany(r => xs[r * 5 + c])));
        var rows = Lines(Enumerable.Range(0, 5).Select(r => Enumerable.Range(0, 5).SelectMany(c => zs[r * 5 + c])));
        for (var r = 0; r < 25; r++)
        {
            var x = xs[r].Count > 0 ? xs[r].Average() : columns[r % 5];
            var z = zs[r].Count > 0 ? zs[r].Average() : rows[r / 5];
            if (x is { } mx && z is { } mz) middles[r] = new(mx, mz);
        }
        return middles;

        static float?[] Lines(IEnumerable<IEnumerable<float>> doors)
        {
            var at = doors.Select(d => d.Select(v => (float?)v).Average()).ToArray();
            if (at[0] == null) at[0] = 2 * at[1] - at[2];
            if (at[4] == null) at[4] = 2 * at[3] - at[2];
            return at;
        }
    }

    private static JArray? Doors(int dungeon, int floor, int layout)
        => layout is 1 or 2 ? Data.Value?[$"{dungeon}.{(floor - 1) / 10 + 1}"]?[layout == 1 ? "A" : "B"] as JArray : null;

    /// <summary>Every door of one of a set's two maps, open today or not.</summary>
    public static List<Ipc.WalkableMap.Door> DoorsOf(int dungeon, int floor, int layout)
        => Doors(dungeon, floor, layout) is not { } all ? []
            : all.Select(w => new Ipc.WalkableMap.Door(new((float)w[2]!, (float)w[3]!), (float)w[4]!, (int)w[1]! >= 2)).ToList();

    /// <summary>
    /// The walls for these rooms' flags (1 north, 2 south, 4 west, 8 east open; 0 no such room). Layout is the director's
    /// LayoutInitializationType: 1 and 2 are the two maps of a set, anything else has no corridors.
    /// </summary>
    public static List<Wall> Of(int dungeon, int floor, int layout, ReadOnlySpan<int> rooms)
    {
        var walls = new List<Wall>();
        if (Doors(dungeon, floor, layout) is not { } all) return walls;
        foreach (var w in all)
        {
            var room = (int)w[0]!;
            var side = (int)w[1]!;
            if (room >= rooms.Length || (rooms[room] & 15) == 0 || (rooms[room] & (1 << side)) != 0) continue;
            walls.Add(new(new((float)w[2]!, (float)w[3]!), (float)w[4]!, side >= 2));
        }
        return walls;
    }

    /// <summary>How far a walk that way (flat, normalized) goes before a closed corridor's wall, up to <paramref name="max"/>.</summary>
    public static float Room(Vector3 from, Vector3 dir, float max, IReadOnlyList<Wall> walls)
    {
        foreach (var w in walls)
        {
            var (gap, speed) = w.EastWest ? (w.Center.X - from.X, dir.X) : (w.Center.Y - from.Z, dir.Z);
            // Walking away from it, or along it.
            if (gap * speed <= 1e-4f) continue;
            var reach = Math.Max(0f, (Math.Abs(gap) - w.Depth) / Math.Abs(speed));
            if (reach >= max) continue;
            var aside = w.EastWest ? from.Z + dir.Z * reach - w.Center.Y : from.X + dir.X * reach - w.Center.X;
            if (Math.Abs(aside) < HalfWidth) max = reach;
        }
        return max;
    }

    /// <summary>A straight walk between the two spots runs into the wall of a closed corridor.</summary>
    public static bool Between(Vector3 from, Vector3 to, IReadOnlyList<Wall> walls)
    {
        var way = new Vector3(to.X - from.X, 0, to.Z - from.Z);
        var length = way.Length();
        return length > 0.1f && Room(from, way / length, length, walls) < length;
    }

    private static JObject? Load()
    {
        try
        {
            using var s = typeof(ClosedCorridors).Assembly.GetManifestResourceStream("closed-corridors.json");
            if (s == null) return null;
            using var r = new StreamReader(s);
            return JObject.Parse(r.ReadToEnd());
        }
        catch (Exception)
        {
            // Without the data the rays and the bumps are what's left.
            return null;
        }
    }
}
