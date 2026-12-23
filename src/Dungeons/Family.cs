using System.Collections.Generic;

namespace AutoPalace.Dungeons;

/// <summary>One of the plugins built on this core, as the others present it.</summary>
/// <param name="Slug">Its page on the site.</param>
/// <param name="Released">In the custom repo. A planned one is only announced.</param>
public sealed record FamilyPlugin(string Name, string Slug, string Dungeon, string Floors, string Pitch, bool Released);

/// <summary>Every plugin on this core. The site keeps the same list in lib/deep-dungeon/family.ts.</summary>
public static class Family
{
    public static readonly IReadOnlyList<FamilyPlugin> All =
    [
        new("AutoPalace", "autopalace", "Palace of the Dead", "Floors 1-200",
            "The first one: solo to The Necromancer, with thousands of floors played and learned from.", true),
        new("AutoOrthos", "autoorthos", "Eureka Orthos", "Floors 1-100",
            "Solo to Excalibur on floor 99, with its own protomander rules and Dread Beasts.", true),
        new("AutoHeaven", "autoheaven", "Heaven-on-High", "Floors 1-100",
            "Magicites and Heaven-on-High's own bosses, on the same engine.", false),
        new("AutoPilgrim", "autopilgrim", "Pilgrim's Traverse", "Floors 1-100",
            "No public trap map exists yet: it will build its own from what players report.", false),
    ];
}
