using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>Holds VBM's Warrior rotation on AoE while its weaponskills heal and two or more are in reach.</summary>
public sealed partial class Runner
{
    private const string WarriorModule = "BossMod.Autorotation.VeynWAR";

    /// <summary>Raw Intuition, Bloodwhetting, Nascent Flash.</summary>
    private static readonly uint[] HealingStatuses = [735, 2678, 1857];

    private bool healingAoE;
    private DateTime lastHealingAoETick = DateTime.MinValue;

    private void HealWithAoE(DateTime now)
    {
        if (now - lastHealingAoETick < TimeSpan.FromSeconds(0.1)) return;
        lastHealingAoETick = now;
        var player = GameActions.Player;
        var healing = player != null && !GameActions.IsDead && GameActions.JobAbbreviation == "WAR"
                      && player.StatusList.Any(s => HealingStatuses.Contains(s.StatusId));
        var inReach = healing
            ? Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0
                && n.IsTargetable && InFight(n)
                && Vector3.Distance(n.Position, player!.Position) <= HealingAoERule.Radius + n.HitboxRadius)
            : 0;
        var want = HealingAoERule.Wanted(healing, inReach);
        if (want == healingAoE) return;
        if (!want)
        {
            ClearHealingAoE();
            return;
        }
        var ok = false;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            ok |= Vbm.SetTransient(preset, WarriorModule, "AOE", "ForceAOE");
        healingAoE = true;
        Plugin.Log.Debug("Floor {Floor}: AoE to heal on {Count} in reach: {Ok}", floor, inReach, ok);
    }

    private void ClearHealingAoE()
    {
        if (!healingAoE) return;
        healingAoE = false;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            Vbm.ClearTransient(preset, WarriorModule, "AOE");
    }
}
