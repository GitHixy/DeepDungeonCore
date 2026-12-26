namespace AutoPalace.Engine;

/// <summary>
/// Pilgrim's Traverse's Anointed, a votive candelabra's effect for a floor: a regen that fills our HP at every tick. Only
/// what lands between two ticks counts, so a tank takes more at once and waits neither for its defensives nor for potions.
/// </summary>
public static class AnointedRule
{
    /// <summary>The HP share under which even this regen isn't keeping up: nothing more is pulled.</summary>
    public const float StopUnder = 0.35f;

    /// <summary>How many a tank takes at once. Past 60 the monsters hit too hard for more than the usual largest pack.</summary>
    public static int Pack(int floor) => floor <= 60 ? 6 : 4;
}
