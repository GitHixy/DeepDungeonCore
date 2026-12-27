using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>
/// The options of VBM's rotations that hold a job's burst back, by the game's job id. The Warrior has a rotation of another
/// kind (Vbm.HoldWarriorBurst). Missing: White Mage, whose option VBM doesn't read, and Scholar, whose Chain Stratagem is
/// lost on a monster that dies under it.
/// </summary>
public static class BurstTracks
{
    public readonly record struct Hold(string Track, string Option);

    private static readonly Hold Buffs = new("Buffs", "Delay");

    private static readonly Dictionary<uint, (string Job, Hold[] Holds)> Jobs = new()
    {
        [19] = ("PLD", [Buffs]),
        [20] = ("MNK", [new("BH", "Delay"), new("RoF", "Delay"), new("PB", "Delay")]),
        [22] = ("DRG", [Buffs, new("LC", "Delay")]),
        [23] = ("BRD", [Buffs]),
        [25] = ("BLM", [new("Manafont", "Delay")]),
        [27] = ("SMN", [Buffs]),
        [30] = ("NIN", [Buffs]),
        // Wildfire is left alone: it's lost on a target that dies under it, and held back it would keep VBM from Hypercharge.
        [31] = ("MCH", [new("Tools", "Delay"), new("Queen", "Never"), new("Hypercharge", "Delay")]),
        [32] = ("DRK", [Buffs, new("Delirium", "Delay"), new("ShB", "Delay"), new("Carve", "Delay")]),
        [33] = ("AST", [Buffs]),
        [34] = ("SAM", [Buffs, new("Meikyo", "HoldOne")]),
        [35] = ("RDM", [Buffs]),
        [37] = ("GNB", [Buffs]),
        [38] = ("DNC", [Buffs]),
        [39] = ("RPR", [Buffs, new("Enshroud", "Delay")]),
        [40] = ("SGE", [Buffs]),
        [41] = ("VPR", [Buffs]),
        [42] = ("PCT", [Buffs, new("Portrait", "Delay")]),
    };

    public static IReadOnlyList<Hold> For(uint job) => Jobs.TryGetValue(job, out var j) ? j.Holds : [];

    public static string? Module(uint job) => Jobs.TryGetValue(job, out var j) ? $"BossMod.Autorotation.xan.{j.Job}" : null;
}
