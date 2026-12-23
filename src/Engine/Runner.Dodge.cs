using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// What VBM doesn't know about ordinary Palace monsters. Its floor modules only handle gazes and a few
/// interrupts, so an untelegraphed cone like the Manticore's Ripper Claw (up to 73% of max HP) is never
/// dodged. The bestiary marks those moves "directional": we step behind the caster.
/// Also: Charybdis (90% of max HP) can be interrupted, so the interrupt is kept for it; and four monsters at
/// once empty the defensive cooldowns, so a fight that starts next to sleeping monsters is moved away from them.
/// </summary>
public sealed unsafe partial class Runner
{
    private bool dodgeHeld;
    private ulong dodgeCaster;
    private Vector3 dodgeGoal;

    /// <summary>
    /// Moves the bestiary says to dodge, while the cast lasts: an untelegraphed cone aimed at us (get behind
    /// the caster), an AoE around the caster (get out: 100-tonze Swing, the Ram's Voice, Tremblor, Cry) or a
    /// donut (get in: the Dragon's Voice, Death Spiral).
    /// </summary>
    private void DodgeDirectional(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead || GameActions.HasStatus(Ids.Transfigured)) { EndDodge(); return; }

        IBattleNpc? caster = null;
        Learning.BeastAbility? move = null;
        List<DodgeSpot.Zone> zones = [];
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsCasting || n.CastActionId == 0 || InterruptUnderWay(n)) continue;
            if (Bestiary.Ability(n.CastActionId) is not { } a || !(a.Directional || a.GetOut || a.GetIn || a.HideFrom || StayedForDrawIn(n, a, player.Position))) continue;
            // One to hide from reaches across the room.
            if (Vector3.Distance(n.Position, player.Position) > (a.HideFrom ? HideRadius(n.CastActionId) + 1f : n.HitboxRadius + 15f)) continue;
            if (a.GetOut && !a.HideFrom) zones.Add(new(n.Position, BlastRadius(n, 8f) + 1f, StayIn: false));
            else if (a.GetIn) zones.Add(new(n.Position, DonutMiddle - 1f, StayIn: true));
            // One to hide from comes before the rest: stepping out of a smaller blast gives up the cover it needs. Of two,
            // the one that lands first. The others' areas are YieldToArea's.
            if (caster != null && !(a.HideFrom && (!move!.HideFrom || CastLeft(n) < CastLeft(caster)))) continue;
            caster = n;
            move = a;
        }
        if (caster == null || move == null) { EndDodge(); return; }
        if (YieldToArea(caster, player.Position, now)) return;

        var to = player.Position - caster.Position;
        to.Y = 0;
        var len = to.Length();
        var dir = len > 0.5f ? to / len : new Vector3(MathF.Sin(caster.Rotation), 0, MathF.Cos(caster.Rotation));
        Vector3 goal;
        string how;
        // Two at once (a pair of chimeras: one to get away from, one to stay close to): a spot safe from both, not from
        // the first one found. When there's none, that first one as usual.
        if (zones.Count >= 2 && (move.GetOut || move.GetIn) && !move.HideFrom && SafeFromAll() is { } both)
        {
            goal = both;
            how = $"with {zones.Count - 1} more at the same time, {(goal == player.Position ? "safe from all where we are" : "to a spot safe from all")}";
        }
        else if (move.HideFrom)
        {
            // Out of its sight already (a wall between us) or out of its range: stay there until the cast is over.
            if (OutOfItsWay(caster.Position, player.Position, caster.CastActionId))
            {
                if (hiddenNoted != caster.GameObjectId)
                {
                    hiddenNoted = caster.GameObjectId;
                    Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, a wall already between us: staying.");
                }
                // The walk here worked: cover lost later is walked back into, not counted as a spot with no path.
                dodgeRetries = 0;
                if (!DeeperIntoCover()) HoldStill();
                return;
            }
            var same = dodgeHeld && dodgeCaster == caster.GameObjectId;
            if (!same) { roomGoal = null; blockedHides.Clear(); }
            if (same && roomGoal is { } room)
                goal = room;
            else if (same && hideGoal is { } blocked
                     && (DodgeStalled(player.Position, now) || (!Navmesh.Busy && GameActions.FlatDistance(player.Position, blocked) < 0.5f)))
            {
                // Walking against a wall the navmesh doesn't have, or there and still in its sight: another spot, twice,
                // then the open room.
                var there = GameActions.FlatDistance(player.Position, blocked) < 0.5f;
                blockedHides.Add(blocked);
                if (!there) RememberBump(player.Position, hidePath);
                dodgeMovedAt = now;
                hideGoal = blockedHides.Count <= 2 ? PickHide(caster, player.Position) : null;
                Note($"Floor {floor}: {(there ? "no cover at" : "a wall in the way to")} the hiding spot, {(hideGoal != null ? "trying another" : "running where there's room instead")}.");
                goal = hideGoal ?? RoomyWayOut(player.Position, dir, caster.HitboxRadius + 15f);
                if (hideGoal == null) roomGoal = goal;
            }
            else if (same && hideGoal is { } known && dodgeRetries < 4)
            {
                if (ReachableHide(caster) is { } reachable) hideGoal = known = reachable;
                goal = known;
            }
            else if (same && hideGoal != null)
            {
                // vnavmesh found no way to the spot (asked again and again, never walking): run where there's room,
                // and keep that goal until the cast ends rather than picking another spot behind a wall.
                Note($"Floor {floor}: no path to the spot behind the wall, running where there's room instead.");
                hideGoal = null;
                dodgeRetries = 0;
                roomGoal = goal = RoomyWayOut(player.Position, dir, caster.HitboxRadius + 15f);
            }
            else
            {
                hideGoal = PickHide(caster, player.Position);
                goal = hideGoal ?? RoomyWayOut(player.Position, dir, caster.HitboxRadius + 15f);
            }
            how = hideGoal != null ? "hiding behind a wall" : "no wall to hide behind, running where there's room";
        }
        else if (move.Directional)
        {
            // Where the cone goes: out of its nose, or out of its back.
            var facing = new Vector3(MathF.Sin(caster.Rotation), 0, MathF.Cos(caster.Rotation)) * (move.Backward ? -1f : 1f);
            // Already well out of it (more than 75° off its middle): stay and keep hitting.
            if (len >= 0.5f && Vector3.Dot(dir, facing) <= MathF.Cos(75f * MathF.PI / 180f)) { HoldStill(); return; }
            goal = PastTraps(-facing) ?? caster.Position - facing * (caster.HitboxRadius + 1.5f);
            if (BetterTaken(goal)) { TakeIt(); return; }
            how = move.Backward ? "getting in front of it" : "getting behind it";
        }
        else if (move.GetOut || move.DrawsIn)
        {
            // Radius unknown: "huge" ones get more room.
            var safe = caster.HitboxRadius + (move.DrawsIn ? 6f : HugeGetOut(caster, move) ? 13f : 9f);
            // The game's own radius when its row has one: a guess on top of it walked twice as far as a Headspin needs.
            if (!move.DrawsIn && BlastRadius(caster, 0f) is > 0f and var known) safe = known + 1f;
            // Once there, a slip back over the margin isn't back in the blast: setting off again each time rocked us on the edge.
            var there = dodgeHeld && dodgeCaster == caster.GameObjectId && !Navmesh.Busy;
            if (len >= (there ? safe - 0.7f : safe)) { HoldStill(); return; }
            if (!dodgeHeld || dodgeCaster != caster.GameObjectId)
            {
                blockedHides.Clear();
                wayCheck = null;
            }
            else if (WayRefused() is { } refused)
            {
                blockedHides.Add(refused);
                Plugin.Log.Debug("Floor {Floor}: no straight way to {X:F1}, {Z:F1} out of {Move}, another one", floor, refused.X, refused.Z, ActionName(caster.CastActionId));
            }
            else if (DodgeStalled(player.Position, now))
            {
                blockedHides.Add(dodgeGoal);
                RememberBump(player.Position, []);
                dodgeMovedAt = now;
                Plugin.Log.Debug("Floor {Floor}: something solid on the way out of {Move}, another way", floor, ActionName(caster.CastActionId));
            }
            if (WayOut(safe + 0.5f, TrapsMatter ? TrapSpots() : []) is { } clear) goal = clear;
            else
            {
                // Every open way passes a possible trap: the nearest open one. None at all: where there's most room.
                goal = WayOut(safe + 0.5f, []) ?? RoomyWayOut(player.Position, dir, safe + 0.5f - len);
                if (BetterTaken(goal)) { TakeIt(); return; }
            }
            how = "getting out of it";
            if ((!dodgeHeld || goal != dodgeGoal) && Navmesh.Pathfind(player.Position, goal) is { } path) wayCheck = (player.Position, goal, path);
        }
        else
        {
            var inside = caster.HitboxRadius + 1f;
            if (len <= inside) { HoldStill(); return; }
            goal = caster.Position + dir * (caster.HitboxRadius * 0.5f);
            how = "getting in close, the middle is safe";
        }

        var fresh = !dodgeHeld || dodgeCaster != caster.GameObjectId;
        if (fresh)
        {
            dodgeHeld = true;
            dodgeCaster = caster.GameObjectId;
            dodgeMovedFrom = player.Position;
            dodgeMovedAt = now;
            Vbm.Set("AIConfig", "ForbidMovement", "true");
            Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, {how}.");
            // A wide one to run out of (Cry): Sprint, if it's off cooldown.
            if (move.GetOut && HugeGetOut(caster, move) && GameActions.Sprint(inFight: true))
                Plugin.Log.Debug("Floor {Floor}: sprint out of {Move}", floor, ActionName(caster.CastActionId));
        }
        // Getting out of a wide one (the Palace Lion's Cry) went very slowly: a new path every tick restarted
        // the walk each frame (vnavmesh plans, takes a step, gets a new goal): one path, renewed only when the goal moves
        // or the walk stopped.
        if (fresh) dodgeRetries = 0;
        else if (!Navmesh.Busy && GameActions.FlatDistance(goal, dodgeGoal) <= 2.5f && GameActions.FlatDistance(player.Position, goal) > 2f) dodgeRetries++;
        if (goal == player.Position) { dodgeGoal = goal; HoldStill(); return; }
        if (!fresh && GameActions.FlatDistance(player.Position, goal) < 0.5f) { dodgeGoal = goal; HoldStill(); return; }
        if (fresh || !Navmesh.Busy || GameActions.FlatDistance(goal, dodgeGoal) > 2.5f)
        {
            dodgeGoal = goal;
            if (hideTurn is { } turn && goal == hideGoal)
            {
                ownBossMoveUntil = now + TimeSpan.FromSeconds(CastLeft(caster));
                Navmesh.Follow([turn, goal]);
            }
            else BossMoveTo(goal, 2f);
            hideTurn = null;
        }

        // Cover starts at the corner, where a step of the caster takes it away: the walk goes on to the spot behind it,
        // unless that leaves the cover again or something solid is in the way.
        bool DeeperIntoCover()
            => dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy && hideGoal is { } spot && dodgeGoal == spot
               && Hidden(caster.Position, spot) && Hidden(caster.Position, (player.Position + spot) / 2)
               && !DodgeStalled(player.Position, now);

        // The only walk crosses a trap a Sight has shown, a sure hit of up to 80% of max HP: a cast known to take less
        // than half is taken standing.
        bool BetterTaken(Vector3 to)
            => pomanderTookEffect.Contains(Pomander.Sight) && TrapsMatter
               && DodgeSpot.Crosses(player.Position, to, TrapSpots(), TrapClearance)
               && Brain.WorstHit(ActionName(caster.CastActionId)) is > 0 and < 0.5;

        void TakeIt()
        {
            HoldStill();
            if (takenNoted == caster.GameObjectId) return;
            takenNoted = caster.GameObjectId;
            Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, every way out crosses a trap: taking it.");
        }

        // The spot we're already walking to stays the goal while it's still safe from all of them.
        Vector3? SafeFromAll()
            => dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy && zones.All(z => z.Safe(dodgeGoal)) ? dodgeGoal
                : DodgeSpot.Among(player.Position, zones, TrapsMatter ? TrapSpots() : [], TrapClearance, spot => Walls.Clear(player.Position, spot));

        // The nearest spot out of the circle in any direction, past the caster if a wall is behind us. The one we're
        // walking to stays the goal while it holds: a new one each tick slid us along the wall inside the circle.
        // Out of the other monsters' areas too when there's such a spot.
        Vector3? WayOut(float radius, IReadOnlyCollection<Vector3> traps)
        {
            DodgeSpot.Zone zone = new(caster.Position, radius, StayIn: false);
            var others = OtherAreas(caster).ConvertAll(a => a.Zone);
            var held = dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy;
            if (others.Count > 0 && !(held && others.All(o => o.Safe(dodgeGoal))) && Out([zone, .. others]) is { } clear) return clear;
            if (dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy && !Blocked(dodgeGoal)
                && GameActions.FlatDistance(dodgeGoal, caster.Position) >= radius - 0.5f
                && !DodgeSpot.Crosses(player.Position, dodgeGoal, traps, TrapClearance)) return dodgeGoal;
            return Out([zone]);

            Vector3? Out(List<DodgeSpot.Zone> areas) => DodgeSpot.Among(player.Position, areas, traps, TrapClearance,
                spot => !Blocked(spot) && !IntoBump(player.Position, spot) && Walls.Clear(player.Position, spot, 1f) && Navmesh.OnMesh(spot));

            bool Blocked(Vector3 spot) => blockedHides.Any(b => GameActions.FlatDistance(b, spot) < 3f);
        }

        void HoldStill()
        {
            if (dodgeHeld && Navmesh.Busy) Navmesh.Stop();
        }

        // A spot that way round the caster with no possible trap on the walk, or as few as can be: a mine takes far more
        // than most casts. Just past the hitbox, else right behind its middle, else farther out.
        // The one we're already walking to stays the goal while it's on that side, so the walk doesn't start over.
        Vector3? PastTraps(Vector3 toward)
        {
            var traps = TrapsMatter ? TrapSpots() : [];
            if (dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy
                && Vector3.Dot(Vector3.Normalize(dodgeGoal - caster.Position), toward) > 0.2f) return dodgeGoal;
            var hitbox = caster.HitboxRadius;
            return DodgeSpot.AroundOrFewestTraps(player.Position, caster.Position, toward, [hitbox + 1.5f, hitbox * 0.5f, hitbox + 4f], traps, TrapClearance,
                spot => Walls.Clear(player.Position, spot));
        }
    }

    /// <summary>
    /// Still close to a draw-in with its cast nearly over: immune to it (Inner Release, Arm's Length), VBM stays and
    /// hits. The AoE that follows a second later isn't stopped by that and takes over a third of a tank's HP.
    /// A dodge under way counts until the cast is over: let go of on the edge, VBM walks straight back in.
    /// </summary>
    private bool StayedForDrawIn(IBattleNpc caster, BeastAbility move, Vector3 at)
        => move.DrawsIn && caster.TotalCastTime - caster.CurrentCastTime < 1.2f
           && (GameActions.FlatDistance(caster.Position, at) < caster.HitboxRadius + 5f || (dodgeHeld && dodgeCaster == caster.GameObjectId));

    /// <summary>The Dragon's Voice and its like leave 8 y around the caster safe.</summary>
    private const float DonutMiddle = 8f;

    /// <summary>
    /// How far from the caster a blast around it reaches, from the game's own data; <paramref name="unknown"/> past the
    /// hitbox when that doesn't say (a cast whose damage comes from another action) or it covers the room.
    /// </summary>
    private static float BlastRadius(IBattleNpc caster, float unknown)
    {
        var action = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(caster.CastActionId);
        return action is { CastType: 2 or 5, EffectRange: >= 3 and <= 25 } a
            ? a.EffectRange + (a.CastType == 5 ? caster.HitboxRadius : 0f)
            : unknown > 0 ? caster.HitboxRadius + unknown : 0f;
    }

    private static float CastLeft(IBattleNpc n) => n.TotalCastTime - n.CurrentCastTime;

    private Vector3 dodgeMovedFrom;
    private DateTime dodgeMovedAt;
    private bool dodgeYielded;
    private readonly List<Vector3> blockedHides = [];
    /// <summary>The walk chosen by <see cref="ReachableHide"/>.</summary>
    private IReadOnlyList<Vector3> hidePath = [];
    private readonly List<DodgeSpot.Bump> bumps = [];
    private int bumpsFloor;

    /// <summary>
    /// Keeps the place where a dodge ran into something solid for the rest of the floor: neither the navmesh nor the
    /// rays may know of it, and the next spot picked would be behind the same wall.
    /// </summary>
    private void RememberBump(Vector3 at, IReadOnlyList<Vector3> path)
    {
        var heading = DodgeSpot.Heading(at, path);
        if (heading == Vector3.Zero)
        {
            heading = new Vector3(dodgeGoal.X - at.X, 0, dodgeGoal.Z - at.Z);
            if (heading.LengthSquared() < 0.01f) return;
            heading = Vector3.Normalize(heading);
        }
        if (bumpsFloor != floor) { bumpsFloor = floor; bumps.Clear(); }
        bumps.Add(new(at, heading));
        Plugin.Log.Debug("Floor {Floor}: stopped at {X:F1}, {Z:F1} heading {Hx:F2}, {Hz:F2}; ray {Ray:F1} y, solid: {Solid}",
            floor, at.X, at.Z, heading.X, heading.Z, Walls.BodyClearance(at, heading, 5f), Walls.Describe(at, heading, 5f));
    }

    private bool IntoBump(Vector3 from, Vector3 to) => bumpsFloor == floor && DodgeSpot.IntoBump(from, to, bumps);

    /// <summary>A dodge walk under way that hasn't moved us for a while: something solid is in the way.</summary>
    private bool DodgeStalled(Vector3 at, DateTime now)
    {
        // Following, not Busy: standing still while vnavmesh is planning says nothing about walls.
        if (GameActions.FlatDistance(at, dodgeMovedFrom) > 0.4f || !Navmesh.Following || GameActions.Incapacitated)
        {
            dodgeMovedFrom = at;
            dodgeMovedAt = now;
            return false;
        }
        // Still walking a yalm short of the spot counts: a wall kept us 1.4 y from cover for a whole Ecliptic Meteor.
        return now - dodgeMovedAt > TimeSpan.FromSeconds(0.7) && GameActions.FlatDistance(at, dodgeGoal) > 0.5f;
    }

    /// <summary>
    /// Another monster's area is on us and this dodge isn't walking us out of it (hidden already, stalled, or the spot
    /// is inside it too): out of it, to a spot that is still safe from the cast being dodged if there is one. Failing that,
    /// cover from a cast to hide from is only left when there's time to come back to it: Quake kills as surely as the area
    /// does, and VBM walks straight out into it. For any other dodge VBM gets the movement back.
    /// Once out, we wait for the area to land rather than walk back through it.
    /// </summary>
    private bool YieldToArea(IBattleNpc dodged, Vector3 at, DateTime now)
    {
        if (dodgeHeld && !Halted && DungeonMovementHold() == null)
        {
            var stalled = DodgeStalled(at, now);
            var circle = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId != dodged.GameObjectId
                && GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && AreaCovers(n, at)
                // Still in it when it lands counts too: the way out of a blast ran along a line that kills (Death's Door).
                && (!Navmesh.Busy || stalled || AreaCovers(n, dodgeGoal) || AreaCovers(n, DodgeSpot.Along(at, dodgeGoal, CastLeft(n) * RunSpeed))));
            if (circle != null)
            {
                if (dodgeYielded && (yieldExit == null || (Navmesh.Busy && !stalled && !AreaCovers(circle, yieldExit.Value)))) return true;
                if (now < noExitUntil) return false;
                yieldExit = dodgeYielded && stalled ? null : AreaExit(dodged, circle, at);
                if (yieldExit == null && (Bestiary.Ability(dodged.CastActionId)?.HideFrom ?? false))
                {
                    // Looked for again a few times a second, not every frame.
                    noExitUntil = now + TimeSpan.FromSeconds(0.25);
                    dodgeYielded = false;
                    return false;
                }
                if (yieldExit is { } exit) Navmesh.MoveTo(exit);
                else
                {
                    Navmesh.Stop();
                    Vbm.Set("AIConfig", "ForbidMovement", "false");
                }
                if (!dodgeYielded)
                    Note($"Floor {floor}: {ActionName(circle.CastActionId)} from the {circle.En()} is on us, out of that first{(yieldExit == null ? " (VBM)" : "")}.");
                dodgeYielded = true;
                return true;
            }
            if (dodgeYielded && yieldExit != null && OtherAreas(dodged).Any(a => !a.Zone.Safe(dodgeGoal)))
            {
                if (Navmesh.Busy && GameActions.FlatDistance(at, yieldExit.Value) < 0.5f) Navmesh.Stop();
                return true;
            }
        }
        if (dodgeYielded && dodgeHeld) Vbm.Set("AIConfig", "ForbidMovement", "true");
        dodgeYielded = false;
        yieldExit = null;
        return false;
    }

    /// <summary>Where we walk ourselves to leave another monster's area; null: VBM does it.</summary>
    private Vector3? yieldExit;
    private DateTime noExitUntil = DateTime.MinValue;

    /// <summary>
    /// The nearest spot out of every other monster's area that we reach before <paramref name="area"/> lands: safe from the
    /// dodged cast too, or, failing that, not (from a cast to hide from only with time to get back into cover).
    /// </summary>
    private Vector3? AreaExit(IBattleNpc dodged, IBattleNpc area, Vector3 at)
    {
        var left = area.TotalCastTime - area.CurrentCastTime;
        var reach = left * RunSpeed;
        var zones = OtherAreas(dodged).ConvertAll(a => a.Zone);
        var traps = TrapsMatter ? TrapSpots() : [];
        var hide = Bestiary.Ability(dodged.CastActionId)?.HideFrom ?? false;
        var blast = hide ? 0f : BlastRadius(dodged, 0f);
        var both = DodgeSpot.Among(at, zones, traps, TrapClearance, s => Walkable(s) && SafeFromDodged(s));
        if (both != null || (hide && dodged.TotalCastTime - dodged.CurrentCastTime < left + 2f)) return both;
        return DodgeSpot.Among(at, zones, traps, TrapClearance, Walkable)
               ?? DodgeSpot.Among(at, zones, [], TrapClearance, Walkable);

        bool Walkable(Vector3 s) => GameActions.FlatDistance(at, s) <= reach && !IntoBump(at, s) && Walls.Clear(at, s) && Navmesh.OnMesh(s);
        bool SafeFromDodged(Vector3 s) => hide ? OutOfItsWay(dodged.Position, s, dodged.CastActionId)
            : GameActions.FlatDistance(s, dodged.Position) >= blast;
    }

    /// <summary>What the monster is casting (on the ground, around itself or in front of it) reaches the spot; not one known to be mild.</summary>
    private bool AreaCovers(IBattleNpc n, Vector3 spot) => !KnownMild(n) && AreaOf(n) is { } area && !area.Safe(spot);

    /// <summary>
    /// A cast that never took much. Where every area kills, that only says it was always dodged. Tanks only: what's known
    /// comes from every job, and a tank's scratch takes most of another's HP.
    /// </summary>
    private bool KnownMild(IBattleNpc n)
        => GameActions.Role == "Tank" && floor < Dungeon.Current.AreasKillFrom && Brain.WorstHit(ActionName(n.CastActionId)) is > 0 and < 0.15;

    /// <summary>The circle, line or cone a monster is casting, with half a yalm to spare. Null when it casts none.</summary>
    private static DodgeSpot.Zone? AreaOf(IBattleNpc n)
    {
        if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId) is not { EffectRange: > 0 } a) return null;
        // Types 3 and 4 start at the hitbox's edge, 12 and 13 at the caster's middle.
        var length = a.EffectRange + (a.CastType is 3 or 4 ? n.HitboxRadius : 0f);
        if (a.CastType is 4 or 12 && a.XAxisModifier > 0) return DodgeSpot.Zone.Line(n.Position, n.Rotation, length, a.XAxisModifier, 0.5f);
        // The width of a cone is only in the name of its marker on the ground ("gl_fan120_1bxf").
        if (a.CastType is 3 or 13)
            return DodgeSpot.FanDegrees(a.Omen.ValueNullable?.Path.ExtractText()) is { } degrees
                ? DodgeSpot.Zone.Cone(n.Position, n.Rotation, length, degrees, 0.5f) : null;
        if (a is not { CastType: 2, EffectRange: <= 15 }) return null;
        var center = n.Position;
        if (a.Range != 0)
        {
            var cast = ((FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)n.Address)->GetCastInfo();
            if (cast == null) return null;
            center = cast->TargetLocation;
        }
        return new(center, a.EffectRange + 0.5f, StayIn: false);
    }

    /// <summary>The navmesh's own path to the way out just chosen, to check that it is one.</summary>
    private (Vector3 From, Vector3 Goal, Task<List<Vector3>> Path)? wayCheck;

    /// <summary>The way out being walked, once, if the navmesh turns out to have no straight path to it.</summary>
    private Vector3? WayRefused()
    {
        if (wayCheck is not { Path.IsCompleted: true } check) return null;
        wayCheck = null;
        return check.Path.IsCompletedSuccessfully && !DodgeSpot.Straight(check.From, check.Goal, check.Path.Result) ? check.Goal : null;
    }

    private Vector3? hideGoal;
    /// <summary>The open-room goal taken after the hide spot proved unreachable, kept for the rest of the cast.</summary>
    private Vector3? roomGoal;
    private ulong hiddenNoted;
    private ulong takenNoted;
    /// <summary>Times the same dodge walk was asked for again because vnavmesh wasn't walking it.</summary>
    private int dodgeRetries;

    /// <summary>A wall stands between the caster and the spot (at chest height, as the game checks sight).</summary>
    private static bool Hidden(Vector3 caster, Vector3 spot) => Walls.SightBlocked(caster, spot);

    /// <summary>
    /// Out of its sight with a yalm to spare on either side. On the edge of a wall one line is blocked and the game's own
    /// still gets through: Ecliptic Meteor took 88% from someone hidden by that one line.
    /// </summary>
    private static bool Covered(Vector3 caster, Vector3 spot)
    {
        var line = spot - caster;
        var side = new Vector3(-line.Z, 0, line.X);
        if (side.LengthSquared() < 0.01f) return false;
        side = Vector3.Normalize(side);
        return Hidden(caster, spot) && Hidden(caster, spot + side) && Hidden(caster, spot - side);
    }

    /// <summary>How far a cast to hide from reaches; the usual 40 y when its row doesn't say.</summary>
    private static float HideRadius(uint castId)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(castId) is { CastType: 2, EffectRange: > 0 } a ? a.EffectRange : 40f;

    /// <summary>A spot a cast to hide from doesn't hit: well behind a wall, or farther than it reaches.</summary>
    private static bool OutOfItsWay(Vector3 caster, Vector3 spot, uint castId)
        => GameActions.FlatDistance(caster, spot) >= HideRadius(castId) + 0.5f || Covered(caster, spot);

    /// <summary>One we don't pull in as an extra: it hurt us before, or the bestiary flags it (enrages, huge hits).</summary>
    private bool Feared(IBattleNpc n) => Brain.IsDangerous(n.BaseId) || Bestiary.IsDangerous(n.NameId, floor);

    /// <summary>The walks to the hiding spots of this dodge, until one is chosen.</summary>
    private List<(Vector3 Spot, Task<List<Vector3>> Path)> hideWalks = [];
    private Vector3 hideWalksFrom;

    /// <summary>The nearest hiding spot to set off for at once; <see cref="ReachableHide"/> corrects it when the walks are known.</summary>
    private Vector3? PickHide(IBattleNpc caster, Vector3 from)
    {
        var spots = HideSpots(caster.Position, from);
        spots.AddRange(FarSpots(caster.Position, from, HideRadius(caster.CastActionId) + 1.5f));
        // One we can't get to before the cast ends hides nothing: only when there's no other.
        var reach = CastLeft(caster) * RunSpeed;
        if (spots.Any(s => GameActions.FlatDistance(from, s) <= reach)) spots.RemoveAll(s => GameActions.FlatDistance(from, s) > reach);
        // Off at once towards one with a clear way to it, if there is one. Asked for before the walks to compare:
        // vnavmesh plans one at a time, and behind twenty others this one started most of a second late.
        var traps = TrapsMatter ? TrapSpots() : [];
        Vector3? first = spots.Count > 0
            ? spots.OrderBy(Solid).ThenBy(s => traps.Count(t => DodgeSpot.Crosses(from, s, [t], TrapClearance))).First()
            : null;
        hideTurn = null;
        hideWalksFrom = from;
        // Straight there means a wall or a possible trap: with one turn on the way instead, if that avoids both.
        if (first is { } near && (Solid(near) || DodgeSpot.Crosses(from, near, traps, TrapClearance))
            && DodgeSpot.OneTurn(from, spots, reach, traps, TrapClearance, (a, b) => !IntoBump(a, b) && !Walls.WalkBlocked(a, b)) is { } way)
        {
            Plugin.Log.Debug("Hiding: round a wall or a trap at {X:F1}, {Z:F1} to {GX:F1}, {GZ:F1}", way.Turn.X, way.Turn.Z, way.Goal.X, way.Goal.Z);
            hideTurn = way.Turn;
            hideWalks = [];
            hidePath = [way.Turn, way.Goal];
            return way.Goal;
        }
        if (first is { } go) BossMoveTo(go, 2f);
        hideWalks = [.. spots.Select(s => (Spot: s, Path: Navmesh.Pathfind(from, s))).Where(w => w.Path != null).Select(w => (w.Spot, w.Path!))];
        hidePath = [];
        return first;

        bool Solid(Vector3 s) => IntoBump(from, s) || Walls.WalkBlocked(from, s);
    }

    /// <summary>The turn on the way to the hiding spot just picked, until that walk is set off on.</summary>
    private Vector3? hideTurn;

    /// <summary>Once, when vnavmesh has answered for every spot: the one with the shortest walk that no wall stops.</summary>
    private Vector3? ReachableHide(IBattleNpc caster)
    {
        if (hideWalks.Count == 0 || hideWalks.Any(w => !w.Path.IsCompleted)) return null;
        var walks = hideWalks.Where(w => w.Path.IsCompletedSuccessfully).Select(w => (w.Spot, (IReadOnlyList<Vector3>)w.Path.Result)).ToList();
        var traps = TrapsMatter ? TrapSpots() : [];
        // Past no possible trap if one of them is; a trap that may be there still beats a wall that is.
        // What a run covers before the cast ends, with a second to spare.
        var reach = Math.Max(0f, caster.TotalCastTime - caster.CurrentCastTime - 1f) * RunSpeed;
        var spot = DodgeSpot.Reachable(hideWalksFrom, walks, reach, (a, b) => Open(a, b) && !DodgeSpot.Crosses(a, b, traps, TrapClearance))
                   ?? DodgeSpot.Reachable(hideWalksFrom, walks, reach, Open);
        Plugin.Log.Debug("Hiding: {Count} spots, {Chosen}", hideWalks.Count, spot is { } s ? $"walk clear to {s.X:F1}, {s.Y:F1}, {s.Z:F1}" : "no walk holds in time");
        hideWalks = [];
        if (spot is { } chosen) hidePath = walks.First(w => w.Spot == chosen).Item2;
        if (spot is { } far && GameActions.FlatDistance(hideWalksFrom, far) > 20f) GameActions.Sprint(inFight: true);
        return spot;

        bool Open(Vector3 a, Vector3 b) => !IntoBump(a, b) && (!Walls.WalkBlocked(a, b) || Walls.ClearOverGround(a, b));
    }

    /// <summary>Past a corridor this floor doesn't have: the way round, if there is one, takes longer than any cast.</summary>
    private static bool BehindClosed(Vector3 from, Vector3 spot) => ClosedCorridors.Between(from, spot, ClosedCorridors.Current);

    /// <summary>Yalms a second on foot, without Sprint.</summary>
    private const float RunSpeed = 6f;

    /// <summary>The nearest few spots on the navmesh just out of the cast's range.</summary>
    private List<Vector3> FarSpots(Vector3 caster, Vector3 from, float radius)
        => [.. Enumerable.Range(0, 36)
            .Select(i => caster + new Vector3(MathF.Sin(i * MathF.PI / 18f), 0, MathF.Cos(i * MathF.PI / 18f)) * radius)
            .Where(s => !BehindClosed(from, s) && blockedHides.All(b => GameActions.FlatDistance(b, s) >= 3f) && Navmesh.OnMesh(s))
            .OrderBy(s => GameActions.FlatDistance(s, from))
            .Take(8)];

    /// <summary>
    /// Spots out of the caster's sight: rings of 24 directions from 4 to 28 y, on the navmesh, a wall between them and
    /// the caster, nearest first (a straight walk there preferred), a few yalms apart.
    /// </summary>
    private List<Vector3> HideSpots(Vector3 caster, Vector3 from)
    {
        const int Most = 12;
        var found = new List<(Vector3 Spot, float Cost)>();
        foreach (var r in new[] { 4f, 7f, 10f, 14f, 19f, 24f, 28f })
        {
            for (var i = 0; i < 24; i++)
            {
                var a = i * MathF.PI * 2 / 24;
                var spot = from + new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * r;
                if (BehindClosed(from, spot) || blockedHides.Any(b => GameActions.FlatDistance(b, spot) < 3f)) continue;
                // On a slope a wall can cover the height we stand at now and not the ground over there.
                // Nor does the inside of a mound count: covered where the navmesh has its floor and where we'd really stand.
                if (Navmesh.Ground(spot) is not { } ground || !Covered(caster, ground)) continue;
                spot = Walls.Standing(ground);
                if (spot.Y - ground.Y > 0.5f && !Covered(caster, spot)) continue;
                // A little past the corner, not on it: the cast's edge reaches round a wall's end.
                var away = spot - caster;
                away.Y = 0;
                if (Hidden(caster, spot + Vector3.Normalize(away) * 2f) is false) continue;
                if (found.Any(f => GameActions.FlatDistance(f.Spot, spot) < 3f)) continue;
                found.Add((spot, r * (Walls.Clear(from, spot) ? 1f : 1.6f)));
            }
            if (found.Count >= Most) break;
        }
        return [.. found.OrderBy(f => f.Cost).Take(Most).Select(f => f.Spot)];
    }

    /// <summary>The most open direction leading away (within 90° of <paramref name="away"/>), as far as <paramref name="want"/> or the wall allows.</summary>
    private static Vector3 RoomyWayOut(Vector3 from, Vector3 away, float want)
    {
        var (dir, room) = Walls.Around(from, away, want + 2f)
            .Where(o => Vector3.Dot(o.Dir, away) > 0f)
            .DefaultIfEmpty(Walls.Openest(from, away, want + 2f))
            .First();
        return from + dir * Math.Max(2f, Math.Min(want, room - 1.5f));
    }

    /// <summary>A wide one to get out of: the note says so, or it's the Palace Lion's Cry (VBM struggles to get out of it).</summary>
    private static bool HugeGetOut(IBattleNpc caster, Learning.BeastAbility move)
        => move.Huge || ActionName(caster.CastActionId).Equals("Cry", StringComparison.OrdinalIgnoreCase);

    private void EndDodge()
    {
        if (!dodgeHeld) return;
        dodgeHeld = false;
        dodgeCaster = 0;
        hideGoal = null;
        hideWalks = [];
        wayCheck = null;
        roomGoal = null;
        dodgeYielded = false;
        yieldExit = null;
        Navmesh.Stop();
        if (!Halted && DungeonMovementHold() == null && !dragHeld) Vbm.Set("AIConfig", "ForbidMovement", "false");
    }

    /// <summary>
    /// A monster in the fight with a deadly move that can be interrupted (Charybdis, 90% of max HP):
    /// the interrupt waits for it instead of going on a Fireball.
    /// </summary>
    private bool InterruptReserved(IBattleNpc caster)
    {
        var player = GameActions.Player;
        if (player == null) return false;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (n.GameObjectId == caster.GameObjectId || !GameActions.IsEnemy(n) || n.IsDead) continue;
            if ((n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) == 0) continue;
            if (Vector3.Distance(n.Position, player.Position) > 30f) continue;
            if (Bestiary.Get(n.NameId, floor)?.Abilities.Any(DeadlyInterruptible) ?? false) return true;
        }
        return false;
    }

    private static bool DeadlyInterruptible(BeastAbility a)
        => a.Interruptible && (a.MaxHpShare >= 0.5
                               || a.Note.Contains("enrage", StringComparison.OrdinalIgnoreCase)
                               || a.Note.Contains("paralysis", StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ fight away from the pack

    private bool dragHeld;
    private float dragGap = float.MaxValue;
    private DateTime dragCloserAt = DateTime.MinValue;
    private DateTime dragSince = DateTime.MinValue;
    private DateTime lastDrag = DateTime.MinValue;
    private Vector3 dragGoal;
    private int dragsThisFloor;
    private int dragFloor;
    /// <summary>Monsters that didn't follow a drag (casters stand and cast): no more drags while they're in the fight.</summary>
    private readonly System.Collections.Generic.HashSet<ulong> wontFollow = [];
    private System.Collections.Generic.List<ulong> dragged = [];

    /// <summary>
    /// In a fight next to monsters that are still asleep: walk away from them, our monster follows, and
    /// the fight goes on out of their reach instead of turning into four at once.
    /// </summary>
    /// <summary>Where we walked out of combat on this floor, a crumb every 4y: ground we know is clear and reachable.</summary>
    private readonly System.Collections.Generic.List<Vector3> trail = [];
    private int trailFloor;

    private void RecordTrail(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (trailFloor != floor) { trailFloor = floor; trail.Clear(); }
        if (GameActions.InCombat || GameActions.IsDead) return;
        if (trail.Count > 0 && Vector3.Distance(trail[^1], player.Position) < 4f) return;
        trail.Add(player.Position);
        if (trail.Count > 120) trail.RemoveAt(0);
    }

    private void DragFromPack(DateTime now)
    {
        var player = GameActions.Player;
        if (player != null) RecordTrail(player);
        if (player == null || GameActions.IsDead || Snap.IsBossFloor || !GameActions.InCombat
            || GameActions.HasStatus(Ids.Transfigured) || dodgeHeld || DungeonMovementHold() != null || witchedFight || TankPacks)
        { EndDrag(); return; }

        // Never a walk into what's being cast: from out of its reach, one went through the caster's cone (the Look, 70% of
        // a Machinist's HP). The dodging is VBM's until it lands.
        var casts = Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting)
            .Select(n => (Zone: AreaOf(n), Left: CastLeft(n))).Where(c => c.Zone != null).ToList();
        if (dragHeld && casts.Any(c => DodgeSpot.WalksInto(c.Zone!.Value, player.Position, DodgeSpot.Along(player.Position, dragGoal, Math.Max(2f, c.Left * RunSpeed)))))
        {
            Plugin.Log.Debug("Floor {Floor}: pull-away over, it goes into an area being cast", floor);
            EndDrag();
            return;
        }
        if (!dragHeld && casts.Count > 0) return;

        if (dragHeld)
        {
            // There, and the monsters have come to us (back off and let them come, don't walk back), or long enough.
            // Held until it reaches us, however long it walks, as long as it keeps coming (released early, VBM runs
            // straight back at it); only one that stopped coming (a caster) is gone after.
            var gap = dragged.Select(id => Plugin.ObjectTable.SearchById(id) is IBattleNpc m && !m.IsDead
                    ? Vector3.Distance(m.Position, player.Position) - m.HitboxRadius : 0f)
                .DefaultIfEmpty(0f).Max();
            if (gap < dragGap - 0.5f) { dragGap = gap; dragCloserAt = now; }
            // Floors 35-39: it caught up 10-19y short of the spot, and we stopped there, still near the sleepers. It's
            // following: keep going until we're clear of them (or there).
            var arrived = Vector3.Distance(player.Position, dragGoal) < 2.5f;
            var cameOver = gap < 5f && (arrived || SleepersAround(player.Position, AggroReach + 4f).Count == 0);
            var stoppedComing = now - dragCloserAt > TimeSpan.FromSeconds(4) && now - dragSince > TimeSpan.FromSeconds(6);
            if (cameOver || stoppedComing || now - dragSince > TimeSpan.FromSeconds(25))
            {
                Plugin.Log.Debug("Floor {Floor}: pull-away over ({Why}), monster {Gap:F0} y off, {Left:F0} y from the spot",
                    floor, cameOver ? "it came" : stoppedComing ? "it stopped coming" : "time", gap, Vector3.Distance(player.Position, dragGoal));
                // A monster that stays put and casts didn't come along, and won't next time either.
                foreach (var id in dragged)
                    if (Plugin.ObjectTable.SearchById(id) is IBattleNpc m && !m.IsDead
                        && Vector3.Distance(m.Position, player.Position) > m.HitboxRadius + 6f)
                        wontFollow.Add(id);
                EndDrag();
            }
            return;
        }
        if (BackOffAfterPull(now, player)) return;
        if (now - lastDrag < TimeSpan.FromSeconds(15)) return;
        // VBM can head back toward the same pack after every drag: three a floor, none once we're behind schedule.
        if (dragFloor != floor) { dragFloor = floor; dragsThisFloor = 0; }
        if (behindSchedule || dragsThisFloor >= 5) return;

        var engagedList = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead
                        && (n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) != 0
                        && Vector3.Distance(n.Position, player.Position) < 30f)
            .ToList();
        if (engagedList.Count is 0 or > 2 || engagedList.Any(n => wontFollow.Contains(n.GameObjectId))) return;
        // Only once they're on us: a monster that stays back casting (Toads, Nankas, Uragnites) doesn't follow, and
        // the stuck watchdog would walk us straight back next to the sleepers.
        if (engagedList.Any(n => Vector3.Distance(n.Position, player.Position) > n.HitboxRadius + 5f)) return;

        // Sleeping monsters whose reach we're at the edge of (3y to spare).
        var near = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsTargetable && n.CurrentHp > 0
                        && (n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) == 0
                        && Vector3.Distance(n.Position, player.Position) < n.HitboxRadius + AggroReach + 3f)
            .ToList();
        if (near.Count == 0) return;

        // Away from all of them: the opposite of their average direction, then 35 and 70 degrees either side,
        // far enough that the fight (our monster stops a few yards from us) ends up clear of every sleeper's reach.
        // Melee saw "pulling ours away" and stayed put: one direction at 12y, no path there, and the note went
        // out anyway.
        var away = Vector3.Zero;
        foreach (var n in near)
        {
            var d = player.Position - n.Position;
            d.Y = 0;
            if (d.LengthSquared() > 0.01f) away += Vector3.Normalize(d);
        }
        if (away.LengthSquared() < 0.01f) return;
        away = Vector3.Normalize(away);

        bool ClearOfSleepers(Vector3 spot) => near.All(n =>
        {
            var d = spot - n.Position;
            d.Y = 0;
            return d.Length() > n.HitboxRadius + AggroReach + 6f;
        });

        // First choice: back along the way we came, toward ground clear of monsters. We walked
        // there out of combat, so it's reachable and woke nobody; the most recent crumb that's clear of every sleeper.
        Vector3? goal = null;
        List<Vector3>? goalPath = null;
        for (var i = trail.Count - 1; i >= 0 && goal == null; i--)
        {
            var crumb = trail[i];
            var back = TrailBack(i);
            // Discord: it snuck past one monster, pulled the next, then ran back the way it came and woke the first.
            // Going back past a sleeper wakes it: no crumb beyond it either.
            if (AggroOnPath(player.Position, back, crumb).Count > 0) break;
            var d = Vector3.Distance(crumb, player.Position);
            if (d < 8f || d > 35f) continue;
            if (!ClearOfSleepers(crumb)) continue;
            if (SleepingZones(player.Position, crumb).Any(z => InZone(z, crumb))) continue;
            goal = crumb;
            goalPath = back;
        }
        foreach (var length in goal == null ? new[] { 12f, 18f, 24f } : [])
        {
            foreach (var degrees in new[] { 0f, 35f, -35f, 70f, -70f })
            {
                var rad = degrees * MathF.PI / 180f;
                var dir = new Vector3(away.X * MathF.Cos(rad) - away.Z * MathF.Sin(rad), 0, away.X * MathF.Sin(rad) + away.Z * MathF.Cos(rad));
                var spot = player.Position + dir * length;
                if (!ClearOfSleepers(spot)) continue;
                // Not into another sleeping monster's reach.
                if (SleepingZones(player.Position, spot).Any(z => InZone(z, spot))) continue;
                // Nor past one on the way there.
                if (AggroOnPath(player.Position, [spot], spot).Count > 0) continue;
                // A straight walk past no wall and no possible trap: a mine takes more than the sleeper would.
                if (!StraightLineClear(player.Position, spot) || !Walls.Clear(player.Position, spot) || !Navmesh.OnMesh(spot)) continue;
                goal = spot;
                break;
            }
            if (goal != null) break;
        }
        if (goal is not { } onMesh)
        {
            Plugin.Log.Debug("Floor {Floor}: no clear spot to pull away to from {Count} sleeping monster(s)", floor, near.Count);
            lastDrag = now;
            return;
        }

        dragged = engagedList.Select(n => n.GameObjectId).ToList();
        if (dragFloor != floor) { dragFloor = floor; dragsThisFloor = 0; }
        dragHeld = true;
        dragSince = now;
        dragGap = float.MaxValue;
        dragCloserAt = now;
        lastDrag = now;
        dragGoal = onMesh;
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        if (!DragWalk(onMesh, goalPath))
        {
            EndDrag();
            return;
        }
        dragsThisFloor++;
        LastDragFromTrail = trail.Contains(onMesh);
        Note($"Floor {floor}: fighting next to {near.Count} sleeping {(near.Count == 1 ? "monster" : "monsters")} ({string.Join(", ", near.Select(n => n.En()).Distinct())}), pulling ours {Vector3.Distance(player.Position, onMesh):F0}y away from them{(LastDragFromTrail ? ", back the way we came" : "")}.");
    }

    private bool LastDragFromTrail;

    /// <summary>
    /// The walk itself. Not SafeMoveTo: its path planning is dropped the moment we're in combat (Runner.SafeNav), so
    /// every pull-away would stand still. A trail crumb was walked already; the spots are clear of
    /// every sleeper's reach.
    /// </summary>
    private bool DragWalk(Vector3 goal, List<Vector3>? path = null)
    {
        safeTask = null;
        bestPath = null;
        // Back along the trail: the very ground we walked without waking anyone, not vnavmesh's shortcut past a sleeper.
        return path is { Count: > 0 } ? Navmesh.Follow(path) : Navmesh.MoveTo(goal);
    }

    /// <summary>The trail walked backwards, from the latest crumb down to crumb <paramref name="to"/>.</summary>
    private List<Vector3> TrailBack(int to)
    {
        var path = new List<Vector3>();
        for (var j = trail.Count - 1; j >= to; j--) path.Add(trail[j]);
        return path;
    }

    /// <summary>
    /// A tank or melee just shot a monster out of its group (Runner.PackedCoffer): back off further along the way
    /// we came and let it walk over to us, away from its neighbours.
    /// </summary>
    private bool BackOffAfterPull(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (pulledOut == 0) return false;
        var id = pulledOut;
        pulledOut = 0;
        if (DateTime.Now - pulledOutAt > TimeSpan.FromSeconds(4)
            || Plugin.ObjectTable.SearchById(id) is not IBattleNpc mob || mob.IsDead) return false;
        var from = mob.Position;
        var here = Vector3.Distance(player.Position, from);
        bool Clear(Vector3 spot) => SleepersAround(spot, AggroReach + 6f).Count == 0
                                    && !SleepingZones(player.Position, spot).Any(z => InZone(z, spot));
        Vector3? goal = null;
        List<Vector3>? goalPath = null;
        for (var i = trail.Count - 1; i >= 0 && goal == null; i--)
        {
            var crumb = trail[i];
            var back = TrailBack(i);
            // Discord: it backed off past the monster it had snuck by and brought it along too.
            if (AggroOnPath(player.Position, back, crumb).Count > 0) break;
            var d = Vector3.Distance(crumb, player.Position);
            if (d < 6f || d > 18f || Vector3.Distance(crumb, from) < here + 4f || !Clear(crumb)) continue;
            goal = crumb;
            goalPath = back;
        }
        if (goal == null)
        {
            var away = player.Position - from;
            away.Y = 0;
            if (away.LengthSquared() > 0.01f)
            {
                var spot = player.Position + Vector3.Normalize(away) * 10f;
                if (Navmesh.OnMesh(spot) && Clear(spot) && AggroOnPath(player.Position, [spot], spot).Count == 0) goal = spot;
            }
        }
        if (goal is not { } g) return false;

        dragged = [id];
        dragHeld = true;
        dragSince = now;
        dragGap = float.MaxValue;
        dragCloserAt = now;
        lastDrag = now;
        dragGoal = g;
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        if (!DragWalk(g, goalPath))
        {
            EndDrag();
            return false;
        }
        Note($"Floor {floor}: {mob.En()} pulled from range, backing off {Vector3.Distance(player.Position, g):F0}y and letting it come.");
        return true;
    }

    // ------------------------------------------------------------------ one at a time in a crowd

    private DateTime lastCrowdCheck = DateTime.MinValue;

    /// <summary>
    /// Three or more asleep within 25y: one monster at a time, whatever the plan says. With two allowed, VBM picks a
    /// second one out of the same room mid-fight (its sleeping neighbours count as targets while we're under the cap).
    /// </summary>
    private void LimitPullsInCrowds(DateTime now)
    {
        // Transformed, the pull limit is TransformForKills's.
        if (now - lastCrowdCheck < TimeSpan.FromSeconds(0.5) || Plan == null || Snap.IsBossFloor || killFormPullApplied) return;
        lastCrowdCheck = now;
        var player = GameActions.Player;
        if (player == null) return;
        // One Wraith at a time: Scream's AoE is too wide to walk out of (the dodge ends up
        // against a wall), so with two or more around the pulls go one monster at a time.
        var wraiths = Plan.MaxPull != 0 ? WraithsAround(player.Position, 25f) : 0;
        var tooManyWraiths = wraiths > 1;
        if (tooManyWraiths != wraithCapped)
        {
            wraithCapped = tooManyWraiths;
            Note(tooManyWraiths
                ? $"Floor {floor}: {wraiths} Wraiths around, one monster at a time until they thin out."
                : $"Floor {floor}: one Wraith left at most, pulls back to the plan.");
        }
        var crowded = !TankPacks && Plan.MaxPull != 0 && SleepersAround(player.Position, 25f).Count >= 3;
        var pull = TankPacks && Plan.MaxPull != 0 ? TankPullNow() : Plan.MaxPull;
        Vbm.Set("AutoDDConfig", "MaxPull", (crowded || tooManyWraiths ? 0 : pull).ToString());
    }

    private bool wraithCapped;

    /// <summary>Wraiths (Scream: Terror, no actions) alive within the radius, asleep or already on us.</summary>
    private static int WraithsAround(Vector3 at, float radius)
        => Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead
            && n.En().EndsWith("Wraith", StringComparison.OrdinalIgnoreCase)
            && Vector3.Distance(n.Position, at) <= radius);

    private void EndDrag()
    {
        if (!dragHeld) return;
        dragHeld = false;
        Navmesh.Stop();
        if (!Halted && DungeonMovementHold() == null && !dodgeHeld) Vbm.Set("AIConfig", "ForbidMovement", "false");
    }
}
