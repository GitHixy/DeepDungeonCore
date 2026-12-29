using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>
/// The options of VBM's rotations that let a melee job attack from out of its reach, by the game's job id. Off by default:
/// tanks do it on their own. Missing: Dragoon, Ninja and Monk, whose rotations have no such option.
/// </summary>
public static class RangedTracks
{
    public readonly record struct Shot(string Module, string Track, string Option);

    private const string Rotations = "BossMod.Autorotation.xan.";

    private static readonly Dictionary<uint, Shot> Jobs = new()
    {
        [34] = new(Rotations + "SAM", "Enpi", "Ranged"),
        [39] = new(Rotations + "RPR", "Harpe", "Ranged"),
        [41] = new(Rotations + "VPR", "WrithingSnap", "Ranged"),
    };

    /// <summary>
    /// What to turn on now, null for nothing. Only while we stand off on purpose: from a monster kept at range, or waiting for one
    /// pulled away to come. Walking, a cast would stop us.
    /// </summary>
    public static Shot? Wanted(uint job, bool keptAtRange, bool waitingForIt, bool walking, bool inMeleeReach)
        => !inMeleeReach && !walking && (keptAtRange || waitingForIt) && Jobs.TryGetValue(job, out var shot) ? shot : null;
}
