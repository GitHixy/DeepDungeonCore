using System;

namespace AutoPalace.Engine;

/// <summary>How far to be from a monster that blows up once dead.</summary>
public static class DeadBlastRule
{
    /// <summary>One that weakens with distance is at its least from here on.</summary>
    public const float WorstWithin = 11f;

    /// <summary>Its reach with half a yalm to spare; type 5 counts from the edge of the hitbox. Wider than this isn't walked out of in time.</summary>
    public static float Radius(int castType, float range, float hitbox) => Math.Min(range + (castType == 5 ? hitbox : 0f), 25f) + 0.5f;
}
