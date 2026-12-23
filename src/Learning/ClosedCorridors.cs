using System;
using System.Collections.Generic;
using System.IO;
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
    }

    /// <summary>
    /// The walls for these rooms' flags (1 north, 2 south, 4 west, 8 east open; 0 no such room). Layout is the director's
    /// LayoutInitializationType: 1 and 2 are the two maps of a set, anything else has no corridors.
    /// </summary>
    public static List<Wall> Of(int dungeon, int floor, int layout, ReadOnlySpan<int> rooms)
    {
        var walls = new List<Wall>();
        if (layout is not (1 or 2) || Data.Value?[$"{dungeon}.{(floor - 1) / 10 + 1}"]?[layout == 1 ? "A" : "B"] is not JArray all) return walls;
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
