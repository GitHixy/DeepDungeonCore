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

    /// <summary>
    /// The tanks' burst comes back every 60 s and the shrublets every 56.5: each wave gets it later. Pressed within 8 s of
    /// their fall it killed all three in time 8 times out of 10, 12 s after it never did, and the next wave had none either.
    /// </summary>
    private const float BurstWorthUntil = 12f;

    /// <summary>The skill a tank's burst hangs on, 0 for the jobs whose damage doesn't follow one a minute long.</summary>
    public static uint BurstSkill(uint job) => job switch { 19 => 20, Warrior => 7389, 32 => 7390, 37 => 16138, _ => 0 };

    /// <summary>The burst can still kill this wave: otherwise it's kept whole for the next one.</summary>
    /// <param name="fallenFor">Seconds since this wave's adds can be hit.</param>
    /// <param name="readyIn">Seconds until the burst is ready.</param>
    public static bool BurstInTime(double fallenFor, float readyIn) => fallenFor + readyIn <= BurstWorthUntil;

    /// <summary>What a tank does about adds that enrage after a boss's cast.</summary>
    /// <param name="castLeft">Seconds left of that cast, null when it isn't being cast.</param>
    public static bool Brace(float? castLeft, int adds) => adds > 0 && castLeft is <= BraceLead;
}
