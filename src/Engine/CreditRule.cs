namespace AutoPalace.Engine;

/// <summary>
/// Some monsters blow up as they die: dead already, their HP reaches zero, and the kill counts, 1 to 3 seconds later. One that
/// may open the way out is waited for, or the next fight starts for nothing.
/// </summary>
public static class CreditRule
{
    /// <summary>The longest wait seen is 3.4 s.</summary>
    public const double Longest = 3.5;

    /// <summary>From here on one kill opens it often enough (13% at 5, 36% at 6, 60% at 7): under it, 37 times in 4,111.</summary>
    public const int NearEnough = 5;

    /// <summary>Not with another monster in the fight, nor when this kill can't be the last one the way out needs.</summary>
    public static bool Wait(double sinceDeath, int othersInFight, bool wayOutOpen, int kills, int fewestKills, int progress)
        => !wayOutOpen && othersInFight == 0 && sinceDeath <= Longest && kills + 1 >= fewestKills && progress >= NearEnough;
}
