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
                   && BossRule.StaysInReach(Dungeon.Current.AddsEnrageAfter(floor) > 0, GameActions.Role);
        if (want == stayingInReach) return;
        stayingInReach = want;
        var ok = Vbm.LeaveLate(Config.VbmPreset, want);
        if (want) Plugin.Log.Info("Floor {Floor}: level {Level}, in reach of the boss until the last moment: {Ok}", floor, GameActions.Player?.Level ?? 0, ok);
    }

    private bool? burstHeld;

    /// <summary>
    /// Where a boss's adds have to die in time, a Warrior's or Machinist's burst waits for them: every minute VBM spends it
    /// on the boss just before they can be hit. A Warrior's also before a last phase that only ends with the boss dead.
    /// </summary>
    private void BurstForAdds()
    {
        bool? want = null;
        var job = GameActions.Player?.ClassJob.RowId ?? 0;
        if (Snap.IsBossFloor && GameActions.InCombat && !GameActions.IsDead && Dungeon.Current.AddsEnrageAfter(floor) > 0 && BossRule.KeepsBurstForAdds(job))
            want = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable) < 2;
        else if (BossLastPhase is { } phase && GameActions.InCombat && !GameActions.IsDead && job == BossRule.Warrior)
            want = LastPhaseRule.HoldBurst(phase, BossHpLeft(), lastPhaseBegun);
        if (want == burstHeld) return;
        burstHeld = want;
        // Given back whatever the job is now: it can have changed since.
        var ok = true;
        if (want == null || job == BossRule.Warrior) ok &= Vbm.HoldWarriorBurst(Config.VbmPreset, want);
        if (want == null || job == BossRule.Machinist) ok &= Vbm.HoldMachinistBurst(Config.VbmPreset, want == true);
        Plugin.Log.Debug("Floor {Floor}: burst {Burst}: {Ok}", floor, want switch { true => "kept", false => "now", _ => "back to VBM" }, ok);
    }

    private const uint InnerReleaseStatus = 1177;

    private bool throwingUnderBurst;

    /// <summary>
    /// Out of reach of a boss under Inner Release, VBM keeps a Fell Cleave next, ranks its Tomahawk below it and ends up
    /// doing neither. Only then: the rest of the time it throws by itself, and off the boss floors a throw could wake a
    /// monster.
    /// </summary>
    private void ThrowUnderBurst()
    {
        var want = Snap.IsBossFloor && GameActions.InCombat && !GameActions.IsDead
                   && GameActions.Player is { } player && player.ClassJob.RowId == 21 && player.StatusList.Any(s => s.StatusId == InnerReleaseStatus);
        if (want == throwingUnderBurst) return;
        throwingUnderBurst = want;
        var ok = Vbm.ThrowOutOfReach(Config.VbmPreset, want);
        if (want) Plugin.Log.Debug("Floor {Floor}: Inner Release on a boss, Tomahawk while out of reach: {Ok}", floor, ok);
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
