namespace AutoPalace.Engine;

/// <summary>A few seconds of debuff that kill whoever moves, turns or uses an action (Passions' Heat, Pilgrim's Traverse 84-86).</summary>
public static class PyreticRule
{
    /// <summary>Seconds left on the cast when we stop: an action already under way is over by the time it lands.</summary>
    public const float StopAt = 0.8f;

    /// <summary>How long the debuff can take to show after the cast.</summary>
    public const float ToShow = 1f;

    /// <summary>Seconds left on the cast when an area we're still in calls for the invulnerability: with the debuff on, it can't be used.</summary>
    public const float LastChance = 0.3f;

    /// <summary>How long the debuff holds us after the cast, from its end to the first step.</summary>
    private const float Holds = 4f;

    /// <summary>Another cast that lands before we can move again.</summary>
    public static bool LandsMeanwhile(float otherLeft, float castLeft) => otherLeft > 0f && otherLeft < castLeft + Holds;

    /// <param name="castLeft">Seconds left on the cast, null when nothing is casting it.</param>
    /// <param name="sinceDue">Seconds since such a cast was last seen about to land, null when none was.</param>
    /// <param name="debuffed">The debuff is on us.</param>
    /// <param name="leavingArea">
    /// Walking out of another monster's area: on until the cast is over, as the debuff shows 0.6 s after it. Stopped sooner
    /// we stood in a Humbaba's Bellows, 111% of a tank's HP.
    /// </param>
    public static bool StandStill(float? castLeft, float? sinceDue, bool debuffed, bool leavingArea = false)
        => debuffed || (castLeft <= StopAt ? !leavingArea || castLeft <= 0f : sinceDue <= ToShow);
}
