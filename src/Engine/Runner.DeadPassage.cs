using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Heaven-on-High has fake Beacons: the one on floor 15 turned us into an otter and then took us nowhere. An exit that does
/// nothing is left for another one, or entered afresh, instead of standing on it until the hour runs out.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>The transference takes about 7.5 s from the moment we stand on it.</summary>
    private static readonly TimeSpan PassageTakes = TimeSpan.FromSeconds(12);

    /// <summary>Times the only exit in sight is entered afresh before it's given up.</summary>
    private const int PassageRetries = 2;

    private DateTime passageStoodSince;
    private DateTime passageStoodSeen;
    private int passageRetries;
    private Vector3? passageStepOff;
    private DateTime passageStepOffUntil;

    private void ForgetDeadPassages()
    {
        GameActions.DeadExits.Clear();
        passageStoodSince = passageStoodSeen = DateTime.MinValue;
        passageRetries = 0;
        passageStepOff = null;
    }

    /// <summary>True when the exit under our feet has had its time and we're leaving it.</summary>
    private bool PassageDoesNothing(DateTime now, IGameObject passage, float off)
    {
        if (GameActions.InCombat || GameActions.BetweenAreas || off > 0.9f || GameActions.HasAnyStatus(Ids.TrapForms))
        {
            passageStoodSince = DateTime.MinValue;
            return false;
        }
        // Out of the loop for a while (a rest, a fight): the count starts again.
        if (passageStoodSince == DateTime.MinValue || now - passageStoodSeen > TimeSpan.FromSeconds(1)) passageStoodSince = now;
        passageStoodSeen = now;
        var fake = IsFakeExit();
        if (!fake && now - passageStoodSince < PassageTakes) return false;
        passageStoodSince = DateTime.MinValue;

        var here = passage.Position;
        Plugin.Log.Info("Floor {Floor}: around the {Exit} that did nothing: {Objects}", floor, Dungeon.Current.PassageName, string.Join("; ",
            Plugin.ObjectTable.Where(o => o.ObjectKind == ObjectKind.EventObj && GameActions.FlatDistance(o.Position, here) < 60f)
                .Select(o => $"{o.Name.TextValue} {o.BaseId} at {o.Position.X:F1},{o.Position.Z:F1}{(o.IsTargetable ? " targetable" : "")}")));
        PinOnCairn(false);
        var another = Plugin.ObjectTable.Any(o => o.BaseId == Dungeon.Current.PassageObject && GameActions.FlatDistance(o.Position, here) > 1f
                                                  && !GameActions.DeadExits.Any(e => GameActions.FlatDistance(e, o.Position) < 1f));
        if (fake || another || passageRetries >= PassageRetries)
        {
            GameActions.DeadExits.Add(here);
            passageRetries = 0;
            Note($"Floor {floor}: this {Dungeon.Current.PassageName} is {(fake ? "a fake" : "taking us nowhere")}, {(another ? "on to the other one" : "looking for another one")}.");
        }
        else
        {
            passageRetries++;
            Note($"Floor {floor}: this {Dungeon.Current.PassageName} isn't taking us, stepping off and back on ({passageRetries}).");
        }

        var at = GameActions.Player!.Position;
        passageStepOff = DodgeSpot.Nearest(at, 8f, s => GameActions.FlatDistance(s, here) >= 4.5f && StraightLineClear(at, s) && Walls.Clear(at, s) && Navmesh.OnMesh(s))
                         ?? DodgeSpot.Nearest(at, 8f, s => GameActions.FlatDistance(s, here) >= 4.5f && Walls.Clear(at, s) && Navmesh.OnMesh(s));
        if (passageStepOff is not { } spot) return true;
        passageStepOffUntil = now + TimeSpan.FromSeconds(4);
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        Navmesh.MoveTo(spot);
        return true;
    }

    private bool IsFakeExit()
    {
        var dd = Palace.Director;
        if (dd == null) return false;
        var live = new int[25];
        var rooms = dd->MapData;
        for (var i = 0; i < rooms.Length && i < live.Length; i++) live[i] = (int)rooms[i];
        return FakeExitRule.IsFake(mapRecorder.Rooms, live, mapRecorder.Room);
    }

    private bool SteppingOffPassage(DateTime now)
    {
        if (passageStepOff is not { } spot) return false;
        if (now < passageStepOffUntil && !GameActions.InCombat && GameActions.FlatDistance(GameActions.Player!.Position, spot) > 0.7f) return true;
        passageStepOff = null;
        if (!Halted && DungeonMovementHold() == null && !dodgeHeld) Vbm.Set("AIConfig", "ForbidMovement", "false");
        return false;
    }
}
