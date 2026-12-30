namespace AutoPalace.Engine;

/// <summary>
/// Triple and Quadruple Blow (Invoked Humbaba, Pilgrim's Traverse 86-89): the blows, then every time Bellows, a cone in front of it cast
/// in 1.2 s that kills. Next to it, behind is a step away; from 8 y there's no time, and it hit ranged jobs 4 times out of 6.
/// </summary>
public static class BlowsRule
{
    private static readonly uint[] Blows = [43325, 43326];

    private const uint Bellows = 44293;

    /// <summary>
    /// How wide Bellows is, in degrees: the game's data draws no marker for it, so nothing here saw it coming. It hit up to 36
    /// degrees off its middle and nobody standing at 60 or more. Null for any other cast.
    /// </summary>
    public static int? Fan(uint action) => action == Bellows ? 120 : null;

    /// <summary>From one blow's cast to the next, or to Bellows.</summary>
    private const float Between = 3f;

    public static bool IsBlow(uint action) => System.Array.IndexOf(Blows, action) >= 0;

    /// <summary>Whether to stand next to it now.</summary>
    /// <param name="casting">What it's casting, 0 for nothing.</param>
    /// <param name="sinceBlow">Seconds since a blow was last seen being cast.</param>
    public static bool ComeIn(bool melee, uint casting, float sinceBlow)
        => !melee && (IsBlow(casting) || (casting == 0 && sinceBlow < Between));
}
