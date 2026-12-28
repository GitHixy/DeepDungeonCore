using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AutoPalace.Learning;

/// <summary>
/// Follows the monsters that walk about and says where they'll be over the next seconds: along the round they have
/// already walked on this floor where it's known, straight on otherwise.
/// </summary>
public sealed class PatrolWatch
{
    /// <summary>How long before one comes within reach it counts as arriving. The recordings were measured with this.</summary>
    public const float Ahead = 8f;
    /// <summary>How far on a way is worked out.</summary>
    private const float Far = 14f;
    private const float Step = 0.5f;
    /// <summary>Slower stands about, faster is after somebody.</summary>
    private const float Slowest = 0.5f, Fastest = 3.2f;
    private const float SameSpot = 2.5f;
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(1.5);

    /// <summary>A monster nobody is fighting, now.</summary>
    public readonly record struct Seen(ulong Id, Vector3 At, float Hitbox);

    /// <summary>One that walks: where it will be every half second, from now on.</summary>
    public sealed record Walker(ulong Id, float Hitbox, IReadOnlyList<Vector3> Way, bool KnownRound)
    {
        /// <summary>Seconds until it's within <paramref name="reach"/> of a spot; null if it isn't within <paramref name="ahead"/>.</summary>
        public float? Reaches(Vector3 spot, float reach, float ahead = Ahead)
        {
            for (var i = 0; i < Way.Count && i * Step <= ahead; i++)
                if (Flat(Way[i], spot) < reach + Hitbox) return i * Step;
            return null;
        }

        /// <summary>Its way passes within <paramref name="reach"/> of the spot from <paramref name="after"/> seconds on.</summary>
        public bool Passes(Vector3 spot, float reach, float after)
        {
            for (var i = Math.Min((int)(after / Step), Way.Count - 1); i < Way.Count; i++)
                if (Flat(Way[i], spot) < reach + Hitbox) return true;
            return false;
        }

        /// <summary>Walking there at <paramref name="speed"/> takes us within its reach, nearer than we are now.</summary>
        public bool Meets(Vector3 from, IEnumerable<Vector3> path, float reach, float speed)
        {
            var start = Flat(Way[0], from);
            var walked = 0f;
            foreach (var to in path)
            {
                var length = Flat(from, to);
                for (var d = 1f; d <= length; d++)
                {
                    var there = Way[Math.Min((int)((walked + d) / speed / Step), Way.Count - 1)];
                    var gap = Flat(Vector3.Lerp(from, to, d / length), there);
                    if (gap < reach + Hitbox && gap < start - 0.5f) return true;
                }
                walked += length;
                from = to;
            }
            return false;
        }

        /// <summary>The point of its way nearest to a spot.</summary>
        public Vector3 Nearest(Vector3 spot) => Way.MinBy(w => Flat(w, spot));
    }

    private readonly Dictionary<ulong, List<(DateTime At, Vector3 Pos)>> tracks = [];
    private DateTime lastLook;

    /// <summary>The monsters walking about at the last look.</summary>
    public IReadOnlyList<Walker> Walkers { get; private set; } = [];

    /// <summary>A new floor.</summary>
    public void Clear()
    {
        tracks.Clear();
        Walkers = [];
        lastLook = default;
    }

    /// <summary>Time for another look: four a second are enough.</summary>
    public bool Due(DateTime now) => now - lastLook >= Every;

    /// <param name="open">Nothing stands between two points: straight on ends at a wall.</param>
    public void Look(DateTime now, IEnumerable<Seen> seen, Func<Vector3, Vector3, bool>? open = null)
    {
        lastLook = now;
        var walkers = new List<Walker>();
        foreach (var s in seen)
        {
            if (!tracks.TryGetValue(s.Id, out var track)) tracks[s.Id] = track = [];
            track.Add((now, s.At));
            if (Pace(track, track.Count - 1) is not { } pace || pace.Length() is < Slowest or > Fastest) continue;
            var round = Round(track, pace);
            walkers.Add(new(s.Id, s.Hitbox, Way(track, round, pace, open), round >= 0));
        }
        Walkers = walkers;
    }

    /// <summary>It's in a fight: where it walked then isn't its round.</summary>
    public void Forget(ulong id) => tracks.Remove(id);

    /// <summary>How it moved over the two seconds up to that entry; null when it wasn't in sight all along.</summary>
    private static Vector3? Pace(List<(DateTime At, Vector3 Pos)> track, int i)
    {
        for (var j = i - 1; j >= 0 && track[j + 1].At - track[j].At <= Gap; j--)
        {
            var seconds = (float)(track[i].At - track[j].At).TotalSeconds;
            if (seconds < 1.95f) continue;
            var v = (track[i].Pos - track[j].Pos) / seconds;
            return new(v.X, 0, v.Z);
        }
        return null;
    }

    /// <summary>When it was last here walking the same way, as an index into its track; -1 if it never was.</summary>
    private static int Round(List<(DateTime At, Vector3 Pos)> track, Vector3 pace)
    {
        var (now, here) = track[^1];
        var (best, nearest) = (-1, SameSpot);
        for (var i = 0; i < track.Count && (now - track[i].At).TotalSeconds >= 5; i++)
        {
            var d = Flat(track[i].Pos, here);
            if (d >= nearest || Pace(track, i) is not { } then || then.Length() < Slowest) continue;
            if (Vector3.Dot(Vector3.Normalize(then), Vector3.Normalize(pace)) < 0.7f) continue;
            (best, nearest) = (i, d);
        }
        return best;
    }

    private static List<Vector3> Way(List<(DateTime At, Vector3 Pos)> track, int round, Vector3 pace, Func<Vector3, Vector3, bool>? open)
    {
        var way = new List<Vector3> { track[^1].Pos };
        var i = round;
        for (var s = Step; s <= Far; s += Step)
        {
            if (i >= 0)
            {
                var then = track[round].At.AddSeconds(s);
                while (i + 1 < track.Count && track[i].At < then && track[i + 1].At - track[i].At <= Gap) i++;
                if (track[i].At >= then)
                {
                    way.Add(track[i].Pos);
                    continue;
                }
                // The round is known only up to here.
                i = -1;
            }
            var next = way[^1] + pace * Step;
            way.Add(open == null || open(way[^1], next) ? next : way[^1]);
        }
        return way;
    }

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
}
