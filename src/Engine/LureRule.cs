namespace AutoPalace.Engine;

/// <summary>How many monsters asleep next to one make it worth pulling out on its own.</summary>
public static class LureRule
{
    /// <summary>
    /// Two, or one where a fight against a pair is too much. From 1,550 recorded floors of jobs other than tanks, by the most
    /// monsters on them at once: Eureka Orthos 1 death in 107 floors with one, 7 in 86 with two; the Palace past 100 none in
    /// 105 and 3 in 52, and up to 100 hardly any difference. Without items: none in 26, 3 in 15 with two or more.
    /// Where HP doesn't come back by itself a fight against a pair goes under 30% HP nine times as often as one against one.
    /// </summary>
    public static int Company(bool noItems, bool noRegen, bool tank, bool late, int floor, int pairsApartFrom)
        => noItems || (!tank && !late && (noRegen || floor >= pairsApartFrom)) ? 1 : 2;
}
