using System;
using System.Collections.Generic;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>
/// The cheapest walk to a good spot, found step by step from where we stand: every step is checked against the walls, so a
/// spot behind one is only reached by going round it. Runs in slices, a room is too many rays for one frame.
/// </summary>
/// <param name="reach">The longest walk, in yalms.</param>
/// <param name="step">Where a step towards a rough spot ends on the ground and what it costs per yalm (1 for open ground); null when it can't be taken.</param>
/// <param name="good">Whether a spot will do.</param>
/// <param name="toward">Where the good spots are, if that's known: looks that way first.</param>
public sealed class StepSearch(Vector3 from, float reach, Func<Vector3, Vector3, (Vector3 At, float Cost)?> step, Func<Vector3, bool> good,
    Vector3? toward = null)
{
    private const float Cell = 2f;

    private sealed record Node(Vector3 At, float Cost, float Length, Node? Before);

    private readonly PriorityQueue<((int X, int Z) Cell, Node Node), float> open = new([(((0, 0), new Node(from, 0, 0, null)), 0f)]);
    private readonly Dictionary<(int X, int Z), float> best = new() { [(0, 0)] = 0 };
    private readonly HashSet<(int X, int Z)> closed = [];

    /// <summary>The walk found, without the spot we stand on. Null until then, or when there's none.</summary>
    public List<Vector3>? Path { get; private set; }

    /// <summary>Cells looked at so far.</summary>
    public int Looked => closed.Count;

    /// <summary>Goes on until it has an answer (true) or <paramref name="pause"/> says to leave the rest for later.</summary>
    public bool Run(Func<bool> pause)
    {
        while (Path == null && open.TryDequeue(out var next, out _))
        {
            var (cell, node) = next;
            if (!closed.Add(cell)) continue;
            if (node.Before != null && good(node.At)) Path = Straightened(node);
            else Spread(cell, node);
            if (pause()) return Path != null;
        }
        return true;
    }

    private void Spread((int X, int Z) cell, Node node)
    {
        for (var x = -1; x <= 1; x++)
            for (var z = -1; z <= 1; z++)
            {
                (int X, int Z) to = (cell.X + x, cell.Z + z);
                if (closed.Contains(to)) continue;
                var spot = new Vector3(from.X + to.X * Cell, node.At.Y, from.Z + to.Z * Cell);
                var flat = Flat(node.At, spot);
                if (node.Length + flat > reach || (best.TryGetValue(to, out var known) && known <= node.Cost + flat)) continue;
                if (step(node.At, spot) is not { } taken) continue;
                var cost = node.Cost + flat * taken.Cost;
                if (best.TryGetValue(to, out known) && known <= cost) continue;
                best[to] = cost;
                open.Enqueue((to, new(taken.At, cost, node.Length + flat, node)), cost + (toward is { } t ? Flat(taken.At, t) : 0f));
            }
    }

    /// <summary>The cells of the walk, less those a straight stretch of open ground makes needless.</summary>
    private List<Vector3> Straightened(Node goal)
    {
        var cells = new List<Vector3>();
        for (var n = goal; n != null; n = n.Before) cells.Insert(0, n.At);
        var path = new List<Vector3>();
        var at = cells[0];
        for (var i = 1; i < cells.Count; i++)
        {
            if (i + 1 < cells.Count && OpenGround(at, cells[i + 1])) continue;
            path.Add(at = cells[i]);
        }
        return path;
    }

    private bool OpenGround(Vector3 a, Vector3 b)
    {
        var steps = (int)MathF.Ceiling(Flat(a, b) / Cell);
        var at = a;
        for (var i = 1; i <= steps; i++)
        {
            if (step(at, Vector3.Lerp(a, b, i / (float)steps) with { Y = at.Y }) is not { Cost: <= 1f } next) return false;
            at = next.At;
        }
        return true;
    }

    private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
}
