using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Two minutes out of combat around one spot: every careful way on has been refused, and waiting longer only runs the
/// set's hour out. vnavmesh's plain way to the passage's room or the nearest monster, possible traps or not.
/// </summary>
public sealed partial class Runner
{
    private static readonly TimeSpan LastResortAfter = TimeSpan.FromMinutes(2);

    private Vector3 idleAt;
    private int idleFloor;
    private TimeSpan idleFor;
    private DateTime idleSeen;

    /// <summary>True when it started such a walk. Only called while exploring: fights, recovery and coffers don't count.</summary>
    private bool LastResort(DateTime now)
    {
        if (GameActions.Player?.Position is not { } at || GameActions.Occupied || GameActions.Incapacitated) return false;
        if (idleFloor != floor || GameActions.FlatDistance(at, idleAt) > 20f)
        {
            idleFloor = floor;
            idleAt = at;
            idleFor = TimeSpan.Zero;
        }
        else if (now - idleSeen < TimeSpan.FromSeconds(1)) idleFor += now - idleSeen;
        idleSeen = now;
        if (idleFor < LastResortAfter || combatWalkUntil != DateTime.MinValue || GameActions.HpRatio < 0.8f) return false;
        if (WayOutOfHere(at) is not { } goal || NeverWakes(goal, KeepClearRule.GoalClear).Count > 0) return false;

        // Half a minute until the next try.
        idleFor = LastResortAfter - TimeSpan.FromSeconds(30);
        EndBackOff();
        safeTask = null;
        roundWalls = null;
        Halt("combat-walk", true);
        combatWalkUntil = now + TimeSpan.FromSeconds(25);
        combatWalkStarted = now;
        escapeWalk = true;
        Explain("Two minutes without a safe way on: walking straight there, possible traps or not.");
        Note($"Floor {floor}: two minutes around the same spot with every way refused, walking straight on ({GameActions.FlatDistance(goal, at):F0} y), possible traps or not.");
        return Navmesh.MoveTo(goal);
    }

    private Vector3? WayOutOfHere(Vector3 at)
    {
        if (Snap.PassageActive && GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) is { } passage) return passage.Position;
        var room = Enumerable.Range(0, mapRecorder.Rooms.Count).FirstOrDefault(r => (mapRecorder.Rooms[r] & 32) != 0, -1);
        if (room >= 0 && room != mapRecorder.Room && mapRecorder.Middle(room) is { } middle
            && Navmesh.Near(new Vector3(middle.X, at.Y, middle.Y), 25f) is { } spot) return spot;
        return Plugin.ObjectTable.OfType<Dalamud.Game.ClientState.Objects.Types.IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsTargetable && n.CurrentHp > 0 && !NeverWake(n))
            .OrderBy(n => GameActions.FlatDistance(n.Position, at)).FirstOrDefault()?.Position;
    }
}
