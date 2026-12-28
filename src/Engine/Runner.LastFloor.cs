using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// The dungeon's last floor: no monsters, one long way down to the exit. The climb only counts once the exit is used, so
/// the duty is never left from here.
/// </summary>
public sealed partial class Runner
{
    private const string LastFloorHalt = "last floor";

    /// <summary>The exit stands somewhere around the end of the way, not exactly on it.</summary>
    private const float ExitAround = 45f;

    private DateTime lastFloorLoggedAt = DateTime.MinValue;
    private DateTime noExitSince = DateTime.MinValue;
    private bool lastFloorTold;

    /// <summary>The last floor's exit was used: with no boss there, that's what clears its set.</summary>
    private bool lastExitUsed;

    /// <summary>In reach of the exit, set's clock running: leaving from here means the player used it.</summary>
    private bool atLastExit;

    private void UpdateLastFloor(DateTime now)
    {
        AcceptYesno();
        if (GameActions.Player is { } me && LastFloorExit(Dungeon.Current.LastFloorEnd) is { } way)
            atLastExit = !GameActions.IsDead && Vector3.Distance(way.Position, me.Position) < 6f && SetTime < TimeSpan.FromMinutes(59.5);
        if (GameActions.InCombat)
        {
            Halt(LastFloorHalt, false);
            SetStep(Phase.Exploring, $"Floor {floor}: fighting");
            return;
        }
        // VBM has nothing to explore here and would pull us off the way.
        Halt(LastFloorHalt, true);
        if (GameActions.Player is not { } player || !GameActions.Ready || GameActions.Occupied) return;

        var end = Dungeon.Current.LastFloorEnd;
        var exit = LastFloorExit(end);
        var target = exit?.Position ?? end;
        var dist = Vector3.Distance(target, player.Position);
        SetStep(Phase.Exiting, $"Floor {floor}: down to the way out ({dist:F0} y)");

        if (exit != null && dist < 6f && (dist < 3f || !Navmesh.Busy))
        {
            if (Navmesh.Busy) Navmesh.Stop();
            if (!ActionReady(3)) return;
            GameActions.Interact(exit);
            lastExitUsed = true;
            return;
        }
        if (dist > 3f)
        {
            if (!Navmesh.Busy && ActionReady(2)) Navmesh.MoveTo(target);
            return;
        }
        if (noExitSince == DateTime.MinValue) noExitSince = now;
        if (now - lastFloorLoggedAt < TimeSpan.FromSeconds(15)) return;
        lastFloorLoggedAt = now;
        if (!lastFloorTold && now - noExitSince > TimeSpan.FromSeconds(10))
        {
            lastFloorTold = true;
            Say($"Floor {floor}: I can't find the way out. Use it yourself, and don't leave the duty: the run only counts once it's used.", error: true);
        }
        Plugin.Log.Warning("Floor {Floor}: at the end of the way and no exit to use. Objects: {Objects}", floor,
            string.Join(", ", EventObjects().Select(o => $"{o.En()}#{o.BaseId} {Vector3.Distance(o.Position, player.Position):F0} y")));
    }

    /// <summary>The way out: one of the exits we know, or else the object to use nearest the end of the way.</summary>
    private static IGameObject? LastFloorExit(Vector3 end)
    {
        var d = Dungeon.Current;
        return EventObjects().Where(o => o.IsTargetable && Vector3.Distance(o.Position, end) < ExitAround)
            .OrderByDescending(o => o.BaseId == d.BossExitObject || o.BaseId == d.PassageObject || o.BaseId == d.LobbyExitObject)
            .ThenBy(o => Vector3.DistanceSquared(o.Position, end)).FirstOrDefault();
    }

    /// <summary>After the boss of 99, when no exit we know shows up: the nearest object to use that isn't a coffer.</summary>
    private static IGameObject? AnyWayOn()
    {
        var d = Dungeon.Current;
        return GameActions.Player is not { } player ? null : EventObjects()
            .Where(o => o.IsTargetable && o.BaseId != d.SilverCoffer && o.BaseId != d.GoldCoffer && o.BaseId != d.HoardObject)
            .MinBy(o => Vector3.DistanceSquared(o.Position, player.Position));
    }

    private static IEnumerable<IGameObject> EventObjects() => Plugin.ObjectTable.Where(o => o.ObjectKind == ObjectKind.EventObj);
}
