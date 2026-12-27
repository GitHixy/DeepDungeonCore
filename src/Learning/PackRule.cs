namespace AutoPalace.Learning;

/// <summary>How many monsters a tank takes at once, by how its packs went in this set.</summary>
public static class PackRule
{
    /// <summary>Packed floors a set needs before its own figures stand on their own.</summary>
    private const double Enough = 5;

    /// <summary>The next set hits harder: until it has shown what it does, no more at once than the set before it takes.</summary>
    public static int AfterSetBefore(int pull, double floors, int setBefore) => floors < Enough ? System.Math.Min(pull, setBefore) : pull;

    /// <summary>
    /// Where one monster alone already takes half our HP between two heals (Heaven-on-High and Pilgrim's Traverse from 61,
    /// plain attacks twice the floor before's): never the full size, however well it went so far.
    /// </summary>
    public static int WhereOneIsHard(int pull, bool hard) => hard ? System.Math.Min(pull, 2) : pull;

    /// <summary>
    /// One at a time, however well packs went: this deep each monster takes as long in a pack as alone, others join on
    /// their own, and tanks die with four or more on them. Anointed's regen still holds a pack.
    /// </summary>
    public static bool Alone(int floor, int from, bool anointed) => floor >= from && !anointed;

    /// <summary>
    /// By the share of floors died on, not the number: two deaths over dozens of floors are no worse than one at a time
    /// does, and a count only ever grows.
    /// </summary>
    /// <param name="othersRate">On the deep floors, the share the other players' packs were lost on (0 above them): our own
    /// clean floors there don't make it any safer.</param>
    public static int Pull(double floors, double deaths, double avgMinHp, double othersRate = 0)
    {
        if (floors <= 0) return 3;
        var rate = deaths / floors;
        if (deaths >= 1.5 && rate > 0.1) return 0;
        return (deaths >= 0.5 && rate > 0.08) || (floors >= 3 && avgMinHp < 0.45) || othersRate > 0.04 ? 2 : 3;
    }
}
