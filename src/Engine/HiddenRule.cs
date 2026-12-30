using System;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>
/// "Target not in line of sight", as the game answers an attack: the monster we tried it on is hidden from where we stood, whatever a
/// check of our own says. True until we have moved, or for a while.
/// </summary>
public sealed class HiddenRule
{
    private const float SameSpot = 3f;
    private static readonly TimeSpan Holds = TimeSpan.FromSeconds(15);

    private ulong target;
    private Vector2 at;
    private DateTime told = DateTime.MinValue;

    public void Told(ulong monster, Vector2 from, DateTime now) => (target, at, told) = (monster, from, now);

    public bool From(ulong monster, Vector2 where, DateTime now) => monster == target && now - told < Holds && Vector2.Distance(where, at) < SameSpot;
}
