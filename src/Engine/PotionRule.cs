using System;

namespace AutoPalace.Engine;

/// <summary>The dungeon's own potion: a 30 s regen, the same strength however often it's drunk.</summary>
public static class PotionRule
{
    /// <summary>Seconds left on a running regen under which another goes in.</summary>
    public const float TopUpUnder = 3f;

    /// <summary>
    /// What a set takes on the floors where they're drunk freely. A Warrior drank 25 in three and a half floors of
    /// Heaven-on-High from 71, ran out on 74 and died there.
    /// </summary>
    public const int HardSet = 80;

    /// <summary>The potions to have before a set. Only where they're bought, and never less than the player's own setting.</summary>
    public static int WantedBefore(int nextFloor, bool drop, int freelyFrom, int setting)
        => !drop && nextFloor >= freelyFrom ? Math.Max(setting, HardSet) : setting;
}
