using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// A rest or a trap's debuff waited out next to a monster ends with it on us: off to a quiet spot nearby first, and again
/// when one comes along.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>The longest walk to a quiet spot, and how many a rest may take.</summary>
    private const float QuietReach = 26f;
    private const int QuietWalks = 3;

    private StepSearch? quietSearch;
    private bool quietWalking;
    private bool restNoted;
    private int quietWalks;
    private DateTime quietSince, nextQuietLook;

    /// <summary>While resting: true as long as we look for the spot or walk there.</summary>
    private bool RestInQuiet(DateTime now)
    {
        if (Snap.IsBossFloor || GameActions.Player is not { } player) return false;
        if (quietSearch is { } search)
        {
            var started = Stopwatch.GetTimestamp();
            if (!search.Run(() => Stopwatch.GetElapsedTime(started).TotalMilliseconds > 3) && now - quietSince < TimeSpan.FromSeconds(3)) return true;
            quietSearch = null;
            if (search.Path is not { Count: > 0 } path)
            {
                Plugin.Log.Debug("Floor {Floor}: a monster near our rest, nowhere quiet in reach ({Cells} cells)", floor, search.Looked);
                return false;
            }
            Note($"Floor {floor}: a monster is too near to rest here, to a quiet spot {GameActions.FlatDistance(player.Position, path[^1]):F0} y away.");
            quietWalking = true;
            quietSince = now;
            Navmesh.Follow(path);
            return true;
        }
        if (quietWalking)
        {
            var going = now - quietSince;
            if (going < TimeSpan.FromSeconds(0.5) || (Navmesh.Busy && going < TimeSpan.FromSeconds(7))) return true;
            quietWalking = false;
            Navmesh.Stop();
        }
        if (quietWalks >= QuietWalks || now < nextQuietLook || player.IsCasting || GameActions.Incapacitated) return false;
        nextQuietLook = now + TimeSpan.FromSeconds(0.5);
        return LookForQuiet(now, player);
    }

    private bool LookForQuiet(DateTime now, IPlayerCharacter player)
    {
        var at = player.Position;
        var near = SleepersAround(at, 2 * QuietReach + AggroReach);
        if (!restNoted)
        {
            restNoted = true;
            var closest = near.OrderBy(n => Far(n, at)).FirstOrDefault();
            Plugin.Log.Debug("Floor {Floor}: resting, the closest monster {Closest}", floor,
                closest == null ? "is out of range" : $"is {closest.En()}, {Far(closest, at):F0} y{(Walls.SightBlocked(at, closest.Position) ? " behind a wall" : "")}");
        }
        if (!near.Any(n => RecoveryRule.TooNearToRest(Far(n, at), AggroReach, !Walls.SightBlocked(at, n.Position)))) return false;
        quietWalks++;
        quietSince = now;
        var all = near.Select(n => new DodgeSpot.Sleeper(n.Position, n.HitboxRadius + AggroReach)).ToArray();
        var step = StepsFrom(at, QuietReach, TrapsMatter ? TrapSpots() : null);
        quietSearch = new(at, QuietReach, (a, b) => DodgeSpot.Wakes(a, b, all) ? null : step(a, b),
            spot => near.All(n => RecoveryRule.QuietToRest(Far(n, spot), AggroReach, !Walls.SightBlocked(spot, n.Position))));
        return true;

        static float Far(IBattleNpc n, Vector3 spot) => GameActions.FlatDistance(n.Position, spot) - n.HitboxRadius;
    }

    private void EndQuietRest()
    {
        if (quietWalking) Navmesh.Stop();
        quietSearch = null;
        quietWalking = false;
        quietWalks = 0;
        restNoted = false;
        nextQuietLook = DateTime.MinValue;
    }
}
