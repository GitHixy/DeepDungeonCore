using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Learning;

/// <summary>An enemy cast that ended: who cast it, our HP just before, and the biggest share it's known to take.</summary>
public readonly record struct EndedCast(string Caster, string Action, float HpBefore, double Expected, DateTime At);

/// <summary>Who gets the blame for a death: the caster of what landed, before the monster we were hitting.</summary>
public static class DeathBlame
{
    /// <summary>Damage lands within about a second of the cast ending.</summary>
    private const double LandsWithin = 1.5;

    /// <summary>The death can be noticed a moment before the scan that sees the cast gone.</summary>
    private const double NoticedEarly = 0.3;

    /// <summary>Below this much HP a plain attack is as likely as the cast.</summary>
    private const float PlainAttackHp = 0.3f;

    /// <summary>The cast that killed us at <paramref name="diedAt"/>, or null when no cast explains it.</summary>
    public static EndedCast? Blow(IEnumerable<EndedCast> casts, DateTime diedAt)
        => casts
            .Where(c => (diedAt - c.At).TotalSeconds is >= -NoticedEarly and <= LandsWithin)
            .Where(c => c.HpBefore > 0 && (c.HpBefore >= PlainAttackHp || c.Expected >= c.HpBefore))
            .OrderByDescending(c => c.Expected)
            .ThenByDescending(c => c.At)
            .Select(c => (EndedCast?)c)
            .FirstOrDefault();
}
