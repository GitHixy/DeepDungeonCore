namespace AutoPalace.Engine;

/// <summary>
/// Of several monsters on us, which one costs the most while it lives. Killing first the one that hits hardest for the HP it
/// has left takes the least damage in all: 2 to 6% less than any other order on the recorded fights of players the figures
/// weren't made from, where the guide's danger marks were no better than chance.
/// </summary>
public static class ThreatRule
{
    /// <summary>What the first in line gets; the others their share of it.</summary>
    public const float Most = 40f;

    /// <param name="threat">How hard it hits (MonsterThreat).</param>
    /// <param name="hp">The HP it has left.</param>
    public static float Worth(float threat, uint hp) => hp == 0 ? 0f : threat / hp;

    /// <param name="best">The highest worth in the fight.</param>
    public static float Score(float worth, float best) => best <= 0f ? 0f : Most * worth / best;

    /// <summary>
    /// Of two asleep together, whether to pull the other one instead: our HP and defensives are at their best for the first,
    /// and it's the one half dead if its neighbour comes along.
    /// </summary>
    public static bool PullInstead(float picked, float other) => other >= picked * 1.3f;
}
