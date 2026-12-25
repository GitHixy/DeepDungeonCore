namespace AutoPalace.Engine;

/// <summary>
/// Silver coffers raise the aetherpool, and some blow up for 70% of max HP. Where a dungeon goes out of its way for them
/// (<see cref="Dungeons.IDungeonProfile.SilverHunt"/>), only close to full HP and with time on the clock.
/// </summary>
public static class SilverRule
{
    /// <summary>How far one is worth walking for, in yalms.</summary>
    public const float Reach = 45f;

    /// <summary>One this close is worth resting for, when HP is all that's missing.</summary>
    public const float RestFor = 25f;

    /// <summary>Nothing left to gain: the aetherpool full, and no stones in there or no room for one.</summary>
    public static bool Useless(int arm, int armor, bool holdsStones, int freeStoneSlots)
        => arm >= 99 && armor >= 99 && (!holdsStones || freeStoneSlots == 0);

    /// <summary>The HP share under which none is opened, by us or by VBM.</summary>
    public static float OpenFrom(bool hunting) => hunting ? 0.95f : 0.85f;

    public static bool WorthTheWalk(bool hunting, float distance, float hp, bool late)
        => hunting && !late && distance < Reach && hp >= OpenFrom(true);
}
