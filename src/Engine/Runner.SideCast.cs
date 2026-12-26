using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Attacks in two parts, the second with no marker: one half of the room and then the other, or a charge that comes back
/// along its own line. VBM leaves the first part and walks into the second: that one is ours.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>How long after the first part the second can still come: measured for the charge, which hits 3.6 s later.</summary>
    private const float OtherHalfFor = 2.5f, WayBackFor = 3.9f;

    /// <summary>The first part's time left when last seen: an interrupted one brings no second.</summary>
    private (ulong Caster, uint Action, Func<float, DodgeSpot.Zone> Zone, float Left, DateTime Lands, float For)? secondPart;
    private bool secondPartNoted;
    private (ulong Caster, uint Action) sideCastNoted;

    private void NoteSideCast(IBattleNpc n, BeastAbility move, DateTime now)
    {
        var facing = CastFacing(n);
        if (move.BothSides) 
        {
            var (from, range) = (n.Position, CastRow(n)?.EffectRange ?? 20);
            NoteSecondPart(n, spare => DodgeSpot.Zone.Cone(from, facing + MathF.PI, range, 180, spare), OtherHalfFor, now);
        }
        if (sideCastNoted == (n.GameObjectId, n.CastActionId)) return;
        sideCastNoted = (n.GameObjectId, n.CastActionId);
        Plugin.Log.Debug("Floor {Floor}: {Move} from the {Name} goes to its {Side}, VBM steps out of it", floor, ActionName(n.CastActionId), n.En(),
            MathF.Sin(facing - n.Rotation) > 0 ? "left" : "right");
    }

    /// <summary>The line it charges down. Behind its start is out of both ways, and it ends up next to us again.</summary>
    private void NoteWayBack(IBattleNpc n, DateTime now)
    {
        if (CastRow(n) is not { } a) return;
        var (from, facing) = (n.Position, CastFacing(n));
        NoteSecondPart(n, spare => DodgeSpot.Zone.Line(from, facing, a.EffectRange, a.XAxisModifier, spare), WayBackFor, now);
    }

    private void NoteSecondPart(IBattleNpc n, Func<float, DodgeSpot.Zone> zone, float lasts, DateTime now)
    {
        secondPartNoted = false;
        secondPart = (n.GameObjectId, n.CastActionId, zone, CastLeft(n), now.AddSeconds(CastLeft(n)), lasts);
    }

    /// <summary>The second part itself being cast: it's dodged as the second part, not as a new attack to get behind.</summary>
    private bool IsSecondPart(IBattleNpc n, DateTime now)
        => secondPart is { } part && part.Caster == n.GameObjectId && part.Action != n.CastActionId
           && now >= part.Lands && now <= part.Lands.AddSeconds(part.For);

    private static Lumina.Excel.Sheets.Action? CastRow(IBattleNpc n)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId);

    /// <summary>True while the movement is ours to be out of the second part.</summary>
    private bool OutOfSecondPart(DateTime now, IPlayerCharacter player)
    {
        if (secondPart is not { } part || now < part.Lands) return false;
        var caster = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId == part.Caster);
        if (caster == null || caster.IsDead || part.Left > 0.4f || now > part.Lands.AddSeconds(part.For))
        {
            secondPart = null;
            return false;
        }

        var at = player.Position;
        var held = dodgeHeld && dodgeCaster == part.Caster;
        // A walk ends up to a yalm short of its goal: it aims farther out than what counts as out.
        var (area, aim) = (part.Zone(1f), part.Zone(2.5f));
        if (area.Safe(at) && !(held && Navmesh.Busy && !aim.Safe(at)))
        {
            if (held && Navmesh.Busy) Navmesh.Stop();
            HoldFor(caster, at, now);
            return true;
        }
        if (held && Navmesh.Busy && aim.Safe(dodgeGoal)) return true;
        if (DodgeSpot.Among(at, [aim], TrapsMatter ? TrapSpots() : [], TrapClearance, s => Walls.Clear(at, s) && Navmesh.OnMesh(s)) is not { } exit) return false;
        if (!held || !secondPartNoted) Note($"Floor {floor}: the second part of {ActionName(part.Action)} from the {caster.En()} comes next, out of its way ({GameActions.FlatDistance(at, exit):F0} y).");
        secondPartNoted = true;
        HoldFor(caster, at, now);
        dodgeGoal = exit;
        Navmesh.MoveTo(exit);
        return true;
    }
}
