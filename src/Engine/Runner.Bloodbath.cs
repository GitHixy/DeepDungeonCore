using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;
using AutoPalace.Game;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Bloodbath (melee role action: 20s of lifesteal, 90s recast). VBM's melee AI only presses it at
/// 30% HP, when there's little time left to hit anything with it. Solo it's our only self-heal
/// besides Second Wind and potions, so it goes up as soon as a fight starts going badly: two or more
/// enemies on us, HP under 75%, or a boss fight under 90%.
/// </summary>
public sealed unsafe partial class Runner
{
    private const uint BloodbathId = 7542;
    private DateTime lastBloodbathTry = DateTime.MinValue;

    private void UseBloodbath(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead) return;
        if (now - lastBloodbathTry < TimeSpan.FromSeconds(1)) return;
        // Transformed, the action bar isn't ours.
        if (GameActions.HasStatus(Ids.Transfigured)) return;
        var player = GameActions.Player;
        if (player == null) return;

        var hp = GameActions.HpRatio;
        var aggro = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId);
        var why = aggro >= 2 ? $"{aggro} enemies on us"
            : hp < 0.75f ? $"HP {hp:P0}"
            : Snap.IsBossFloor && bossEngaged && hp < 0.9f ? $"boss fight, HP {hp:P0}"
            : null;
        if (why == null) return;

        lastBloodbathTry = now;
        var am = ActionManager.Instance();
        // Not a melee job, not learned yet or on recast: the game says no and that's the end of it.
        if (am == null || am->GetActionStatus(ActionType.Action, BloodbathId) != 0) return;
        if (am->UseAction(ActionType.Action, BloodbathId, player.GameObjectId))
            Plugin.Log.Debug("Floor {Floor}: Bloodbath ({Why})", floor, why);
    }
}
