using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// What's left to fight, or the open passage rooms away, behind a monster that must not notice us. It stays in its room
/// for the whole floor, so turning back each time never ends: round it to the far side, while it looks elsewhere.
/// </summary>
public sealed partial class Runner
{
    /// <summary>The longest we stand and watch it for a chance before another round of the rooms.</summary>
    private static readonly TimeSpan WatchFor = TimeSpan.FromSeconds(45);

    private Task<List<Vector3>>? pastPlan;
    private List<Vector3>? pastPath;
    private readonly Queue<(Vector3 Goal, float Radius)> pastGoals = [];
    private DateTime pastSince = DateTime.MinValue;
    private DateTime pastMovedAt, nextPast;

    /// <summary>Asleep on the way to the open passage: pulled out and fought back here first, as nothing leaves the floor in a fight.</summary>
    private ulong wayBlocker;
    /// <summary>The one to pull if none of this round's ways is free of sleepers.</summary>
    private ulong wayBlockerSeen;
    private bool wayFree;

    private void ForgetWayPast()
    {
        wayBlockerSeen = 0;
        wayFree = false;
        pastPlan = null;
        pastPath = null;
        pastGoals.Clear();
        pastSince = DateTime.MinValue;
        nextPast = DateTime.MinValue;
    }

    /// <summary>True while we watch it from a safe distance for a way round, or walk that way.</summary>
    private bool WayPast(DateTime now, Vector3 at)
    {
        var open = Snap.PassageActive;
        if (!open && backedOff <= BackOffs) return false;
        var passage = open ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false)?.Position : null;
        if (open && passage == null) return false;
        var beasts = NeverWakes(at, 90f);
        if (pastPath is { } walk)
        {
            if (Navmesh.Following) pastMovedAt = now;
            var next = Enumerable.Range(0, walk.Count).MinBy(i => GameActions.FlatDistance(walk[i], at));
            var ended = now - pastMovedAt > TimeSpan.FromSeconds(1);
            var halfway = GameActions.FlatDistance(at, walk[^1]) < GameActions.FlatDistance(at, walk[0]);
            if (!ended && (halfway || beasts.All(n => KeepClearRule.UnseenAlong(walk, next, n.Position, n.Rotation)))) return true;
            ForgetWayPast();
            nextPast = now + TimeSpan.FromSeconds(10);
            Navmesh.Stop();
            // On its far side: what's here to fight comes first again.
            if (halfway) { backedOff = 0; clearTried.Clear(); }
            return false;
        }

        // Straight to the passage is clear of them all, or that walk is on already.
        if (passage is { } straight && ((clearToPassage && (Navmesh.Busy || SafeNavBusy))
            || (now >= nextClearPassage && KeepClearRule.Pick(at, beasts.ConvertAll(n => n.Position), [straight]) == 0))) return false;
        if (now < nextPast || beasts.Count == 0 || beasts.Any(n => GameActions.FlatDistance(n.Position, at) < KeepClearRule.WatchFrom(open))) return false;
        if (pastSince == DateTime.MinValue) pastSince = now;
        if (now - pastSince > WatchFor)
        {
            ForgetWayPast();
            nextPast = now + TimeSpan.FromSeconds(10);
            return false;
        }
        var beast = beasts.MinBy(n => GameActions.FlatDistance(n.Position, at))!;
        if (pastPlan is { IsCompleted: true } plan)
        {
            pastPlan = null;
            if (plan.IsCompletedSuccessfully && plan.Result is { Count: > 0 } way && !PathHitsWall(at, way, out _)
                && (!TrapsMatter || TrapsOnPath(at, way, way[^1]).Count <= BearableTraps)
                && (passage is not { } door || NobodyWoken(at, way, door)))
            {
                List<Vector3> path = [at, .. way];
                if (beasts.All(n => KeepClearRule.UnseenAlong(path, 0, n.Position, n.Rotation)))
                {
                    pastPath = path;
                    pastMovedAt = now;
                    Navmesh.Follow(way);
                    GameActions.Sprint();
                    Note($"Floor {floor}: {(open ? $"the {Dungeon.Current.PassageName}" : "what's left")} is past the {beast.En()}, and it isn't looking: round it.");
                    return true;
                }
            }
        }
        if (pastPlan == null)
        {
            if (open && pastGoals.Count == 0 && !wayFree && wayBlockerSeen != 0 && (GameActions.HpRatio > 0.8f || GameActions.NoNaturalRegen))
            {
                wayBlocker = wayBlockerSeen;
                EndKeepClear(now);
                return true;
            }
            if (pastGoals.Count == 0)
            {
                // Wide round it, out of its notice whichever way it looks; where the room is too small, close behind its back.
                List<Vector3> rooms = passage is { } exit ? [exit] : RoomsBeyond(at, beast.Position, beasts.ConvertAll(n => n.Position));
                foreach (var radius in new[] { KeepClearRule.Noticed + 1f, KeepClearRule.BehindIt + 1f })
                    foreach (var goal in rooms) pastGoals.Enqueue((goal, radius));
            }
            if (!pastGoals.TryDequeue(out var to)) return false;
            // A new round of ways.
            if (pastGoals.Count == 1) { wayBlockerSeen = 0; wayFree = false; }
            Navmesh.Stop();
            pastPlan = Navmesh.Pathfind(at, to.Goal, beast.Position, to.Radius);
        }
        return true;
    }

