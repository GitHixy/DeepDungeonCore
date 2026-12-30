using System;

namespace AutoPalace.Engine;

/// <summary>How far to be from a monster that blows up once dead.</summary>
public static class DeadBlastRule
{
    /// <summary>One that weakens with distance is at its least from here on.</summary>
    public const float WorstWithin = 11f;

    /// <summary>Yalms past its reach where the next step could already be into it.</summary>
    public const float StandWithin = 3f;

    /// <summary>The Huldu's Self-destruct: 130% of a tank's HP next to it, 12 to 18% from eleven yalms on.</summary>
    private const uint Fades = 42771;

    /// <summary>The Dreamer's Endless Nightmare: 170% of a damage dealer's HP and 80% of a tank's, eleven yalms from it.</summary>
    private const uint KillsAllOver = 44350;

    /// <summary>Where it's known to kill; 0 for the others.</summary>
    public static float KillsWithin(uint cast, float radius) => cast switch
    {
        Fades => Math.Min(radius, WorstWithin),
        KillsAllOver => radius,
        _ => 0f,
    };

    /// <summary>
    /// Out of its reach we stay put until it's over: always after running from it, and between fights when the way on may lead
    /// through. In a fight we never ran from it the movement stays with that fight.
    /// </summary>
    public static bool Stands(bool ranFromIt, bool inCombat) => ranFromIt || !inCombat;

    /// <summary>Its reach with half a yalm to spare; type 5 counts from the edge of the hitbox. Wider than this isn't walked out of in time.</summary>
    public static float Radius(int castType, float range, float hitbox) => Math.Min(range + (castType == 5 ? hitbox : 0f), 25f) + 0.5f;
}
