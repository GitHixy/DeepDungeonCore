namespace AutoPalace.Engine;

/// <summary>The end of a boss fight: under <paramref name="From"/> of its HP it keeps casting <paramref name="Cast"/>, for most of our HP.</summary>
/// <param name="Repeats">Again and again: the boss has to die before we do.</param>
public sealed record LastPhase(string Cast, float From, bool Repeats);

/// <summary>What a fight keeps for its last phase, going by how fast the boss is losing HP.</summary>
public static class LastPhaseRule
{
    /// <summary>The invulnerability goes up this long before the cast lands: late enough for a heal to make it needless.</summary>
    public const float Late = 1.5f;

    /// <summary>The cast takes 80% of max HP, and the attack that comes with it a little more.</summary>
    public const float Survives = 0.85f;

    /// <summary>A Warrior's burst waits from this much boss HP above the phase.</summary>
    public const float BurstWait = 0.1f;

    /// <summary>Seconds until the phase begins at the pace so far; endless before the boss has lost anything.</summary>
    public static double SecondsTo(float bossHp, double fightSeconds, float from)
        => bossHp <= from ? 0
            : bossHp >= 1f || fightSeconds <= 0 ? double.PositiveInfinity
            : (bossHp - from) * fightSeconds / (1f - bossHp);

    /// <summary>Used now, the invulnerability wouldn't be back in time.</summary>
    public static bool KeepInvuln(double secondsTo, double recast) => secondsTo < recast;

    public static bool Braces(float castLeft, float hp) => castLeft <= Late && hp < Survives;

    /// <summary>True: the burst waits. False: all of it now. Null: as usual.</summary>
    public static bool? HoldBurst(LastPhase phase, float bossHp, bool begun)
        => !phase.Repeats ? null
            : begun ? false
            : bossHp <= phase.From + BurstWait ? true : null;
}
