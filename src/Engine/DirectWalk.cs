using System;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>
/// When a walk needs no planned route. Mapping the Realm may plan a jump even for one yalm, and backs up for the
/// run-up first: out of an attack, that is back into it.
/// </summary>
public static class DirectWalk
{
    /// <summary>Farther than this the route is planned.</summary>
    public const float Reach = 15f;

    /// <summary>The most the ground may rise or fall over one yalm.</summary>
    private const float Slope = 0.7f;

    /// <summary>
    /// The straight line can be walked: short, no wall on it, ground all along and no ledge.
    /// </summary>
    /// <param name="clear">No wall between the two spots.</param>
    /// <param name="ground">The spot at the height of the ground there; null where there is none.</param>
    public static bool Works(Vector3 from, Vector3 to, Func<Vector3, Vector3, bool> clear, Func<Vector3, Vector3?> ground)
    {
        var flat = new Vector2(to.X - from.X, to.Z - from.Z);
        var length = flat.Length();
        if (length is < 0.1f or > Reach || !clear(from, to)) return false;
        var steps = (int)MathF.Ceiling(length);
        var height = from.Y;
        for (var i = 1; i <= steps; i++)
        {
            var part = (float)i / steps;
            if (ground(new Vector3(from.X + flat.X * part, height, from.Z + flat.Y * part)) is not { } spot) return false;
            if (MathF.Abs(spot.Y - height) > Slope) return false;
            height = spot.Y;
        }
        return true;
    }
}
