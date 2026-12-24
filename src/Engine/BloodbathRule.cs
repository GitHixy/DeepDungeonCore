namespace AutoPalace.Engine;

/// <summary>
/// When Bloodbath (20 s of lifesteal, 90 s recast) is worth pressing: with HP to get back, and enough fight left to
/// get it back from.
/// </summary>
public static class BloodbathRule
{
    /// <summary>With less than this left on everything we fight, summed up, the fight is over in about 3 seconds.</summary>
    public const float FightOver = 0.3f;

    /// <param name="hp">Our HP share.</param>
    /// <param name="onUs">How many monsters are on us.</param>
    /// <param name="enemyHp">Their HP shares, summed up.</param>
    /// <param name="boss">A boss fight in progress.</param>
    public static bool Worth(float hp, int onUs, float enemyHp, bool boss)
    {
        if (boss) return hp < 0.9f;
        if (hp < 0.35f) return true;
        return enemyHp >= FightOver && hp < (onUs >= 2 ? 0.85f : 0.75f);
    }
}
