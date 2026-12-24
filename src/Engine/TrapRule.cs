namespace AutoPalace.Engine;

/// <summary>How many possible-trap spots a walk may pass when there's no way without any.</summary>
public static class TrapRule
{
    /// <summary>
    /// Three above the deep floors with 80% HP, one past them, where a landmine is half our HP. With nothing left to do where
    /// we are, six at nearly full HP: those ways are the only ones, and one landmine is survived.
    /// </summary>
    public static int Bearable(bool deep, float hp, bool nothingElse)
        => nothingElse && hp >= 0.9f ? 6
            : !deep && hp >= 0.8f ? 3
            : 1;
}
