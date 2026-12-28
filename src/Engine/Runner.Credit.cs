using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>The last monster of a fight is dead but its kill doesn't count yet: no new one until it does (<see cref="CreditRule"/>).</summary>
public sealed partial class Runner
{
    private ulong creditFor;
    private DateTime creditSince = DateTime.MinValue;

    private bool WaitForCredit(DateTime now)
    {
        if (!GameActions.InCombat || Snap.IsBossFloor || GameActions.Transformed || GameActions.Player is not { } player) return false;
        var enemies = Plugin.ObjectTable.OfType<IBattleNpc>().Where(GameActions.IsEnemy).ToList();
        var dying = enemies.FirstOrDefault(n => n.IsDead && n.CurrentHp > 0 && GameActions.FlatDistance(n.Position, player.Position) < 40f);
        if (dying == null) return false;
        if (creditFor != dying.GameObjectId) { creditFor = dying.GameObjectId; creditSince = now; }
        var others = enemies.Count(n => !n.IsDead && n.CurrentHp > 0 && (InFight(n) || n.TargetObjectId == player.GameObjectId));
        if (!CreditRule.Wait((now - creditSince).TotalSeconds, others, Snap.PassageActive, passageKills, CairnQuotaMin, Snap.PassageProgress)) return false;
        if (creditSince == now) Plugin.Log.Debug("Floor {Floor}: {Name} is dead but doesn't count yet, no new fight until it does", floor, dying.En());
        Vbm.PickNoTargets(Config.VbmPreset);
        DropIdleTarget();
        return true;
    }
}
