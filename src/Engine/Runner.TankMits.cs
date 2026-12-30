using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Tank mitigation that doesn't wait for VBM. Its tank AI puts the short cooldown (Raw Intuition, Sheltron,
/// Dark Mind, Camouflage) up only once HP is already under 80%, at the lowest priority, late in the GCD:
/// players saw their Warrior "never" use Raw Intuition, and on the deep floors one hit takes 40% before it would.
///
/// - The short one: before a big hit (25%+ of max HP, measured here or by other installations), on two or more, or
///   under 80%, or when EchoAI warns.
/// - Rampart, then the job's big one (never both at once): a 30%+ hit, any pack (two or more on us), one under 60%.
/// - Reprisal with two or more in its 5y, or a big hit from something in reach, and nobody asleep there: it wakes them; Thrill of Battle under 50%.
/// The game says whether an action is learned and ready (level, job, cooldown, gauge), so base classes and
/// low levels simply skip what they don't have.
/// </summary>
public sealed unsafe partial class Runner
{
    private DateTime lastTankMitTry = DateTime.MinValue;

    /// <summary>When Rampart or the big defensive last went up.</summary>
    private DateTime bigPressed = DateTime.MinValue;

    private const uint Rampart = 7531;
    private const uint RampartStatus = 1191;
    private const uint Reprisal = 7535;
    private const uint ThrillOfBattle = 40;

    /// <summary>Short cooldown, then the job's big one, with the big one's status, by job or base class.</summary>
    private static (uint Short, uint Big, uint BigStatus) TankKit(uint job, int level) => job switch
    {
        // At 92 the big one becomes another action, with a status of its own.
        21 when level >= 92 => (3551, 44, 3832),     // Damnation
        19 when level >= 92 => (3542, 17, 3829),     // Guardian
        32 when level >= 92 => (3634, 3636, 3835),   // Shadowed Vigil
        37 when level >= 92 => (16140, 16148, 3838), // Great Nebula
        3 or 21 => (3551, 44, 89),          // Marauder/Warrior: Raw Intuition, Vengeance
        1 or 19 => (3542, 17, 74),          // Gladiator/Paladin: Sheltron, Sentinel
        32 => (3634, 3636, 747),            // Dark Knight: Dark Mind, Shadow Wall
        37 => (16140, 16148, 1834),         // Gunbreaker: Camouflage, Nebula
        _ => (0, 0, 0),
    };

    /// <summary>Seconds until one of our actions is ready again (0 when it is).</summary>
    private static unsafe float RecastLeft(uint actionId)
    {
        var am = ActionManager.Instance();
        if (am == null) return 999f;
        actionId = am->GetAdjustedActionId(actionId);
        var total = am->GetRecastTime(ActionType.Action, actionId);
        var done = am->GetRecastTimeElapsed(ActionType.Action, actionId);
        return total <= 0 ? 0f : Math.Max(0f, total - done);
    }

    /// <summary>Seconds until Rampart or the job's big defensive is ready, 0 when one is.</summary>
    private static float TankMitReadyIn()
    {
        var player = GameActions.Player;
        if (player == null) return 0f;
        var (_, bigMit, _) = TankKit(player.ClassJob.RowId, player.Level);
        return bigMit == 0 ? RecastLeft(Rampart) : Math.Min(RecastLeft(Rampart), RecastLeft(bigMit));
    }

