using System.Collections.Generic;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>Where to go instead, with a monster ahead that must not notice us.</summary>
public static class KeepClearRule
{
    /// <summary>How close to one we let the exploring take us: they notice from about 10 y, and they patrol.</summary>
    public const float TurnAt = 18f;

    /// <summary>How far from one a place has to be to go there.</summary>
    public const float GoalClear = 25f;

    /// <summary>How far the straight way there has to stay from one.</summary>
    public const float WayClear = 14f;

    /// <summary>The index of the nearest place that is clear of them all with a clear way to it, or -1.</summary>
    public static int Pick(Vector3 at, IReadOnlyList<Vector3> beasts, IReadOnlyList<Vector3> places)
    {
        var best = -1;
        var bestFar = float.MaxValue;
        for (var i = 0; i < places.Count; i++)
        {
            var far = Flat(places[i] - at).Length();
            if (far >= bestFar) continue;
            var clear = true;
            foreach (var b in beasts)
                clear &= Flat(places[i] - b).Length() >= GoalClear && WayFrom(at, places[i], b);
            if (!clear) continue;
            best = i;
            bestFar = far;
        }
        return best;
    }

    /// <summary>How far a walk from here has to stay from one: already closer than <see cref="WayClear"/>, it mustn't get closer still.</summary>
    public static float Clearance(Vector3 from, Vector3 beast)
        => System.Math.Clamp(Flat(beast - from).Length() - 1f, 0f, WayClear);

    /// <summary>In front of one or beside it, nearer than this is noticed: 10 y at most in the recordings, and it may take a step.</summary>
    public const float Noticed = 12f;

    /// <summary>How near one we stand and watch it for a chance: farther off with the passage open, where nothing else presses.</summary>
    public static float WatchFrom(bool passageOpen) => passageOpen ? WayClear : Noticed;

    /// <summary>Which sleeper on the way out to pull away first: the nearest that can be. -1 for none.</summary>
    public static int PullFirst(IReadOnlyList<(float Far, bool Can)> asleep)
    {
        var best = -1;
        for (var i = 0; i < asleep.Count; i++)
            if (asleep[i].Can && (best < 0 || asleep[i].Far < asleep[best].Far)) best = i;
        return best;
    }

    /// <summary>More than 110 degrees off its nose nobody was noticed from farther than 6 y, and some passed at 2.</summary>
    public const float BehindIt = 7f;

    /// <summary>True when the straight walk there stays out of its notice, the way it's looking now.</summary>
    public static bool Unseen(Vector3 from, Vector3 to, Vector3 beast, float rotation)
    {
        var looks = new Vector2(System.MathF.Sin(rotation), System.MathF.Cos(rotation));
        var steps = (int)System.MathF.Ceiling(Flat(to - from).Length());
        for (var i = 0; i <= steps; i++)
        {
            var off = Flat(Vector3.Lerp(from, to, steps == 0 ? 0f : i / (float)steps) - beast);
            var behind = Vector2.Dot(off, looks) <= -0.34f * off.Length();
            if (off.Length() < (behind ? BehindIt : Noticed)) return false;
        }
        return true;
    }

    /// <summary>The same for a path, from a corner of it on.</summary>
    public static bool UnseenAlong(IReadOnlyList<Vector3> path, int first, Vector3 beast, float rotation)
    {
        for (var i = first; i + 1 < path.Count; i++)
            if (!Unseen(path[i], path[i + 1], beast, rotation)) return false;
        return true;
    }

    /// <summary>True for a place on the far side of one: well clear of it, and the straight way there comes near it.</summary>
    public static bool Beyond(Vector3 at, Vector3 place, Vector3 beast)
        => Flat(place - beast).Length() >= GoalClear && !WayFrom(at, place, beast);

    /// <summary>How near the straight walk there comes to one: a path instead of it stays at least as far.</summary>
    public static float Nearest(Vector3 from, Vector3 to, Vector3 beast) => ClosestTo(Flat(to - from), Flat(beast - from));

    /// <summary>A spot to carry a fight on at, with one near: well clear of it, or at least clearly farther than here.</summary>
    public static bool FightOn(Vector3 from, Vector3 spot, Vector3 beast)
        => Flat(beast - spot).Length() >= System.Math.Min(GoalClear, Flat(beast - from).Length() + 8f);

    /// <summary>Already closer than that, the way only has to lead away from it.</summary>
    private static bool WayFrom(Vector3 at, Vector3 to, Vector3 beast)
    {
        var way = Flat(to - at);
        var toBeast = Flat(beast - at);
        return Vector2.Dot(toBeast, way) <= 0f || ClosestTo(way, toBeast) >= WayClear;
    }

    private static float ClosestTo(Vector2 way, Vector2 beast)
    {
        var length = way.LengthSquared();
        var along = length < 0.01f ? 0f : System.Math.Clamp(Vector2.Dot(beast, way) / length, 0f, 1f);
        return Vector2.Distance(way * along, beast);
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
}
