using System;
using System.Collections.Generic;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>The monsters' attacks that throw us off the boss floors, measured in the players' recordings.</summary>
public static class ThrowRule
{
    /// <summary>Yalms away from the caster by action. Zero: it draws us in, up to the caster.</summary>
    private static readonly Dictionary<uint, float> Throws = new()
    {
        [32380] = 11, // Wild Horn (Orthos 5-7)
        [32449] = 12, // Kneeling Snath (Orthos 37-39)
        [11982] = 10, // Heaven 4-6
        [44702] = 13, // Pilgrim 31-33
        [40557] = 20, // Pilgrim 36-39
        [6372] = 0,   // Sucker (Palace 36-39, 136-139)
        [12186] = 0,  // Enter Night (Heaven 26-28)
        [12392] = 0,  // Heaven 57-59
        [32413] = 0,  // Electromagnetism (Orthos 24-25)
        [32477] = 0,  // Water III (Orthos 57-58)
    };

    /// <summary>Where the attack leaves someone standing at <paramref name="us"/>, or null when it isn't known to throw.</summary>
    public static Vector3? Ends(uint action, Vector3 us, Vector3 caster, float hitbox)
    {
        if (!Throws.TryGetValue(action, out var yalms)) return null;
        var away = us - caster;
        away.Y = 0;
        var distance = away.Length();
        if (distance < 0.1f) return us;
        return yalms > 0 ? us + away / distance * yalms : us - away / distance * Math.Max(0, distance - hitbox);
    }
}
