using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace AutoPalace.Engine;

/// <summary>
/// An area is about to land on us and VBM isn't moving: out of it ourselves. It leaves nearly all of them, but one cone
/// it stood in (the Orthos Dahak's the Look) takes 90-110% of a damage dealer's HP.
/// </summary>
public sealed unsafe partial class Runner
{
    private Vector3 stoodAt;
    private DateTime stoodSince;
    private DateTime nextStepOut;
    private bool steppingOut;

    /// <summary>True while the movement is ours for it.</summary>
    private bool StepOut(DateTime now, IPlayerCharacter player)
    {
        var at = player.Position;
        var areas = AreasBeingCast();
        var on = areas.Where(a => !a.Zone.Safe(at)).OrderBy(a => CastLeft(a.Caster)).FirstOrDefault().Caster;
        if (on == null || GameActions.FlatDistance(at, stoodAt) > 0.4f)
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
            if (on == null || now < nextStepOut || GameActions.Role == "Tank" || Snap.IsBossFloor || !GameActions.InCombat
                || Halted || passageHold || dragHeld || DungeonMovementHold() != null || GameActions.Incapacitated) return false;
        }

        nextStepOut = now + TimeSpan.FromSeconds(0.1);
        var left = CastLeft(on);
        var reach = left * RunSpeed;
        if (DodgeSpot.AmongQuiet(at, areas.ConvertAll(a => a.Zone), TrapsMatter ? TrapSpots() : [], TrapClearance,
                s => GameActions.FlatDistance(at, s) <= reach && !IntoBump(at, s) && Walls.Clear(at, s) && Navmesh.OnMesh(s),
                Sleepers(at), reach) is not { } exit) return false;
        if (!steppingOut && !StepOutRule.Due((float)(now - stoodSince).TotalSeconds, left, GameActions.FlatDistance(at, exit) / RunSpeed,
                areas.Count(a => !a.Zone.Safe(at)))) return false;

        if (!steppingOut)
            Note($"Floor {floor}: standing in {ActionName(on.CastActionId)} from the {on.En()} with {left:F1} s left, stepping out ({GameActions.FlatDistance(at, exit):F0} y).");
        steppingOut = true;
        HoldFor(on, at, now);
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        dodgeGoal = exit;
        Navmesh.MoveTo(exit);
        return true;
    }
}
