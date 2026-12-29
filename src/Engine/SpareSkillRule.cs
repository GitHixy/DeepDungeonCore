using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>
/// Heals and defensives that cost nothing and that VBM leaves to the player: on the recorded fights they were ready and
/// unused in most of those that went under half HP. Bloodbath, the shields of the DPS jobs, the ranged jobs' kit and the
/// tanks' main defensives have rules of their own.
/// </summary>
/// <param name="Action">The skill.</param>
/// <param name="UnderHp">Our HP share it's pressed under.</param>
/// <param name="Heals">It gives HP back at once: worth it however little fight is left.</param>
/// <param name="OnPacks">Pressed with two or more on us too, whatever our HP.</param>
/// <param name="NotWith">Statuses it would use up or overlap with.</param>
public sealed record SpareSkill(uint Action, string Name, float UnderHp, bool Heals = false, bool OnPacks = false, params uint[] NotWith)
{
    /// <param name="onUs">How many monsters on us are close enough to hit.</param>
    /// <param name="enemyHp">The HP shares of everything on us, summed up.</param>
    public bool Worth(float hp, int onUs, float enemyHp)
        => Heals ? hp < UnderHp : onUs > 0 && enemyHp >= BloodbathRule.FightOver && (hp < UnderHp || (OnPacks && onUs >= 2));
}

public static class SpareSkillRule
{
    private const uint ThrillUp = 87, VengeanceUp = 89, DamnationUp = 3832, RawIntuitionUp = 735, BloodwhettingUp = 2678;
    private const uint SheltronUp = 1856, HolySheltronUp = 2674;

    private static readonly SpareSkill[] Warrior =
    [
        new(3552, "Equilibrium", 0.55f, Heals: true),
        // It ends Thrill of Battle, Damnation and Bloodwhetting for next to nothing in return.
        new(7388, "Shake It Off", 0.65f, NotWith: [ThrillUp, VengeanceUp, DamnationUp, RawIntuitionUp, BloodwhettingUp]),
    ];
    private static readonly SpareSkill[] Paladin =
    [
        new(3540, "Divine Veil", 0.7f),
        // Sheltron blocks everything already.
        new(22, "Bulwark", 0.8f, OnPacks: true, NotWith: [SheltronUp, HolySheltronUp]),
    ];
    private static readonly SpareSkill[] DarkKnight = [new(16471, "Dark Missionary", 0.8f, OnPacks: true)];
    private static readonly SpareSkill[] Gunbreaker = [new(16160, "Heart of Light", 0.8f, OnPacks: true)];
    private static readonly SpareSkill[] Melee = [new(7541, "Second Wind", 0.5f, Heals: true)];

    /// <summary>By job, the first one worth pressing goes.</summary>
    public static IReadOnlyList<SpareSkill> For(uint job) => job switch
    {
        3 or 21 => Warrior,
        1 or 19 => Paladin,
        32 => DarkKnight,
        37 => Gunbreaker,
        2 or 4 or 20 or 22 or 29 or 30 or 34 or 39 or 41 => Melee,
        _ => [],
    };
}
