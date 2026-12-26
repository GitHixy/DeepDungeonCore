using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Casts that hit one half of the room, at the caster's left or right. VBM leaves the first half. Some monsters hit the
/// other half right after, with no cast and no marker: we cross over as soon as the first one lands.
/// </summary>
public sealed unsafe partial class Runner
{
    private const float SecondHalfFor = 2.5f;

    private (ulong Caster, uint Action, float Facing, float Range, DateTime Lands)? secondHalf;
    private (ulong Caster, uint Action) sideCastNoted;

    private void NoteSideCast(IBattleNpc n, BeastAbility move, DateTime now)
    {
        var facing = CastFacing(n);
        if (move.BothSides)
        {
            var range = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId)?.EffectRange ?? 20;
            secondHalf = (n.GameObjectId, n.CastActionId, facing + MathF.PI, range, now.AddSeconds(CastLeft(n)));
        }
        if (sideCastNoted == (n.GameObjectId, n.CastActionId)) return;
        sideCastNoted = (n.GameObjectId, n.CastActionId);
        Plugin.Log.Debug("Floor {Floor}: {Move} from the {Name} goes to its {Side}, VBM steps out of it", floor, ActionName(n.CastActionId), n.En(),
            MathF.Sin(facing - n.Rotation) > 0 ? "left" : "right");
    }

    /// <summary>True while the movement is ours to be out of the other half.</summary>
    private bool OutOfSecondHalf(DateTime now, IPlayerCharacter player)
    {
        if (secondHalf is not { } half || now < half.Lands) return false;
        var caster = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId == half.Caster);
        if (caster == null || caster.IsDead || now > half.Lands.AddSeconds(SecondHalfFor))
        {
            secondHalf = null;
            return false;
        }

        var at = player.Position;
        var zone = DodgeSpot.Zone.Cone(caster.Position, half.Facing, half.Range, 180, 0.5f);
        var held = dodgeHeld && dodgeCaster == half.Caster;
        if (zone.Safe(at))
        {
            if (held && Navmesh.Busy) Navmesh.Stop();
            HoldFor(caster, at, now);
            return true;
        }
        if (held && Navmesh.Busy && zone.Safe(dodgeGoal)) return true;
        if (DodgeSpot.Among(at, [zone], TrapsMatter ? TrapSpots() : [], TrapClearance, s => Walls.Clear(at, s) && Navmesh.OnMesh(s)) is not { } exit) return false;
        if (!held) Note($"Floor {floor}: the other half of {ActionName(half.Action)} from the {caster.En()} comes next, crossing over ({GameActions.FlatDistance(at, exit):F0} y).");
        HoldFor(caster, at, now);
        dodgeGoal = exit;
        Navmesh.MoveTo(exit);
        return true;
    }
}
