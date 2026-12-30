using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Stopping a monster's cast, with whatever this role has: an interrupt (tanks' Interject, ranged
/// Head Graze) on anything the game lets us interrupt, a stun (tanks' Low Blow, melee Leg Sweep) on
/// a dangerous cast of a monster the bestiary says can be stunned. Casters and healers have neither:
/// for them the bestiary still feeds the potion and invulnerability timing.
/// </summary>
public sealed unsafe partial class Runner
{
    private const uint Interject = 7538, LowBlow = 7540, LegSweep = 7863, HeadGraze = 7551;
    /// <summary>
    /// The Orthos Spriggan's (42-45), about 20 s into the fight: from then on its hardest hit comes with every attack, up to
    /// 30% of a DPS's HP every 3 s. By name, since the bestiary has it under another action.
    /// </summary>
    private const string SelfHaste = "Haste";
    /// <summary>
    /// The Heaven-on-High Yuki's draw-in (26-29): 30 y of reach, through traps and other monsters, with a cone right after.
    /// Not the other draw-ins: over 700 in the recordings of the Palace and Orthos cost next to nothing, dodged as usual.
    /// </summary>
    private const string LongDrawIn = "Enter Night";
    private DateTime lastControl = DateTime.MinValue;
    private DateTime lastControlScan = DateTime.MinValue;
    /// <summary>The monster we last interrupted or stunned: its cast still shows for a moment after.</summary>
    private ulong lastControlledId;

    /// <summary>
    /// A cast that an interrupt, ours or VBM's, is about to stop or just stopped: it shows for a moment after, and running
    /// from it is for nothing. One still going a second later is dodged as usual.
    /// </summary>
    /// <remarks>
    /// The tanks' interrupt reaches 3 y: running to cover from the first moment leaves it behind. In reach of a blast to
    /// hide from it gets longer: an animation can hold it back for a second, and what's left is still a walk to cover.
    /// </remarks>
    private static bool InterruptUnderWay(IBattleNpc n)
    {
        uint interrupt = GameActions.Role switch { "Tank" => Interject, "Ranged" => HeadGraze, _ => 0 };
        if (interrupt == 0 || !n.IsCastInterruptible || !GameActions.Unlocked(interrupt) || GameActions.HasStatus(Ids.Amnesia)) return false;
        var am = ActionManager.Instance();
        return am->IsRecastTimerActive(ActionType.Action, interrupt)
            ? am->GetRecastTimeElapsed(ActionType.Action, interrupt) < 1f
            : BlastToInterject(n) ? InterjectGap(n) <= 0f && n.CurrentCastTime < 1.5f
            : n.CurrentCastTime < 0.6f;
    }

    /// <summary>One that nothing but the interrupt stops, and it will be ready before the cast ends.</summary>
    private static bool InterruptComing(IBattleNpc n)
    {
        uint interrupt = GameActions.Role switch { "Tank" => Interject, "Ranged" => HeadGraze, _ => 0 };
        if (interrupt == 0 || !n.IsCastInterruptible || !GameActions.Unlocked(interrupt) || GameActions.HasStatus(Ids.Amnesia) || Bestiary.Ability(n.CastActionId) is not { KillsThroughWalls: true }) return false;
        // A tank's reaches 3 y: only from close by.
        if (GameActions.Role == "Tank" && InterjectGap(n) > 6f) return false;
        var am = ActionManager.Instance();
        var left = am->IsRecastTimerActive(ActionType.Action, interrupt)
            ? am->GetRecastTime(ActionType.Action, interrupt) - am->GetRecastTimeElapsed(ActionType.Action, interrupt) : 0f;
        return InterruptRule.BackInTime(left, CastLeft(n));
    }

    /// <summary>The interrupt and the stun wait for a cast that nothing else stops, of this monster or another in the fight, unless this is it.</summary>
    private bool InterruptOrDie(IBattleNpc caster, BeastAbility? cast)
        => cast is not { KillsThroughWalls: true } && GameActions.Player is { } me && Plugin.ObjectTable.OfType<IBattleNpc>()
            .Any(n => GameActions.IsEnemy(n) && !n.IsDead && (n.GameObjectId == caster.GameObjectId || InFight(n)) && Vector3.Distance(n.Position, me.Position) < 40f
                      && (Bestiary.Get(n.NameId, floor)?.Abilities.Any(a => a.KillsThroughWalls) ?? false));

