using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// A floor whose map is hidden (a votive candelabra's effect in Pilgrim's Traverse, until a Sight or a Mazeroot): the game no
/// longer says which room we're in, and VBM, which goes from room to room by it, stands still. It still fights and dodges;
/// the walking between fights is ours: the closest monsters, then the other rooms, until the way out is in sight.
/// </summary>
public sealed partial class Runner
{
    private int blindFloor;
    private int blindKills;
    private DateTime blindNext = DateTime.MinValue;
    private readonly HashSet<ulong> blindTried = [];

    /// <summary>True when it has just started a walk; <see cref="UpdateCombatStuck"/> sees it through.</summary>
    private bool ExploreWithoutMap(DateTime now)
    {
        if (blindFloor != floor) { blindFloor = floor; blindTried.Clear(); blindNext = DateTime.MinValue; }
        if (!mapRecorder.RoomHidden || Snap.IsBossFloor || GameActions.InCombat || GameActions.Incapacitated || holdingForRecovery
            || pinnedOnCairn || dodgeHeld || lookingAway || dropGoing != 0 || GameActions.HpRatio < 0.7f
            || combatWalkUntil != DateTime.MinValue || SafeNavBusy || Navmesh.Busy || now < selfWalkBlockedUntil || now < blindNext
            || GameActions.Player is not { } player) return false;
        // In sight and open: the walk to it has its own code.
        if (Snap.PassageActive && GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) != null) return false;
        blindNext = now + TimeSpan.FromSeconds(1.5);
        EndBackOff();
        if (Snap.Count(Pomander.Sight) > 0 && !usedThisFloor.Contains(Pomander.Sight) && UsePomanderTracked(Pomander.Sight, now))
        {
            Note($"Floor {floor}: {Palace.Name(Pomander.Sight)} (the map is hidden).");
            return false;
        }
        if (blindKills != (record?.Kills ?? 0))
        {
            blindKills = record?.Kills ?? 0;
            blindTried.Clear();
        }

        var at = player.Position;
        if (!Snap.PassageActive && NextWithoutMap(at) is { } next)
        {
            blindTried.Add(next.GameObjectId);
            Halt("combat-walk", true);
            combatWalkUntil = now + TimeSpan.FromSeconds(25);
            combatWalkStarted = now;
            escapeWalk = true;
            if (SafeMoveTo(next.Position, next.En(), now, nothingElse: true))
            {
                Note($"Floor {floor}: no map, walking to {next.En()} myself ({Vector3.Distance(next.Position, at):F0} y).");
                return true;
            }
            combatWalkUntil = DateTime.MinValue;
            escapeWalk = false;
            Halt("combat-walk", false);
            return false;
        }
        return WalkToAnotherRoom(now, at);
    }

    /// <summary>The closest one on foot, those in a group we can take before the others.</summary>
    private IBattleNpc? NextWithoutMap(Vector3 at)
    {
        var most = TankPacks ? TankPullNow() : 1;
        return Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable && !blindTried.Contains(n.GameObjectId)
                        && Vector3.Distance(n.Position, at) < 80f && !Feared(n) && !IsWraith(n)
                        && !n.En().Contains("Mimic", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => SleepersAround(n.Position, PackRadius).Count > most).ThenBy(n => WalkDistance(n, at))
            .FirstOrDefault();
    }
}
