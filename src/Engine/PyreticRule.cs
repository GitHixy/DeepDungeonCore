namespace AutoPalace.Engine;

/// <summary>A few seconds of debuff that kill whoever moves, turns or uses an action (Passions' Heat, Pilgrim's Traverse 84-86).</summary>
public static class PyreticRule
{
    /// <summary>
    /// Seconds left on the cast when we stop. One queued before still goes off half a second later, and an action in the last
    /// 1.2 s before it lands killed as it landed 7 times out of 24; earlier than that only a step did.
    /// </summary>
    public const float StopAt = 2f;

    /// <summary>The same while walking out of another area: a step as it lands kills like an action does.</summary>
    public const float OutBy = 0.4f;

    /// <summary>How long the debuff can take to show after the cast.</summary>
    public const float ToShow = 1f;

    /// <summary>Seconds left on the cast when an area we're still in calls for the invulnerability: with the debuff on, it can't be used.</summary>
    public const float LastChance = 0.3f;

    /// <summary>
    /// Seconds left on the cast from which a way out other than standing still is used, and those left when the invulnerability is:
    /// after a stone had its chance, and before <see cref="StopAt"/>.
    /// </summary>
    private const float WayOutFrom = 4f, InvulnFrom = 2.6f;

    /// <summary>
    /// It will hold us in the open, not behind a wall and with no stun to end it: one time in ten that was the end, from full HP,
    /// mostly by another monster's attack.
    /// </summary>
    public static bool InTheOpen(float? castLeft, bool hiding, bool stunReady) => castLeft is > StopAt and <= WayOutFrom && !hiding && !stunReady;

    /// <summary>The tanks' invulnerability before it lands, with more than its caster on us.</summary>
    public static bool WorthInvuln(bool inTheOpen, float castLeft, int onUs) => inTheOpen && castLeft <= InvulnFrom && onUs >= 2;

    /// <summary>How long the debuff holds us after the cast, from its end to the first step.</summary>
    private const float Holds = 4f;

    /// <summary>Another cast that lands before we can move again.</summary>
    public static bool LandsMeanwhile(float otherLeft, float castLeft) => otherLeft > 0f && otherLeft < castLeft + Holds;

    /// <summary>How long a ready stun is waited for before going behind a wall instead.</summary>
    private const float StunWithin = 1.5f;

    /// <summary>
    /// Behind a wall it does nothing at all, in the open it hits and holds us for five seconds or more. Not when the stun is about
    /// to end the cast, nor for a caster about to die.
    /// </summary>
    public static bool WorthHiding(float casterHp, bool stunReady, float castFor) => casterHp > 0.1f && !(stunReady && castFor < StunWithin);

    /// <summary>The longest walk behind a wall: there half a second before the last moment to stop.</summary>
    public static float WalkBehindWall(float castLeft, float speed) => System.Math.Max(0f, castLeft - OutBy - 0.5f) * speed;

    /// <param name="castLeft">Seconds left on the cast, null when nothing is casting it.</param>
    /// <param name="sinceDue">Seconds since such a cast was last seen about to land, null when none was.</param>
    /// <param name="debuffed">The debuff is on us.</param>
    /// <param name="leavingArea">
    /// Walking out of another monster's area: on until <see cref="OutBy"/>. Stopped sooner we stood in a Humbaba's Bellows,
    /// 111% of a tank's HP.
    /// </param>
    public static bool StandStill(float? castLeft, float? sinceDue, bool debuffed, bool leavingArea = false)
        => debuffed || (castLeft <= StopAt ? !leavingArea || castLeft <= OutBy : sinceDue <= ToShow);
}
