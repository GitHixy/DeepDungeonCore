using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AutoPalace.Dungeons;
using AutoPalace.Game;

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

    private void ForgetWayPast()
    {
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
                && (!open || AggroOnPath(at, way, way[^1]).TrueForAll(w => NeverWake(w.Mob))))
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
            if (pastGoals.Count == 0)
            {
                // Wide round it, out of its notice whichever way it looks; where the room is too small, close behind its back.
                List<Vector3> rooms = passage is { } exit ? [exit] : RoomsBeyond(at, beast.Position, beasts.ConvertAll(n => n.Position));
                foreach (var radius in new[] { KeepClearRule.Noticed + 1f, KeepClearRule.BehindIt + 1f })
                    foreach (var goal in rooms) pastGoals.Enqueue((goal, radius));
            }
            if (!pastGoals.TryDequeue(out var to)) return false;
            Navmesh.Stop();
            pastPlan = Navmesh.Pathfind(at, to.Goal, beast.Position, to.Radius);
        }
        return true;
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
