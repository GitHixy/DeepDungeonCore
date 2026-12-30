using System;
using System.Collections.Generic;
using AutoPalace.Game;
using AutoPalace.Models;

namespace AutoPalace.Engine;

/// <summary>What the pomander policy needs to know about the moment.</summary>
public sealed class PomanderContext
{
    public required PalaceSnapshot Palace;
    public required Configuration Config;
    public required RunKind Kind;
    public required FloorPlan Plan;
    public bool InCombat;
    public float HpRatio;
    public int Aggro;
    public bool DangerNear;
    /// <summary>Three on us of a kind that kills from full HP in threes (Dungeon.Current.DeadlyInThrees).</summary>
    public bool DeadlyThree;
    public bool FloorStartDone;
    public bool BossBuffsDone;
    public bool DangerBuffsDone;
    public bool BossEngaged;
    /// <summary>A Raising is on us already (taken by the game, not used up by a KO yet).</summary>
    public bool RaisingArmed;
    /// <summary>A tank taking packs on purpose (Runner.TankPacks): three on us is the plan, not an emergency.</summary>
    public bool TankPacks;
    /// <summary>A melee, ranged or caster: kills are slower than a tank's packs, and a transformation speeds them up.</summary>
    public bool Dps;
    /// <summary>How long since our last Witching (MaxValue if never).</summary>
    public TimeSpan SinceWitching = TimeSpan.MaxValue;
    public TimeSpan SincePetrification = TimeSpan.MaxValue;
    public TimeSpan SinceStorms = TimeSpan.MaxValue;
    /// <summary>Enemies on us that the last Witching didn't catch (a new pack).</summary>
    public int FreshAggro;
    /// <summary>How many of those on us are witched right now, or held in another way that keeps them from hitting.</summary>
    public int Witched;
    /// <summary>Everything on us is witched: next to no damage until it wears off.</summary>
    public bool AllWitched;
    public HashSet<Pomander> UsedThisFloor = [];
    /// <summary>An Alteration was used on the floor before: a Fortune makes its mimics leave coffers.</summary>
    public bool Altered;
    /// <summary>The game said "You sense the Accursed Hoard calling you..." on entering this floor.</summary>
    public bool HoardSensed;
    /// <summary>The Accursed Hoard is in sight and we're going to dig it up, which a transformation puts off.</summary>
    public bool HoardAhead;
    /// <summary>Monsters alive within a transformation's reach (40 y), those on us included.</summary>
    public int MonstersNear;
    /// <summary>The way out is open, with this many monsters asleep by it or across our way there: 0 when it can be walked.</summary>
    public int GuardsAhead;
    /// <summary>The set clock runs late: behind schedule, or past 100 more than 4.2 minutes a floor so far.</summary>
    public bool SetLate;
    /// <summary>25 minutes or less left in the set with floors still to go, or behind schedule: Rage for the kills.</summary>
    public bool RageForTime;
    /// <summary>25 minutes or less left in the set, whatever the pace: nothing is worth keeping for later floors of it.</summary>
    public bool HourEnding;

    // What the character has on it, read from the game by the Runner, so the rules below are pure and testable.
    /// <summary>Transformed by Rage, Lust or Resolution.</summary>
    public bool Transfigured;
    /// <summary>Item Penalty: no pomanders or potions.</summary>
    public bool ItemPenalty;
    /// <summary>Knockback disabled, which leaves Rage doing nothing.</summary>
    public bool KnockbackPenalty;
    public bool Pox;
    /// <summary>A trap took our weaponskills or spells away.</summary>
    public bool Pacified;
    public bool Amnesia;
    /// <summary>
    /// Whether Amnesia is worth a Serenity now: in a fight too, where the defensives are missed. On the way to an open
    /// exit the last one is kept, unless a fight there turns hard.
    /// </summary>
    public bool CureAmnesia => Amnesia
        && (!Palace.PassageActive || Palace.Count(Pomander.Serenity) >= 2 || (InCombat && (Aggro >= 2 || HpRatio < 0.6f)));
    /// <summary>
    /// Whether a floor without items is worth a Serenity now. With the exit open little of the floor is left: it waits
    /// for the next one, unless the stack is full.
    /// </summary>
    public bool LiftItemPenalty(int keepLastUpTo) => ItemPenalty && !InCombat
        && Palace.Count(Pomander.Serenity) >= (Palace.PassageActive ? 3 : Palace.Floor > keepLastUpTo ? 1 : 2);
    /// <summary>One of the floor enchantments Serenity is worth spending on.</summary>
    public bool BadEnchantment;
    public bool Gloom;
    /// <summary>Auto-heal Penalty: monsters out of combat don't heal back up either (they regain 10% every 3 s without it).</summary>
    public bool AutoHealPenalty;
    /// <summary>Seconds left on Steel and Strength (0 when not up).</summary>
    public float SteelLeft;
    public float StrengthLeft;
    /// <summary>
    /// Three Witchings: the next one found stays in its coffer, so two monsters are worth one too. Not for a tank with the
    /// packs it took on purpose.
    /// </summary>
    public bool SpareWitching => InCombat && !TankPacks && Aggro >= 2 && !Palace.IsBossFloor && Palace.Count(Pomander.Witching) >= 3;

    /// <summary>Seconds left in the set's hour.</summary>
    public float SetLeft = 3600;

    /// <summary>Strength lasts eight minutes.</summary>
    private const float StrengthCoversTheRest = 420;

    /// <summary>
    /// With seven minutes left and the boss not reached, a Strength lasts to the end of the set, boss included: nothing to
    /// keep the last one for.
    /// </summary>
    public bool LastStrengthNow => !Palace.IsBossFloor && SetLeft <= StrengthCoversTheRest && StrengthLeft <= 120
                                   && Palace.Count(Pomander.Strength) > 0 && !UsedThisFloor.Contains(Pomander.Strength);
}
