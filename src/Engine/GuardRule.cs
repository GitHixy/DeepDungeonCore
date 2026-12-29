using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>A sleeper on the way out that's being pulled away.</summary>
public static class GuardRule
{
    /// <summary>Still worth pulling, once chosen: picked within <paramref name="from"/>, kept a little past it.</summary>
    public static bool Holds(float distance, float from) => distance <= from + 12f;

    /// <summary>
    /// Asleep on our way there: two close together, or one our walk is sure to wake. The passage doesn't work in combat, so
    /// that fight comes anyway, and better from range than walked into.
    /// </summary>
    /// <param name="group">How many sleep there, itself included.</param>
    public static bool Pull(int group, bool wakes) => group > 1 || wakes;

    /// <summary>
    /// Asleep across the straight way to the exit: walked past, it wakes. Of 606 fights begun on the way to one with two of these
    /// close together, 19% began with two or more on us, against 6% where they were pulled out one at a time by the exit.
    /// </summary>
    public static bool Across(Vector3 us, Vector3 exit, Vector3 monster, float reach) => DodgeSpot.SegmentDistance(monster, us, exit) < reach;
}
