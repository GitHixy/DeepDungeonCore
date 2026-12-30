using System;

namespace AutoPalace.Engine;

/// <summary>From what HP to rest between fights, and up to where, by role and how hard the floor hits.</summary>
public static class RecoveryRule
{
    /// <summary>
    /// The HP share a rest starts under. Tanks and healers heal themselves through the next pull, so a little lower. On
    /// deep floors and careful ones two hits can take close to 40% each.
    /// </summary>
    public static float StartUnder(string role, bool deep, bool careful)
        => role is "Tank" or "Healer" ? (deep || careful ? 0.75f : 0.6f)
            : deep ? 0.85f
            : careful ? (role == "Melee" ? MeleeReady : 0.85f)
            : 0.7f;

    /// <summary>
    /// The HP share a rest goes on to: a quarter more than where it starts, or the next pull begins at that HP. A melee
    /// job above the deep floors gets going at 80%: most of its resting was past that, and it heals as it hits.
    /// </summary>
    public static float RestTo(string role, bool deep, bool careful)
        => role == "Melee" && !deep ? MeleeReady : Math.Min(StartUnder(role, deep, careful) + 0.25f, 0.95f);

    /// <summary>
    /// With no potions allowed, whether to start each fight close to full HP. Tanks and healers have enough of their own for
    /// the first fifty floors.
    /// </summary>
    public static bool FullWithoutItems(string role, int floor) => floor > 50 || role is not ("Tank" or "Healer");

    /// <summary>
    /// Whether a tank with neither big defensive ready rests until one is: only for the last few seconds of its cooldown. Over
    /// 11,000 tank fights those begun without one went as low as the others, and waiting took 45 s of every floor on 61-70.
    /// </summary>
    /// <param name="readyIn">Seconds until the first of the two is back, 0 when one is.</param>
    public static bool WaitForDefensive(float readyIn) => readyIn is > 0f and <= 15f;

    /// <summary>
    /// Whether to wait out the Weakness a revival leaves before anything else is woken. Of 87 fights begun within 15 s of a
    /// revival 34 ended in another knock-out, none of the 13 begun later.
    /// </summary>
    /// <param name="guarded">Someone sleeps on the way to the open exit.</param>
    public static bool WaitOutWeakness(bool weak, bool boss, bool wayOutOpen, bool guarded, bool late) => weak && !boss && !late && (!wayOutOpen || guarded);

    /// <summary>
    /// Whether a rest needs a regen potion at once: poison or bleeding goes on after the fight, and stacked it takes more
    /// than resting gives back.
    /// </summary>
    public static bool DrinkAgainstDamageOverTime(float hp, bool damageOverTime) => damageOverTime && hp < 0.5f;

    /// <summary>The HP to step on an exit with that may be a fake: a Landmine under it takes 80%.</summary>
    public static float BeforeUnsureExit(bool waiting) => waiting ? 0.95f : 0.9f;

    /// <summary>Whether a monster is too near to rest here. A few yalms more than it notices: it may turn or take a step.</summary>
    /// <param name="far">From its hitbox.</param>
    public static bool TooNearToRest(float far, float notices, bool inSight) => inSight && far < notices + 5f;

    /// <summary>Whether a spot is quiet as far as one monster goes: farther still in the open, or we would move again at once.</summary>
    public static bool QuietToRest(float far, float notices, bool inSight) => far >= notices + (inSight ? 8f : 0f);

    private const float MeleeReady = 0.8f;
}
