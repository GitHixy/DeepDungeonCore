using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace AutoPalace.Engine;

/// <summary>
/// An area is about to land on us and VBM isn't moving: out of it ourselves. It leaves nearly all of them, but one cone
/// it stood in (the Orthos Dahak's the Look) takes 90-110% of a damage dealer's HP. Between fights VBM is often paused,
/// and some monsters cast on us from across the room without ever joining a fight (Heavenly Ichijama's Accursed Pox, 140%).
/// </summary>
public sealed unsafe partial class Runner
{
    private Vector3 stoodAt;
    private DateTime stoodSince;
    private DateTime nextStepOut;
    private bool steppingOut;

    /// <summary>Inside a dungeon, nothing is between us and the spot: no wall, ledge, closed corridor or place that stopped us before.</summary>
    private bool StraightTo(Vector3 spot)
        => Plugin.Condition[ConditionFlag.InDeepDungeon] && GameActions.Player is { } player
           && DirectWalk.Works(player.Position, spot, (from, to) => !IntoBump(from, to) && !Walls.WalkBlocked(from, to) && Walls.Clear(from, to), Navmesh.Ground, hurry: dodgeHeld);

    /// <summary>Out of an attack with the route still being planned: straight there meanwhile, as long as no wall is seen on the way.</summary>
    private bool DontWaitForRoute(Vector3 spot)
        => dodgeHeld && Plugin.Condition[ConditionFlag.InDeepDungeon] && GameActions.Player is { } player
           && GameActions.FlatDistance(player.Position, spot) <= DirectWalk.HurryReach && !IntoBump(player.Position, spot) && Walls.Clear(player.Position, spot);

    /// <summary>True while the movement is ours for it.</summary>
    private bool StepOut(DateTime now, IPlayerCharacter player)
    {
        var at = player.Position;
        var fighting = GameActions.InCombat;
        var areas = AreasBeingCast();
        var on = areas.Where(a => !a.Zone.Safe(at)).OrderBy(a => CastLeft(a.Caster)).FirstOrDefault().Caster;
        if (on == null || StepOutRule.GotAway(GameActions.FlatDistance(at, stoodAt)))
        {
            stoodAt = at;
            stoodSince = now;
        }
        if (steppingOut && dodgeHeld)
        {
            // Out: wait for it to land, VBM would walk back in to hit.
            if (on == null)
            {
                if (Navmesh.Busy && GameActions.FlatDistance(at, dodgeGoal) < 0.5f) Navmesh.Stop();
                return areas.Any(a => a.Caster.GameObjectId == dodgeCaster);
            }
            var stalled = DodgeStalled(at, now);
            if (!stalled && Navmesh.Busy) return true;
            if (stalled) RememberBump(at, []);
        }
        else
        {
            steppingOut = false;
            if (on == null || now < nextStepOut || Snap.IsBossFloor || DungeonMovementHold() != null || GameActions.Incapacitated
                || !StepOutRule.Ours(GameActions.Role == "Tank", fighting, floor, Dungeon.Current.AreasKillFrom)
                || (fighting && (Halted || passageHold || dragHeld))) return false;
        }

        nextStepOut = now + TimeSpan.FromSeconds(0.1);
        var left = CastLeft(on);
        var reach = left * RunSpeed;
        var zones = areas.ConvertAll(a => a.Zone);
        var traps = TrapsMatter ? TrapSpots() : [];
        var sleepers = Sleepers(at);
        bool Walkable(Vector3 s) => GameActions.FlatDistance(at, s) <= reach && !IntoBump(at, s) && Walls.Clear(at, s) && Navmesh.OnMesh(s);
        if (DodgeSpot.AmongQuiet(at, zones, traps, TrapClearance, Walkable, sleepers, reach) is not { } exit) return false;
        var walk = GameActions.FlatDistance(at, exit) / RunSpeed;
        if (!steppingOut && fighting && !StepOutRule.Due((float)(now - stoodSince).TotalSeconds, left, walk, areas.Count(a => !a.Zone.Safe(at)),
                UnmarkedCones.Width(on.CastActionId) != null, floor >= Dungeon.Current.AreasKillFrom && !Snap.IsBossFloor)
            && !(sleepers.Length > 0 && StepOutRule.Quieter(at, exit, DodgeSpot.Among(at, zones, traps, TrapClearance, Walkable), sleepers, left, walk))) return false;

        if (!steppingOut)
            Note($"Floor {floor}: standing in {ActionName(on.CastActionId)} from the {on.En()} with {left:F1} s left, stepping out ({GameActions.FlatDistance(at, exit):F0} y).");
        if (!steppingOut && !fighting)
        {
            // Whatever walk was being planned would take us off this one.
            safeTask = null;
            safeWaitFor = null;
            roundWalls = null;
            bestPath = null;
        }
        steppingOut = true;
        HoldFor(on, at, now);
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        dodgeGoal = exit;
        Navmesh.MoveTo(exit);
        return true;
    }
}
