namespace AutoPalace.Engine;

/// <summary>When to drink the dungeon's instant potion in and between fights, by how many are in the bag.</summary>
public static class InstantPotionRule
{
    /// <summary>At rest one ready within this many seconds is waited for, and the dungeon's own potion kept.</summary>
    public const float WorthWaiting = 15f;

    /// <summary>Resting where HP doesn't come back by itself: the instant one comes first, when there's one about to be ready.</summary>
    public static bool WaitAtRest(int bag, float readyIn) => bag > 0 && readyIn <= WorthWaiting;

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
    /// The same while waiting for HP between fights. HP comes back by about 10% every 3 s there, and the potion's 68 s
    /// recast would run into the next fight: only with plenty of them. Where HP doesn't come back on its own the spare
    /// ones go, and the reserve too under half.
    /// </summary>
    public static float RestLine(int inBag, bool regenerates)
        => regenerates ? (inBag >= Plenty ? 0.7f : 0f)
            : inBag > Reserve ? 0.7f
            : inBag > 0 ? 0.5f : 0f;
}
