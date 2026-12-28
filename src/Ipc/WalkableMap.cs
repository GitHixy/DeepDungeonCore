using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AutoPalace.Ipc;

/// <summary>
/// The ground of a floor or an arena in square cells: true is walkable. Written as the black and white
/// picture VBM reads its obstacle maps from.
/// </summary>
public sealed class WalkableMap
{
    /// <summary>The highest step between two cells next to each other: a stair or a slope, not a ledge.</summary>
    private const float Step = 1f;

    private readonly bool[] cells;

    public float Cell { get; }
    public Vector3 Min { get; }
    public Vector3 Max { get; }
    public int Width { get; }
    public int Height { get; }

    private WalkableMap(bool[] cells, int width, int height, float cell, Vector3 min, Vector3 max)
        => (this.cells, Width, Height, Cell, Min, Max) = (cells, width, height, cell, min, max);

    public bool this[int x, int z] => x >= 0 && z >= 0 && x < Width && z < Height && cells[z * Width + x];

    /// <summary>The spot is on the map, or within a yalm of it: right against a wall is off the ground a mesh keeps.</summary>
    public bool Holds(Vector3 spot)
    {
        if (spot.Y < Min.Y - 4f || spot.Y > Max.Y + 4f) return false;
        var (x, z) = ((int)MathF.Floor((spot.X - Min.X) / Cell), (int)MathF.Floor((spot.Z - Min.Z) / Cell));
        var near = (int)MathF.Ceiling(1f / Cell);
        for (var dz = -near; dz <= near; dz++)
            for (var dx = -near; dx <= near; dx++)
                if (this[x + dx, z + dz]) return true;
        return false;
    }

    /// <summary>A way between two rooms, or a room and its corridor, open on this floor or not.</summary>
    public readonly record struct Door(Vector2 Center, float Depth, bool EastWest);

    /// <summary>What can be reached on foot from one spot: a boss's arena. Null without ground there.</summary>
    /// <param name="floors">The height of the ground cell by cell, NaN where there is none.</param>
    public static WalkableMap? Around(float[] floors, int size, Vector2 origin, float cell, Vector3 start)
    {
        var reached = new bool[floors.Length];
        var at = Index(start.X, start.Z, origin, cell, size);
        if (at < 0) return null;
        var near = Near(at, size, (int)MathF.Ceiling(2f / cell))
            .Where(c => MathF.Abs(floors[c] - start.Y) <= 3f).OrderBy(c => Square(c % size - at % size) + Square(c / size - at / size)).Take(1).ToList();
        if (near.Count == 0) return null;
        Spread(floors, size, near[0], reached);
        return Cut(floors, reached, size, origin, cell);
    }

    /// <summary>
    /// All the rooms of a floor, the corridors closed today too: VBM keeps one map for ten floors and knows the closed ones by
    /// itself. The ground is cut at every door, so it's gathered from both sides of each and joined across. Null when the pieces
    /// don't make one floor.
    /// </summary>
    /// <param name="layers">The heights of the ground as seen from several levels: where some lies over other, each holds one.</param>
    public static WalkableMap? Rooms(IReadOnlyList<float[]> layers, int size, Vector2 origin, float cell, IReadOnlyList<Door> doors)
        => Rooms(layers, size, origin, cell, doors, out _);

