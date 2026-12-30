using System;
using System.Collections.Generic;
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
    private bool burstGauge;
    private readonly HashSet<ulong> addsSeen = [];
    private DateTime addsFellAt = DateTime.MinValue;
    /// <summary>This wave gets the burst; null until its adds can be hit.</summary>
    private bool? burstThisWave;

    /// <summary>The adds of the wave on the field get the job's burst, or it's too late for them and it stays for the next.</summary>
    private bool BurstForThisWave(IReadOnlyCollection<IBattleNpc> enemies, uint job)
    {
        var now = DateTime.UtcNow;
        // The boss is the first one seen, alone. A wave's three fall within a couple of seconds.
        var fresh = false;
        foreach (var n in enemies) fresh |= addsSeen.Add(n.GameObjectId);
        if (enemies.Count < 2) return false;
        if (fresh && now - addsFellAt > TimeSpan.FromSeconds(20))
        {
            addsFellAt = now;
            burstThisWave = null;
        }
        if (burstThisWave is { } decided) return decided;
        var skill = BossRule.BurstSkill(job);
        var readyIn = skill == 0 ? 0f : RecastLeft(skill);
        var inTime = BossRule.BurstInTime((now - addsFellAt).TotalSeconds, readyIn);
        burstThisWave = inTime;
        if (!inTime)
        {
            Note($"Floor {floor}: the burst is {readyIn:F0} s away, too late for these adds: kept for the next ones.");
            Explain("The burst comes back too late for these adds: kept for the next ones.");
        }
        return inTime;
    }

    /// <summary>
    /// Where a boss's adds have to die in time, the job's burst waits for them: every minute VBM spends it on the boss just
    /// before they can be hit. A Warrior's also before a last phase that only ends with the boss dead.
    /// </summary>
    private void BurstForAdds()
    {
        bool? want = null;
        bool? gauge = null;
        if (!GameActions.InCombat && addsSeen.Count > 0)
        {
            addsSeen.Clear();
            addsFellAt = DateTime.MinValue;
            burstThisWave = null;
        }
        var job = GameActions.Player?.ClassJob.RowId ?? 0;
        if (Snap.IsBossFloor && GameActions.InCombat && !GameActions.IsDead && Dungeon.Current.AddsEnrageAfter(floor) > 0 && BossRule.KeepsBurstForAdds(job))
        {
            var enemies = Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable).ToList();
            want = !BurstForThisWave(enemies, job);
            // The gauge isn't on a timer: it goes on any adds there are.
            gauge = enemies.Count >= 2;
        }
        else if (BossLastPhase is { } phase && GameActions.InCombat && !GameActions.IsDead && job == BossRule.Warrior)
            want = LastPhaseRule.HoldBurst(phase, BossHpLeft(), lastPhaseBegun);
        var spend = gauge ?? want == false;
        if (want == burstHeld && spend == burstGauge) return;
        burstHeld = want;
        burstGauge = spend;
        // Given back whatever the job is now: it can have changed since.
        var ok = true;
        if (want == null || job == BossRule.Warrior) ok &= Vbm.HoldWarriorBurst(Config.VbmPreset, want, spend);
        ok &= Vbm.HoldBurst(Config.VbmPreset, want == true ? job : 0);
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
