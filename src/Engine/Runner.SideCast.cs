using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Attacks in two parts, the second with no marker: one half of the room and then the other, a charge that comes back
/// along its own line, a cone in front and then behind, the same cone again, or a blast and then all around it. VBM leaves the first part and walks into the second: that one is ours.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>How long after the first part the second can still come: measured for the charge, which hits 3.6 s later.</summary>
    private const float OtherHalfFor = 2.5f, WayBackFor = 3.9f;

    /// <summary>The Invoked Gusion's other half hits 3.3 s after the first, for four times a damage dealer's HP.</summary>
    private const float SmiteHalfFor = 3.9f;

    /// <summary>A blast and donut pair: the second hits 3.3 s after the first, on the same circle of 10 y.</summary>
    private const float TurnedOutFor = 3.6f, PairRadius = 10f;

    /// <summary>Buster Knuckles, 15 y around where Moatmaker fell: hits 2.4 s after it.</summary>
    private const float WiderFor = 2.8f, WiderRadius = 15f;

    /// <summary>The cone out of its back: hits 3.6 s after the front one, Poison Pollen Pair's 5.6 s after.</summary>
    private const float BehindFor = 3.9f, PollenBehindFor = 5.9f;
    private const uint PoisonPollenPair = 41344;

    /// <summary>
    /// Hail of Heels (Forgiven Arrogance) lands three more times where the first did, with no cast: the last one hit
    /// 6.2 s after it, the monster's next move comes 8.6 s after.
    /// </summary>
    private const uint HailOfHeels = 44759;
    private const float RepeatsFor = 6.7f;

    /// <summary>
    /// Tusk Butt (Heavenly Mammoth, 74-77) has no cast: it hits 2.8 s after Wooly Inspiration ends, most of a tank's HP, and
    /// never farther than 8 y from its middle. The monster stands still meanwhile.
    /// </summary>
    private const uint WoolyInspiration = 12218;
    private const float TuskFor = 3.2f, TuskReach = 6f;

    /// <param name="Left">The first part's time left when last seen: an interrupted one brings no second.</param>
    private sealed record SecondPart(ulong Caster, uint Action, Func<float, DodgeSpot.Zone> Zone, float Left, DateTime Lands, float For);

    private readonly List<SecondPart> secondParts = [];
    private bool secondPartNoted;

    /// <summary>
    /// Accelerate (Traverse Talos) lands on a spot, then Subduction goes off with no cast 3 s later: a ring from 5 to 10 y around
    /// it, 135% of a Reaper's HP. VBM steps back in to the monster: until it's over, the movement is its alone.
    /// </summary>
    private const uint Accelerate = 42516;
    private const float RingFor = 3.4f;
    private DateTime ringUntil = DateTime.MinValue;

    private bool RingComing(DateTime now)
    {
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
            if (n.IsCasting && n.CastActionId == Accelerate && !n.IsDead) ringUntil = now.AddSeconds(CastLeft(n) + RingFor);
        return now < ringUntil;
    }
    private (ulong Caster, uint Action) sideCastNoted;

    private void NoteSideCast(IBattleNpc n, BeastAbility move, DateTime now)
    {
        var facing = HalfFacing(n) ?? CastFacing(n);
        if (move.BothSides)
        {
            var (from, range) = (n.Position, CastRow(n)?.EffectRange ?? 20);
            NoteSecondPart(n, spare => DodgeSpot.Zone.Cone(from, facing + MathF.PI, range, 180, spare), HalfFacing(n) != null ? SmiteHalfFor : OtherHalfFor, now);
        }
        if (sideCastNoted == (n.GameObjectId, n.CastActionId)) return;
        sideCastNoted = (n.GameObjectId, n.CastActionId);
        Plugin.Log.Debug("Floor {Floor}: {Move} from the {Name} goes to its {Side} first", floor, ActionName(n.CastActionId), n.En(),
            MathF.Sin(facing - n.Rotation) > 0 ? "left" : "right");
    }

    /// <summary>The line it charges down. Behind its start is out of both ways, and it ends up next to us again.</summary>
    private void NoteWayBack(IBattleNpc n, DateTime now)
    {
        if (CastRow(n) is not { } a) return;
        var (from, facing) = (n.Position, CastFacing(n));
        NoteSecondPart(n, spare => DodgeSpot.Zone.Line(from, facing, a.EffectRange, a.XAxisModifier, spare), WayBackFor, now);
    }

    /// <summary>The front cone turned round. Its flanks are out of both.</summary>
    private void NoteBehind(IBattleNpc n, DateTime now)
    {
        var (from, facing, range) = (n.Position, CastFacing(n), CastRow(n)?.EffectRange ?? 12);
        var degrees = DodgeSpot.FanDegrees(CastRow(n)?.Omen.ValueNullable?.Path.ExtractText()) ?? 180;
        NoteSecondPart(n, spare => DodgeSpot.Zone.Cone(from, facing + MathF.PI, range, degrees, spare),
            n.CastActionId == PoisonPollenPair ? PollenBehindFor : BehindFor, now);
    }

    /// <summary>The same cone again: its back stays the place to be.</summary>
    private void NoteRepeats(IBattleNpc n, DateTime now)
    {
        var (from, facing, range) = (n.Position, CastFacing(n), CastRow(n)?.EffectRange ?? 8);
        NoteSecondPart(n, spare => DodgeSpot.Zone.Cone(from, facing, range, 180, spare), RepeatsFor, now);
    }

    /// <summary>The other part of a blast and donut pair, the same circle turned inside out.</summary>
    private void NoteTurnedOut(IBattleNpc n, bool donut, DateTime now)
    {
        var from = n.Position;
        // A donut's row has no size for its middle, only the marker's name does: the pair's own second row says 10.
        var radius = donut && BlastRadius(n, 0f) is > 0f and var known ? known : PairRadius;
        NoteSecondPart(n, spare => new(from, donut ? radius - spare : radius + spare, StayIn: donut), TurnedOutFor, now);
    }

    /// <summary>The blow all around it that comes after its cone.</summary>
    private void NoteTusk(IBattleNpc n, DateTime now)
    {
        var (from, radius) = (n.Position, n.HitboxRadius + TuskReach);
        NoteSecondPart(n, spare => new(from, radius + spare, StayIn: false), TuskFor, now);
    }

    /// <summary>The wider circle that follows one on the ground, around the same spot.</summary>
    private void NoteWider(IBattleNpc n, Vector3 middle, DateTime now)
        => NoteSecondPart(n, spare => new(middle, WiderRadius + spare, StayIn: false), WiderFor, now);

    private void NoteSecondPart(IBattleNpc n, Func<float, DodgeSpot.Zone> zone, float lasts, DateTime now)
    {
        if (secondParts.RemoveAll(p => p.Caster == n.GameObjectId) == 0) secondPartNoted = false;
        secondParts.Add(new(n.GameObjectId, n.CastActionId, zone, CastLeft(n), now.AddSeconds(CastLeft(n)), lasts));
    }

    /// <summary>The second part itself being cast: it's dodged as the second part, not as a new attack to get behind.</summary>
    private bool IsSecondPart(IBattleNpc n, DateTime now)
        => secondParts.Any(p => p.Caster == n.GameObjectId && p.Action != n.CastActionId && now >= p.Lands && now <= p.Lands.AddSeconds(p.For));

    /// <summary>The second parts still to land, their first ones over.</summary>
    private List<(IBattleNpc Caster, SecondPart Part)> ComingSecondParts(DateTime now)
    {
        List<(IBattleNpc, SecondPart)> coming = [];
        secondParts.RemoveAll(p =>
        {
            if (now < p.Lands) return false;
            if (p.Left > 0.4f || now > p.Lands.AddSeconds(p.For)
                || Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId == p.Caster) is not { IsDead: false } caster) return true;
            coming.Add((caster, p));
            return false;
        });
        return coming;
    }

    private static Lumina.Excel.Sheets.Action? CastRow(IBattleNpc n)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId);

    /// <summary>True while the movement is ours to be out of the second part.</summary>
    private bool OutOfSecondPart(DateTime now, IPlayerCharacter player)
    {
        var coming = ComingSecondParts(now);
        if (coming.Count == 0) return false;
        var (caster, part) = coming[0];
        var at = player.Position;
        var held = dodgeHeld && dodgeCaster == part.Caster;
        // What else is being cast, on the guides' list or not: out of that too when a spot allows it.
        var others = CastAreas(0, 1f);
        // A walk ends up to a yalm short of its goal: it aims farther out than what counts as out.
        List<DodgeSpot.Zone> areas = [.. coming.Select(c => c.Part.Zone(1f)), .. others], aims = [.. coming.Select(c => c.Part.Zone(2.5f)), .. others];
        if (areas.All(a => a.Safe(at)) && !(held && Navmesh.Busy && !aims.All(a => a.Safe(at))))
        {
            if (held && Navmesh.Busy) Navmesh.Stop();
            HoldFor(caster, at, now);
            return true;
        }
        if (held && Navmesh.Busy && aims.All(a => a.Safe(dodgeGoal))) return true;
        var exit = Spot(aims) ?? (others.Count > 0 ? Spot(areas) : null);
        // No spot out of everything: out of the second part at least. Out of that already, VBM steps out of the rest.
        if (exit == null && coming.Any(c => !c.Part.Zone(1f).Safe(at))) exit = Spot([.. coming.Select(c => c.Part.Zone(2.5f))]);
        if (exit is not { } goal) return false;
        if (!held || !secondPartNoted) Note($"Floor {floor}: the second part of {ActionName(part.Action)} from the {caster.En()} comes next, out of its way ({GameActions.FlatDistance(at, goal):F0} y).");
        secondPartNoted = true;
        HoldFor(caster, at, now);
        dodgeGoal = goal;
        Navmesh.MoveTo(goal);
        return true;

        Vector3? Spot(List<DodgeSpot.Zone> zones)
            => DodgeSpot.Among(at, zones, TrapsMatter ? TrapSpots() : [], TrapClearance, s => Walls.Clear(at, s) && Navmesh.OnMesh(s));
    }
}