    private void TankMitigation(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead || now - lastTankMitTry < TimeSpan.FromSeconds(0.5)) return;
        var player = GameActions.Player;
        if (player == null || player.ClassJob.Value.Role != 1 || GameActions.Transformed) return;
        var (shortMit, bigMit, bigStatus) = TankKit(player.ClassJob.RowId, player.Level);
        if (shortMit == 0) return;
        if (GameActions.HpRatio >= 0.4f && Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && InterjectComesFirst(n))) return;
        lastTankMitTry = now;

        var hp = GameActions.HpRatio;
        var onUs = 0;
        var close = 0;   // within Reprisal's 5y (plus their size)
        var biggest = 0.0;
        var biggestClose = false;
        string? biggestName = null;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || n.CurrentHp == 0) continue;
            var dist = Vector3.Distance(n.Position, player.Position);
            if (n.TargetObjectId == player.GameObjectId && dist < 8f + n.HitboxRadius) onUs++;
            if (InFight(n) && dist < 5f + n.HitboxRadius) close++;
            if (!n.IsCasting || n.CastActionId == 0 || dist > 40f || !CastDue(n)) continue;
            var name = ActionName(n.CastActionId);
            var expect = Math.Max(Brain.ExpectedHit(name), Learning.Bestiary.ExpectedShare(n.CastActionId));
            // A hornet's Final Sting past 100 (Kirtimukha, 120) hits for 70% of max HP, against the 22% the low floors
            // measured: mitigated as the big hit it is.
            if (floor > 100 && name.Equals("Final Sting", StringComparison.OrdinalIgnoreCase)) expect = Math.Max(expect, 0.7);
            if (expect > biggest) { biggest = expect; biggestName = name; biggestClose = dist < 5f + n.HitboxRadius; }
        }
        // Kirtimukha's hornets: a Low Blow stops the cast but the sting lands anyway a few seconds later with no cast
        // seen, 70% of max HP each wave. Their clock says when: brace 4 s ahead.
        if (floor >= Dungeon.Current.DeepFloor && Snap.IsBossFloor && biggest < 0.7
            && SkillTimers.Any(t => t.Skill == "Final Sting" && !t.Witched && t.Left is > -1 and <= 4))
        {
            biggest = 0.7;
            biggestName = "Final Sting (on its clock)";
        }
        // Little Leafmash: no cast to see it by, and its stun leaves no time to answer once it has begun.
        var brace = AddsAboutToEnrage();
        if (brace)
        {
            biggest = Math.Max(biggest, 0.45);
            biggestName = "The adds' enrage";
        }
        if (onUs == 0 && biggest < 0.25) return;
        // Everything else on that floor leaves the big ones for it, unless HP runs low.
        var kept = Snap.IsBossFloor && Dungeon.Current.AddsEnrageAfter(floor) > 0 && !brace && hp >= 0.6f;

        var am = ActionManager.Instance();
        if (am == null) return;
        // One just pressed counts as up: its status takes most of a second to show, and the next one went after it for nothing.
        var bigUp = GameActions.HasStatus(RampartStatus) || GameActions.HasStatus(bigStatus) || now - bigPressed < TimeSpan.FromSeconds(2);
        var big = biggest >= 0.25 ? $"{biggestName} hits for about {biggest:P0}" : null;

        // The short one (Raw Intuition, Sheltron...: from level 56 and on): any big hit, a pack, or HP going.
        if ((big != null || onUs >= 2 || hp < 0.8f) && TryTankAction(am, shortMit, player.GameObjectId))
            Plugin.Log.Debug("Floor {Floor}: {Action} ({Why})", floor, ActionName(shortMit), big ?? $"{onUs} on us, HP {hp:P0}");
        else if (Echo.Warns && TryTankAction(am, shortMit, player.GameObjectId))
        {
            Echo.Helped(ActionName(shortMit));
            Note($"Floor {floor}: {ActionName(shortMit)} (EchoAI sees danger, {Echo.Risk:P0}).");
        }

        // Rampart and the job's big one, never both at once, used freely (they come back): a big hit, a pack of three, two on us with HP under 85%, one with HP under 60%. Rampart first,
        // the big one when Rampart is down or on cooldown and it's getting worse.
        if (!bigUp && !kept)
        {
            // Any pack: two or more on us is enough, whatever the HP.
            string? why = big != null && biggest >= 0.3 ? big
                : onUs >= 2 ? $"{onUs} enemies on us"
                : onUs >= 1 && hp < 0.6f ? $"HP {hp:P0}"
                : null;
            if (why != null)
            {
                if (TryTankAction(am, Rampart, player.GameObjectId))
                {
                    bigPressed = now;
                    Note($"Floor {floor}: Rampart ({why}).");
                    Explain($"Rampart: {why}.", "Rampart");
                }
                else if ((biggest >= 0.4 || onUs >= 3 || (onUs >= 2 && hp < 0.75f) || hp < 0.5f) && TryTankAction(am, bigMit, player.GameObjectId))
                {
                    bigPressed = now;
                    Note($"Floor {floor}: {ActionName(bigMit)} ({why}).");
                    Explain($"{ActionName(bigMit)}: {why}.", "big defensive");
                }
                else if (brace && onUs >= 2 && RecastLeft(Rampart) > 1f && RecastLeft(bigMit) > 1f && RaiseInvuln(now))
                    Note($"Floor {floor}: the adds are about to enrage with no defensive left: invulnerability up.");
            }
        }

        // A hit of half our HP or more with only one of the two up: the other one too.
        else if (bigUp && biggest >= 0.5 && !(GameActions.HasStatus(RampartStatus) && GameActions.HasStatus(bigStatus)))
        {
            var second = GameActions.HasStatus(RampartStatus) ? bigMit : Rampart;
            if (TryTankAction(am, second, player.GameObjectId))
                Note($"Floor {floor}: {ActionName(second)} as well ({big}).");
        }

        // Reprisal: 10% off what everything within 5y deals, 60s cooldown, used freely: two or more in reach, or a big
        // hit from something in reach. Whoever sleeps in reach would wake up: one more on us costs more than the 10%.
        if ((brace || (!kept && (Snap.IsBossFloor || SleepersAround(player.Position, 5.5f).Count == 0) && (close >= 2 || (big != null && biggestClose)))) && TryTankAction(am, Reprisal, player.GameObjectId))
            Note($"Floor {floor}: Reprisal ({(close >= 2 && !brace ? $"{close} in reach" : big)}).");

        // The job's self-heal under half (Thrill of Battle, the Warrior's).
        if (hp < 0.5f && player.ClassJob.RowId is 3 or 21 && TryTankAction(am, ThrillOfBattle, player.GameObjectId))
            Note($"Floor {floor}: Thrill of Battle (HP {hp:P0}).");
    }

    private int lastTankPull = -1;

    /// <summary>
    /// A tank's pack size, pull by pull (four at most, more under Anointed): one at a time under 60% HP or with Rampart and the big one
    /// both on cooldown; four on any floor when HP is 85%+ and both are ready; the set's own size
    /// (Brain.TankPackPull) otherwise.
    /// </summary>
    private int TankPullNow()
    {
        var pull = TankPackPull;
        var player = GameActions.Player;
        var am = ActionManager.Instance();
        if (pull == 0 || player == null || am == null) return pull;
        var (_, bigMit, bigStatus) = TankKit(player.ClassJob.RowId, player.Level);
        bool Ready(uint action, uint status) => action != 0 && GameActions.Unlocked(action)
            // The cooldown itself, not GetActionStatus: that one says "no" during every GCD and animation lock, and the
            // pull flapped between three and one every few seconds.
            && (GameActions.HasStatus(status) || !am->IsRecastTimerActive(ActionType.Action, am->GetAdjustedActionId(action)));
        var rampart = Ready(Rampart, RampartStatus);
        var bigOne = Ready(bigMit, bigStatus);
        var hp = GameActions.HpRatio;
        // Plenty of instant potions make up for a defensive on cooldown: the packs go on with one of the two ready.
        // Not where one monster alone is hard: a potion a minute is far less than a pack takes there.
        var stocked = InstantPotions.Count >= InstantPotionRule.Plenty && floor < Dungeon.Current.HardAloneFrom;
        var why = "";
        // A dangerous monster already on us (an Ahriman's gazes keep us turned away while anything else pulled in hits
        // freely): that one alone, nothing more pulled in until it's dead.
        var danger = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0
                                                                                && InFight(n) && (Brain.BreaksPacks(n.BaseId) || KeptAtRange(n) || FoughtAlone(n) || IsMimic(n)));
        // No potions to fall back on (Item Penalty), or a berserk monster hitting half again as hard: one at a time.
        // A Damage Up every monster of the floor has counts too: a pack of those hits too hard to take at once.
        var berserk = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0
                                                                                 && InFight(n) && n.StatusList.Any(st => st.StatusId != 0 && IsBerserkStatus(st.StatusId)));
        var anointed = GameActions.HasStatus(Ids.Anointed);
        if (hp < (anointed ? AnointedRule.StopUnder : 0.6f)) { pull = 0; why = $"HP {hp:P0}"; }
        else if (danger != null) { pull = 0; why = $"{danger.En()} in the fight"; }
        else if (!anointed && (GameActions.ItemsBlocked || GameActions.HasStatus(Ids.ItemPenalty))) { pull = 0; why = "Item Penalty: no potions"; }
        else if (TwoToInterrupt()) { pull = 0; why = "two monsters whose blast needs the interrupt"; }
        else if (berserk != null) { pull = 0; why = $"{berserk.En()} hits harder (Berserk or Damage Up)"; }
        else if (anointed) { pull = AnointedRule.Pack(floor); why = "Anointed fills our HP"; }
        // With only one of the two big defensives left, a pull on top only from high HP.
        else if (!(rampart && bigOne) && hp < (stocked ? 0.7f : 0.85f) && GameActions.InCombat) { pull = 0; why = $"HP {hp:P0} with a defensive on cooldown"; }
        else if (!rampart && !bigOne && GameActions.Unlocked(Rampart)) { pull = 0; why = "defensives on cooldown"; }
        // Both ready and HP high: four, on any floor, unless this set already went badly (the brain's size under three).
        else if (rampart && bigOne && hp >= 0.85f && pull >= 3 && floor < Dungeon.Current.TankThreeFrom) { pull = 4; why = "HP high, defensives ready"; }
        // Two would be single-target for VBM's rotations (AoE starts at three): a set that went badly (the brain's 2) takes three only with both big defensives ready, else one at a time.
        if (pull == 2)
        {
            pull = rampart && bigOne || (stocked && (rampart || bigOne)) ? 3 : 0;
            why = pull == 0 ? "careful floors, a defensive on cooldown" : rampart && bigOne ? "careful floors, defensives ready" : "careful floors, one defensive ready and potions to spare";
        }
        if (pull != lastTankPull)
        {
            lastTankPull = pull;
            Plugin.Log.Info("Floor {Floor}: tank pull {Pull}{Why}", floor, pull == 0 ? "one at a time" : pull.ToString(),
                why.Length > 0 ? $" ({why})" : "");
            if (pull == 0 && why.Length > 0) Explain($"One monster at a time for now: {why}.");
        }
        return pull;
    }

    private DateTime lastGather = DateTime.MinValue;
    // The sleeper being pulled in: Tomahawk is a weaponskill and VBM keeps the GCD queue busy mid-fight, so the
    // game takes it only on some ticks (status 582 twice on floors 86 and 88): keep trying the same one for 3 s.
    private ulong gatherId;
    private DateTime gatherUntil = DateTime.MinValue;
    private DateTime lastGatherMiss = DateTime.MinValue;

    /// <summary>
    /// Packs don't form on their own past 70: the monsters sleep apart and VBM fights what it walked into, one or two at
    /// a time. In a fight with room for more, healthy and a defensive
    /// ready: the job's ranged pull on the nearest sleeping monster in reach, and it walks over into the AoE. Never a
    /// dangerous one, a Wraith or a Mimic, never past 3:00 on the floor.
    /// </summary>
    private void TankGather(DateTime now)
    {
        if (!TankPacks || Plan is not { MaxPull: > 0 } || !GameActions.InCombat || GameActions.IsDead || floorOverdue) return;
        // Cairn open: more monsters only cost time (unless the plan clears the floor).
        if (HeadingOut) return;
        var retrying = gatherId != 0 && now < gatherUntil;
        if ((!retrying && now - lastGather < TimeSpan.FromSeconds(GameActions.HasStatus(Ids.Anointed) ? 3 : 6)) || dodgeHeld || lookingAway || Halted || GameActions.Transformed) return;
        var player = GameActions.Player;
        if (player == null || GameActions.HpRatio < 0.75f) return;
        var want = TankPullNow();
        if (want < 3 || TooCrowded(player.Position)) return;
        var enemies = Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0).ToList();
        var onUs = enemies.Count(n => InFight(n));
        if (onUs == 0 || onUs >= want) return;
        // Already fighting a dangerous one (the Orthos Behemoth's meteor, a self-destruct): no company for it.
        if (enemies.Any(n => InFight(n) && Feared(n))) return;
        IBattleNpc? next = null;
        if (retrying)
            next = enemies.FirstOrDefault(n => n.GameObjectId == gatherId && !InFight(n)
                                               && (n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) == 0);
        if (next == null)
        {
            gatherId = 0;
            var sleepers = enemies
                .Where(n => n.IsTargetable && !InFight(n) && (n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) == 0
                            && !Feared(n)
                            && !IsWraith(n)
                            && !IsMimic(n)
                            // Not out of a group with something dangerous in it: the pull could bring that along.
                            && !enemies.Any(o => o.GameObjectId != n.GameObjectId && Feared(o)
                                                 && Vector3.Distance(o.Position, n.Position) < 12f))
                .OrderBy(n => Vector3.Distance(n.Position, player.Position))
                .ToList();
            next = sleepers.FirstOrDefault(GameActions.CanRangedPull);
            if (next == null)
            {
                if (now - lastGatherMiss > TimeSpan.FromSeconds(30))
                {
                    lastGatherMiss = now;
                    var near = sleepers.FirstOrDefault();
                    Plugin.Log.Debug("Floor {Floor}: {OnUs} on us, nothing to pull in ({Why})", floor, onUs,
                        near == null
                            ? "no safe sleeper left; unsafe: " + string.Join(", ", enemies.Where(n => !InFight(n) && n.IsTargetable)
                                .OrderBy(n => Vector3.Distance(n.Position, player.Position)).Take(4)
                                .Select(n => $"{n.En()} {Vector3.Distance(n.Position, player.Position):F0}y{(Feared(n) ? " dangerous" : "")}"))
                            : $"nearest safe sleeper {near.En()} {Vector3.Distance(near.Position, player.Position):F0} y");
                }
                return;
            }
            gatherId = next.GameObjectId;
            gatherUntil = now.AddSeconds(3);
        }
        lastGather = now;
        if (GameActions.RangedPull(next, out var status))
        {
            gatherId = 0;
            NoteChoice(Learning.ChoiceTopic.PullIn, fightRecorder.NumberOf(next.GameObjectId));
            Note($"Floor {floor}: {onUs} on us, pulling {next.En()} in too ({Vector3.Distance(next.Position, player.Position):F0} y).");
            Explain($"{onUs} on us and room for more: pulling {next.En()} in too.");
        }
        else if (now >= gatherUntil.AddMilliseconds(-250))
            Plugin.Log.Debug("Floor {Floor}: couldn't pull {Name} into the pack (status {Status})", floor, next.En(), status);
    }

    /// <summary>Asked for by the name it has at this level: the game turns down Vengeance once it's Damnation.</summary>
    private static bool TryTankAction(ActionManager* am, uint action, ulong target)
    {
        action = am->GetAdjustedActionId(action);
        return am->GetActionStatus(ActionType.Action, action, target) == 0 && am->UseAction(ActionType.Action, action, target);
    }
}
