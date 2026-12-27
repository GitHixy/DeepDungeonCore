using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>Skills that splash around their target (the Machinist's Checkmate and Double Check, Ricochet before them) wake who sleeps next to it.</summary>
public static class SplashRule
{
    /// <summary>The splash is 5 y around the target. One more for a target on the move.</summary>
    private const float Reach = 6f;

    public static bool Wakes(Vector3 target, Vector3 sleeper, float hitbox)
        => Vector2.Distance(new(target.X, target.Z), new(sleeper.X, sleeper.Z)) - hitbox < Reach;
}
