using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Every monster on us witched (frogs, imps, chickens: next to no damage). Nothing to run from: no pull-away. And for a job with little
/// AoE (MCH) one at a time, single target, instead of AoE on a handful of frogs.
/// </summary>
public sealed partial class Runner
{
    /// <summary>Jobs whose AoE isn't worth it on witched monsters, with their VBM module.</summary>
    private static readonly System.Collections.Generic.Dictionary<string, string> SingleTargetWhenWitched = new()
    {
        ["MCH"] = "BossMod.Autorotation.xan.MCH",
    };

    private bool witchedFight;
    private string? witchedStModule;
    private DateTime lastWitchedTick = DateTime.MinValue;

    private void WatchWitchedFight(DateTime now)
    {
        if (now - lastWitchedTick < TimeSpan.FromSeconds(0.5)) return;
        lastWitchedTick = now;
        var player = GameActions.Player;
        var on = false;
        if (player != null && GameActions.InCombat && !GameActions.IsDead && !Snap.IsBossFloor)
        {
            var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && InFight(n)
                            && Vector3.Distance(n.Position, player.Position) < 30f)
                .ToList();
            on = onUs.Count > 0 && onUs.All(n => n.StatusList.Any(st => Ids.Disabling.Contains(st.StatusId)));
        }
        if (on != witchedFight)
        {
            witchedFight = on;
            if (on)
            {
                Plugin.Log.Info("Floor {Floor}: everything on us is witched: no pull-away", floor);
                EndDrag();
            }
        }
        // Single target for a job with little AoE: on witched monsters, and on a boss's adds one at a time.
        SingleTarget(witchedFight || (DungeonHoldsFocus() && Snap.IsBossFloor && GameActions.InCombat));
    }

    private void SingleTarget(bool want)
    {
        if (want == (witchedStModule != null)) return;
        if (!want)
        {
            ClearSingleTarget();
            return;
        }
        if (!SingleTargetWhenWitched.TryGetValue(GameActions.JobAbbreviation, out var module)) return;
        var ok = false;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            ok |= Vbm.SetTransient(preset, module, "AOE", "ST");
        if (ok)
        {
            witchedStModule = module;
            Plugin.Log.Info("Floor {Floor}: single target for {Job}", floor, GameActions.JobAbbreviation);
        }
        else Plugin.Log.Debug("Floor {Floor}: VBM wouldn't take single target for {Module}", floor, module);
    }

    private void ClearSingleTarget()
    {
        if (witchedStModule == null) return;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            Vbm.ClearTransient(preset, witchedStModule, "AOE");
        witchedStModule = null;
    }

    private void EndWitchedFight()
    {
        witchedFight = false;
        ClearSingleTarget();
    }
}
