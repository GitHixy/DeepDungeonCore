using System;

namespace AutoPalace.Engine;

/// <summary>The dungeon's own potion: a 30 s regen, the same strength however often it's drunk.</summary>
public static class PotionRule
{
    /// <summary>Seconds left on a running regen under which another goes in.</summary>
    public const float TopUpUnder = 3f;

    /// <summary>One purchase, in every dungeon: with fewer than this between two sets, it's off to the vendor.</summary>
    public const int Stack = 20;

    /// <summary>
    /// What a set can take on the deep floors. A Warrior drank 25 in three and a half floors of
    /// Heaven-on-High from 71, ran out on 74 and died there.
    /// </summary>
    public const int HardSet = 80;

    /// <summary>What a floor and the set's boss take at least on the deep floors, drinking only once a fight has hurt.</summary>
    private const int AFloor = 2, ABoss = 6;

    /// <summary>Whether what's in the bag lasts to the end of the set.</summary>
    /// <param name="floorsLeft">Before the boss, this one included; 0 on the boss's.</param>
    public static bool Enough(int have, int floorsLeft) => have >= AFloor * floorsLeft + ABoss;

    /// <summary>
    /// The HP an optional one goes in under on the deep floors where they're only bought: halfway between a dungeon that
    /// drops them and the floors before, or as on those when too few are left. Never one after the other at full HP.
    /// </summary>
    public static float Line(float free, float scarce, int have, int floorsLeft) => Enough(have, floorsLeft) ? (free + scarce) / 2 : scarce;

    /// <summary>Fewer than this and more are bought: a stack, or the player's own setting when it's higher.</summary>
    public static int BuyUnder(int setting) => Math.Max(setting, Stack);

    /// <summary>
    /// Whether to go to the vendor. On a trip made for potions they're bought up to the target: a sack opened on the way that
    /// holds one or two would otherwise send us back in with 30 of the 60 wanted.
    /// </summary>
    public static bool Buys(int have, int under, int upTo, bool cameForThem) => have < (cameForThem ? upTo : under);

    /// <summary>What to buy up to: more before the sets that drink them all, where they're only bought.</summary>
    public static int BuyUpTo(int nextFloor, bool drop, int freelyFrom, int setting)
        => !drop && nextFloor >= freelyFrom ? Math.Max(setting, HardSet) : setting;
}
