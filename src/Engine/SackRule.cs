using System;

namespace AutoPalace.Engine;

/// <summary>When the appraiser is done with the hoard's sacks.</summary>
public static class SackRule
{
    /// <summary>What the last sack gave shows up within a second or so: past this no window is coming.</summary>
    private static readonly TimeSpan LastResult = TimeSpan.FromSeconds(3);

    /// <param name="atStart">Sacks held when we walked up, zero or less when we never did.</param>
    /// <param name="emptyList">For how long the only window has been the list, with no sack left for it.</param>
    public static bool Finished(int held, int atStart, bool windowOpen, TimeSpan emptyList)
        => held == 0 && (!windowOpen || atStart <= 0 || emptyList > LastResult);
}
