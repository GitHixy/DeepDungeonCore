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
/// <param name="Hazards">Objects not to walk into, by base id, and the radius to keep from each.</param>
public sealed record BossTwister(uint[] Casts, System.Numerics.Vector3 Middle, float Arena, IReadOnlyDictionary<uint, float> Hazards)
{
    /// <summary>Seconds before the cast's end at which we set off: still on the move when it appears.</summary>
    public const float SetOff = 0.5f;

    /// <summary>How far we go: a second at a run, so half of it is behind us as the cast ends.</summary>
    public const float Step = 6f;
}
