namespace AutoPalace.Engine;

/// <summary>Choices of a boss fight that need no game to check.</summary>
public static class BossRule
{
    /// <summary>The defensives go up this long before the adds' enrage: they last fifteen seconds or more.</summary>
    public const float BraceLead = 1.5f;

    /// <summary>The deepest floor where hitting the boss until the last moment is worth being caught once.</summary>
    private const int LastGreedyFloor = 50;

    /// <summary>
    /// Melee and tanks stay in reach of the boss until they have to leave an attack's area, instead of walking out as soon
    /// as it's announced. Not where one area kills.
    /// </summary>
    public static bool StaysInReach(int floor, int areasKillFrom, string role)
        => role is "Tank" or "Melee" && floor <= LastGreedyFloor && floor < areasKillFrom;

    /// <summary>What a tank does about adds that enrage after a boss's cast.</summary>
    /// <param name="castLeft">Seconds left of that cast, null when it isn't being cast.</param>
    public static bool Brace(float? castLeft, int adds) => adds > 0 && castLeft is <= BraceLead;
}
