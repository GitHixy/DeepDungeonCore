namespace AutoPalace.Engine;

/// <summary>
/// A Petrification turns every monster on the floor to stone: none can act, and any hit kills one. It pays with many
/// monsters near and the way out still closed, so that's when it's worth one, and while it lasts the kills come before rest.
/// </summary>
public static class StoneRule
{
    /// <summary>How long they stay stone, in seconds.</summary>
    public const double Lasts = 20;

    /// <summary>Monsters within 40 y, those on us included, that make it worth using.</summary>
    public const int Crowd = 4;

    /// <summary>Walking speed in yalms a second, and what's left for the hit itself.</summary>
    private const float Speed = 6f, ForTheHit = 2f;

    /// <summary>With this much left, sleeping monsters are no danger to walk by.</summary>
    public static bool Safe(double left) => left > 4;

    /// <summary>One this far away, less our reach, still dies as stone.</summary>
    public static bool InTime(float distance, float reach, double left)
        => System.Math.Max(0f, distance - reach) / Speed + ForTheHit <= left;
}
