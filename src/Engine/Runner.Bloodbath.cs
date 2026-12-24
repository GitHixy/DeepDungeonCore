using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;
using AutoPalace.Game;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Bloodbath (melee role action: 20s of lifesteal, 90s recast). VBM's melee AI only presses it at
/// 30% HP, when there's little time left to hit anything with it. Solo it's our only self-heal
/// besides Second Wind and potions, so it goes up as soon as a fight starts going badly
/// (<see cref="BloodbathRule"/>).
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
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.MaxHp > 0 && n.TargetObjectId == player.GameObjectId)
            .ToList();
        var left = onUs.Sum(n => (float)n.CurrentHp / n.MaxHp);
        if (!BloodbathRule.Worth(hp, onUs.Count, left, Snap.IsBossFloor && bossEngaged)) return;

        lastBloodbathTry = now;
        var am = ActionManager.Instance();
        // Not a melee job, not learned yet or on recast: the game says no and that's the end of it.
        if (am == null || am->GetActionStatus(ActionType.Action, BloodbathId) != 0) return;
        if (am->UseAction(ActionType.Action, BloodbathId, player.GameObjectId))
            Plugin.Log.Debug("Floor {Floor}: Bloodbath at HP {Hp:P0}, {OnUs} on us with {Left:P0} HP left between them", floor, hp, onUs.Count, left);
    }
}
