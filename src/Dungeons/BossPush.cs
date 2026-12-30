using System.Collections.Generic;

namespace AutoPalace.Dungeons;

/// <summary>A boss's push away from the middle of its arena.</summary>
/// <param name="Yalms">How far it throws us.</param>
/// <param name="Arena">The arena's radius.</param>
/// <param name="Hazards">Objects not to be thrown through, by base id, and the radius to keep from each.</param>
public sealed record BossPush(float Yalms, float Arena, IReadOnlyDictionary<uint, float> Hazards);

/// <summary>A twister that appears where we stand as a cast ends, and mustn't be touched.</summary>
/// <param name="Casts">The casts that leave one.</param>
/// <param name="Middle">The arena's middle, and <paramref name="Arena"/> its radius.</param>
/// <param name="Object">The twister's base id.</param>
/// <param name="Hazards">Objects not to walk into, by base id, and the radius to keep from each.</param>
public sealed record BossTwister(uint[] Casts, uint Object, System.Numerics.Vector3 Middle, float Arena, IReadOnlyDictionary<uint, float> Hazards)
{
    /// <summary>Seconds before the cast's end at which we set off: still on the move when it appears.</summary>
    public const float SetOff = 0.5f;

    /// <summary>How far we go: a second at a run, so half of it is behind us as the cast ends.</summary>
    public const float Step = 6f;

    /// <summary>How long the step lasts past the cast's end.</summary>
    public const float StepEnds = 0.7f;

    /// <summary>
    /// Seconds past the cast's end for which we stay away at most. One still killed at 5.9 seconds, and the next comes after 13 at
    /// the soonest.
    /// </summary>
    public const float StayAway = 12f;

    /// <summary>
    /// Seconds past the cast's end before none in sight means it's gone: until then it may not be there yet. It killed between 1.4
    /// and 2 seconds after the cast.
    /// </summary>
    public const float Appears = 3f;

    /// <summary>A twister this near is one VBM can walk us back into.</summary>
    public const float Near = 8f;

    /// <summary>Whether to stay where the step ended: VBM goes back to its place next to the boss, past the twister's edge.</summary>
    /// <param name="pastStep">Seconds since the step was over.</param>
    /// <param name="nearest">How far the nearest twister is. Null with none there.</param>
    /// <param name="nextComing">Another one is about to appear where we stand: a new step.</param>
    public static bool Stays(double pastStep, float? nearest, bool nextComing)
        => !nextComing && (nearest is { } yalms ? yalms <= Near && pastStep < StayAway - StepEnds : pastStep < Appears - StepEnds);
}
