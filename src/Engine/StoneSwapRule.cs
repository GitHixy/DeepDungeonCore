namespace AutoPalace.Engine;

/// <summary>Whether a silver coffer is worth opening with all three stones held.</summary>
public static class StoneSwapRule
{
    /// <summary>From this count on the next kill opens the way out more often than not: clearing the floor saves little.</summary>
    public const int NearlyOpen = 7;

    public static bool Can(int freeSlots, bool oneToSpare, bool titleRun, bool spentHere, bool wayOutOpen, int progress)
        => freeSlots == 0 && oneToSpare && titleRun && !spentHere && !wayOutOpen && progress < NearlyOpen;
}
