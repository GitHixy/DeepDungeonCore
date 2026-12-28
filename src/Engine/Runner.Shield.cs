using System;
using System.Linq;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>Presses the short shield of the DPS jobs that have one (<see cref="ShieldRule"/>).</summary>
public sealed unsafe partial class Runner
{
    private DateTime shieldedUntil = DateTime.MinValue;

    private void UseOwnShield(DateTime now)
    {
        if (now < shieldedUntil || !GameActions.InCombat || GameActions.IsDead || GameActions.Transformed) return;
        if (GameActions.Player is not { IsCasting: false } player || ShieldRule.For(player.ClassJob.RowId) is not { } shield) return;
        var am = ActionManager.Instance();
        if (am == null || am->AnimationLock > 0.05f) return;
        var action = am->GetAdjustedActionId(shield.Action);
        // Not learned yet, on recast, or a Summoner without Carbuncle: the game says no.
        if (am->GetActionStatus(ActionType.Action, action) != 0) return;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.MaxHp > 0 && n.TargetObjectId == player.GameObjectId)
            .ToList();
        var inReach = onUs.Count(n => GameActions.FlatDistance(n.Position, player.Position) <= n.HitboxRadius + shield.Reach);
        if (!shield.Worth(GameActions.HpRatio, inReach, onUs.Sum(n => (float)n.CurrentHp / n.MaxHp))) return;
        if (!am->UseAction(ActionType.Action, action, player.GameObjectId)) return;
        shieldedUntil = now + TimeSpan.FromSeconds(shield.Lasts);
        Plugin.Log.Debug("Floor {Floor}: {Name} at HP {Hp:P0}, {OnUs} on us", floor, shield.Name, GameActions.HpRatio, onUs.Count);
    }
}
