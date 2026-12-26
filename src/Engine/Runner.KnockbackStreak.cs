using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>When Arm's Length goes up against a cast that throws us several times in a row once it's over.</summary>
public static class KnockbackStreakRule
{
    /// <summary>Its six seconds, less the half second it takes to go up.</summary>
    private const float Lasts = 5.4f;

    /// <summary>The last knockback measured, counted from the end of the cast.</summary>
    private const float Over = 7f;

    /// <param name="sinceEnd">Seconds since the cast ended, or would have: a stun takes away one knockback, not the rest.</param>
    /// <param name="immuneFor">Seconds left of an immunity already up (Inner Release gives one).</param>
    public static bool Press(float sinceEnd, float immuneFor) => sinceEnd is >= -0.1f and < Over - 3f && immuneFor < Math.Min(Lasts, Over - sinceEnd);
}

/// <summary>
/// Valfodr (Traverse Rider) throws us up to three times over seven seconds, 20 yalms and more: into traps, sleeping
/// monsters or another one's area. VBM presses a tank's Arm's Length as a fight begins, so it's never there for it.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>Arm's Length and Inner Strength, which Inner Release gives.</summary>
    private static readonly uint[] KnockbackImmunity = [1209, 2663];

    private readonly Dictionary<ulong, DateTime> streakFrom = [];
    private bool armsLengthKept;

    private void GuardAgainstStreaks(DateTime now)
    {
        var (monster, cast) = Dungeon.Current.KnockbackStreak;
        if (monster == 0) return;
        var player = GameActions.Player;
        var throwers = player == null || GameActions.IsDead || Snap.IsBossFloor ? []
            : Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => n.NameId == monster && GameActions.IsEnemy(n) && !n.IsDead).ToList();
        KeepArmsLength(throwers.Count > 0);
        if (throwers.Count == 0 || !GameActions.InCombat)
        {
            streakFrom.Clear();
            return;
        }
        foreach (var n in throwers.Where(n => n.IsCasting && n.CastActionId == cast)) streakFrom[n.GameObjectId] = now.AddSeconds(CastLeft(n));
        if (GameActions.Transformed || GameActions.HasStatus(Ids.KnockbackPenalty) || now - lastKnockbackGuard < TimeSpan.FromSeconds(0.3)) return;
        var immune = player!.StatusList.Where(s => KnockbackImmunity.Contains(s.StatusId)).Select(s => s.RemainingTime).DefaultIfEmpty(0f).Max();
        var due = throwers.FirstOrDefault(n => streakFrom.TryGetValue(n.GameObjectId, out var from)
                                               && KnockbackStreakRule.Press((float)(now - from).TotalSeconds, immune));
        if (due != null) StandFirm(due, cast, now, player);
    }

    private void KeepArmsLength(bool keep)
    {
        if (keep == armsLengthKept) return;
        armsLengthKept = keep;
        if (GameActions.Role != "Tank") return;
        var ok = Vbm.KeepArmsLength(Config.VbmPreset, keep);
        Plugin.Log.Debug("Floor {Floor}: Arm's Length {Kept}: {Ok}", floor, keep ? "kept for knockbacks" : "back to VBM", ok);
    }
}
