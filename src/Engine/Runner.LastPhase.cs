using System;
using System.Linq;
using AutoPalace.Dungeons;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>What is kept for a boss's last phase (<see cref="LastPhaseRule"/>).</summary>
public sealed unsafe partial class Runner
{
    private DateTime bossEngagedAt = DateTime.MinValue;
    private bool lastPhaseBegun;

    private LastPhase? BossLastPhase => Snap.IsBossFloor && bossEngaged ? Dungeon.Current.LastPhaseOf(floor) : null;

    private float BossHpLeft()
        => Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId == bossActorId) is { MaxHp: > 0 } boss
            ? (float)boss.CurrentHp / boss.MaxHp : 1f;

    private double SecondsToLastPhase(LastPhase phase)
        => LastPhaseRule.SecondsTo(BossHpLeft(), (DateTime.UtcNow - bossEngagedAt).TotalSeconds, phase.From);

    private bool KeepInvulnFor(LastPhase phase)
    {
        var am = ActionManager.Instance();
        var player = Game.GameActions.Player;
        if (am == null || player == null || InvulnFor(player.ClassJob.RowId, player.Level) is not (> 0 and var action)) return false;
        return lastPhaseBegun || LastPhaseRule.KeepInvuln(SecondsToLastPhase(phase), am->GetRecastTime(ActionType.Action, action));
    }
}