    /// <summary>A blast to hide from, long enough for a tank to get to its caster and interrupt it.</summary>
    private static bool BlastToInterject(IBattleNpc n)
        => GameActions.Role == "Tank" && !GameActions.HasStatus(Ids.Amnesia) && n.IsCastInterruptible && n.TotalCastTime >= 3.5f && Bestiary.Ability(n.CastActionId) is { HideFrom: true };

    /// <summary>
    /// A blast the interrupt can still stop, ready and in time. Nothing else is pressed until it has gone out: each defensive's animation holds
    /// it back, and one after the other they took all of the cast (Quake, 41-44).
    /// </summary>
    private static bool InterjectComesFirst(IBattleNpc n)
        => GameActions.Role == "Tank" && n.IsCastInterruptible && GameActions.Unlocked(Interject) && !GameActions.HasStatus(Ids.Amnesia)
           && Bestiary.Ability(n.CastActionId) is { HideFrom: true } or { KillsThroughWalls: true }
           && !ActionManager.Instance()->IsRecastTimerActive(ActionType.Action, Interject)
           && InterruptRule.WorthAStep(InterjectGap(n), CastLeft(n), RunSpeed);

    /// <summary>Yalms between us and Interject's reach of it.</summary>
    private static float InterjectGap(IBattleNpc n)
        => GameActions.Player is { } me ? GameActions.FlatDistance(me.Position, n.Position) - me.HitboxRadius - n.HitboxRadius - 3f : float.MaxValue;

    /// <summary>
    /// Interject is ready and its caster a few steps away: up to it, with no wall, trap or sleeping monster on the way. The
    /// interrupt itself goes out as soon as it reaches. False: cover, as usual.
    /// </summary>
    private bool StepUpToInterject(IBattleNpc caster, Vector3 at, DateTime now)
    {
        if (!BlastToInterject(caster) || !GameActions.Unlocked(Interject)
            || ActionManager.Instance()->IsRecastTimerActive(ActionType.Action, Interject)) return false;
        var gap = InterjectGap(caster);
        if (!InterruptRule.WorthAStep(gap, CastLeft(caster), RunSpeed)) return false;
        if (gap <= 0f)
        {
            HoldFor(caster, at, now);
            if (Navmesh.Busy) Navmesh.Stop();
            return true;
        }
        var goal = Vector3.Lerp(at, caster.Position, (gap + 0.7f) / Math.Max(GameActions.FlatDistance(at, caster.Position), 0.1f));
        if (!Walls.Clear(at, goal) || !StraightLineClear(at, goal) || DodgeSpot.Wakes(at, goal, Sleepers(at))) return false;
        var fresh = !dodgeHeld || dodgeCaster != caster.GameObjectId;
        HoldFor(caster, at, now);
        if (fresh) Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, up to it for the interrupt ({gap:F0} y).");
        if (fresh || !Navmesh.Busy || GameActions.FlatDistance(goal, dodgeGoal) > 1f)
        {
            dodgeGoal = goal;
            BossMoveTo(goal, 1f);
        }
        return true;
    }

    /// <summary>
    /// Monsters (by name) a stun did nothing to, whatever the bestiary says: the Orthos Acheron, the Deep Palace Effigy. The
    /// stun is kept for another one from then on.
    /// </summary>
    private readonly HashSet<uint> stunProof = [];
    /// <summary>Stunned before: the game lets each further one in a row do less, that says nothing about the monster.</summary>
    private readonly HashSet<ulong> stunnedBefore = [];
    private (ulong Id, uint Cast, uint Stun, DateTime At)? stunTried;
    private (uint Action, string Cast, DateTime At)? controlAsked;

    /// <summary>The game can take the call and never do it: no cooldown running, so it's asked again at once.</summary>
    private void CheckControl(DateTime now)
    {
        if (controlAsked is not { } asked || now - asked.At < TimeSpan.FromSeconds(0.35)) return;
        controlAsked = null;
        if (ActionManager.Instance()->IsRecastTimerActive(ActionType.Action, asked.Action)) return;
        lastControl = DateTime.MinValue;
        var target = lastControlledId;
        lastControlledId = 0;
        var am = ActionManager.Instance();
        Plugin.Log.Info("Floor {Floor}: the game dropped {Action} on {Cast}, asking again (status {Status}, {Dist:F1} y, queued {Queued} {QueuedId}, animation lock {Lock:F2}).",
            floor, ActionName(asked.Action), asked.Cast, am->GetActionStatus(ActionType.Action, asked.Action, target),
            Plugin.ObjectTable.SearchById(target) is { } t && GameActions.Player is { } me ? GameActions.FlatDistance(t.Position, me.Position) - t.HitboxRadius : -1f,
            am->ActionQueued, am->QueuedActionId, am->AnimationLock);
    }

