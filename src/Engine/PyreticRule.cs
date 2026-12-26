namespace AutoPalace.Engine;

/// <summary>A few seconds of debuff that kill whoever moves, turns or uses an action (Passions' Heat, Pilgrim's Traverse 84-86).</summary>
public static class PyreticRule
{
    /// <summary>Seconds left on the cast when we stop: an action already under way is over by the time it lands.</summary>
    public const float StopAt = 0.8f;

    /// <summary>How long the debuff can take to show after the cast.</summary>
    public const float ToShow = 1f;

    /// <param name="castLeft">Seconds left on the cast, null when nothing is casting it.</param>
    /// <param name="sinceHeld">Seconds since such a cast last had us standing still, null when none did.</param>
    /// <param name="debuffed">The debuff is on us.</param>
    public static bool StandStill(float? castLeft, float? sinceHeld, bool debuffed)
        => debuffed || castLeft <= StopAt || sinceHeld <= ToShow;
}
