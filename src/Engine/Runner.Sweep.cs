using System;
using System.Collections.Generic;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Learning;

namespace AutoPalace.Engine;

/// <summary>
/// A stone that kills everyone on the floor also opens the way out, often with half the rooms unseen. They're empty for a while:
/// round those with coffers first (<see cref="FloorSweep"/>). <see cref="OpenDroppedCoffers"/> opens them once they're in reach.
/// </summary>
public sealed unsafe partial class Runner
{
    private const string SweepHalt = "rooms";

    /// <summary>Close enough to a room's middle to have seen what's in it.</summary>
    private const float SweepSeen = 12f;

    /// <summary>
    /// A stone emptied this floor: its coffers are worth a way past a possible trap or two, as the monsters and the way out
    /// are on any floor. Never one that a Sight has shown.
    /// </summary>
    private bool FewTrapsForCoffers => stoneUsed != 0 && Dungeon.Current.StoneClears(stoneUsed) && Snap.PassageActive && !GameActions.InCombat
                                       && GameActions.HpRatio >= 0.8f && !pomanderTookEffect.Contains(Pomander.Sight);

    private int sweepFloor;
    private int? sweepRoom;
    private readonly HashSet<int> sweepDone = [];
    private DateTime sweepTick = DateTime.MinValue;
    private DateTime sweepSince = DateTime.MinValue;
    private DateTime sweepCloserAt = DateTime.MinValue;
    private float sweepBest = float.MaxValue;

    /// <summary>True while walking to one of those rooms.</summary>
    private bool SweepRooms(DateTime now)
    {
        if (sweepFloor != floor)
        {
            sweepFloor = floor;
            sweepDone.Clear();
            EndSweep();
        }
        if (stoneUsed == 0 || !Dungeon.Current.StoneClears(stoneUsed) || !Snap.PassageActive || Snap.IsBossFloor || !OpensCoffers || LateForCoffers
            || !CofferDetour.Plenty(setToSpare) || GameActions.Transformed || now - onCairnAt < TimeSpan.FromSeconds(10)
            || mapRecorder.Room is not (>= 0 and < 25 and var mine) || GameActions.Player is not { } player)
        {
            EndSweep();
            return false;
        }

        var coffers = mapRecorder.Coffers;
        var silver = HuntingSilver && !SilverUseless();
        // What was seen in the rooms walked before is the coffer rules' to go back for.
        sweepDone.UnionWith(mapRecorder.Walked);
        sweepDone.Add(mine);
        // Back from a coffer: the time it took isn't this walk's.
        if (now - sweepTick > TimeSpan.FromSeconds(1))
        {
            if (sweepRoom != null) sweepSince += now - sweepTick;
            sweepCloserAt = now;
            safeOptionalFailed = false;
        }
        sweepTick = now;
        if (sweepRoom is { } to && (sweepDone.Contains(to) && AtMiddle(to) || !FloorSweep.Worth(mapRecorder.Rooms, coffers, to, silver)
                                    || safeOptionalFailed || now - sweepCloserAt > TimeSpan.FromSeconds(6) || now - sweepSince > TimeSpan.FromSeconds(40)))
        {
            sweepDone.Add(to);
            safeOptionalFailed = false;
            EndSweep();
        }
        if (sweepRoom == null)
        {
            if (FloorSweep.Next(mapRecorder.Rooms, coffers, mine, sweepDone, silver) is not { } next) return false;
            sweepRoom = next;
            sweepSince = sweepCloserAt = sweepTick = now;
            sweepBest = float.MaxValue;
            safeOptionalFailed = false;
            safeTask = null;
            roundWalls = null;
            Navmesh.Stop();
            Note($"Floor {floor}: every monster is dead, looking for coffers in room {next}, {CairnGrid.Describe(next, mine)}, before the {Dungeon.Current.PassageName}.");
        }

        var room = sweepRoom.Value;
        if (mapRecorder.Middle(room) is not { } middle || Navmesh.Near(new Vector3(middle.X, player.Position.Y, middle.Y), 25f) is not { } goal)
        {
            sweepDone.Add(room);
            EndSweep();
            return false;
        }
        var left = GameActions.FlatDistance(goal, player.Position);
        if (left < sweepBest - 1f) (sweepBest, sweepCloserAt) = (left, now);
        // A way round walks away from it at first.
        else if (Navmesh.Busy && FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance()->IsPlayerMoving) sweepCloserAt = now;
        SetStep(Phase.Exploring, $"Floor {floor}: looking for coffers in the rooms left");
        Halt(SweepHalt, true);
        watchSince = DateTime.MinValue;
        if (!Navmesh.Busy && !SafeNavBusy && ActionReady(1)) SafeMoveTo(OffTraps(goal), $"room {room}", now, optional: true, fewTrapsOk: FewTrapsForCoffers);
        return true;

        bool AtMiddle(int r) => mapRecorder.Middle(r) is not { } m || Vector2.Distance(m, new(player.Position.X, player.Position.Z)) < SweepSeen;
    }

    private void EndSweep()
    {
        if (sweepRoom != null && !GameActions.InCombat) Navmesh.Stop();
        sweepRoom = null;
        Halt(SweepHalt, false);
    }
}