    private void CheckStun(DateTime now)
    {
        if (stunTried is not { } tried || now - tried.At < TimeSpan.FromSeconds(0.9)) return;
        stunTried = null;
        // The game can take the call and never do it: no cooldown running, no stun went out.
        if (!ActionManager.Instance()->IsRecastTimerActive(ActionType.Action, tried.Stun))
        {
            lastControlledId = 0;
            return;
        }
        var n = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId == tried.Id);
        var first = stunnedBefore.Add(tried.Id);
        // The same cast still going, not one begun since.
        if (n is not { IsDead: false, IsCasting: true } || n.CastActionId != tried.Cast || n.CurrentCastTime < (now - tried.At).TotalSeconds) return;
        if (!first || !stunProof.Add(n.NameId)) return;
        lastControlledId = 0;
        Note($"Floor {floor}: the {n.En()} can't be stunned, no more stuns on it.");
    }

    private void ControlCasts(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead) return;
        if (now - lastControlScan < TimeSpan.FromMilliseconds(150)) return;
        lastControlScan = now;
        CheckStun(now);
        CheckControl(now);
        if (now - lastControl < TimeSpan.FromSeconds(1)) return;
        // Transformed, the action bar isn't ours.
        if (GameActions.Transformed) return;
        var player = GameActions.Player;
        if (player == null) return;

        var role = GameActions.Role;
        uint interrupt = role switch { "Tank" => Interject, "Ranged" => HeadGraze, _ => 0 };
        uint stun = role switch { "Tank" => LowBlow, "Melee" => LegSweep, _ => 0 };
        if (interrupt == 0 && stun == 0) return;

        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>()
                     .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && n.CastActionId != 0)
                     .OrderBy(n => Vector3.Distance(n.Position, player.Position)))
        {
            if (Vector3.Distance(n.Position, player.Position) > 30f) break;
            // Nearly done: too late to stop it, the invulnerability/potion logic takes it from here.
            if (n.TotalCastTime - n.CurrentCastTime < 0.3f) continue;
            // Just stopped, its cast only still shows: the other one is for the next monster.
            if (n.GameObjectId == lastControlledId && now - lastControl < TimeSpan.FromSeconds(1.5)) continue;

            var name = ActionName(n.CastActionId);
            var beast = Bestiary.Get(n.NameId, floor);
            var book = Bestiary.Ability(beast, n.CastActionId);
            // A gaze is looked away from. One whose caster also has a blast to interrupt (the Heaven-on-High Naga's Baleful
            // Roar, 51-54, most of our HP) leaves the interrupt and the stun for that.
            if (book?.Gaze == true && (beast?.Abilities.Any(a => a.KeepsInterrupt) ?? false)) continue;
            var hurts = Math.Max(Brain.ExpectedHit(name), book?.MaxHpShare ?? 0);
            var dangerous = hurts >= 0.2 || book is { EnrageAt: > 0 } || KnownDeadly(name) || Config.DeadlyCasts.ContainsKey(n.CastActionId)
                            || (book?.Note.Contains("inflicts", StringComparison.OrdinalIgnoreCase) ?? false)
                            // Tailwind: another monster hits twice as hard for a minute.
                            || (book?.Note.Contains("grants damage up", StringComparison.OrdinalIgnoreCase) ?? false)
                            || name.Equals(SelfHaste, StringComparison.OrdinalIgnoreCase)
                            || name.Equals(LongDrawIn, StringComparison.OrdinalIgnoreCase);

            // Anything interruptible: the cast is lost for them, the 30s cooldown is all it costs us.
            // Charybdis (90% of max HP) can be interrupted: with such a monster in the fight, only dangerous casts
            // get the interrupt. With a Scream-caster (Wraiths) in the fight, the interrupt waits for Scream unless
            // the cast is worse: Terror leaves us with no actions, not even a pomander.
            var lockdown = IsLockdown(name, book);
            var kept = !lockdown && hurts < 0.5 && LockdownInFight(n);
            if (interrupt != 0 && (n.IsCastInterruptible || (book?.Interruptible ?? false)) && !kept
                && InterruptRule.MaySpend(dangerous || lockdown, book?.KeepsInterrupt ?? false, InterruptReserved(n), InterruptOrDie(n, book)) && TryControl(interrupt, n, name, "interrupt", now))
                return;

            // A dangerous cast of a monster that can be stunned: a stun ends it. Scream also gets the stun when
            // the interrupt is on cooldown: if the stun doesn't take, 25s of Low Blow is all it cost.
            // Where every area kills, so does one that leaves no room next to another.
            var oneTooMany = floor >= Dungeon.Current.AreasKillFrom && book is { GetOut: true } or { GetIn: true } or { Directional: true }
                             && AreasBeingCast(n.GameObjectId).Count > 0;
            if (stun != 0 && (dangerous || lockdown || oneTooMany) && ((beast?.Stun ?? false) || lockdown) && !stunProof.Contains(n.NameId)
                && !InterruptUnderWay(n) && !InterruptOrDie(n, book)
                && (book is { EnrageAt: > 0 } || lockdown || hurts >= 0.5 || !EnrageSoon())
                && TryControl(stun, n, name, "stun", now))
            {
                stunTried = (n.GameObjectId, n.CastActionId, stun, now);
                return;
            }
        }
    }

    /// <summary>
    /// Casts that take our actions away (Terror, petrification): worse than most hits when a pack is on us. The Ahriman's
    /// Level 5 Petrify (131-140) petrifies for 15 s, deadly with a pack on us: the interrupt and the stun are kept for it
    /// instead of going on its Stone.
    /// </summary>
    private static readonly string[] LockdownCasts = ["Scream", "Terror", "Level 5 Petrify"];

    private static bool IsLockdown(string name, BeastAbility? book)
        => LockdownCasts.Any(c => name.Equals(c, StringComparison.OrdinalIgnoreCase))
           || (book?.Note.Contains("terror", StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>One in the fight that a stun works on is close to the HP its enrage comes at.</summary>
    private bool EnrageSoon()
        => Plugin.ObjectTable.OfType<IBattleNpc>().Any(m => GameActions.IsEnemy(m) && !m.IsDead && m.MaxHp > 0 && InFight(m) && !stunProof.Contains(m.NameId)
            && Bestiary.Get(m.NameId, floor) is { Stun: true } b
            && b.Abilities.Any(a => InterruptRule.StunWaits((float)m.CurrentHp / m.MaxHp, a.EnrageAt)));

    /// <summary>Another monster in the fight, within 30y, that can cast a lockdown (Wraiths' Scream).</summary>
    private bool LockdownInFight(IBattleNpc caster)
    {
        var player = GameActions.Player;
        if (player == null) return false;
        foreach (var m in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (m.GameObjectId == caster.GameObjectId || !GameActions.IsEnemy(m) || m.IsDead) continue;
            if ((m.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) == 0) continue;
            if (Vector3.Distance(m.Position, player.Position) > 30f) continue;
            if (IsWraith(m)) return true;
            if (Bestiary.Get(m.NameId, floor)?.Abilities.Any(a => IsLockdown(ActionName(a.ActionId), a)) ?? false) return true;
        }
        return false;
    }

    private bool TryControl(uint action, IBattleNpc target, string castName, string what, DateTime now)
    {
        if (!GameActions.Unlocked(action)) return false;
        var am = ActionManager.Instance();
        // During another action's animation, its last instant included, the game only puts the call in its queue, says yes,
        // and VBM's next action takes its place there.
        if (am == null || am->AnimationLock > 0f) return false;
        // 0 = ready. It says nothing of the distance: from too far the call is taken and nothing goes out.
        if (am->GetActionStatus(ActionType.Action, action, target.GameObjectId) != 0 || !GameActions.Reaches(action, target)) return false;
        if (!am->UseAction(ActionType.Action, action, target.GameObjectId)) return false;
        if (am->ActionQueued && am->QueuedActionId == action)
            Plugin.Log.Debug("Floor {Floor}: {Action} went into the game's queue", floor, ActionName(action));
        lastControl = now;
        lastControlledId = target.GameObjectId;
        controlAsked = (action, castName, now);
        Note($"Floor {floor}: {ActionName(action)} on {target.En()} ({what} {castName}).");
        Explain($"{ActionName(action)} on {target.En()}: {what} {castName}.");
        return true;
    }
}
