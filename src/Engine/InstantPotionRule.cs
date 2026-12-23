namespace AutoPalace.Engine;

/// <summary>When to drink the dungeon's instant potion in and between fights, by how many are in the bag.</summary>
public static class InstantPotionRule
{
    /// <summary>The last two wait for half HP; any beyond them are there to be used.</summary>
    public const int Reserve = 2;

    /// <summary>From here on they won't run out: one goes in as soon as it isn't wasted (it heals about 17%).</summary>
    public const int Plenty = 10;

    /// <summary>The HP share under which one goes in; 0 with none left.</summary>
    public static float Line(int inBag, int enemiesOnUs, bool boss)
        => inBag <= 0 ? 0f
            : inBag <= Reserve ? 0.5f
            : inBag >= Plenty ? 0.8f
            : boss || enemiesOnUs >= 3 ? 0.7f
            : 0.6f;

    /// <summary>
    /// The same while waiting for HP between fights: the spare ones shorten the wait. Where HP doesn't come back on
    /// its own the reserve goes too, under half.
    /// </summary>
    public static float RestLine(int inBag, bool regenerates)
        => inBag > Reserve ? 0.7f : inBag > 0 && !regenerates ? 0.5f : 0f;
}
