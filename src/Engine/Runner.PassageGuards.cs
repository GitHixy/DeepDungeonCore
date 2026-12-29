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
    /// <summary>The one we're pulling: it stays the choice until it's pulled or given up, or we'd start and stop several times a second.</summary>
    private ulong guardPicked;
    private string guardWhere = string.Empty;

    /// <summary>
    /// The sleeping monsters our last walk to the passage, or to a coffer by it, goes past, whichever way they look: one that only wakes to what it
    /// sees has turned round by the time we get there.
    /// </summary>
    private readonly HashSet<ulong> onTheWay = [];

    /// <summary>Those among them that the walk wakes, with no way round: seen, or too close.</summary>
    private readonly HashSet<ulong> wokenOnTheWay = [];

    private ulong guardHeldNote;

    private static string PassageWalk => $"the {Dungeon.Current.PassageName}";
    private static string PassageCofferWalk => $"a coffer by the {Dungeon.Current.PassageName}";

    private void NoteGuardsOnTheWay(List<Vector3> path)
    {
        // The walk to pull one of them out is ours too: it changes nothing about who is on the way.
        if ((safeWhat != PassageWalk && safeWhat != PassageCofferWalk) || GameActions.Player is not { } player) return;
        onTheWay.Clear();
        wokenOnTheWay.Clear();
        foreach (var w in AggroOnPath(player.Position, path, safeGoal)) wokenOnTheWay.Add(w.Mob.GameObjectId);
        foreach (var n in SleepersAround(player.Position, 70f))
        {
            var from = player.Position;
            foreach (var to in path)
            {
                if (DodgeSpot.SegmentDistance(n.Position, from, to) < n.HitboxRadius + AggroReach)
                {
                    onTheWay.Add(n.GameObjectId);
                    break;
                }
                from = to;
            }
        }
    }

    /// <summary>Those still asleep in reach, with another one close enough to come along, or that our walk wakes on its own.</summary>
    private List<IBattleNpc> GuardsOnTheWay(IPlayerCharacter player)
        => onTheWay.Count == 0 ? []
            : SleepersAround(player.Position, GuardsFrom)
                .Where(n => onTheWay.Contains(n.GameObjectId)
                            && GuardRule.Pull(SleepersAround(n.Position, n.HitboxRadius + AggroReach).Count, wokenOnTheWay.Contains(n.GameObjectId))).ToList();

    /// <summary>
    /// The same while VBM does the walking: there's no path of ours to look along then, so those in sight across the straight way.
    /// </summary>
    private List<IBattleNpc> GuardsAcross(IPlayerCharacter player, Vector3 exit)
        => SleepersAround(player.Position, GuardsFrom)
            .Where(n => GuardRule.Across(player.Position, exit, n.Position, n.HitboxRadius + AggroReach)
                        && SleepersAround(n.Position, n.HitboxRadius + AggroReach).Count > 1 && !Walls.SightBlocked(player.Position, n.Position)).ToList();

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

    /// <summary>Two or more asleep by the open passage, or else those in a group across our way there.</summary>
    private (List<IBattleNpc> Guards, string Where) GuardsOfTheWayOut(IPlayerCharacter player)
    {
        var passage = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
        var close = passage != null && GameActions.FlatDistance(passage.Position, player.Position) <= GuardsFrom;
        var guards = close ? SleepersAround(passage!.Position, AggroReach) : [];
        if (close && guards.Count < 2 && SleepersAround(passage!.Position, LureRule.ByTheWayOut(AggroReach, true)) is { Count: >= 2 } around && around.Any(FoughtAlone))
            guards = around;
        if (guards.Count >= 2) return (guards, $"asleep by the {Dungeon.Current.PassageName}");
        var onOurWay = GuardsOnTheWay(player);
        if (onOurWay.Count == 0 && close) onOurWay = GuardsAcross(player, passage!.Position);
        return (onOurWay, $"asleep on the way to the {Dungeon.Current.PassageName}");
    }

    /// <summary>Out of combat: true while pulling one of them.</summary>
    private bool PassageGuards(DateTime now, IPlayerCharacter player)
    {
        pullingGuard = false;
        if (!Snap.PassageActive || InKillForm || (behindSchedule && SetTime >= LastStretch) || GameActions.Transformed) return false;
        if (!Vbm.HasFocusPreset || !(CanPullFromRange(player) || GameActions.HasRangedPull)) return false;
        var (guards, where) = GuardsOfTheWayOut(player);
        if (guards.Count == 0 && guardPicked != 0 && guardPicked == lureTarget && Plugin.ObjectTable.SearchById(guardPicked) is IBattleNpc { IsDead: false } held
            && !InFight(held) && GuardRule.Holds(GameActions.FlatDistance(held.Position, player.Position), GuardsFrom))
        {
            if (guardHeldNote != guardPicked)
            {
                guardHeldNote = guardPicked;
                Plugin.Log.Debug("Floor {Floor}: {Name} no longer counts as {Where} from {Dist:F1} y ({Company} with it, on the way {OnTheWay}, targetable {Targetable}), pulling it all the same",
                    floor, held.En(), guardWhere, GameActions.FlatDistance(held.Position, player.Position), SleepersAround(held.Position, held.HitboxRadius + AggroReach).Count,
                    onTheWay.Contains(guardPicked), held.IsTargetable);
            }
            (guards, where) = ([held], guardWhere);
        }
        // A tank taking packs takes them together, but for one that's fought alone.
        if (guards.Count == 0 || guards.Any(NeverWake) || (TankPacks && !guards.Any(FoughtAlone))) return false;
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
            // The coffer walk keeps VBM paused: let go of it, and back to the coffer once the way is clear.
            cairnCoffersTried.Remove(cairnCoffer);
            EndCairnCoffer();
        }
        if (Lure(now, player, next, $"{guards.Count} {where}") == LureState.Busy)
        {
            pullingGuard = true;
            (guardPicked, guardWhere) = (next.GameObjectId, where);
            return true;
        }
        lureFailed.Add(next.GameObjectId);
        return false;
    }
}