    /// <param name="why">What was missing when there's no map.</param>
    public static WalkableMap? Rooms(IReadOnlyList<float[]> layers, int size, Vector2 origin, float cell, IReadOnlyList<Door> doors, out string why)
    {
        why = "no doors known";
        // The narrowest doorway is 4.5 y wide: joined any wider, the frame of the door becomes ground.
        const float beside = 1.5f, halfWidth = 2f;
        // The largest rooms, Pilgrim's Traverse's, reach 99 y past the last door.
        const float beyond = 110f;
        if (doors.Count == 0 || layers.Count == 0) return null;
        var length = size * size;
        var reached = new bool[length];
        var heights = new float[length];
        Array.Fill(heights, float.NaN);
        // How high the ground is on each side of each door, from the first level: at the others the ground there can be another one.
        var doorstep = new Dictionary<(Door, int), float>();
        foreach (var floors in layers)
        {
            var pieces = new Dictionary<int, List<int>>();
            var seen = new int[length];
            var visited = new bool[length];
            foreach (var d in doors)
                foreach (var side in new[] { -1, 1 })
                {
                    var step = side * (d.Depth + beside);
                    var at = Index(d.Center.X + (d.EastWest ? step : 0), d.Center.Y + (d.EastWest ? 0 : step), origin, cell, size);
                    if (at < 0)
                    {
                        why = $"the door at {d.Center.X:F0},{d.Center.Y:F0} is off the ground looked at";
                        return null;
                    }
                    // The largest piece of ground there: the small ones are tops of rubble.
                    List<int>? largest = null;
                    var ground = 0f;
                    foreach (var c in Near(at, size, 2).Where(c => !float.IsNaN(floors[c]) && (!doorstep.TryGetValue((d, side), out var level) || MathF.Abs(floors[c] - level) <= Step)))
                    {
                        if (seen[c] == 0)
                        {
                            var piece = Spread(floors, size, c, visited);
                            var id = pieces.Count + 1;
                            foreach (var p in piece) seen[p] = id;
                            pieces[id] = piece;
                        }
                        if (largest == null || pieces[seen[c]].Count > largest.Count) (largest, ground) = (pieces[seen[c]], floors[c]);
                    }
                    if (largest != null) doorstep.TryAdd((d, side), ground);
                    foreach (var p in largest ?? [])
                    {
                        if (reached[p]) continue;
                        reached[p] = true;
                        heights[p] = floors[p];
                    }
                }
        }

        var joined = (bool[])reached.Clone();
        // Cuts a cell or two wide: the rim of a platform, the seam between two pieces of a corridor. A wall is never that thin.
        for (var at = 0; at < reached.Length; at++)
        {
            if (reached[at]) continue;
            var (x, z) = (at % size, at / size);
            joined[at] = Gap(x, size, d => reached[at + d]) || Gap(z, size, d => reached[at + d * size]);
        }
        foreach (var d in doors)
        {
            // The ground is cut as deep as the door's own wall, and a little more.
            var far = (int)(MathF.Max(3f, d.Depth + 2f) / cell);
            for (var off = -(int)(halfWidth / cell); off <= (int)(halfWidth / cell); off++)
            {
                var at = Index(d.Center.X + (d.EastWest ? 0 : off * cell), d.Center.Y + (d.EastWest ? off * cell : 0), origin, cell, size);
                if (at < 0) continue;
                var one = d.EastWest ? 1 : size;
                bool On(int k) => at + k * one is >= 0 and var c && c < reached.Length && reached[c];
                var back = Enumerable.Range(0, far + 1).FirstOrDefault(k => On(-k), -1);
                var ahead = Enumerable.Range(0, far + 1).FirstOrDefault(k => On(k), -1);
                if (back < 0 || ahead < 0) continue;
                for (var k = -back; k <= ahead; k++) joined[at + k * one] = true;
            }
        }

        // One floor, every room of it, and nothing of the world around it.
        var first = Array.IndexOf(joined, true);
        why = "no ground next to any door";
        if (first < 0) return null;
        var level = joined.Select(j => j ? 0f : float.NaN).ToArray();
        var (whole, part) = (joined.Count(j => j), Spread(level, size, first, new bool[joined.Length]).Count);
        var bare = doors.SelectMany(d => new[] { -1, 1 }.Select(side => (d, side))).Count(k => !doorstep.ContainsKey(k));
        why = $"the ground is in pieces, {part} cells of {whole} together, {bare} of {doors.Count * 2} door sides without ground";
        if (part != whole) return null;
        var map = Cut(heights, joined, size, origin, cell);
        why = $"it runs past the rooms, {map.Min.X:F0},{map.Min.Z:F0} to {map.Max.X:F0},{map.Max.Z:F0}";
        return map.Min.X < doors.Min(d => d.Center.X) - beyond || map.Max.X > doors.Max(d => d.Center.X) + beyond
               || map.Min.Z < doors.Min(d => d.Center.Y) - beyond || map.Max.Z > doors.Max(d => d.Center.Y) + beyond ? null : map;
    }

    /// <summary>The cell is one of up to three between two that are on the ground, along a line.</summary>
    private static bool Gap(int at, int size, Func<int, bool> on)
    {
        for (var back = 1; back <= 3 && at - back >= 0; back++)
            if (on(-back))
                for (var ahead = 1; ahead <= 4 - back && at + ahead < size; ahead++)
                    if (on(ahead)) return true;
        return false;
    }

    private static int Square(int v) => v * v;

    private static int Index(float x, float z, Vector2 origin, float cell, int size)
    {
        var (cx, cz) = ((int)MathF.Floor((x - origin.X) / cell), (int)MathF.Floor((z - origin.Y) / cell));
        return cx < 0 || cz < 0 || cx >= size || cz >= size ? -1 : cz * size + cx;
    }

    private static IEnumerable<int> Near(int at, int size, int reach)
    {
        for (var z = Math.Max(0, at / size - reach); z <= Math.Min(size - 1, at / size + reach); z++)
            for (var x = Math.Max(0, at % size - reach); x <= Math.Min(size - 1, at % size + reach); x++)
                yield return z * size + x;
    }

