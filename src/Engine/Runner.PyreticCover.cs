using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Out of sight of a Passions' Heat: behind a wall as it lands, neither the hit nor its debuff comes. With no wall in reach
/// <see cref="StandStillForPyretic"/> does what it can.
/// </summary>
public sealed unsafe partial class Runner
{
    private const string BehindAWall = "out of sight";

    private bool heatHeld;
    /// <summary>Behind the wall and still fighting from there.</summary>
    private bool heatFights;
    /// <summary>The cast looked at last: its caster and when it began, to tell one from the next.</summary>
    private (ulong Id, DateTime Began) heatCast;
    private StepSearch? heatSearch;
    private Vector3? heatGoal;
    private bool heatNoWall;

    /// <summary>True while walking behind a wall, or waiting there for the cast to end.</summary>
    private bool HideFromPyretic(IBattleNpc caster, float left, DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        var began = now - TimeSpan.FromSeconds(caster.CurrentCastTime);
        if (heatCast.Id != caster.GameObjectId || (began - heatCast.Began).Duration() > TimeSpan.FromSeconds(1.5))
        {
            heatCast = (caster.GameObjectId, began);
            heatSearch = null;
            heatGoal = null;
            heatNoWall = Bestiary.Ability(caster.CastActionId) is not { LineOfSight: true };
        }
        if (heatNoWall || !GameActions.InCombat || GameActions.Incapacitated || GameActions.Transformed || dodgeHeld && !heatHeld
            || !PyreticRule.WorthHiding((float)caster.CurrentHp / Math.Max(1, caster.MaxHp), StunReady(caster), caster.CurrentCastTime)) return false;

        var at = player.Position;
        List<IBattleNpc> casters = [.. Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && n.CastActionId != 0
            && Vector3.Distance(n.Position, at) < 40f && Bestiary.Ability(n.CastActionId) is { Pyretic: true } && PyreticRule.LandsMeanwhile(CastLeft(n), left))];
        bool Behind(Vector3 spot) => casters.All(n => Covered(n.Position, spot));

        if (Behind(at) && (heatGoal is not { } end || !Navmesh.Following || GameActions.FlatDistance(at, end) < 0.5f || left < 0.6f))
        {
            if (left > PyreticRule.StopAt) FightBehindWall();
            else HoldBehindWall();
            if (Navmesh.Busy) Navmesh.Stop();
            return true;
        }
        if (heatGoal is { } goal)
        {
            // Stopped short of it, or one of them moved: standing still is what's left.
            if (left > PyreticRule.OutBy && Navmesh.Following && !DodgeStalled(at, now) && Behind(goal)) return true;
            return NoWall("the way behind the wall was cut short");
        }

        var reach = PyreticRule.WalkBehindWall(left, RunSpeed);
        if (reach < 1f) return NoWall(null);
        var areas = AreasBeingCast().ConvertAll(a => a.Zone);
        heatSearch ??= new(at, reach, StepsFrom(at, reach, TrapsMatter ? TrapSpots() : null), spot => Behind(spot) && areas.All(z => z.Safe(spot))
            && casters.All(n => Hidden(n.Position, spot + Vector3.Normalize(new Vector3(spot.X - n.Position.X, 0.001f, spot.Z - n.Position.Z)) * 1.5f)));
        var started = Stopwatch.GetTimestamp();
        // The fight goes on while it looks.
        if (!heatSearch.Run(() => Stopwatch.GetElapsedTime(started).TotalMilliseconds > 10)) return false;
        if (heatSearch.Path is not { } path) return NoWall(null);
        // The search began a few frames ago, and what it found must still be in time.
        var length = path.Prepend(at).Zip(path, GameActions.FlatDistance).Sum();
        // Next to a sleeping one, or across a patrol: one more of them is worse than the hit.
        if (length > reach || AggroOnPath(at, path, path[^1]).Count > 0 || FreeWalkers().Any(w => w.Passes(path[^1], AggroReach, length / RunSpeed))) return NoWall(null);

        HoldBehindWall();
        heatGoal = dodgeGoal = path[^1];
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, behind a wall {length:F0} y away, {left:F1} s left.");
        Navmesh.Follow(path);
        return true;

        bool NoWall(string? why)
        {
            heatNoWall = true;
            heatSearch = null;
            heatGoal = null;
            if (why != null) Plugin.Log.Debug("Floor {Floor}: {Why}, {Left:F1} s left", floor, why, left);
            return false;
        }
    }

    private void HoldBehindWall()
    {
        BeginBehindWall();
        if (!halts.Contains(BehindAWall)) Halt(BehindAWall, true);
        heatFights = false;
    }

    /// <summary>
    /// In place with time left: only the steps are ours, the attacks and defensives go on until <see cref="PyreticRule.StopAt"/>. With
    /// everything held for the whole cast, a Humbaba next to us had five seconds of us doing nothing.
    /// </summary>
    private void FightBehindWall()
    {
        BeginBehindWall();
        if (heatFights) return;
        heatFights = true;
        Halt(BehindAWall, false);
        Vbm.HoldStill(Config.VbmPreset);
        Vbm.Set("AIConfig", "ForbidMovement", "true");
    }

    private void BeginBehindWall()
    {
        if (heatHeld) return;
        heatHeld = true;
        heatFights = false;
        EndLookAway();
        EndDodge();
        Navmesh.Stop();
    }

    private void EndBehindWall()
    {
        if (!heatHeld) return;
        heatHeld = false;
        heatFights = false;
        heatGoal = null;
        heatSearch = null;
        Navmesh.Stop();
        Vbm.LetWalk();
        Halt(BehindAWall, false);
        if (!Halted && !dodgeHeld && !dragHeld && DungeonMovementHold() == null) Vbm.Set("AIConfig", "ForbidMovement", "false");
    }

    /// <summary>Our stun can still end this cast: better than any wall.</summary>
    private bool StunReady(IBattleNpc n)
    {
        uint stun = GameActions.Role switch { "Tank" => LowBlow, "Melee" => LegSweep, _ => 0 };
        return stun != 0 && GameActions.Unlocked(stun) && !GameActions.HasStatus(Ids.Amnesia) && !stunProof.Contains(n.NameId)
               && (Bestiary.Get(n.NameId, floor)?.Stun ?? false) && !ActionManager.Instance()->IsRecastTimerActive(ActionType.Action, stun);
    }
}
