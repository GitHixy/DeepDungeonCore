namespace AutoPalace.Engine;

/// <summary>
/// The short shield some DPS jobs have for themselves. They cost nothing and stop plain attacks, which do most of the
/// damage down here, but VBM keeps them for casts it sees coming or leaves them to the player. How much of all the damage
/// each would take was simulated on the recorded fights.
/// </summary>
/// <param name="Action">The skill, by its first name when a level changes it.</param>
/// <param name="Lasts">Seconds: it isn't pressed again while it may still be up.</param>
/// <param name="Reach">How far past its hitbox a monster on us may be, in yalms.</param>
/// <param name="UnderHp">Our HP share it's pressed under: a long recast is kept for a fight that has begun to hurt.</param>
public readonly record struct ShieldRule(uint Action, string Name, float Lasts, float Reach, float UnderHp)
{
    private const float Always = 2f;

    /// <summary>By job; null for one with no such skill, or whose worth nothing recorded tells.</summary>
    public static ShieldRule? For(uint job) => job switch
    {
        39 => new(24404, "Arcane Crest", 5f, 6f, Always),    // Reaper, 30 s recast: 16%
        27 => new(25799, "Radiant Aegis", 30f, 30f, Always), // Summoner, 60 s, only with Carbuncle out: up to 28%
        34 => new(7498, "Third Eye", 4f, 6f, Always),        // Samurai, 15 s: 2%, and Kenki for each hit
        42 => new(34685, "Tempera Coat", 10f, 6f, 0.9f),     // Pictomancer, 120 s: 8%
        7 or 25 => new(157, "Manaward", 20f, 6f, 0.8f),       // Black Mage, 120 s: up to 30% of max HP; never used in the recordings
        _ => null,
    };

    /// <param name="inReach">How many of the monsters on us are close enough.</param>
    /// <param name="enemyHp">The HP shares of everything on us, summed up.</param>
    public bool Worth(float hp, int inReach, float enemyHp) => hp < UnderHp && inReach > 0 && enemyHp >= BloodbathRule.FightOver;
}
