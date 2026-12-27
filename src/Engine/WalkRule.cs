namespace AutoPalace.Engine;

/// <summary>When we walk instead of running near a sleeping monster that hears, while others are on us.</summary>
public static class WalkRule
{
    /// <summary>Under this we need our legs more than its sleep.</summary>
    public const double LeastHp = 0.5;

    /// <param name="hp">Our HP, 0 to 1.</param>
    /// <param name="moving">We're getting out of something, or pulling a monster back.</param>
    /// <param name="casting">A monster around is casting: there may be an area to leave.</param>
    public static bool InAFight(double hp, bool moving, bool casting) => hp >= LeastHp && !moving && !casting;
}
