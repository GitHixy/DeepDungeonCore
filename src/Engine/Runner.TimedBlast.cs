using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Areas with no cast to see, known by their time (<see cref="TimedBlast"/>): a run away from the monster just before. In
/// the players' recordings a monster on our heels is 9 y behind after a second and a half.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>A 30 s status with this much left was put on us just now.</summary>
    private const float Fresh = 26f;

    private readonly Dictionary<uint, BlastClock> blastClocks = [];
    private readonly HashSet<uint> blastNoted = [];

    private void Struck(uint attacker, uint action, uint damage)
    {
        Echo.Struck(DateTime.UtcNow, damage);
        NoteStruck(attacker, action, damage);
        if (!Dungeon.Current.TimedBlasts.Any(b => b.Marker == action)
            || Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.EntityId == attacker) is not { } n
            || Dungeon.Current.TimedBlasts.FirstOrDefault(b => b.Marker == action && b.Monster == n.NameId) is not { } blast) return;
        if (!blastClocks.TryGetValue(attacker, out var clock)) blastClocks[attacker] = clock = new BlastClock(blast);
        clock.Marked(Environment.TickCount64 / 1000.0, GameActions.StatusLeft(blast.Leaves) >= Fresh);
    }

    private void ForgetBlasts()
    {
        blastClocks.Clear();
        blastNoted.Clear();
    }

    /// <summary>True while the movement is ours for it.</summary>
    private bool RunFromTimedBlast(DateTime now, IPlayerCharacter player)
    {
        if (blastClocks.Count == 0 || !GameActions.InCombat || Snap.IsBossFloor || Halted || passageHold || dragHeld || GameActions.Incapacitated)
            return false;
        var at = player.Position;
        var time = Environment.TickCount64 / 1000.0;
        var due = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => !n.IsDead && blastClocks.TryGetValue(n.EntityId, out var c) && c.Due(time));
        if (due == null) return false;
        var reach = Dungeon.Current.TimedBlasts.First(b => b.Monster == due.NameId).Reach;
        if (!running && GameActions.FlatDistance(at, due.Position) > reach + 4f) return false;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => n == due || (GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId)).Select(n => n.Position).ToList();
        if (!RunAway(now, at, onUs)) return false;
        if (blastNoted.Add(due.EntityId))
            Note($"Floor {floor}: the {due.En()}'s blast has no cast to see, away from it while it lands.");
        return true;
    }
}
