using System.Collections.Generic;

namespace AutoPalace.Dungeons;

/// <summary>A boss's push away from the middle of its arena.</summary>
/// <param name="Yalms">How far it throws us.</param>
/// <param name="Arena">The arena's radius.</param>
/// <param name="Hazards">Objects not to be thrown through, by base id, and the radius to keep from each.</param>
public sealed record BossPush(float Yalms, float Arena, IReadOnlyDictionary<uint, float> Hazards);
