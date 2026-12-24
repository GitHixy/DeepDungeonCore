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
/// The way out open, with monsters asleep right next to it: stepping on it wakes them all at once, and the passage
/// doesn't work in combat. Pulled one at a time until a single one is left. Without a tank's defences, a fight against two
/// goes under 30% HP about five times as often as a fight against one (1,100 recorded in Eureka Orthos).
/// The same for a group asleep across our own way there.
/// </summary>
public sealed partial class Runner
{
    /// <summary>How close to the passage we start on its guards: before VBM has walked us in among them.</summary>
    private const float GuardsFrom = 40f;

    private bool pullingGuard;

    /// <summary>The sleeping monsters our last walk to the passage goes past.</summary>
    private readonly HashSet<ulong> onTheWay = [];

    private static string PassageWalk => $"the {Dungeon.Current.PassageName}";

    private void NoteGuardsOnTheWay(List<Vector3> path)
    {
        onTheWay.Clear();
        if (safeWhat != PassageWalk || GameActions.Player is not { } player) return;
        foreach (var zone in AggroOnPath(player.Position, path, safeGoal)) onTheWay.Add(zone.Mob.GameObjectId);
    }

    /// <summary>Those still asleep in reach, with another one close enough to come along.</summary>
    private List<IBattleNpc> GuardsOnTheWay(IPlayerCharacter player)
        => onTheWay.Count == 0 ? []
            : SleepersAround(player.Position, GuardsFrom)
                .Where(n => onTheWay.Contains(n.GameObjectId) && SleepersAround(n.Position, n.HitboxRadius + AggroReach).Count > 1).ToList();

    /// <summary>
    /// The way out open but not in sight yet, and VBM standing still: on foot to where the map says it is. Before the
    /// watchdog steps back from a wall that isn't there.
    /// </summary>
    private void WalkToUnseenPassage(DateTime now, Vector3 guess, IPlayerCharacter player)
    {
        if (watchSince == DateTime.MinValue || now - watchSince < TimeSpan.FromSeconds(4) || now < selfWalkBlockedUntil
            || GameActions.BetweenAreas || Navmesh.Busy || SafeNavBusy || GameActions.FlatDistance(guess, player.Position) < 8f || !ActionReady(3)) return;
        if (SafeMoveTo(guess, PassageWalk, now, optional: true, fewTrapsOk: true))
            Note($"Floor {floor}: VBM stands still with the {Dungeon.Current.PassageName} open, walking to where it should be.");
    }

    /// <summary>Out of combat: true while pulling one of them.</summary>
    private bool PassageGuards(DateTime now, IPlayerCharacter player)
    {
        pullingGuard = false;
        if (!Snap.PassageActive || TankPacks || InKillForm || behindSchedule || GameActions.HasStatus(Ids.Transfigured)) return false;
        if (!Vbm.HasFocusPreset || !(CanPullFromRange(player) || GameActions.HasRangedPull)) return false;
        var passage = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
        var close = passage != null && GameActions.FlatDistance(passage.Position, player.Position) <= GuardsFrom;
        var guards = close ? SleepersAround(passage!.Position, AggroReach) : [];
        var where = $"asleep by the {Dungeon.Current.PassageName}";
        if (guards.Count < 2)
        {
            guards = GuardsOnTheWay(player);
            where = $"asleep on the way to the {Dungeon.Current.PassageName}";
        }
        if (guards.Count == 0 || guards.Any(NeverWake)) return false;
        var next = guards.Where(n => MayLure(n, player.Position))
            .OrderBy(n => n.GameObjectId == lureTarget ? 0f : GameActions.FlatDistance(n.Position, player.Position))
            .FirstOrDefault();
        if (next == null) return false;
        if (lureTarget != next.GameObjectId)
        {
            // Whatever walk was on led to the passage, in among them.
            safeTask = null;
            roundWalls = null;
            Navmesh.Stop();
        }
        if (Lure(now, player, next, $"{guards.Count} {where}") == LureState.Busy)
        {
            pullingGuard = true;
            return true;
        }
        lureFailed.Add(next.GameObjectId);
        return false;
    }
}
