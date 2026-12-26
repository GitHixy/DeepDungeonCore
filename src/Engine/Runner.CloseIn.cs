using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// A monster VBM fights from out of its reach can be hit for free while witched and while it casts, and VBM often stands
/// off all the same. We walk up to it ourselves, until it turns back or its cast is about to land.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>What VBM keeps clear of around such a monster, past its hitbox.</summary>
    private const float StandOff = 5.5f;

    private bool closingIn;
    private Vector3 closeInGoal;

    private void CloseInOnSlow()
    {
        if (CloseInSpot() is not { } goal)
        {
            if (!closingIn) return;
            closingIn = false;
            if (!coverHeld) Vbm.LetWalk();
            // A dodge or a halt that took over sets VBM's walking as it needs it.
            if (dodgeHeld || Halted) return;
            Navmesh.Stop();
            Vbm.Set("AIConfig", "ForbidMovement", "false");
            return;
        }
        var at = GameActions.Player!.Position;
        if (!closingIn) Note($"Floor {floor}: {(Plugin.TargetManager.Target as IBattleNpc)?.En()} can be hit safely for now, going in.");
        closingIn = true;
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        // Its rotation walks too, to where it thinks we should stand.
        Vbm.HoldStill(Config.VbmPreset);
        if (GameActions.FlatDistance(at, goal) < 0.5f)
        {
            if (Navmesh.Busy) Navmesh.Stop();
            return;
        }
        if (Navmesh.Busy && GameActions.FlatDistance(goal, closeInGoal) < 1.5f) return;
        closeInGoal = goal;
        Navmesh.MoveTo(goal);
    }

    /// <summary>Where to stand to hit the target, or null when VBM's own walking will do or it isn't safe.</summary>
    private Vector3? CloseInSpot()
    {
        var player = GameActions.Player;
        if (player == null || !GameActions.InCombat || GameActions.IsDead || GameActions.Transformed || Snap.IsBossFloor || dodgeHeld || lookingAway
            || Halted || dragHeld || passageHold || GameActions.Role is not ("Tank" or "Melee") || DungeonMovementHold() != null) return null;
        if (Plugin.TargetManager.Target is not IBattleNpc { IsDead: false } target)
        {
            // Alone with it, VBM can be left without a target.
            if (Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => KeptAtRange(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId
                    && Vector3.Distance(n.Position, player.Position) < 25f) is not { } near) return null;
            Plugin.TargetManager.Target = target = near;
        }
        if (!GameActions.IsEnemy(target) || !InFight(target)) return null;

        var at = player.Position;
        var away = at - target.Position;
        away.Y = 0;
        var distance = away.Length();
        var reach = target.HitboxRadius + player.HitboxRadius + 2f;
        // Once there, anywhere we can still hit from is fine: a walk ends a little short of its goal.
        var spot = distance <= (closingIn ? reach + 0.8f : reach) || distance < 0.1f ? at : target.Position + away * (reach / distance);
        var slow = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => KeptAtRange(n) && !n.IsDead && Vector3.Distance(n.Position, spot) < n.HitboxRadius + StandOff).ToList();
        // None there: VBM walks up by itself. One back to its own shape: its attacks are why VBM stands off.
        // The walk in must leave time to hit.
        var walk = closingIn ? 0 : GameActions.FlatDistance(at, spot) / RunSpeed + 1f;
        if (slow.Count == 0 || !slow.All(n => (n.IsCasting && CastLeft(n) > KeptAtRangeLeave + walk)
                                              || n.StatusList.Any(s => Ids.Disabling.Contains(s.StatusId) && s.RemainingTime > 1.5f + walk))) return null;
        if (AreasBeingCast().Any(a => !a.Zone.Safe(spot) || !a.Zone.Safe(at))) return null;
        return Walls.Clear(at, spot) ? spot : null;
    }
}
