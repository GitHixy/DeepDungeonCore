using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>Getting out of sight of a cast that covers the room (Ecliptic Meteor, Quake, Self-detonate).</summary>
public sealed unsafe partial class Runner
{
    /// <summary>New walks to cover for the same cast before giving up on it.</summary>
    private const int CoverTries = 6;

    private ulong coverCaster;
    private StepSearch? coverSearch;
    private bool noCover;
    private int coverTries;
    private long coverTicks;
    private Vector3? hideGoal;

    /// <summary>The movement is ours for as long as this cast is dodged.</summary>
    private void HoldFor(IBattleNpc caster, Vector3 at, DateTime now)
    {
        if (dodgeHeld && dodgeCaster == caster.GameObjectId) return;
        dodgeHeld = true;
        dodgeCaster = caster.GameObjectId;
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        Vbm.Set("AIConfig", "ForbidMovement", "true");
    }

    /// <summary>
    /// Walks to the nearest cover, or out of its range, that we can get to before the cast ends. Stopped on the way, or there and still in sight: the
    /// search starts again from where we are, knowing what stopped us. Without any cover we stay in the fight: the cast
    /// ends with its caster, and running in the open saves nobody.
    /// </summary>
    private void TakeCover(IBattleNpc caster, Vector3 at, DateTime now)
    {
        if (coverCaster != caster.GameObjectId)
        {
            HoldFor(caster, at, now);
            coverCaster = caster.GameObjectId;
            noCover = false;
            coverTries = 0;
            hideGoal = null;
            blockedHides.Clear();
            Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, looking for cover.");
            Search();
        }
        if (noCover) return;
        if (hideGoal is { } goal)
        {
            var stalled = DodgeStalled(at, now);
            if (!stalled && Navmesh.Following) return;
            var there = GameActions.FlatDistance(at, goal) < 0.5f;
            if (there) blockedHides.Add(goal);
            else if (stalled) RememberBump(at, hidePath);
            hideGoal = null;
            if (++coverTries > CoverTries) { GiveUp(); return; }
            Note($"Floor {floor}: {(there ? "still in its sight here" : stalled ? "something in the way to cover" : "the walk to cover ended early")}, looking again.");
            Search();
        }

        var started = Stopwatch.GetTimestamp();
        var done = coverSearch!.Run(() => Stopwatch.GetElapsedTime(started).TotalMilliseconds > 3);
        coverTicks += Stopwatch.GetTimestamp() - started;
        if (!done) return;
        var path = coverSearch.Path;
        Plugin.Log.Debug("Cover: {Cells} cells in {Ms:F0} ms, {Path}", coverSearch.Looked, coverTicks * 1000.0 / Stopwatch.Frequency,
            path == null ? "none in reach" : string.Join(" > ", path.Select(p => $"{p.X:F1}, {p.Y:F1}, {p.Z:F1}")));
        if (path == null) { GiveUp(); return; }

        hidePath = [at, .. path];
        hideGoal = dodgeGoal = path[^1];
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        var length = hidePath.Zip(path, GameActions.FlatDistance).Sum();
        Note($"Floor {floor}: cover {length:F0} y away, {CastLeft(caster):F0} s left.");
        if (length > 12f) GameActions.Sprint(inFight: true);
        ownBossMoveUntil = now + TimeSpan.FromSeconds(CastLeft(caster));
        Navmesh.Follow(path);

        void Search()
        {
            Navmesh.Stop();
            coverTicks = 0;
            coverSearch = NewCoverSearch(caster, at);
        }

        void GiveUp()
        {
            Note($"Floor {floor}: no cover from {ActionName(caster.CastActionId)} in reach, staying in the fight.");
            EndDodge();
            coverCaster = caster.GameObjectId;
            noCover = true;
        }
    }

    private StepSearch NewCoverSearch(IBattleNpc caster, Vector3 at)
    {
        var origin = caster.Position;
        var cast = caster.CastActionId;
        // A second to spare: the cast is checked when it ends, not when it lands.
        var left = Math.Max(0f, CastLeft(caster) - 1f);
        var reach = left * RunSpeed + (GameActions.SprintReady ? Math.Min(left, 10f) * RunSpeed * 0.3f : 0f);
        return new(at, reach, StepsFrom(at, reach), spot => blockedHides.All(b => GameActions.FlatDistance(b, spot) >= 1.5f) && Covers(spot));

        // A little past the corner, not on it: the cast's edge reaches round a wall's end.
        bool Covers(Vector3 spot)
        {
            if (GameActions.FlatDistance(origin, spot) >= HideRadius(cast) + 2f) return true;
            var away = new Vector3(spot.X - origin.X, 0, spot.Z - origin.Z);
            return away.LengthSquared() > 1f && Covered(origin, spot) && Hidden(origin, spot + Vector3.Normalize(away) * 2f);
        }
    }

    /// <summary>The steps of a <see cref="StepSearch"/> here: past no wall and nothing that stopped us, dearer by a possible trap or a sleeping monster.</summary>
    private Func<Vector3, Vector3, (Vector3 At, float Cost)?> StepsFrom(Vector3 at, float reach)
    {
        const float TrapPenalty = 10f, SleeperPenalty = 3f, Climb = 1.8f;
        var traps = TrapsMatter ? TrapSpots() : [];
        var sleepers = SleepersAround(at, reach + AggroReach).ConvertAll(n => n.Position);
        return (a, b) =>
        {
            if (Navmesh.Ground(b) is not { } ground) return null;
            // From not far above: a lintel over a doorway is no ground.
            var to = Walls.Standing(ground, 2f);
            if (Math.Abs(to.Y - a.Y) > Climb || (bumpsFloor == floor && DodgeSpot.ThroughBump(a, to, bumps))) return null;
            if (Walls.StepCost(a, to) is not { } cost) return null;
            if (DodgeSpot.Crosses(a, to, traps, TrapClearance)) cost += TrapPenalty;
            if (sleepers.Any(s => GameActions.FlatDistance(s, to) < AggroReach)) cost += SleeperPenalty;
            return (to, cost);
        };
    }
}
