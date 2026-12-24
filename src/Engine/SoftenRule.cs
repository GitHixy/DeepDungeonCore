namespace AutoPalace.Engine;

/// <summary>When the cooldowns that take the edge off auto-attacks (15 s each, 90 to 120 s recast) are worth pressing.</summary>
public static class SoftenRule
{
    /// <param name="hp">Our HP share.</param>
    /// <param name="onUs">How many monsters are on us.</param>
    /// <param name="enemyHp">Their HP shares, summed up: under 0.6 most of the 15 seconds would go to waste.</param>
    /// <param name="boss">A boss fight in progress.</param>
    public static bool Worth(float hp, int onUs, float enemyHp, bool boss)
        => boss ? hp < 0.95f : enemyHp >= 0.6f && (onUs >= 2 || (onUs == 1 && hp < 0.9f));
}
