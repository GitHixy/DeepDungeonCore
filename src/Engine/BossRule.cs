namespace AutoPalace.Engine;

/// <summary>Choices of a boss fight that need no game to check.</summary>
public static class BossRule
{
    /// <summary>The defensives go up this long before the adds' enrage: they last fifteen seconds or more.</summary>
    public const float BraceLead = 1.5f;

    /// <summary>
    /// Melee and tanks stay in reach of the boss until they have to leave an attack's area, instead of walking out as soon
    /// as it's announced. Only in a race against adds that enrage: VBM then holds on to the boss even across ground that
    /// kills whoever stands on it too long.
    /// </summary>
    public static bool StaysInReach(bool addsEnrage, string role) => addsEnrage && role is "Tank" or "Melee";

    public const uint Warrior = 21;

    /// <summary>Jobs whose burst is kept for a boss's adds that have to die in time.</summary>
    public static bool KeepsBurstForAdds(uint job) => job == Warrior || BurstTracks.For(job).Count > 0;

    /// <summary>What a tank does about adds that enrage after a boss's cast.</summary>
    /// <param name="castLeft">Seconds left of that cast, null when it isn't being cast.</param>
    public static bool Brace(float? castLeft, int adds) => adds > 0 && castLeft is <= BraceLead;
}
