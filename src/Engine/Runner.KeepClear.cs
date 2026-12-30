using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Monsters that must not notice us (<see cref="NeverWake"/>). VBM doesn't pull them, but it walks to the next room
/// right past them: with one ahead we take over and go where the way is clear, or back off until it has moved on.
/// </summary>
public sealed partial class Runner
{
    private const string ClearHalt = "keep clear";

    /// <summary>
    /// The longest a floor waits on them altogether: past that the exploring goes on. Longer for one in front of the open
    /// way out, with time to spare: walking on means walking into it.
    /// </summary>
    private TimeSpan ClearBudget => TimeSpan.FromSeconds(Snap.PassageActive && SetTime < TimeSpan.FromMinutes(40) ? 300 : 180);

    /// <summary>On the way to the open passage behind the back of one, or out of its sight.</summary>
    private bool slipping;
    private DateTime slipWalkedAt;

    private bool clearing;
    private int clearFloor;
    private TimeSpan clearSpent;
    private DateTime clearSince, clearWalkAt, nextClear;
    private readonly HashSet<ulong> clearTried = [];

    /// <summary>Backing off this often on a floor, what's left to fight is past the monster: another room instead.</summary>
    private const int BackOffs = 3;
    private int backedOff;
    /// <summary>The best path found so far passes one of them.</summary>
    private bool cleanDeadly;
    private bool clearToPassage;
    private DateTime nextClearPassage;
    private readonly HashSet<int> clearRooms = [];

