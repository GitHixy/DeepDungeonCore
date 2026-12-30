using System.Collections.Generic;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Pomander of Alteration: one room of the next floor becomes mimics, or mandragoras that die in a hit. A mimic pays with
/// a coffer when a Fortune is up, but on the deep floors a room of them can kill.
/// </summary>
public static class AlterRule
{
    /// <summary>With three held the next one found stays in its coffer: only that one is spare.</summary>
    public const int Full = 3;

    /// <summary>Walks up to the same mandragora that ended with VBM going elsewhere, before it's left alone.</summary>
    public const int Walks = 3;

    /// <summary>
    /// How near a mandragora has to be for the fight to begin. Any other monster wakes on the way and comes; these never do.
    /// </summary>
    public static float HitFrom(bool melee) => melee ? 2.5f : 15f;

    /// <param name="floors">Where a changed room is worth meeting: the floor after this one has to be among these.</param>
    /// <param name="used">What was used on this floor. A Flight takes away the monsters to change, a Devotion makes us fight transformed.</param>
    public static bool Worth(int floor, int count, (int From, int To) floors, bool late, IReadOnlySet<Pomander> used)
        => count >= Full && !late
           && floor + 1 >= floors.From && floor + 1 <= floors.To && (floor + 1) % 10 != 0
           && !used.Contains(Pomander.Alteration) && !used.Contains(Pomander.Flight) && !used.Contains(Pomander.Devotion);
}
