using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Too close to a group to pull one monster out of it: back to where that one is still in reach and the others are not
/// woken. Giving up instead sent VBM in on foot among all of them.
/// </summary>
public sealed unsafe partial class Runner
{
    private StepSearch? lureSpot;
    private ulong lureSpotFor;
    private DateTime lureSpotSince;
    private bool lureStepping;
    /// <summary>No spot well clear of the others: one just out of their reach.</summary>
    private bool lureSpotTight;
    private Func<StepSearch>? lureSpotTighter;

    /// <summary>True while looking for the spot or walking to it. One try a monster.</summary>
    private bool StepBackToPull(DateTime now, IPlayerCharacter player, IBattleNpc guard, float pullReach)
    {
        var at = player.Position;
        if (lureSpotFor != guard.GameObjectId)
        {
            lureSpotFor = guard.GameObjectId;
            lureSpotSince = now;
            lureStepping = false;
            lureSpotTight = false;
            var target = guard.Position;
            var all = SleepersAround(at, 26f + AggroReach).Where(n => n.GameObjectId != guard.GameObjectId)
                .Select(n => new DodgeSpot.Sleeper(n.Position, n.HitboxRadius + AggroReach)).ToArray();
            var step = StepsFrom(at, 20f);
            lureSpot = Search(LureRule.WideSpot);
            lureSpotTighter = () => Search(LureRule.TightSpot);
            Halt("lure", true);
            Navmesh.Stop();

            StepSearch Search(float margin) => new(at, 20f, (a, b) => DodgeSpot.Wakes(a, b, all) ? null : step(a, b),
                // A little more than the pull itself asks for (Lure: 3 y past their reach), a little less than its range.
                spot => GameActions.FlatDistance(spot, target) - guard.HitboxRadius <= pullReach - 0.5f
                        && all.All(s => GameActions.FlatDistance(s.At, spot) >= s.Reach + margin) && !Walls.SightBlocked(target, spot));
        }
        if (now - lureSpotSince > TimeSpan.FromSeconds(6)) return false;
        if (lureSpot is { } search)
        {
            var started = Stopwatch.GetTimestamp();
            if (!search.Run(() => Stopwatch.GetElapsedTime(started).TotalMilliseconds > 4)) return true;
            lureSpot = null;
            if (search.Path is not { } path)
            {
                if (lureSpotTighter == null) return false;
                lureSpotTight = true;
                lureSpot = lureSpotTighter();
                lureSpotTighter = null;
                return true;
            }
            Note($"Floor {floor}: too close to the others, back {GameActions.FlatDistance(at, path[^1]):F0} y to pull {guard.En()} on its own.");
            lureStepping = true;
            Navmesh.Follow(path);
            return true;
        }
        return lureStepping && Navmesh.Busy;
    }
}
