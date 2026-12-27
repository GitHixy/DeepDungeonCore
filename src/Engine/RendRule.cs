namespace AutoPalace.Engine;

/// <summary>
/// When the Warrior's Primal Rend goes. Left to VBM it waits for the last of its 30 seconds, and off the bosses the fight is often over
/// by then: it's lost, and Primal Ruination with it.
/// </summary>
public static class RendRule
{
    public enum Leap
    {
        /// <summary>VBM's own choice: kept until it's about to run out.</summary>
        Vbm,
        Now,
        Never,
    }

    private const float Gcd = 2.5f;

    /// <param name="ruination">Primal Ruination is up: it takes the same setting in VBM, but it doesn't leap.</param>
    /// <param name="freeCleaves">Inner Release's free Fell Cleaves left, and the seconds to use them: they come first when time is short.</param>
    /// <param name="hitComing">An area about to land on us: Primal Rend roots for over a second.</param>
    public static Leap Choose(bool rend, bool ruination, bool inMelee, bool trapBetween, int freeCleaves, float cleavesLeft, bool hitComing)
    {
        if (!ruination && trapBetween) return Leap.Never;
        if (!rend && !ruination || !inMelee) return Leap.Vbm;
        if (freeCleaves > 0 && cleavesLeft < Gcd * (freeCleaves + 2)) return Leap.Vbm;
        return hitComing && !ruination ? Leap.Vbm : Leap.Now;
    }
}
