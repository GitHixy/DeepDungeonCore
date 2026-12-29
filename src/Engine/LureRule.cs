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

    /// <summary>How far from the others' reach to pull from, and the least when there's no such spot. They notice from 10 y or so.</summary>
    public const float WideSpot = 3.5f, TightSpot = 0.5f;

    /// <summary>
    /// Another of the group after one that couldn't be pulled out: with three or more around it, and three tries in all. Of 19
    /// times one was given up in such a crowd, others woke in 11.
    /// </summary>
    public static bool TryAnother(int around, int failed) => around >= 3 && failed < 2;

    /// <summary>
    /// The one that walks before those asleep: started on a sleeper, two of three that join are the patrol. On 20,000 recorded
    /// pulls with as many others near, fewer end with two or more on us (melee 8% and 16%, ranged 6% and 8%); tanks no difference.
    /// </summary>
    public static bool PatrolFirst(bool tank, float toPicked, float toPatrol, float apart) => !tank && apart < 25f && toPatrol < toPicked + 10f;

    /// <summary>The pull from range VBM should have opened a while ago: a second for our own shot, before the pull is given up.</summary>
    public static bool OwnShot(double waited, bool casting) => !casting && waited is >= 2.5 and < 3.5;
}
