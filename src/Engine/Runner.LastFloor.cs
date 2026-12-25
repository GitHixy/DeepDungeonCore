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

    private void UpdateLastFloor(DateTime now)
    {
        AcceptYesno();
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
            if (ActionReady(3)) GameActions.Interact(exit);
            return;
        }
        if (dist > 3f)
        {
            if (!Navmesh.Busy && ActionReady(2)) Navmesh.MoveTo(target);
            return;
        }
        if (now - lastFloorLoggedAt < TimeSpan.FromSeconds(15)) return;
        lastFloorLoggedAt = now;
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

    private static IEnumerable<IGameObject> EventObjects() => Plugin.ObjectTable.Where(o => o.ObjectKind == ObjectKind.EventObj);
}
