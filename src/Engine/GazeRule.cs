using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>Gazes that only reach what's in front of their caster, with nothing drawn on the ground to read it from.</summary>
public static class GazeRule
{
    public const uint CursedGaze = 32448, CalcifyingMist = 12397;

    /// <summary>
    /// Their angles. Cursed Gaze (Orthonaga): 26 of them in replays hit up to 42 degrees off its front and never from 70 on,
    /// whichever way we faced. Calcifying Mist (Heavenly Naga): the same attack elsewhere is drawn 90 wide, plus a margin.
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, int> Fans = new Dictionary<uint, int> { [CursedGaze] = 120, [CalcifyingMist] = 120 };

    /// <summary>
    /// Out of the cone, we still turn away from it at the end. Calcifying Mist: once petrified the next hit kills, and too
    /// few players faced it from close by its side to be sure of the angle. How far it reaches is sure: none of 93 facing
    /// it from farther was hit.
    /// </summary>
    /// <param name="reach">From the caster's middle.</param>
    public static bool TurnToo(uint action, float distance, float reach) => action == CalcifyingMist && distance <= reach + 2f;
}
