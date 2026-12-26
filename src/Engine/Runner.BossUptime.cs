using System;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// A boss fight that lasts too long outlives the pomanders it started with. VBM walks out of an area as soon as it's
/// announced, and a tank or melee spends all of a long cast throwing things from out of reach.
/// </summary>
public sealed unsafe partial class Runner
{
    private bool stayingInReach;

    private void StayInReachOfBoss()
    {
        var want = Snap.IsBossFloor && GameActions.InCombat && !GameActions.IsDead
                   && BossRule.StaysInReach(floor, Dungeon.Current.AreasKillFrom, GameActions.Role);
        if (want == stayingInReach) return;
        stayingInReach = want;
        var ok = Vbm.LeaveLate(Config.VbmPreset, want);
        if (want) Plugin.Log.Info("Floor {Floor}: level {Level}, in reach of the boss until the last moment: {Ok}", floor, GameActions.Player?.Level ?? 0, ok);
    }

    /// <summary>The boss's adds are about to enrage.</summary>
    private bool AddsAboutToEnrage()
    {
        if (!Snap.IsBossFloor || Dungeon.Current.AddsEnrageAfter(floor) is not (> 0 and var cast)) return false;
        var enemies = Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable).ToList();
        var boss = enemies.FirstOrDefault(n => n.IsCasting && n.CastActionId == cast);
        return BossRule.Brace(boss == null ? null : CastLeft(boss), enemies.Count(n => n.GameObjectId != boss?.GameObjectId));
    }
}