    /// <summary>Marks every cell that can be walked to from this one and returns them.</summary>
    private static List<int> Spread(float[] floors, int size, int from, bool[] reached)
    {
        var all = new List<int> { from };
        reached[from] = true;
        for (var i = 0; i < all.Count; i++)
        {
            var at = all[i];
            var x = at % size;
            if (x > 0) Reach(at - 1);
            if (x < size - 1) Reach(at + 1);
            if (at >= size) Reach(at - size);
            if (at + size < floors.Length) Reach(at + size);

            void Reach(int next)
            {
                if (reached[next] || !(MathF.Abs(floors[next] - floors[at]) <= Step)) return;
                reached[next] = true;
                all.Add(next);
            }
        }
        return all;
    }

    /// <summary>The smallest map that holds these cells.</summary>
    private static WalkableMap Cut(float[] floors, bool[] on, int size, Vector2 origin, float cell)
    {
        int minX = size, minZ = size, maxX = 0, maxZ = 0;
        float low = float.MaxValue, high = float.MinValue;
        for (var at = 0; at < on.Length; at++)
        {
            if (!on[at]) continue;
            var (x, z) = (at % size, at / size);
            (minX, maxX, minZ, maxZ) = (Math.Min(minX, x), Math.Max(maxX, x), Math.Min(minZ, z), Math.Max(maxZ, z));
            if (!float.IsNaN(floors[at])) (low, high) = (MathF.Min(low, floors[at]), MathF.Max(high, floors[at]));
        }
        var (width, height) = (maxX - minX + 1, maxZ - minZ + 1);
        var cells = new bool[width * height];
        for (var z = 0; z < height; z++) Array.Copy(on, (z + minZ) * size + minX, cells, z * width, width);
        var min = new Vector3(origin.X + minX * cell, low, origin.Y + minZ * cell);
        return new WalkableMap(cells, width, height, cell, min, new Vector3(min.X + width * cell, high, min.Z + height * cell));
    }

    /// <summary>
    /// The file is this same map with the frames of the doors drawn as ground, the way they were joined before: the only real
    /// differences are cells next to a door, open there and closed here. A map made by anyone else differs along every wall.
    /// </summary>
    public bool MendsDoorsOf(byte[] file, IReadOnlyList<Door> doors)
    {
        const float frame = 9f, across = 5f;
        var row = (Width + 31) >> 5 << 2;
        if (file.Length != Header + Height * row || BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(18)) != Width
            || BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(22)) != -Height) return false;
        var (frames, others) = (0, 0);
        for (var z = 0; z < Height; z++)
            for (var x = 0; x < Width; x++)
            {
                var open = (file[Header + z * row + (x >> 3)] & 0x80 >> (x & 7)) == 0;
                if (open == this[x, z]) continue;
                var at = new Vector2(Min.X + (x + 0.5f) * Cell, Min.Z + (z + 0.5f) * Cell);
                if (open && doors.Any(d => Beside(at - d.Center, d.EastWest))) frames++;
                else others++;
            }
        return frames > 0 && others <= Width * Height / 500;

        static bool Beside(Vector2 off, bool eastWest)
            => MathF.Abs(eastWest ? off.X : off.Y) <= across && MathF.Abs(eastWest ? off.Y : off.X) <= frame;
    }

    private const int Header = 62;

    /// <summary>One bit a cell, set where nobody can walk, rows from the north padded to four bytes; the resolution is cells per 1024 yalms.</summary>
    public byte[] ToBitmap()
    {
        var row = (Width + 31) >> 5 << 2;
        var file = new byte[Header + Height * row];
        var head = file.AsSpan(0, Header);
        head[0] = (byte)'B';
        head[1] = (byte)'M';
        Put(head[2..], file.Length);
        Put(head[10..], Header);
        Put(head[14..], 40);
        Put(head[18..], Width);
        Put(head[22..], -Height);
        head[26] = 1;
        head[28] = 1;
        var resolution = (int)(1024f / Cell);
        Put(head[38..], resolution);
        Put(head[42..], resolution);
        BinaryPrimitives.WriteUInt32LittleEndian(head[58..], 0xffff7f00u);
        var pixels = file.AsSpan(Header);
        pixels.Fill(0xFF);
        for (var z = 0; z < Height; z++)
            for (var x = 0; x < Width; x++)
                if (cells[z * Width + x])
                    pixels[z * row + (x >> 3)] &= (byte)~(0x80 >> (x & 7));
        return file;

        static void Put(Span<byte> at, int value) => BinaryPrimitives.WriteInt32LittleEndian(at, value);
    }
}
