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

    /// <summary>
    /// Whether a fight may still be moved on this floor. From sleepers five times: they stay where they are, and VBM can go back to them
    /// each time. A patrol comes only once each way: counted apart, or the first two of a floor leave none for the next four.
    /// </summary>
    public static bool MayPullAway(bool late, int fromSleepers, int fromPatrols, bool patrol) => !late && (patrol ? fromPatrols < 12 : fromSleepers < 5);

    /// <summary>One that a tank fights with nothing else around (the profile's <c>FoughtAlone</c>) never goes with another, packs or not.</summary>
    public static bool NeverTogether(bool tank, bool alone, int company, bool aloneAmongThem) => tank && company > 0 && (alone || aloneAmongThem);

    /// <summary>
    /// How far from the way out one asleep still counts as next to it. With one that's fought alone there, farther: it takes a second
    /// one walking up while we stand on it to have both.
    /// </summary>
    public static float ByTheWayOut(float reach, bool foughtAlone) => foughtAlone ? reach + 7f : reach;

    /// <summary>
    /// Whether a dangerous monster nearer the way out may be walked to instead of the closest: only when the closest is dangerous too,
    /// and with nobody asleep around it. One of the two is fought either way.
    /// </summary>
    public static bool DangerousInstead(bool closestDangerous, int company) => closestDangerous && company == 0;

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

    /// <summary>A weaponskill or spell went out after the last fight ended: VBM has already opened on its own target.</summary>
    /// <param name="gcdElapsed">Seconds since the last one, null when the next is ready.</param>
    public static bool ShotGone(float? gcdElapsed, double outOfCombat) => gcdElapsed is { } g && g < outOfCombat - 0.1;

    /// <summary>
    /// The game turned the shot down from this far: where to try from next, null when that's as near as it gets. Off the distance
    /// we stood at, not off the longest one: with the monster at 17 y the next try came from the same spot.
    /// </summary>
    public static float? Closer(float reach) => reach > 8f ? System.MathF.Max(5f, reach - 5f) : null;

    /// <summary>The pull from range VBM should have opened a while ago: a second for our own shot, before the pull is given up.</summary>
    public static bool OwnShot(double waited, bool casting) => !casting && waited is >= 2.5 and < 3.5;
}
