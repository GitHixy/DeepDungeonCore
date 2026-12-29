using System;
using System.Linq;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>Presses the free heals and defensives VBM leaves alone (<see cref="SpareSkillRule"/>).</summary>
public sealed unsafe partial class Runner
{
    private DateTime lastSpareSkill = DateTime.MinValue;

    private void UseSpareSkills(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead || GameActions.Transformed || now - lastSpareSkill < TimeSpan.FromSeconds(1)) return;
        if (GameActions.Player is not { IsCasting: false } player) return;
        var skills = SpareSkillRule.For(player.ClassJob.RowId);
        var am = ActionManager.Instance();
        if (skills.Count == 0 || am == null || am->AnimationLock > 0.05f) return;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.MaxHp > 0 && n.TargetObjectId == player.GameObjectId)
            .ToList();
        var close = onUs.Count(n => GameActions.FlatDistance(n.Position, player.Position) <= n.HitboxRadius + 8f);
        var enemyHp = onUs.Sum(n => (float)n.CurrentHp / n.MaxHp);
        foreach (var skill in skills)
        {
            if (!skill.Worth(GameActions.HpRatio, close, enemyHp) || skill.NotWith.Any(GameActions.HasStatus)) continue;
            // Not learned yet or on recast: the game says no.
            if (am->GetActionStatus(ActionType.Action, skill.Action, player.GameObjectId) != 0) continue;
            if (!am->UseAction(ActionType.Action, skill.Action, player.GameObjectId)) continue;
            lastSpareSkill = now;
            Plugin.Log.Debug("Floor {Floor}: {Name} at HP {Hp:P0}, {OnUs} on us", floor, skill.Name, GameActions.HpRatio, onUs.Count);
            return;
        }
    }
}