    private static List<IBattleNpc> NeverWakes(Vector3 at, float radius)
        => Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && !InFight(n) && NeverWake(n)
                        && GameActions.FlatDistance(n.Position, at) < radius)
            .ToList();

    /// <summary>Out of combat: true while we're the ones walking, away from one.</summary>
    private bool KeepClear(DateTime now, IPlayerCharacter player)
    {
        if (clearFloor != floor)
        {
            EndKeepClear(now);
            clearFloor = floor;
            clearSpent = TimeSpan.Zero;
            clearTried.Clear();
            backedOff = 0;
            ForgetWayPast();
            clearRooms.Clear();
            nextClear = DateTime.MinValue;
            nextClearPassage = DateTime.MinValue;
            clearToPassage = false;
            wayBlocker = 0;
        }
        if (PullFromWay(now, player)) return true;
        var at = player.Position;
        var ahead = NeverWakes(at, KeepClearRule.TurnAt).Where(n => !Walls.SightBlocked(at, n.Position)).ToList();
        if (clearing && clearSpent + (now - clearSince) <= ClearBudget && (SlipPast(now, at) || WayPast(now, at))) return Hold(ahead);
        if (clearing)
        {
            var walking = Navmesh.Busy || SafeNavBusy || safeWaitFor != null;
            var close = ahead.Any(n => GameActions.FlatDistance(n.Position, at) < KeepClearRule.WayClear);
            var refused = safeOptionalFailed && !walking;
            if (refused && clearToPassage) nextClearPassage = now + TimeSpan.FromSeconds(10);
            var stale = now - clearWalkAt > TimeSpan.FromSeconds(refused ? 0.5 : 3);
            if (walking && !(close && stale) && now - clearWalkAt < TimeSpan.FromSeconds(20)) return Hold(ahead);
            // Nobody in the way any more.
            if (ahead.Count == 0) { EndKeepClear(now); return false; }
            if (!stale) return Hold(ahead);
        }
        else if (ahead.Count == 0 || now < nextClear || clearSpent > ClearBudget) return false;

        if (!clearing)
        {
            clearing = true;
            clearSince = now;
            EndSeek();
            EndLookout();
            EndLure();
            EndDrop(retry: true);
            Halt(ClearHalt, true);
        }
        else if (clearSpent + (now - clearSince) > ClearBudget)
        {
            Note($"Floor {floor}: {ahead[0].En()} isn't moving on, exploring again.");
            EndKeepClear(now);
            return false;
        }
        clearWalkAt = now;
        // Whatever we were walking to, it's past the monster.
        safeTask = null;
        roundWalls = null;
        Navmesh.Stop();

        if (SlipPast(now, at) || WayPast(now, at)) return Hold(ahead);
        var beasts = NeverWakes(at, 90f).ConvertAll(n => n.Position);
        var passage = Snap.PassageActive ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) : null;
        clearToPassage = passage != null && now >= nextClearPassage && KeepClearRule.Pick(at, beasts, [passage.Position]) == 0;
        if (clearToPassage && SafeMoveTo(passage!.Position, $"the {Dungeon.Current.PassageName}", now, optional: true))
            return Hold(ahead);
        var others = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsTargetable && n.CurrentHp > 0 && !InFight(n) && !Feared(n)
                        && !clearTried.Contains(n.GameObjectId) && Vector3.Distance(n.Position, at) < 80f)
            .ToList();
        var pick = KeepClearRule.Pick(at, beasts, others.ConvertAll(n => n.Position));
        if (pick >= 0 && passage == null)
        {
            var next = others[pick];
            clearTried.Add(next.GameObjectId);
            if (SafeMoveTo(next.Position, next.En(), now, optional: true))
            {
                Note($"Floor {floor}: {ahead[0].En()} {GameActions.FlatDistance(ahead[0].Position, at):F0} y ahead, "
                     + $"leaving it alone: to {next.En()} instead.");
                return Hold(ahead);
            }
        }
        // Another monster to pull is on its far side, and VBM heads for it again each time: a room away from it, where new
        // monsters show up in the meantime. The same with the way out open and the monster in front of it.
        if ((passage != null || ++backedOff > BackOffs) && RoomClearOf(at, beasts) is { } room)
        {
            clearRooms.Add(room.Room);
            if (SafeMoveTo(OffTraps(room.At), $"room {room.Room}", now, optional: true))
            {
                Note($"Floor {floor}: {ahead[0].En()} is in the way{(passage != null ? $" to the {Dungeon.Current.PassageName}" : " of what's left")}, to room {room.Room} until it moves on or something else shows up.");
                return Hold(ahead);
            }
        }
        var away = at - ahead[0].Position;
        away.Y = 0;
        if (away.LengthSquared() > 0.01f)
        {
            Plugin.Log.Debug("Floor {Floor}: backing off from {Name}", floor, ahead[0].En());
            SafeMoveTo(OffTraps(RoomyWayOut(at, Vector3.Normalize(away), 12f)), "clear of it", now, optional: true);
        }
        return Hold(ahead);
    }

    /// <summary>
    /// One patrols in front of the open way out. True while we stand and watch it from a safe distance, or walk past: that
    /// starts when the whole way is out of its notice, and is given up when it turns round early on.
    /// </summary>
    private bool SlipPast(DateTime now, Vector3 at)
    {
        if (!Snap.PassageActive || GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) is not { } passage)
        {
            slipping = false;
            return false;
        }
        var goal = passage.Position;
        var left = GameActions.FlatDistance(at, goal);
        var beasts = NeverWakes(at, 90f);
        // On it: it takes a few seconds to work.
        if (left < 2f) return beasts.All(n => GameActions.FlatDistance(n.Position, at) > KeepClearRule.BehindIt);
        // Already on a way round it.
        if (pastPath != null && !slipping) return false;
        var unseen = beasts.All(n => KeepClearRule.Unseen(at, goal, n.Position, n.Rotation));
        if (slipping)
        {
            if (Navmesh.Busy || SafeNavBusy) slipWalkedAt = now;
            var ended = now - slipWalkedAt > TimeSpan.FromSeconds(1);
            // Nearly there, going back is no shorter.
            if (!ended && (unseen || left < 10f)) return true;
            slipping = false;
            nextClearPassage = now + TimeSpan.FromSeconds(ended ? 10 : 1);
            StopWalk();
            return false;
        }
        if (beasts.Count == 0 || now < nextClearPassage || !Walls.Clear(at, goal)) return false;
        if (!unseen)
        {
            if (beasts.Any(n => GameActions.FlatDistance(n.Position, at) < KeepClearRule.WayClear)) return false;
            StopWalk();
            return true;
        }
        StopWalk();
        slipping = true;
        slipWalkedAt = now;
        if (!SafeMoveTo(goal, $"the {Dungeon.Current.PassageName}", now, optional: true))
        {
            slipping = false;
            return false;
        }
        GameActions.Hurry();
        Note($"Floor {floor}: the {beasts[0].En()} isn't looking, past it to the {Dungeon.Current.PassageName} ({left:F0} y).");
        return true;

        void StopWalk()
        {
            safeTask = null;
            roundWalls = null;
            if (Navmesh.Busy) Navmesh.Stop();
        }
    }

    /// <summary>The nearest room we're not in that is clear of them, each once before starting over.</summary>
    private (int Room, Vector3 At)? RoomClearOf(Vector3 at, List<Vector3> beasts)
    {
        for (var round = 0; round < 2; round++)
        {
            List<(int Room, Vector3 At)> rooms = [];
            for (var r = 0; r < mapRecorder.Rooms.Count; r++)
                if (mapRecorder.Rooms[r] != 0 && r != mapRecorder.Room && !clearRooms.Contains(r) && mapRecorder.Middle(r) is { } middle
                    && Navmesh.Near(new Vector3(middle.X, at.Y, middle.Y), 25f) is { } spot)
                    rooms.Add((r, spot));
            var pick = KeepClearRule.Pick(at, beasts, rooms.ConvertAll(r => r.At));
            if (pick >= 0) return rooms[pick];
            clearRooms.Clear();
        }
        return null;
    }

    /// <summary>No path but past one of them: no walk, until the floor has waited long enough.</summary>
    private bool RefuseDeadly(DateTime now)
    {
        if (!cleanDeadly || NeverWakeHandled || (!safeOptional && clearSpent > ClearBudget)) return false;
        Plugin.Log.Debug("Floor {Floor}: every path to {What} passes a monster that must not notice us, not going", floor, safeWhat);
        bestPath = null;
        if (safeOptional) safeOptionalFailed = true;
        else selfWalkBlockedUntil = now + TimeSpan.FromSeconds(10);
        return true;
    }

    private bool Hold(List<IBattleNpc> ahead)
    {
        Explain($"Keeping clear of {(ahead.Count > 0 ? ahead[0].En() : "a monster")}: it must not notice us.");
        SetStep(Phase.Exploring, $"Floor {floor}: keeping clear of {(ahead.Count > 0 ? ahead[0].En() : "a monster")}");
        watchSince = DateTime.MinValue;
        areaSince = DateTime.MinValue;
        return true;
    }

    private void EndKeepClear(DateTime now)
    {
        if (!clearing) return;
        clearing = false;
        slipping = false;
        ForgetWayPast();
        clearSpent += now - clearSince;
        nextClear = now + TimeSpan.FromSeconds(1);
        Halt(ClearHalt, false);
    }
}
