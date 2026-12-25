namespace AutoPalace.Learning;

/// <summary>How many monsters a tank takes at once, by how its packs went in this set.</summary>
public static class PackRule
{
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
