using System;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>
/// Standing in reach of a monster the game says we can't see: it hits us round a corner and none of our attacks go. Distance
/// alone calls that a fight like any other.
/// </summary>
public sealed class UnseenRule
{
    /// <summary>Moving more than this is a walk under way, not standing there.</summary>
    private const float Stands = 1.5f;
    private const int Tries = 4;

    private ulong target;
    private Vector2 anchor;
    private DateTime since = DateTime.MinValue;
    private int tried;

    /// <summary>A ranged job waits a little longer: what comes for it usually walks into sight.</summary>
    public static TimeSpan Wait(bool melee) => TimeSpan.FromSeconds(melee ? 2 : 4);

    public void Seen() => since = DateTime.MinValue;

    /// <summary>Whether to walk to it now. Four walks a monster at most.</summary>
    public bool Due(ulong monster, Vector2 at, bool melee, DateTime now)
    {
        if (monster != target) (target, tried, since) = (monster, 0, DateTime.MinValue);
        if (since == DateTime.MinValue || Vector2.Distance(at, anchor) > Stands)
        {
            (anchor, since) = (at, now);
            return false;
        }
        if (tried >= Tries || now - since < Wait(melee)) return false;
        tried++;
        since = DateTime.MinValue;
        return true;
    }
}
