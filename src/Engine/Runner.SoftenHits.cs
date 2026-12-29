using System;
using System.Linq;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Auto-attacks are about 70% of the damage a DPS takes, and nothing dodges them. Arm's Length slows whoever hits us
/// (measured: one every 3.6 s instead of 3.0), Feint, Dismantle and Addle weaken one monster. VBM presses none of them solo.
/// One at a time, so that they last the fight. Tanks have their own (Runner.TankMits).
/// </summary>
public sealed unsafe partial class Runner
{
    private const uint ArmsLength = 7548, Feint = 7549, Dismantle = 2887, Addle = 7560;
    private DateTime lastSoftenTry = DateTime.MinValue;
    private DateTime softenedUntil = DateTime.MinValue;

    private void SoftenHits(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead || now < softenedUntil || now - lastSoftenTry < TimeSpan.FromSeconds(1)) return;
        if (GameActions.Role is not ("Melee" or "Ranged" or "Caster") || GameActions.Transformed) return;
        lastSoftenTry = now;
        var player = GameActions.Player;
        if (player == null) return;

        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.MaxHp > 0 && n.TargetObjectId == player.GameObjectId)
            .OrderByDescending(n => n.CurrentHp)
            .ToList();
        var boss = Snap.IsBossFloor && bossEngaged;
        if (onUs.Count == 0 || !SoftenRule.Worth(GameActions.HpRatio, onUs.Count, onUs.Sum(n => (float)n.CurrentHp / n.MaxHp), boss)) return;

        // On a boss floor, or near a monster that throws us, Arm's Length is for the knockbacks, and a hornet's sting is what Feint is for.
        if (!Snap.IsBossFloor && !armsLengthKept && Press(ArmsLength, player, "Arm's Length", 15)) return;
        if (!onUs.Any(IsRepeatingStinger) && Press(Feint, onUs[0], "Feint", 15)) return;
        if (Press(Dismantle, onUs[0], "Dismantle", 10)) return;
        Press(Addle, onUs[0], "Addle", 15);

        bool Press(uint action, IGameObject on, string name, int lasts)
        {
            var am = ActionManager.Instance();
            if (am == null || am->AnimationLock > 0.05f || am->GetActionStatus(ActionType.Action, action, on.GameObjectId) != 0) return false;
            if (!am->UseAction(ActionType.Action, action, on.GameObjectId)) return false;
            softenedUntil = now + TimeSpan.FromSeconds(lasts);
            Plugin.Log.Debug("Floor {Floor}: {Name} at HP {Hp:P0}, {OnUs} on us", floor, name, GameActions.HpRatio, onUs.Count);
            return true;
        }
    }
}
