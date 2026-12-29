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

    /// <summary>Whether silver off the way is fetched here: for the aetherpool, or for a stone the climb will need higher up.</summary>
    public static bool Hunting(int floor, (int From, int To) aetherpool, (int From, int To) stones, bool climbing, int freeStoneSlots)
        => (floor >= aetherpool.From && floor <= aetherpool.To)
           || (climbing && freeStoneSlots > 0 && floor >= stones.From && floor <= stones.To);

    /// <summary>The HP share under which none is opened, by us or by VBM.</summary>
    public static float OpenFrom(bool hunting) => hunting ? 0.95f : 0.85f;

    /// <summary>
    /// Late, one this close is still opened on the deep floors where a stone is worth more than the seconds. Never without room for it.
    /// </summary>
    public const float LateReach = 10f;

    /// <param name="from">The first floor for it, 0 for nowhere (<see cref="Dungeons.IDungeonProfile.LateSilverFrom"/>).</param>
    public static bool WorthItLate(int floor, int from, int freeStoneSlots, float distance, float hp)
        => from > 0 && floor >= from && freeStoneSlots > 0 && distance <= LateReach && hp >= OpenFrom(true);

    public static bool WorthTheWalk(bool hunting, float distance, float hp, bool late, bool met = false)
        => hunting && !late && distance < CofferDetour.Reach(met) && hp >= OpenFrom(true);
}
