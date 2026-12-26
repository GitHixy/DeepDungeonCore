using System;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>
/// Thrown across the room (a knockback, a pull, our own charge): faster than anyone runs. A walk planned before it starts
/// from somewhere else and can lead straight through what it was meant to leave.
/// </summary>
public sealed class ThrownRule
{
    /// <summary>Yalms a second: Sprint is under 9.</summary>
    private const float Faster = 13f;

    /// <summary>Long enough to tell a throw from an uneven frame.</summary>
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(0.15);

    private Vector2 from;
    private DateTime since = DateTime.MinValue;
    private bool flying;

    /// <summary>Each tick, wherever we are. True once, on landing.</summary>
    public bool Landed(Vector2 at, DateTime now)
    {
        var time = now - since;
        if (time < Window) return false;
        var fast = time < TimeSpan.FromSeconds(1) && Vector2.Distance(at, from) / time.TotalSeconds > Faster;
        (from, since) = (at, now);
        var landed = flying && !fast;
        flying = fast;
        return landed;
    }
}
