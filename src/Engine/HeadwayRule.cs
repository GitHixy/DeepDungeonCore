using System;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>A walk that no longer gets anywhere, whether we stand still or rock to and fro against something.</summary>
public sealed class HeadwayRule
{
    /// <summary>A walk that gets on is this far from any place within a second.</summary>
    private const float Leaves = 3f;
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(1);

    private Vector2 anchor, goal;
    private DateTime since = DateTime.MinValue;

    public void Reset() => since = DateTime.MinValue;

    public bool Stopped(Vector2 at, Vector2 to, DateTime now)
    {
        if (since == DateTime.MinValue || Vector2.Distance(at, anchor) > Leaves || Vector2.Distance(to, goal) > 1f)
        {
            (anchor, goal, since) = (at, to, now);
            return false;
        }
        return now - since > Within && Vector2.Distance(at, to) > Leaves;
    }
}
