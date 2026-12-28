namespace AutoPalace.Engine;

/// <summary>
/// A Paladin's Clemency in a fight. It gave back a quarter to a third of the HP bar in the 45 casts recorded under 70%, for one
/// attack less and 2,000 MP.
/// </summary>
public static class ClemencyRule
{
    public const uint Cost = 2000;

    /// <summary>An instant potion ready within this many seconds comes first: it costs no attack.</summary>
    private const float PotionSoon = 3f;

    private const float Low = 0.5f, VeryLow = 0.35f;

    /// <param name="hp">Our HP share.</param>
    /// <param name="potionIn">Seconds until the next instant potion, infinity with none.</param>
    /// <param name="enemyHp">The HP shares of those on us, summed up.</param>
    public static bool Worth(float hp, uint mp, int onUs, float enemyHp, float potionIn)
    {
        if (onUs == 0 || mp < Cost) return false;
        if (hp < VeryLow) return true;
        return hp < Low && potionIn > PotionSoon && enemyHp >= BloodbathRule.FightOver;
    }
}