    /// <summary>No sleeper on this way out, nor at the passage itself. Otherwise the nearest one we may pull is noted.</summary>
    private bool NobodyWoken(Vector3 at, List<Vector3> way, Vector3 passage)
    {
        var woken = AggroOnPath(at, way, passage).ConvertAll(w => w.Mob).FindAll(n => !NeverWake(n));
        var asleep = woken.Count;
        woken.AddRange(SleepersAround(passage, AggroReach).Where(n => !NeverWake(n) && !woken.Contains(n)));
        var pick = KeepClearRule.PullFirst(woken.ConvertAll(n => (GameActions.FlatDistance(n.Position, at), CanPullOut(n, at))));
        if (pick >= 0) wayBlockerSeen = woken[pick].GameObjectId;
        // Those at the passage that can't be pulled: it has worked next to a sleeper before.
        var free = asleep == 0 && pick < 0;
        wayFree |= free;
        return free;
    }

    private bool CanPullOut(IBattleNpc n, Vector3 at)
        => GameActions.Player is { } me && (CanPullFromRange(me) || GameActions.HasRangedPull) && Vbm.HasFocusPreset
           && !GameActions.Transformed && !NeverWake(n) && !KeptAtRange(n) && MayLure(n, at);

    /// <summary>True while pulling out the sleeper that keeps us from the passage. Off the moment the beast comes near.</summary>
    private bool PullFromWay(DateTime now, IPlayerCharacter player)
    {
        if (wayBlocker == 0) return false;
        if (Snap.PassageActive && Plugin.ObjectTable.SearchById(wayBlocker) is IBattleNpc { IsDead: false, IsTargetable: true } mob && !InFight(mob)
            && NeverWakes(player.Position, KeepClearRule.WayClear).Count == 0)
        {
            if (Lure(now, player, mob, $"asleep on the way to the {Dungeon.Current.PassageName}") == LureState.Busy) return true;
            lureFailed.Add(mob.GameObjectId);
        }
        wayBlocker = 0;
        EndLure();
        return false;
    }

    /// <summary>The rooms on its far side and clear of the others, those not seen yet first, then the nearest.</summary>
    private List<Vector3> RoomsBeyond(Vector3 at, Vector3 beast, List<Vector3> beasts)
    {
        List<(bool Seen, Vector3 At)> rooms = [];
        for (var r = 0; r < mapRecorder.Rooms.Count; r++)
            if (mapRecorder.Rooms[r] != 0 && r != mapRecorder.Room && mapRecorder.Middle(r) is { } middle
                && Navmesh.Near(new Vector3(middle.X, at.Y, middle.Y), 25f) is { } spot && KeepClearRule.Beyond(at, spot, beast)
                && beasts.All(b => GameActions.FlatDistance(b, spot) >= KeepClearRule.GoalClear))
                rooms.Add(((mapRecorder.Rooms[r] & 128) != 0, spot));
        return rooms.OrderBy(r => r.Seen).ThenBy(r => GameActions.FlatDistance(r.At, at)).Take(4).Select(r => r.At).ToList();
    }
}
