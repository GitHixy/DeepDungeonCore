using System;
using System.Linq;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Physical ranged (Bard, Machinist, Dancer) have no invulnerability and no stun: what keeps them alive
/// solo is Second Wind, the Dancer's Curing Waltz and the party mitigation (Troubadour, Shield Samba, Tactician).
/// VBM's solo rotation is built for damage, so these go up from here when a fight goes badly.
/// </summary>
public sealed unsafe partial class Runner
{
    private const uint SecondWind = 7541;
    private const uint CuringWaltz = 16015;   // Dancer, level 52
    private const uint ShieldSamba = 16012;   // Dancer, level 56
    private const uint Tactician = 16889;     // Machinist, level 56
    private const uint Troubadour = 7405;     // Bard, level 62
    private DateTime lastRangedKitTry = DateTime.MinValue;

    private void UseRangedKit(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead || now - lastRangedKitTry < TimeSpan.FromSeconds(0.8)) return;
        if (GameActions.Transformed) return;
        var player = GameActions.Player;
        if (player == null) return;
        var job = player.ClassJob.RowId;
        if (job is not (23 or 31 or 38)) return;
        lastRangedKitTry = now;

        var hp = GameActions.HpRatio;
        var aggro = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId);
        var heavyCast = Plugin.ObjectTable.OfType<IBattleNpc>().Any(n =>
            GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && n.CastActionId != 0 && CastDue(n)
            && (Brain.ExpectedHit(ActionName(n.CastActionId)) >= 0.3 || Learning.Bestiary.ExpectedShare(n.CastActionId) >= 0.3));

        if (hp < 0.5f && Try(SecondWind, "Second Wind")) return;
        if (job == 38 && hp < 0.65f && Try(CuringWaltz, "Curing Waltz")) return;

        // Mitigation: a pack on us, a big cast coming, or a boss fight that's biting.
        var bossBiting = Snap.IsBossFloor && bossEngaged && hp < 0.85f;
        if (aggro >= 2 || heavyCast || bossBiting || hp < 0.6f)
        {
            if (job == 38 && Try(ShieldSamba, "Shield Samba")) return;
            if (job == 31 && Try(Tactician, "Tactician")) return;
            if (job == 23 && Try(Troubadour, "Troubadour")) return;
        }

        bool Try(uint action, string name)
        {
            var am = ActionManager.Instance();
            if (am == null || am->GetActionStatus(ActionType.Action, action, player.GameObjectId) != 0) return false;
            if (!am->UseAction(ActionType.Action, action, player.GameObjectId)) return false;
            Plugin.Log.Debug("Floor {Floor}: {Name} at HP {Hp:P0} ({Aggro} on us)", floor, name, hp, aggro);
            return true;
        }
    }
}
