using System;

namespace AutoPalace.Engine;

/// <summary>
/// Pilgrim's Traverse's votive candelabras: a quarter of a minute's walk for an effect on the whole next floor. Only the
/// set's own hour turns one down, neither a floor that takes long nor a deep one.
/// </summary>
public static class VotiveRule
{
    /// <summary>What a floor and the boss take at the least, on a tank from 61 to 70 (219 to 360 s, 446 s).</summary>
    private const int AFloor = 220, ABoss = 480;

    /// <summary>Yalms farther a monster asleep next to one may be, among those to kill first.</summary>
    public const float GuardWorth = 30f;

    /// <summary>
    /// One with monsters to pull out first, the way out open: one in ten was never within 45 y of our way. A free one is fetched from
    /// <see cref="CofferDetour.FarReach"/> then.
    /// </summary>
    public const float GuardedReach = 60f;

    /// <param name="setTime">Since the set began.</param>
    /// <param name="floorsAfter">Floors between this one and the boss's.</param>
    public static bool Late(TimeSpan setTime, int floorsAfter)
        => TimeSpan.FromMinutes(59) - setTime < TimeSpan.FromSeconds(floorsAfter * AFloor + ABoss);

    /// <summary>
    /// One with monsters asleep next to it, once the way out is open: they're pulled out first. 28 of 198 were left for them. A
    /// good effect, nine in ten, makes the next floor 20 to 40 s shorter, about what a fight takes. From 71 a fight costs a
    /// death in about a hundred: only for a single guard there, with our HP nearly full.
    /// </summary>
    public static bool GuardsWorth(int guards, int floor, float hp)
        => floor >= 71 ? guards == 1 && hp >= 0.9f : guards is 1 or 2 && hp >= 0.7f;

    /// <summary>
    /// A form opens no coffers, and with the way out open it has done its work: it goes for a coffer worth opening close by.
    /// </summary>
    public static bool FormDone(bool passageOpen, bool inCombat, bool late, bool cofferNear)
        => passageOpen && !inCombat && !late && cofferNear;

    /// <summary>
    /// VBM goes to light any candelabra it sees, transformed too: a form can't, and it would stay there trying. The next
    /// monster is walked to instead.
    /// </summary>
    public static bool DrawsTheForm(bool form, bool votiveInSight, bool passageOpen, bool inCombat)
        => form && votiveInSight && !passageOpen && !inCombat;

    /// <summary>Yalms from a monster's edge at which a form can already hit it.</summary>
    public const float FormReach = 13f;

    /// <summary>Someone's lighting it: a step more would interrupt that.</summary>
    public static bool Lighting(bool votive, bool busy, float distance) => votive && busy && distance < LightFrom;

    /// <summary>Yalms from which one can already be lit, with some to spare.</summary>
    private const float LightFrom = 7f;
}
