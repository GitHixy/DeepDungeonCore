using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;
using AutoPalace.Game;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>A Paladin healing itself in a fight that goes badly (<see cref="ClemencyRule"/>): VBM never casts it.</summary>
public sealed unsafe partial class Runner
{
    private const uint ClemencyId = 3541, PaladinJob = 19;
    private DateTime lastClemencyTry = DateTime.MinValue;
    private DateTime clemencyNotedAt = DateTime.MinValue;

    private void UseClemency(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead || GameActions.Transformed || now - lastClemencyTry < TimeSpan.FromSeconds(0.1)) return;
        if (GameActions.Player is not { ClassJob.RowId: PaladinJob } player || player.IsCasting) return;
        lastClemencyTry = now;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.MaxHp > 0 && n.TargetObjectId == player.GameObjectId).ToList();
        var potionIn = InstantPotions.Count == 0 || GameActions.ItemsBlocked ? float.PositiveInfinity : GameActions.ItemRecastLeft(InstantPotions.Next.Id);
        if (!ClemencyRule.Worth(GameActions.HpRatio, player.CurrentMp, onUs.Count, onUs.Sum(n => (float)n.CurrentHp / n.MaxHp), potionIn)) return;
        // Moving breaks the cast.
        if (dodgeHeld || Navmesh.Busy || HitComing(player.Position)) return;
        var am = ActionManager.Instance();
        if (am == null) return;
        // 582 and 572: the global cooldown still rolls, and the game takes the spell for when it ends.
        if (am->GetActionStatus(ActionType.Action, ClemencyId, player.GameObjectId) is not (0 or 582 or 572)) return;
        var hp = GameActions.HpRatio;
        if (!am->UseAction(ActionType.Action, ClemencyId, player.GameObjectId) || now - clemencyNotedAt < TimeSpan.FromSeconds(2)) return;
        clemencyNotedAt = now;
        Note($"Floor {floor}: Clemency at HP {hp:P0} ({onUs.Count} on us).");
    }
}
