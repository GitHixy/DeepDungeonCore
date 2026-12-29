using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// VBM's AoE choice for tanks: a Warrior's stays on while its weaponskills heal and two or more are in reach; every tank's
/// is off while it would wake monsters we don't want.
/// </summary>
public sealed partial class Runner
{
    private const string WarriorModule = "BossMod.Autorotation.VeynWAR";

    /// <summary>Raw Intuition, Bloodwhetting, Nascent Flash.</summary>
    private static readonly uint[] HealingStatuses = [735, 2678, 1857];

    /// <summary>Each tank's VBM module, and its option for one target at a time.</summary>
    private static readonly System.Collections.Generic.Dictionary<string, (string Module, string Single)> TankRotations = new()
    {
        ["WAR"] = (WarriorModule, "SingleTarget"),
        ["PLD"] = ("BossMod.Autorotation.xan.PLD", "ST"),
        ["DRK"] = (DrkModule, "ST"),
        ["GNB"] = ("BossMod.Autorotation.xan.GNB", "ST"),
    };

    private string? tankAoE;
    private string? tankAoEModule;
    private DateTime letSleepUntil = DateTime.MinValue;
    private DateTime lastHealingAoETick = DateTime.MinValue;

    private void HealWithAoE(DateTime now)
    {
        if (now - lastHealingAoETick < TimeSpan.FromSeconds(0.1)) return;
        lastHealingAoETick = now;
        if (GameActions.Player is not { } player || GameActions.IsDead || !TankRotations.TryGetValue(GameActions.JobAbbreviation, out var tank))
        {
            ClearHealingAoE();
            return;
        }
        var healing = GameActions.JobAbbreviation == "WAR"
                      && player.StatusList.Any(s => HealingStatuses.Contains(s.StatusId));
        var inReach = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0
                && n.IsTargetable && InFight(n)
                && Vector3.Distance(n.Position, player.Position) <= HealingAoERule.Radius + n.HitboxRadius);
        // Half a yalm more for one of us on the move.
        var asleep = Snap.IsBossFloor || !GameActions.InCombat ? 0 : SleepersAround(player.Position, HealingAoERule.Radius + 0.5f).Count;
        if (asleep > 0 && HealingAoERule.LetSleep(inReach, asleep, TankPullNow(), HeadingOut)) letSleepUntil = now.AddSeconds(1);
        var witched = HealingAoERule.OneOfTheWitched(GameActions.JobAbbreviation, Deep, witchedFight, inReach, GameActions.HpRatio);
        var want = witched || (now < letSleepUntil && (inReach <= 2 || asleep >= 2)) ? tank.Single : HealingAoERule.Wanted(healing, inReach) ? "ForceAOE" : null;
        if (want == tankAoE) return;
        ClearHealingAoE();
        if (want == null) return;
        var ok = false;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            ok |= Vbm.SetTransient(preset, tank.Module, "AOE", want);
        (tankAoE, tankAoEModule) = (want, tank.Module);
        if (want == "ForceAOE") Plugin.Log.Debug("Floor {Floor}: AoE to heal on {Count} in reach: {Ok}", floor, inReach, ok);
        else if (witched) Plugin.Log.Debug("Floor {Floor}: {Count} on us, all witched: one target at a time: {Ok}", floor, inReach, ok);
        else Plugin.Log.Debug("Floor {Floor}: {Asleep} asleep in reach of our AoE, {Count} on us: one target at a time: {Ok}", floor, asleep, inReach, ok);
    }

    private void ClearHealingAoE()
    {
        tankAoE = null;
        if (tankAoEModule is not { } module) return;
        tankAoEModule = null;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            Vbm.ClearTransient(preset, module, "AOE");
    }
}
