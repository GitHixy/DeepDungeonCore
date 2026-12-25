using System;

namespace AutoPalace.Learning;

/// <summary>
/// Whether EchoAI's warnings come true: each has <see cref="Ahead"/> to see HP fall under <see cref="Low"/>. A fall with
/// no warning before it is one missed.
/// </summary>
public sealed class EchoScore
{
    public static readonly TimeSpan Ahead = TimeSpan.FromSeconds(10);
    public const double Low = 0.3;

    private DateTime? warnedAt;
    private bool low;

    public enum Event { None, Warned, Right, Wrong, Missed }

    public int Warnings { get; private set; }
    public int Right { get; private set; }
    public int Missed { get; private set; }

    /// <summary>Goes on from what was counted before.</summary>
    public EchoScore(int warnings = 0, int right = 0, int missed = 0) => (Warnings, Right, Missed) = (warnings, right, missed);

    /// <summary>Every time HP fell under <see cref="Low"/> in a fight.</summary>
    public int Dangers => Right + Missed;

    /// <summary>One look: our HP, whether we're fighting (it can't see a trap coming), and whether the risk is past the threshold.</summary>
    public Event Look(DateTime now, double hp, bool fighting, bool risky)
    {
        var fell = hp < Low && !low;
        low = hp < Low;
        if (warnedAt is { } at)
        {
            if (fell)
            {
                warnedAt = null;
                Right++;
                return Event.Right;
            }
            if (now - at <= Ahead) return Event.None;
            warnedAt = null;
            return Event.Wrong;
        }
        if (fell && fighting)
        {
            Missed++;
            return Event.Missed;
        }
        if (!risky || low) return Event.None;
        warnedAt = now;
        Warnings++;
        return Event.Warned;
    }
}
