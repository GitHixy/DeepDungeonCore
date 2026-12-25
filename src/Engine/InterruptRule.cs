namespace AutoPalace.Engine;

/// <summary>When a tank walks up to a blast's caster to interrupt it, instead of running for cover.</summary>
public static class InterruptRule
{
    /// <summary>The invulnerability goes up this many seconds before the end: past that it's too late for a step.</summary>
    private const float LeftForTheRest = 2f;

    /// <summary>Asking for the interrupt, once there.</summary>
    private const float ToAsk = 0.4f;

    /// <param name="gap">Yalms to its reach, 0 or less once in it.</param>
    /// <param name="left">Seconds until the cast lands.</param>
    public static bool WorthAStep(float gap, float left, float runSpeed)
        => gap <= 6f && System.Math.Max(gap, 0f) / runSpeed + ToAsk <= left - LeftForTheRest;
}
