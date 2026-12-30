using System.Numerics;

namespace AutoPalace.Game;

/// <summary>Pomanders of the Palace of the Dead, numbered like the DeepDungeonItem sheet.</summary>
public enum Pomander : uint
{
    None = 0,
    Safety = 1,
    Sight = 2,
    Strength = 3,
    Steel = 4,
    Affluence = 5,
    Flight = 6,
    Alteration = 7,
    Purity = 8,
    Fortune = 9,
    Witching = 10,
    Serenity = 11,
    Rage = 12,
    Lust = 13,
    Intuition = 14,
    Raising = 15,
    Resolution = 16,
    // Eureka Orthos's own protomanders.
    Lethargy = 17,
    Storms = 18,
    Dread = 19,
    // Pilgrim's Traverse's own pomanders.
    Haste = 20,
    Purification = 21,
    Devotion = 22,
    // Heaven-on-High's own pomanders.
    Frailty = 23,
    Concealment = 24,
    Petrification = 25,
}

/// <summary>Deep dungeon statuses and log messages AutoPalace relies on.</summary>
public static class Ids
{
    // Places, objects and items of the dungeon itself are in its profile (Dungeons/).

    // ---------------------------------------------------------------- statuses
    public const uint Pox = 1087;
    /// <summary>Temporary Misdirection: we only walk where the arrow on us points.</summary>
    public static readonly uint[] Misdirection = [1422, 2936, 3694, 3909];
    public const uint Blind = 1088;
    public const uint HpDown = 1089;
    public const uint DamageDown = 1090;
    public const uint Amnesia = 1092;

    /// <summary>After a revival, for 100 s: a quarter off our strength, dexterity, intelligence and mind.</summary>
    public const uint Weakness = 43;
    public const uint ItemPenalty = 1094;
    public const uint SprintPenalty = 1095;
    public const uint Sprinting = 50;
    public const uint Peloton = 1199;
    public const uint PelotonNoFightCheck = 1985;
    public const uint KnockbackPenalty = 1096;
    public const uint AutoHealPenalty = 1097;
    public const uint Steel = 1100;
    public const uint Strength = 687;
    public const uint Transfigured = 565;
    /// <summary>A Concealment: monsters and traps don't notice us, for a minute or until we act.</summary>
    public const uint Vanished = 1496;
    /// <summary>Food, and a stat potion (gemdraughts and tinctures).</summary>
    public const uint WellFed = 48, Medicated = 49;

    /// <summary>The five-minute buffs of Heaven-on-High's Komainu (damage dealt), Inugami (damage taken) and Senri (regen).</summary>
    public const uint KomainuFavor = 1584, InugamiFavor = 1585, SenriFavor = 1586;

    /// <summary>The mudball and the bomb a votive candelabra of Pilgrim's Traverse turns us into for a floor.</summary>
    public const uint VotiveForm = 4708;

    /// <summary>The floor enchantments that forbid the dungeon's stones: demiclones and incense.</summary>
    public static readonly uint[] StonePenalties = [3489, 4591];

    /// <summary>Pilgrim's Traverse: a Purification's barrier against the next ailment, and a Barkbalm's doubled HP.</summary>
    public const uint Pure = 4589, Balm = 4584;

    /// <summary>Pilgrim's Traverse: a votive candelabra's regen for our whole HP (AnointedRule).</summary>
    public const uint Anointed = 4587;
    /// <summary>The Traverse Tolba's name (43-46): slow, with attacks far heavier than its floor's. VBM keeps out of its reach.</summary>
    public const uint Tolba = 14153;
    public const uint Toad = 439;
    public const uint Frog = 1101;
    public const uint Chicken = 1102;
    public const uint Imp = 1103;
    public const uint Raising = 1113;
    public const uint Pacification = 620;
    public const uint Silence = 7;

    /// <summary>Floor enchantments Serenity is worth spending on.</summary>
    public static readonly uint[] BadEnchantments = [Blind, HpDown, DamageDown, Amnesia, ItemPenalty, AutoHealPenalty];

    /// <summary>Statuses that turn you into something that can't fight normally.</summary>
    public static readonly uint[] Disabling = [Toad, Frog, Chicken, Imp];

    /// <summary>What a trap turns us into, one per dungeon: Toad, Odder, Owlet, Away with the Fae. No action or item works, walking does.</summary>
    public static readonly uint[] TrapForms = [Toad, 1546, 3502, 4586];

    /// <summary>Messages of the LogMessage sheet the brain listens to.</summary>
    public static class Log
    {
        public const uint PomanderOvercap = 7222;
        public const uint TransferenceInitiated = 7248;
        public const uint SafetyUsed = 7255;
        public const uint SightUsed = 7256;
    }
}
