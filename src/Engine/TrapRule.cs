namespace AutoPalace.Engine;

/// <summary>How many possible-trap spots a walk may pass when there's no way without any.</summary>
public static class TrapRule
{
    /// <summary>
    /// Three above the deep floors with 80% HP, one past them, where a landmine is half our HP. With nothing left to do where
    /// we are, six at nearly full HP: those ways are the only ones, and one landmine is survived.
    /// Any number once another room was refused already: waiting there brings nothing, and VBM has nowhere to go either.
    /// </summary>
    public static int Bearable(bool deep, float hp, bool nothingElse, bool refusedBefore = false)
        => nothingElse && hp >= 0.9f ? refusedBefore ? int.MaxValue : 6
            : !deep && hp >= 0.8f ? 3
            : 1;

    /// <summary>
    /// The longest way round instead of one past possible traps: about seven seconds more. Few of those walks set one off, so
    /// not at any price.
    /// </summary>
    public static float LongestRound(float past) => past + 40f;

    /// <summary>The same wall again and again: we walk somewhere else ourselves. After the second time when the exit is there to go to, or a form's minute is running out.</summary>
    /// <param name="again">Times it came back, not counting the first.</param>
    public static bool SameWall(int again, bool hurry) => again >= (hurry ? 1 : 2);

    /// <summary>A monster woken is worse than a trap that may not be there.</summary>
    public static bool RoundIsBetter(int wakesRound, int wakesPast) => wakesRound <= wakesPast;
}
