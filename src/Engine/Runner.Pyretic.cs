using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>Standing still, with no target and no action of any kind, while <see cref="PyreticRule"/> asks for it.</summary>
public sealed partial class Runner
{
    /// <summary>Every Pyretic of the game: they differ in how long they last and what they take.</summary>
    private static readonly uint[] PyreticStatuses = [639, 960, 1049, 1133, 1599, 3522];

    private bool pyreticHeld;
    /// <summary>One is about to hold us in the open: the moment for a stone or the invulnerability.</summary>
    private bool heatInTheOpen;
    private DateTime pyreticCastSeen = DateTime.MinValue;

    /// <summary>
    /// True while nothing else may run this tick. The target goes too: the auto-attacks count as actions, and the game
    /// turns us to face it. On boss floors VBM's module knows its own.
    /// </summary>
    private bool StandStillForPyretic(DateTime now)
    {
        heatInTheOpen = false;
        if (Snap.IsBossFloor || GameActions.IsDead || GameActions.Player is not { } player)
        {
            EndBehindWall();
            EndPyretic();
            return false;
        }

        var caster = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && n.CastActionId != 0
                        && !(n.GameObjectId == lastControlledId && now - lastControl < TimeSpan.FromSeconds(1.5))
                        && Vector3.Distance(n.Position, player.Position) < 40f
                        && Learning.Bestiary.Ability(n.CastActionId) is { Pyretic: true })
            .MinBy(CastLeft);
        float? left = caster == null ? null : CastLeft(caster);
        if (left <= PyreticRule.StopAt) pyreticCastSeen = now;
        var since = (float)(now - pyreticCastSeen).TotalSeconds;
        var debuffed = PyreticStatuses.Any(GameActions.HasStatus);
        // Another area that lands while we couldn't move any more: a Cama's Claw and Tail takes 244% of a tank's HP.
        var other = left is not { } until || debuffed ? null
            : Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId != caster!.GameObjectId
                && PyreticRule.LandsMeanwhile(CastLeft(n), until) && WouldHit(n, player.Position)
                && Learning.Bestiary.Ability(n.CastActionId) is not { Pyretic: true });
        if (other != null && left <= PyreticRule.LastChance && floor >= Dungeon.Current.AreasKillFrom && RaiseInvuln(now))
            Note($"Floor {floor}: {ActionName(other.CastActionId)} from the {other.En()} lands while we can't move, invulnerability up.");
        if (!pyreticHeld && !debuffed && other == null && left is { } time && HideFromPyretic(caster!, time, now, player))
        {
            if (left <= PyreticRule.StopAt && Plugin.TargetManager.Target != null) Plugin.TargetManager.Target = null;
            return true;
        }
        heatInTheOpen = !pyreticHeld && !debuffed && caster != null && PyreticRule.InTheOpen(left, heatHeld || heatSearch != null, StunReady(caster));
        if (heatInTheOpen && PyreticRule.WorthInvuln(heatInTheOpen, left!.Value, OnUs(player)) && RaiseInvuln(now))
            Note($"Floor {floor}: {ActionName(caster!.CastActionId)} will hold us still in the open with {OnUs(player)} on us, invulnerability up.");
        var leaving = other != null || !pyreticHeld && dodgeHeld && Navmesh.Busy && dodgeCaster != caster?.GameObjectId;
        if (!PyreticRule.StandStill(left, since, debuffed, leaving))
        {
            EndPyretic();
            EndBehindWall();
            return false;
        }

        if (!pyreticHeld)
        {
            pyreticHeld = true;
            EndLookAway();
            EndDodge();
            Halt("pyretic", true);
            if (caster != null || debuffed)
                Note($"Floor {floor}: {(caster == null ? "Pyretic on us" : $"{ActionName(caster.CastActionId)} from the {caster.En()}")}, no move and no action until it's over.");
            else Plugin.Log.Debug("Floor {Floor}: that cast is over, a second to see whether it left Pyretic on us", floor);
        }
        if (Navmesh.Busy) Navmesh.Stop();
        if (Plugin.TargetManager.Target != null) Plugin.TargetManager.Target = null;
        return true;
    }

    private static int OnUs(IGameObject player)
        => Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId);

    private void EndPyretic()
    {
        if (!pyreticHeld) return;
        pyreticHeld = false;
        Halt("pyretic", false);
    }
}
