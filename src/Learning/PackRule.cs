namespace AutoPalace.Learning;

/// <summary>How many monsters a tank takes at once, by how its packs went in this set.</summary>
public static class PackRule
{
    /// <summary>
    /// By the share of floors died on, not the number: two deaths over dozens of floors are no worse than one at a time
    /// does, and a count only ever grows.
    /// </summary>
    public static int Pull(double floors, double deaths, double avgMinHp)
    {
        if (floors <= 0) return 3;
        var rate = deaths / floors;
        if (deaths >= 1.5 && rate > 0.1) return 0;
        return (deaths >= 0.5 && rate > 0.08) || (floors >= 3 && avgMinHp < 0.45) ? 2 : 3;
    }
}
