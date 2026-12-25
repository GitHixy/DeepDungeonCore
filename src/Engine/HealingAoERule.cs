namespace AutoPalace.Engine;

/// <summary>
/// Raw Intuition and Bloodwhetting heal for every enemy a weaponskill hits: from two in reach the Warrior's AoE heals
/// twice as much as single target. VBM's own rotation, made for damage, waits for three.
/// </summary>
public static class HealingAoERule
{
    /// <summary>The Warrior's AoE: a circle of this radius around us, to the edge of the monster.</summary>
    public const float Radius = 5f;

    public static bool Wanted(bool healing, int inReach) => healing && inReach >= 2;
}
