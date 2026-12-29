namespace AutoPalace.Engine;

/// <summary>Whether a coffer seen on the way to the open way out is worth the extra walk.</summary>
public static class CofferDetour
{
    /// <summary>Yalms added to the walk: about four seconds.</summary>
    public const float Most = 25f;

    /// <summary>The same in a hurry: next to the path only.</summary>
    public const float MostInAHurry = 10f;

    /// <summary>The same for a gold coffer with plenty of time, or when it may hold what the boss calls for: about eight seconds.</summary>
    public const float MostWanted = 50f;

    /// <summary>
    /// Whether gold coffers are worth going out of the way for: no Steel for the boss, and time for them. One in eight
    /// pomanders found is a Steel, and one gold coffer in forty a mimic.
    /// </summary>
    public static bool SteelWanted((int From, int To) floors, int floor, int steel, System.TimeSpan setToSpare)
        => floor >= floors.From && floor <= floors.To && steel == 0 && setToSpare >= System.TimeSpan.FromMinutes(5);

    /// <summary>
    /// A floor that takes long is no hurry while its set has minutes to spare: a room just cleared is the safest place for
    /// coffers there is. On the deep floors the way out always comes first. <paramref name="late"/>: too long on this
    /// floor, or past the budget of the floors so far, which is short of the time really left.
    /// </summary>
    public static bool Hurry(bool deep, bool late, System.TimeSpan setToSpare)
        => deep || (late && setToSpare < System.TimeSpan.FromMinutes(5));

    /// <summary>
    /// A gold coffer with the way out open, on the deep floors too: most deep sets end with ten minutes of the hour or more unused,
    /// and the walk costs a few seconds.
    /// </summary>
    public static bool HurryForGold(bool deepOrLate, System.TimeSpan setToSpare) => Hurry(false, deepOrLate, setToSpare);

    /// <summary>
    /// Minutes to spare after the floors left and the boss: most sets end with half the hour unused, and less than half of
    /// the gold coffers seen get opened. Those who reach the hard sets with more pomanders come through them more often.
    /// </summary>
    public static bool Plenty(System.TimeSpan setToSpare) => setToSpare >= System.TimeSpan.FromMinutes(10);

    /// <summary>How far off a free gold coffer in another room is still looked at, in a straight line, and the longest walk to it.</summary>
    public const float FarReach = 80f;
    public const float FarWalk = 100f;

    /// <summary>
    /// A gold coffer nobody sleeps next to while the way out is still closed: before the next monster. VBM shoots at whoever comes
    /// in range first, and a ranged fight ends rooms away: on floors 1-30 of the Palace they left 0.56 a floor shut, tanks 0.26.
    /// </summary>
    /// <param name="met">See <see cref="Reach"/>.</param>
    public static bool Cleared(bool tank, bool passageOpen, bool hurry, float distance, bool met)
        => !passageOpen && !hurry && distance < (tank ? TankReach : Reach(met));

    /// <summary>A tank fights where it stands: only what's close to there, before the next pack halts VBM and its walk to them.</summary>
    public const float TankReach = 30f;

    /// <summary>
    /// Too long on this floor to go back for a coffer: it depends on how long, and on what the set has left. A quarter of the
    /// minutes to spare, three at most. A set that is late itself is always too late.
    /// </summary>
    /// <param name="over">Time on this floor past its limit, zero or less when it isn't.</param>
    public static bool TooLate(bool setLate, System.TimeSpan over, System.TimeSpan setToSpare)
        => setLate || (over > System.TimeSpan.Zero && (over > setToSpare / 4 || over > System.TimeSpan.FromMinutes(3)));

    /// <summary>
    /// How far off a coffer is fetched, in a straight line. Half the ranged fights end more than 35 y from where they began: one we
    /// had in plain sight (<paramref name="met"/>) is gone back for from farther, by a way that wakes nobody.
    /// </summary>
    public static float Reach(bool met) => met ? FarReach : SilverRule.Reach;

    /// <summary>
    /// A gold coffer in a room we never went into, once the way out is open: a quarter of them are left there. Only with
    /// minutes to spare and our HP up. On every floor: the deepest leave 1 to 1.7 of them shut, and walking about with the way
    /// out open costs a death in 36 minutes at most.
    /// </summary>
    /// <param name="deep">On the deep floors our HP must be nearly full.</param>
    public static bool Far(bool deep, System.TimeSpan setToSpare, float distance, float hp)
        => Plenty(setToSpare) && distance < FarReach && hp >= (deep ? 0.9f : 0.8f);

    /// <summary>
    /// A gold coffer with one or two asleep next to it, once the way out is open: they're pulled out one by one first. A
    /// damage dealer's fight against one with company near costs a death in 900 to 3,300 in the Palace, in 400 on the easier floors of
    /// Heaven-on-High and Pilgrim's Traverse, but in 50 to 140 in Eureka Orthos.
    /// </summary>
    /// <param name="upTo">The last floor for it, 0 for nowhere.</param>
    public static bool GuardsWorth(int guards, int floor, int upTo, System.TimeSpan setToSpare, float hp)
        => guards is 1 or 2 && floor <= upTo && Plenty(setToSpare) && hp >= 0.7f;

    /// <summary>The way there once planned: through the doors it can be far longer, and a coffer isn't worth waking anyone.</summary>
    public static bool FarWayWorth(float walk, int woken) => walk <= FarWalk && woken == 0;

    /// <summary>VBM's coffers are switched off for one to leave (its guards, a silver one with a full aetherpool), or since we got stuck: the free ones nearby are ours, unless we're short of time.</summary>
    public static bool OursToOpen(bool offForOne, bool offSinceStuck, bool hurry) => (offForOne || offSinceStuck) && !hurry;

    /// <summary>A coffer one of three was used for, and not opened again yet: worth the way back while it's close and not long ago.</summary>
    public static bool Owed(int held, double secondsSince, float distance)
        => held < 3 && secondsSince < 120 && distance < 30f;

    /// <summary>
    /// The walk through the coffer against the straight one. With the way out not in sight yet: there and back.
    /// </summary>
    public static bool Worth(float toCoffer, float? cofferToExit, float? toExit, bool hurry, bool wanted = false)
    {
        var extra = cofferToExit is { } rest && toExit is { } straight ? toCoffer + rest - straight : toCoffer * 2;
        return extra <= (wanted ? MostWanted : hurry ? MostInAHurry : Most);
    }
}
