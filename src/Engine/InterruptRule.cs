namespace AutoPalace.Engine;

/// <summary>When a tank walks up to a blast's caster to interrupt it, instead of running for cover.</summary>
public static class InterruptRule
{
    /// <summary>The invulnerability goes up this many seconds before the end: past that it's too late for a step.</summary>
    private const float LeftForTheRest = 2f;

    /// <summary>Asking for the interrupt, once there.</summary>
    private const float ToAsk = 0.4f;

    /// <param name="worthIt">The cast hurts or takes our actions away.</param>
    /// <param name="keptForThis">The interrupt is kept for casts like this one: with two such monsters, each one's cast
    /// would otherwise wait for the other's.</param>
    /// <param name="keptForAnother">Another monster in the fight has a cast it's kept for.</param>
    /// <param name="orWeDie">A monster in the fight has one that nothing else stops: whatever this cast does, it waits.</param>
    public static bool MaySpend(bool worthIt, bool keptForThis, bool keptForAnother, bool orWeDie = false) => keptForThis || (!orWeDie && (worthIt || !keptForAnother));

    /// <summary>The interrupt is back in time for this cast: we stay in reach for it instead of running.</summary>
    public static bool BackInTime(float readyIn, float castLeft) => readyIn < castLeft - LeftForTheRest;

    /// <summary>
    /// A stun waits for an enrage that comes at low HP (the Traverse Queen's Final Sting follows us and can't be dodged):
    /// it takes 25 s to be ready again, and a monster loses a quarter of its HP in about that.
    /// </summary>
    public static bool StunWaits(float hp, float enrageAt) => enrageAt > 0 && hp <= enrageAt + 0.25f;

    /// <summary>
    /// First to be killed: at or under the HP its enrage comes at, and from as early as the stun is kept for one that can't
    /// be escaped, to have it dead before the cast ends.
    /// </summary>
    public static bool KillFirst(float hp, float enrageAt, bool inescapable)
        => inescapable ? StunWaits(hp, enrageAt) : enrageAt > 0 && hp <= enrageAt;

    /// <param name="gap">Yalms to its reach, 0 or less once in it.</param>
    /// <param name="left">Seconds until the cast lands.</param>
    public static bool WorthAStep(float gap, float left, float runSpeed)
        => gap <= 6f && System.Math.Max(gap, 0f) / runSpeed + ToAsk <= left - LeftForTheRest;
}
