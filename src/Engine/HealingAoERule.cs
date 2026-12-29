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

    /// <summary>
    /// Three or more on us, all witched: one at a time, so that one is dead when it wears off. On the deep floors one target takes
    /// 74 to 94% of the damage three take together; a Paladin's only about 60 to 70%, so not for them. Low on HP the area
    /// attacks heal.
    /// </summary>
    public static bool OneOfTheWitched(string job, bool deep, bool allWitched, int inReach, float hp)
        => deep && allWitched && inReach >= 3 && hp >= 0.5f && job is ("WAR" or "DRK" or "GNB");

    /// <summary>
    /// One target at a time, so that who sleeps in reach stays asleep: when waking them makes more than we take at once,
    /// or the exit is open. From three on us AoE goes on with one asleep in reach: one at a time, those would take far longer. Two or
    /// more asleep would make it a crowd.
    /// </summary>
    /// <param name="allowed">How many a tank takes at once here; 0 for one at a time.</param>
    public static bool LetSleep(int onUs, int asleep, int allowed, bool exitOpen)
        => onUs <= 2 ? asleep > 0 && (exitOpen || onUs + asleep > System.Math.Max(1, allowed)) : asleep >= 2;
}
