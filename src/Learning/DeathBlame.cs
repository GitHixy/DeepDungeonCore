using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Learning;

/// <summary>
/// An enemy cast that ended: who cast it, our HP just before, the biggest share it's known to take, and whether we stood
/// in its area at the end.
/// </summary>
public readonly record struct EndedCast(string Caster, string Action, float HpBefore, double Expected, DateTime At, bool OnUs = false);

/// <summary>Who gets the blame for a death: the caster of what landed, before the monster we were hitting.</summary>
public static class DeathBlame
{
    /// <summary>Damage lands within about a second of the cast ending.</summary>
    private const double LandsWithin = 1.5;

    /// <summary>The death can be noticed a moment before the scan that sees the cast gone.</summary>
    private const double NoticedEarly = 0.3;

    /// <summary>Below this much HP a plain attack is as likely as the cast.</summary>
    private const float PlainAttackHp = 0.3f;

    /// <summary>
    /// Another cast that ended about when <paramref name="mine"/> did explains this drop better: more than mine has ever
    /// taken, and we stood in the other's area and not in mine, or the other is known to take more.
    /// </summary>
    public static bool SomeoneElses(double drop, EndedCast mine, IEnumerable<EndedCast> casts, Func<string, double> worst)
    {
        var known = worst(mine.Action);
        return drop > known + 0.1 && casts.Any(c => c.Action != mine.Action && Math.Abs((c.At - mine.At).TotalSeconds) <= LandsWithin
                                                    && (c.OnUs == mine.OnUs ? worst(c.Action) > known : c.OnUs));
    }

    /// <summary>The cast that killed us at <paramref name="diedAt"/>, or null when no cast explains it. <paramref name="struckBy"/>: the big hit the game reported, if any.</summary>
    public static EndedCast? Blow(IEnumerable<EndedCast> casts, DateTime diedAt, string? struckBy = null)
        => casts
            .Where(c => (diedAt - c.At).TotalSeconds is >= -NoticedEarly and <= LandsWithin)
            .Where(c => c.HpBefore > 0 && (c.HpBefore >= PlainAttackHp || c.Expected >= c.HpBefore))
            .OrderByDescending(c => c.Action == struckBy)
            .ThenByDescending(c => c.Expected)
            .ThenByDescending(c => c.At)
            .Select(c => (EndedCast?)c)
            .FirstOrDefault();
}
