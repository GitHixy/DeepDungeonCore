using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Out of a blast when no straight walk leads out of it, or something solid stopped the one we took: a way with turns,
/// found step by step like the ones to cover (<see cref="StepSearch"/>).
/// </summary>
public sealed unsafe partial class Runner
{
    private const int RoundTries = 3;

    private StepSearch? roundSearch;
    /// <summary>The walk with turns under way, from where it began. Empty: none.</summary>
    private IReadOnlyList<Vector3> roundPath = [];
    private int roundTries;

    private void ForgetWayRound()
    {
        roundSearch = null;
        roundPath = [];
        roundTries = 0;
    }

    /// <summary>Looks for a way with turns that gets us out before the cast lands. False when we've tried enough.</summary>
    private bool LookWayRound(IBattleNpc caster, float radius, Vector3 at)
    {
        roundPath = [];
        if (roundTries >= RoundTries) return false;
        roundTries++;
        Navmesh.Stop();
        var middle = caster.Position;
        var others = OtherAreas(caster).ConvertAll(a => a.Zone);
        var reach = CastLeft(caster) * RunSpeed;
        roundSearch = new(at, reach, StepsFrom(at, reach, TrapsMatter && pomanderTookEffect.Contains(Pomander.Sight) ? TrapSpots() : null),
            spot => GameActions.FlatDistance(middle, spot) >= radius && others.All(o => o.Safe(spot)));
        return true;
    }

    /// <summary>Each tick of it, the search and then the walk. True while the movement is its own.</summary>
    private bool WayRound(IBattleNpc caster, float radius, Vector3 at, DateTime now)
    {
        if (roundPath.Count > 0)
        {
            var stalled = DodgeStalled(at, now);
            if (Navmesh.Following && !stalled) return true;
            if (stalled) RememberBump(at, roundPath);
            if (!LookWayRound(caster, radius, at)) return false;
        }
        if (roundSearch is not { } search) return false;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!search.Run(() => System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds > 4)) return true;
        roundSearch = null;
        if (search.Path is not { } path)
        {
            // Asked again from the same spot the answer would be the same.
            roundTries = RoundTries;
            Plugin.Log.Debug("Floor {Floor}: no way round out of {Move} in time ({Cells} cells)", floor, ActionName(caster.CastActionId), search.Looked);
            return false;
        }
        roundPath = [at, .. path];
        dodgeGoal = path[^1];
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        ownBossMoveUntil = now + TimeSpan.FromSeconds(CastLeft(caster));
        Note($"Floor {floor}: round what's in the way of leaving {ActionName(caster.CastActionId)}, {roundPath.Zip(path, GameActions.FlatDistance).Sum():F0} y, {CastLeft(caster):F1} s left.");
        Navmesh.Follow(path);
        return true;
    }
}
