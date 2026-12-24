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

    /// <summary>A spot to carry a fight on at, with one near: well clear of it, or at least clearly farther than here.</summary>
    public static bool FightOn(Vector3 from, Vector3 spot, Vector3 beast)
        => Flat(beast - spot).Length() >= System.Math.Min(GoalClear, Flat(beast - from).Length() + 8f);

    /// <summary>Already closer than that, the way only has to lead away from it.</summary>
    private static bool WayFrom(Vector3 at, Vector3 to, Vector3 beast)
    {
        var way = Flat(to - at);
        var toBeast = Flat(beast - at);
        var along = Vector2.Dot(toBeast, way);
        if (along <= 0f) return true;
        var closest = way * System.Math.Min(1f, along / way.LengthSquared());
        return Vector2.Distance(closest, toBeast) >= WayClear;
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
}
