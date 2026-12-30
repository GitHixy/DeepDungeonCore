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
    /// VBM has a module for the boss here. What the boss has others cast is a mechanic only that module knows: the
    /// Maliktender's cacti (Pilgrim 60) walk to another tile before they burst, behind them is no safer.
    /// </summary>
    private bool BossHasModule() => Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => GameActions.IsEnemy(n) && n.IsTargetable && Vbm.HasBossModule(n.BaseId));

    /// <summary>
    /// Moves the bestiary says to dodge, while the cast lasts: an untelegraphed cone aimed at us (get behind
    /// the caster), an AoE around the caster (get out: 100-tonze Swing, the Ram's Voice, Tremblor, Cry) or a
    /// donut (get in: the Dragon's Voice, Death Spiral).
    /// </summary>
    private void DodgeDirectional(DateTime now)
    {
        var player = GameActions.Player;
        // In a form we stay on the monsters it kills: a dodge already begun is finished, and only a hard hit starts another.
        if (player == null || GameActions.IsDead || GameActions.Transformed && !dodgeHeld && (Snap.IsBossFloor || !HardHitComing(player.Position)))
        {
            EndDodge();
            return;
        }

        if (LeaveItToVbm(now)) return;

        // Wherever a knockback leaves us, the way out starts from there.
        if (thrown.Landed(new(player.Position.X, player.Position.Z), now) && dodgeHeld)
        {
            Navmesh.Stop();
            ForgetWayRound();
            yieldExit = null;
            Plugin.Log.Debug("Floor {Floor}: thrown to {X:F1}, {Z:F1}, a new way out from here", floor, player.Position.X, player.Position.Z);
        }

        if (RunFromTheDead(now, player)) { steppingOut = running = false; return; }

        IBattleNpc? caster = null;
        Learning.BeastAbility? move = null;
        List<DodgeSpot.Zone> zones = [];
        HashSet<ulong> zoned = [];
        bool? bossCovered = null;
        IBattleNpc? roomWide = null;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsCasting || n.CastActionId == 0 || IsSecondPart(n, now)) continue;
            // Stepped up to it: we stay until the interrupt is out, or VBM walks us back out of its reach.
            if (InterruptUnderWay(n) && !(dodgeHeld && dodgeCaster == n.GameObjectId && BlastToInterject(n) && InterjectComesFirst(n))) continue;
            if (Snap.IsBossFloor && !n.IsTargetable && (bossCovered ??= BossHasModule())) continue;
            if (n.CastActionId == WoolyInspiration) NoteTusk(n, now);
            if (Bestiary.Ability(n.CastActionId) is not { } a) continue;
            if (a.ThenDonut || a.ThenBlast) NoteTurnedOut(n, a.ThenDonut, now);
            // Falls on a spot, not around the caster: running from the caster can end up inside it. VBM leaves that circle.
            if (a.GetOut && !a.HideFrom && CastRow(n) is { TargetArea: true } && AreaOf(n) is { StayIn: false } fallsAt)
            {
                zones.Add(fallsAt);
                if (a.ThenWider) NoteWider(n, fallsAt.Center, now);
                continue;
            }
            if (!(a.Directional || a.GetOut || a.GetIn || a.HideFrom || StayedForDrawIn(n, a, player.Position))) continue;
            if (a.HideFrom ? CastLeft(n) > CoverLead || InterruptComing(n) : !CastDue(n)) continue;
            if (KeptAtRange(n) && CastLeft(n) > KeptAtRangeLeave) continue;
            // One to hide from reaches across the room. A wide blast counts until we're out of it: let go of earlier, the
            // next cast turned us round inside it.
            if (Vector3.Distance(n.Position, player.Position) > (a.HideFrom ? HideRadius(n.CastActionId) + 1f : Math.Max(n.HitboxRadius + 15f, BlastRadius(n, 0f) + 2f))) continue;
            if (a is { EnrageAt: > 0, HideFrom: false, GetOut: true } && CoversTheRoom(n)) { roomWide = n; continue; }
            if (a.GetOut && !a.HideFrom && !ConeAfterAll(n, a)) Zoned(n, new(n.Position, BlastRadius(n, 8f) + 1f, StayIn: false));
            else if (a.GetIn) Zoned(n, AreaOf(n, 1f) is { StayIn: true } donut ? donut : new(n.Position, DonutMiddle - 1f, StayIn: true));
            // One to hide from comes before the rest: stepping out of a smaller blast gives up the cover it needs. Of two,
            // the one that lands first. The others' areas are YieldToArea's.
            // A cross has an arm behind the caster as well (Rockslide, 60% of a tank's HP): VBM knows the shape and steps between two.
            if (AreaOf(n) is { FourWays: true } arms)
            {
                Zoned(n, arms);
                continue;
            }
            // At its flank: VBM steps to the free side by itself, "behind" would hold us on the edge of it.
            if (a.ThenBehind) NoteBehind(n, now);
            if (n.CastActionId == HailOfHeels) NoteRepeats(n, now);
            if (a.ComesBack) NoteWayBack(n, now);
            else if ((a.Directional || ConeAfterAll(n, a)) && CastSideways(n))
            {
                NoteSideCast(n, a, now);
                continue;
            }
            if (HalfFacing(n) != null) NoteSideCast(n, a, now);
            // Only a cone the game's sheet gives the width of.
            if ((a.Directional && !a.Backward || ConeAfterAll(n, a)) && AreaOf(n) is { } ahead) Zoned(n, ahead);
            if (caster != null && !(a.HideFrom && (!move!.HideFrom || CastLeft(n) < CastLeft(caster)))) continue;
            caster = n;
            move = a;
        }
        var coming = ComingSecondParts(now);
        zones.AddRange(coming.Select(c => c.Part.Zone(1f)));
        List<DodgeSpot.Zone> soon = [.. coming.Select(c => c.Part.Zone(0f))];
        if (caster == null || move == null)
        {
            if (RunInTrapForm(now, player) || RunFromTimedBlast(now, player)) { steppingOut = false; return; }
            running = false;
            if (OutOfSecondPart(now, player)) { steppingOut = false; return; }
            // An enrage nobody outruns: next to it, hitting it, is what ends it. VBM would run from it all the same.
            if (roomWide != null)
            {
                steppingOut = false;
                if (YieldToArea(roomWide, player.Position, now)) return;
                if (!dodgeHeld || dodgeCaster != roomWide.GameObjectId)
                {
                    HoldFor(roomWide, player.Position, now);
                    Note($"Floor {floor}: {ActionName(roomWide.CastActionId)} from the {roomWide.En()} reaches the whole room, staying on it.");
                }
                dodgeGoal = player.Position;
                if (Navmesh.Busy) Navmesh.Stop();
                return;
            }
            if (!StepOut(now, player)) EndDodge();
            return;
        }
        steppingOut = false;
        running = false;
        if (YieldToArea(caster, player.Position, now)) return;

        var to = player.Position - caster.Position;
        to.Y = 0;
        var len = to.Length();
        var dir = len > 0.5f ? to / len : new Vector3(MathF.Sin(caster.Rotation), 0, MathF.Cos(caster.Rotation));
        Vector3 goal;
        string how;
        // Something stopped the last walk: off again, however near the new spot is to the old one.
        var again = false;
        // Two at once (a pair of chimeras: one to get away from, one to stay close to): a spot safe from both, not from
        // the first one found. When there's none, that first one as usual.
        var cone = ConeAfterAll(caster, move);
        if (zones.Count >= 2 && !move.HideFrom && zoned.Contains(caster.GameObjectId) && SafeFromAll() is { } both)
        {
            goal = both;
            how = $"with {zones.Count - 1} more at the same time, {(goal == player.Position ? "safe from all where we are" : "to a spot safe from all")}";
        }
        else if (move.HideFrom)
        {
            if (StepUpToInterject(caster, player.Position, now)) return;
            TakeCover(caster, player.Position, now);
            return;
        }
        else if (move.Directional || cone)
        {
            // Where the cone goes: out of its nose, or out of its back.
            var half = HalfFacing(caster);
            var turned = half ?? (cone ? CastFacing(caster) : caster.Rotation);
            var facing = new Vector3(MathF.Sin(turned), 0, MathF.Cos(turned)) * (move.Backward ? -1f : 1f);
            // Already well out of it (more than 75° off its middle, 100° of half a room's): stay and keep hitting.
            if (len >= 0.5f && Vector3.Dot(dir, facing) <= MathF.Cos((half != null ? 100f : 75f) * MathF.PI / 180f)) { HoldStill(); return; }
            if (!move.Backward && AnotherWayOut(caster, player.Position, now)) return;
            // Clear of it in front too, past its reach, or on the way to such a spot (from a dodge of two at once): the way
            // round to its back would run through the cone just before it lands.
            var walkingTo = dodgeHeld && Navmesh.Busy ? dodgeGoal : (Vector3?)null;
            if (!move.Backward && AreaOf(caster) is { } reached && DodgeSpot.KeepTo(reached, player.Position, walkingTo) is { } kept)
            {
                if (!dodgeHeld || dodgeCaster != caster.GameObjectId) HoldFor(caster, player.Position, now);
                dodgeGoal = kept;
                if (kept != walkingTo) HoldStill();
                return;
            }
            var aside = move.Backward ? null : OutOfOthersToo();
            goal = aside ?? PastTraps(-facing) ?? caster.Position - facing * (caster.HitboxRadius + 1.5f);
            var nearest = move.Backward || aside != null ? null : NearestOut(goal);
            goal = nearest ?? goal;
            if (BetterTaken(goal)) { TakeIt(); return; }
            how = nearest != null ? "to the nearest spot out of it" : aside != null ? "to a spot safe from the other one too" : move.Backward ? "getting in front of it" : half != null ? "to its other side" : "getting behind it";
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
                ForgetWayRound();
            }
            else if (WayRound(caster, safe + 0.5f, player.Position, now)) return;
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
                if (LookWayRound(caster, safe + 0.5f, player.Position)) return;
                again = true;
            }
            if (WayOut(safe + 0.5f, TrapsMatter ? TrapSpots() : []) is { } clear) goal = clear;
            else
            {
                // Every open way passes a possible trap: the nearest open one. None at all: one with turns, or where there's most room.
                var open = WayOut(safe + 0.5f, []);
                if (open == null && dodgeHeld && dodgeCaster == caster.GameObjectId && LookWayRound(caster, safe + 0.5f, player.Position)) return;
                goal = open ?? RoomyWayOut(player.Position, dir, safe + 0.5f - len);
                if (BetterTaken(goal)) { TakeIt(); return; }
            }
            how = "getting out of it";
            if ((!dodgeHeld || goal != dodgeGoal) && Navmesh.Pathfind(player.Position, goal) is { } path) wayCheck = (player.Position, goal, path);
        }
        else
        {
            var inside = Math.Min(caster.HitboxRadius + 1f, (DonutHole(caster) ?? DonutMiddle) - 0.5f);
            if (len <= inside) { HoldStill(); return; }
            goal = WayIn() ?? caster.Position + dir * (caster.HitboxRadius * 0.5f);
            how = "getting in close, the middle is safe";
        }

        var fresh = !dodgeHeld || dodgeCaster != caster.GameObjectId;
        if (fresh)
        {
            HoldFor(caster, player.Position, now);
            Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, {how}.");
            Explain($"{ActionName(caster.CastActionId)} from {caster.En()}: {how}.");
            // A wide one to run out of (Cry): Sprint, if it's off cooldown.
            if (move.GetOut && HugeGetOut(caster, move) && GameActions.Sprint(inFight: true))
                Plugin.Log.Debug("Floor {Floor}: sprint out of {Move}", floor, ActionName(caster.CastActionId));
        }
        // Getting out of a wide one (the Palace Lion's Cry) went very slowly: a new path every tick restarted
        // the walk each frame (vnavmesh plans, takes a step, gets a new goal): one path, renewed only when the goal moves
        // or the walk stopped.
        if (goal == player.Position) { dodgeGoal = goal; HoldStill(); return; }
        if (!fresh && GameActions.FlatDistance(player.Position, goal) < 0.5f) { dodgeGoal = goal; HoldStill(); return; }
        if (fresh || again || !Navmesh.Busy || GameActions.FlatDistance(goal, dodgeGoal) > 2.5f)
        {
            dodgeGoal = goal;
            BossMoveTo(goal, 2f);
        }

        void Zoned(IBattleNpc n, DodgeSpot.Zone zone)
        {
            zones.Add(zone);
            zoned.Add(n.GameObjectId);
        }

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

        // Behind the caster can be inside what another monster is casting: with a second area on the ground, the nearest
        // spot out of both. Null when there's no other, or no such spot in reach.
        Vector3? OutOfOthersToo()
        {
            if (AreaOf(caster) is not { } own || OtherAreas(caster) is not { Count: > 0 } others) return null;
            List<DodgeSpot.Zone> areas = [own, .. others.ConvertAll(a => a.Zone)];
            if (dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy && areas.All(z => z.Safe(dodgeGoal))) return dodgeGoal;
            var reach = CastLeft(caster) * RunSpeed;
            return DodgeSpot.AmongQuiet(player.Position, areas, TrapsMatter ? TrapSpots() : [], TrapClearance,
                spot => GameActions.FlatDistance(player.Position, spot) <= reach && Walls.Clear(player.Position, spot) && Navmesh.OnMesh(spot),
                Sleepers(player.Position), reach);
        }

        // Instead of its back when that's too far to reach in time, or when a dodge has just stopped a step short of clear.
        Vector3? NearestOut(Vector3 back)
        {
            var justShort = dodgeHeld && !Navmesh.Busy && GameActions.FlatDistance(player.Position, dodgeGoal) <= 1.5f;
            if (!justShort && !DodgeSpot.OutOfTime(player.Position, back, CastLeft(caster), RunSpeed)) return null;
            // A walk ends up to a yalm short of its goal: farther out if there's time, and out by any way that's shorter than
            // to its back when there's none left. Through the cone is where it lands.
            var reach = CastLeft(caster) * RunSpeed;
            return Out(1.5f, reach) ?? Out(0.5f, reach) ?? (justShort ? null : Out(0.5f, GameActions.FlatDistance(player.Position, back) - 1f));

            Vector3? Out(float spare, float within) => AreaOf(caster, spare) is not { } own ? null
                : DodgeSpot.AmongQuiet(player.Position, [own], TrapsMatter ? TrapSpots() : [], TrapClearance,
                    spot => GameActions.FlatDistance(player.Position, spot) <= within && Walls.Clear(player.Position, spot) && Navmesh.OnMesh(spot),
                    Sleepers(player.Position), within);
        }

        // Close to the caster, or anywhere in the safe middle, past no possible trap.
        Vector3? WayIn()
        {
            var middle = DonutHole(caster) ?? DonutMiddle;
            if (dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy
                && GameActions.FlatDistance(dodgeGoal, caster.Position) <= middle - 1f) return dodgeGoal;
            return In(Math.Min(caster.HitboxRadius + 0.5f, middle - 1f)) ?? In(middle - 1f);

            Vector3? In(float radius) => DodgeSpot.AmongQuiet(player.Position, [new(caster.Position, radius, StayIn: true)],
                TrapsMatter ? TrapSpots() : [], TrapClearance, spot => Walls.Clear(player.Position, spot) && Navmesh.OnMesh(spot),
                Sleepers(player.Position), CastLeft(caster) * RunSpeed);
        }

        // The spot we're already walking to stays the goal while it's still safe from all of them.
        // With a second part to come, a narrow one is better than none: each of the two kills on the deep floors.
        Vector3? SafeFromAll()
        {
            if (dodgeHeld && Navmesh.Busy && zones.All(z => z.Safe(dodgeGoal)) && !DodgeSpot.Through(player.Position, dodgeGoal, soon)) return dodgeGoal;
            return Round(zones) ?? Spot(zones) ?? (coming.Count > 0 ? Spot([.. CastAreas(0, 0.5f), .. zones[..^coming.Count].Where(z => z.StayIn), .. coming.Select(c => c.Part.Zone(0.5f))]) : null);

            Vector3? Spot(List<DodgeSpot.Zone> areas) => DodgeSpot.AmongQuiet(player.Position, areas, TrapsMatter ? TrapSpots() : [], TrapClearance,
                spot => Walls.Clear(player.Position, spot), Sleepers(player.Position), CastLeft(caster) * RunSpeed);
        }

        // A second part can land while we walk: not through it, when a spot round it is reached in time.
        Vector3? Round(List<DodgeSpot.Zone> areas) => soon.Count == 0 ? null
            : DodgeSpot.Among(player.Position, areas, TrapsMatter ? TrapSpots() : [], TrapClearance,
                spot => GameActions.FlatDistance(player.Position, spot) <= (CastLeft(caster) - 0.3f) * RunSpeed && !DodgeSpot.Through(player.Position, spot, soon)
                        && Walls.Clear(player.Position, spot) && Navmesh.OnMesh(spot));

        // The nearest spot out of the circle in any direction, past the caster if a wall is behind us. The one we're
        // walking to stays the goal while it holds: a new one each tick slid us along the wall inside the circle.
        // Out of the other monsters' areas too when there's such a spot.
        Vector3? WayOut(float radius, IReadOnlyCollection<Vector3> traps)
        {
            DodgeSpot.Zone zone = new(caster.Position, radius, StayIn: false);
            var others = OtherAreas(caster).ConvertAll(a => a.Zone);
            var held = dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy;
            if (others.Count > 0 && !(held && others.All(o => o.Safe(dodgeGoal))) && (Round([zone, .. others]) ?? Out([zone, .. others])) is { } clear) return clear;
            if (dodgeHeld && dodgeCaster == caster.GameObjectId && Navmesh.Busy && !Blocked(dodgeGoal)
                && GameActions.FlatDistance(dodgeGoal, caster.Position) >= radius - 0.5f
                && !DodgeSpot.Crosses(player.Position, dodgeGoal, traps, TrapClearance)) return dodgeGoal;
            return Out([zone]);

            Vector3? Out(List<DodgeSpot.Zone> areas) => DodgeSpot.AmongQuiet(player.Position, areas, traps, TrapClearance,
                spot => !Blocked(spot) && !IntoBump(player.Position, spot) && Walls.Clear(player.Position, spot, 1f) && Navmesh.OnMesh(spot),
                Sleepers(player.Position), CastLeft(caster) * RunSpeed);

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

    /// <summary>The Dragon's Voice and its like leave 8 y around the caster safe. For those whose marker says nothing (<see cref="DonutHole"/>).</summary>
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

    /// <summary>The safe middle of a donut, from the name of its marker on the ground: 5 y for a Traverse Stone Eater's.</summary>
    private static float? DonutHole(IBattleNpc n)
        => CastRow(n) is { CastType: 10 } a ? DodgeSpot.DonutHole(a.Omen.ValueNullable?.Path.ExtractText(), a.EffectRange) : null;

    /// <summary>A blast around the caster too wide to run out of while it's cast.</summary>
    private static bool CoversTheRoom(IBattleNpc n)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId) is { CastType: 2 or 5, EffectRange: > 25 };

    private static float CastLeft(IBattleNpc n) => n.TotalCastTime - n.CurrentCastTime;

    /// <summary>Which way the cast goes: not always where the caster looks.</summary>
    private static float CastFacing(IBattleNpc n) => ((FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)n.Address)->CastRotation;

    /// <summary>
    /// Written down as a blast all around, and a cone by the game's own sheet (Forgiven Intolerance's Swinge, 40 y): behind
    /// it is a few steps, out of its reach is across the room.
    /// </summary>
    private static bool ConeAfterAll(IBattleNpc n, Learning.BeastAbility move)
        => move.GetOut && !move.HideFrom
           && Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId) is { CastType: 3 or 13 };

    private static bool CastSideways(IBattleNpc n) => DodgeSpot.Sideways(CastFacing(n), n.Rotation);

    /// <summary>The middle of the half of the room it hits first, when the cast itself goes straight ahead and only the guide tells.</summary>
    private static float? HalfFacing(IBattleNpc n)
        => !CastSideways(n) && Bestiary.Ability(n.CastActionId) is { FirstSide: not 0 and var side } ? CastFacing(n) + side * MathF.PI / 2 : null;

    /// <summary>
    /// One VBM fights from out of its reach, going in to hit only while it casts. Standing off isn't being stuck, and its
    /// cast is left at the end: leaving at the start gives up the only time to hit it.
    /// </summary>
    private static bool KeptAtRange(IBattleNpc n) => n.NameId == Ids.Tolba;

    private static bool FoughtAlone(IBattleNpc n) => Dungeon.Current.FoughtAlone.Contains(n.NameId);

    private const float KeptAtRangeLeave = 2f;

    /// <summary>Time to answer a cast. Only one slowed by Lethargy waits, and bosses aren't slowed.</summary>
    private bool CastDue(IBattleNpc n)
        => Snap.IsBossFloor || SlowCastRule.Due(n.TotalCastTime, CastLeft(n), Bestiary.Ability(n.CastActionId) is { } a && HugeGetOut(n, a));

    private readonly ThrownRule thrown = new();
    private readonly HeadwayRule headway = new();
    private Vector3 dodgeMovedFrom;
    private DateTime dodgeMovedAt;
    private bool dodgeYielded;
    private readonly List<Vector3> blockedHides = [];
    /// <summary>The walk chosen by <see cref="TakeCover"/>.</summary>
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
        // Following, not Busy: standing still while vnavmesh is planning says nothing about walls. Nor does our own cast,
        // or a pomander just used.
        if (GameActions.FlatDistance(at, dodgeMovedFrom) > 0.4f || !Navmesh.Following || GameActions.Incapacitated
            || now < rootedUntil || GameActions.Player is { IsCasting: true })
        {
            dodgeMovedFrom = at;
            dodgeMovedAt = now;
            return false;
        }
        // Still walking a yalm short of the spot counts: a wall kept us 1.4 y from cover for a whole Ecliptic Meteor.
        return now - dodgeMovedAt > TimeSpan.FromSeconds(0.7) && GameActions.FlatDistance(at, dodgeGoal) > 0.5f;
    }

    /// <summary>
    /// Out of a cone, stopped short of the spot behind the monster by something solid: the way to its side instead. Rocking to
    /// and fro against it counts as stopped.
    /// </summary>
    private bool AnotherWayOut(IBattleNpc caster, Vector3 at, DateTime now)
    {
        if (!dodgeHeld || dodgeCaster != caster.GameObjectId || !Navmesh.Following || GameActions.Incapacitated || now < rootedUntil)
        {
            headway.Reset();
            return false;
        }
        if (!headway.Stopped(new(at.X, at.Z), new(dodgeGoal.X, dodgeGoal.Z), now) || AreaOf(caster) is not { } own || own.Safe(at)) return false;
        headway.Reset();
        var refused = dodgeGoal;
        RememberBump(at, []);
        var reach = CastLeft(caster) * RunSpeed;
        List<DodgeSpot.Zone> areas = [own, .. OtherAreas(caster).ConvertAll(a => a.Zone)];
        if (DodgeSpot.AmongQuiet(at, areas, TrapsMatter ? TrapSpots() : [], TrapClearance,
                s => GameActions.FlatDistance(at, s) <= reach && GameActions.FlatDistance(s, refused) >= 3f && !IntoBump(at, s)
                     && Walls.Clear(at, s) && Navmesh.OnMesh(s), Sleepers(at), reach) is not { } other) return false;
        Plugin.Log.Debug("Floor {Floor}: stopped on the way behind the {Name}, to {X:F1}, {Z:F1} instead", floor, caster.En(), other.X, other.Z);
        dodgeGoal = other;
        BossMoveTo(other, 2f);
        return true;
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
                && GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && CastDue(n) && AreaCovers(n, at)
                // Still in it when it lands counts too: the way out of a blast ran along a line that kills (Death's Door).
                && (!Navmesh.Busy || stalled || AreaCovers(n, dodgeGoal) || AreaCovers(n, DodgeSpot.Along(at, dodgeGoal, CastLeft(n) * RunSpeed))));
            if (circle != null)
            {
                if (dodgeYielded && (yieldExit == null || (Navmesh.Busy && !stalled && !AreaCovers(circle, yieldExit.Value)))) return true;
                if (now < noExitUntil) return false;
                var clear = false;
                yieldExit = dodgeYielded && stalled ? null : AreaExit(dodged, circle, at, out clear);
                // The way out leads back through the first one, about to land, and the second leaves the time to go after it.
                if (!dodgeYielded && !clear && !(Bestiary.Ability(dodged.CastActionId)?.HideFrom ?? false)
                    && DodgeSpot.FirstLandsFirst(CastLeft(dodged), CastLeft(circle), yieldExit is { } way ? GameActions.FlatDistance(at, way) : null, RunSpeed))
                {
                    yieldExit = null;
                    noExitUntil = now + TimeSpan.FromSeconds(0.1);
                    return false;
                }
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
                    Vbm.LetWalk();
                }
                if (!dodgeYielded)
                    Note($"Floor {floor}: {ActionName(circle.CastActionId)} from the {circle.En()} is on us, out of that first{(yieldExit == null ? " (VBM)" : "")}.");
                dodgeYielded = true;
                return true;
            }
            if (dodgeYielded && yieldExit != null && OtherAreas(dodged).Any(a => !a.Zone.Safe(dodgeGoal) || a.Zone.Crosses(at, dodgeGoal)))
            {
                if (Navmesh.Busy && GameActions.FlatDistance(at, yieldExit.Value) < 0.5f) Navmesh.Stop();
                return true;
            }
        }
        if (dodgeYielded && dodgeHeld)
        {
            Vbm.Set("AIConfig", "ForbidMovement", "true");
            if (coverHeld) Vbm.HoldStill(Config.VbmPreset);
        }
        dodgeYielded = false;
        yieldExit = null;
        return false;
    }

    /// <summary>Where we walk ourselves to leave another monster's area; null: VBM does it.</summary>
    private Vector3? yieldExit;
    private DateTime noExitUntil = DateTime.MinValue;

    /// <summary>
    /// The nearest spot out of every other monster's area that we reach before <paramref name="area"/> lands: safe from the
    /// dodged cast too (<paramref name="clear"/>), or, failing that, not (from a cast to hide from only with time to get back into cover).
    /// </summary>
    private Vector3? AreaExit(IBattleNpc dodged, IBattleNpc area, Vector3 at, out bool clear)
    {
        var left = area.TotalCastTime - area.CurrentCastTime;
        var reach = left * RunSpeed;
        var traps = TrapsMatter ? TrapSpots() : [];
        var hide = Bestiary.Ability(dodged.CastActionId)?.HideFrom ?? false;
        var blast = hide ? 0f : BlastRadius(dodged, 0f);
        var sleepers = Sleepers(at);
        // A walk ends up to a yalm short of its goal: it aims farther out than what counts as out, where there's room for it.
        var zones = AreasBeingCast(dodged.GameObjectId, 1.5f).ConvertAll(a => a.Zone);
        var both = Both();
        if (both == null)
        {
            zones = OtherAreas(dodged).ConvertAll(a => a.Zone);
            both = Both();
        }
        clear = both != null;
        if (both != null || (hide && dodged.TotalCastTime - dodged.CurrentCastTime < left + 2f)) return both;
        return DodgeSpot.AmongQuiet(at, zones, traps, TrapClearance, Walkable, sleepers, reach)
               ?? DodgeSpot.Among(at, zones, [], TrapClearance, Walkable);

        Vector3? Both() => DodgeSpot.AmongQuiet(at, zones, traps, TrapClearance, s => Walkable(s) && SafeFromDodged(s), sleepers, reach);
        bool Walkable(Vector3 s) => GameActions.FlatDistance(at, s) <= reach && !IntoBump(at, s) && Walls.Clear(at, s) && Navmesh.OnMesh(s);
        bool SafeFromDodged(Vector3 s) => hide ? OutOfItsWay(dodged.Position, s, dodged.CastActionId)
            : GameActions.FlatDistance(s, dodged.Position) >= blast && (blast > 0f || AreaOf(dodged) is not { } own || (own.Safe(s) && !own.Crosses(at, s)));
    }

    /// <summary>What the monster is casting (on the ground, around itself or in front of it) reaches the spot; not one known to be mild.</summary>
    private bool AreaCovers(IBattleNpc n, Vector3 spot) => !KnownMild(n) && AreaOf(n) is { } area && !area.Safe(spot);

    /// <summary>
    /// A cast that never took much. Where every area kills, that only says it was always dodged. Tanks only: what's known
    /// comes from every job, and a tank's scratch takes most of another's HP.
    /// </summary>
    private bool KnownMild(IBattleNpc n)
        => GameActions.Role == "Tank" && floor < Dungeon.Current.AreasKillFrom && Brain.WorstHit(ActionName(n.CastActionId)) is > 0 and < 0.15;

    /// <summary>The circle, line or cone a monster is casting, with <paramref name="spare"/> yalms around it. Null when it casts none.</summary>
    private DodgeSpot.Zone? AreaOf(IBattleNpc n, float spare = 0.5f)
    {
        if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId) is not { EffectRange: > 0 } a) return null;
        // Types 3 and 4 start at the hitbox's edge, 12 and 13 at the caster's middle.
        var length = a.EffectRange + (a.CastType is 3 or 4 ? n.HitboxRadius : 0f);
        if (HalfFacing(n) is { } half) return DodgeSpot.Zone.Cone(n.Position, half, length, 180, spare);
        var facing = CastFacing(n);
        if (a is { CastType: 11, XAxisModifier: > 0 }) return DodgeSpot.Zone.Cross(n.Position, facing, length, a.XAxisModifier, spare);
        if (a.CastType is 4 or 12 && a.XAxisModifier > 0) return DodgeSpot.Zone.Line(n.Position, facing, length, a.XAxisModifier, spare);
        // The width of a cone is only in the name of its marker on the ground ("gl_fan120_1bxf"). One at a flank with no
        // marker is half the room.
        if (a.CastType is 3 or 13)
            return (DodgeSpot.FanDegrees(a.Omen.ValueNullable?.Path.ExtractText()) ?? UnmarkedCones.Width(n.CastActionId) ?? (CastSideways(n) ? 180 : null)) is { } degrees
                ? DodgeSpot.Zone.Cone(n.Position, facing, length, degrees, spare) : null;
        // A boss's is VBM's. One cast at somebody else is out of the fight.
        if (DonutHole(n) is { } hole)
            return Snap.IsBossFloor || n.TargetObjectId != GameActions.Player?.GameObjectId ? null : DodgeSpot.Zone.Donut(n.Position, hole, a.EffectRange, spare);
        if (a is not { CastType: 2, EffectRange: <= 15 }) return null;
        var center = n.Position;
        if (a.Range != 0)
        {
            var cast = ((FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)n.Address)->GetCastInfo();
            if (cast == null) return null;
            center = cast->TargetLocation;
        }
        return new(center, a.EffectRange + spare, StayIn: false);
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

    private ulong hiddenNoted;
    private ulong takenNoted;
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

    /// <summary>A wall does nothing against it: out of its reach is the only way (<see cref="BeastAbility.KillsThroughWalls"/>).</summary>
    private static bool ThroughWalls(uint castId) => Bestiary.Ability(castId) is { KillsThroughWalls: true };

    /// <summary>How far a cast to hide from reaches: a charge as far as it sees us; the usual 40 y when its row doesn't say.</summary>
    private static float HideRadius(uint castId)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(castId) switch
        {
            { CastType: 2, EffectRange: > 0 } a => a.EffectRange,
            { CastType: 8 } => 50f,
            // Its row says 20 y, from hitbox to hitbox; it hit at 18.5 and not at 32.
            { CastType: 1, Range: > 0 } a when ThroughWalls(castId) => a.Range + 6f,
            _ => 40f,
        };

    /// <summary>A spot a cast to hide from doesn't hit: well behind a wall, or farther than it reaches.</summary>
    private static bool OutOfItsWay(Vector3 caster, Vector3 spot, uint castId)
        => GameActions.FlatDistance(caster, spot) >= HideRadius(castId) + 0.5f || (!ThroughWalls(castId) && Covered(caster, spot));

    /// <summary>One we don't pull in as an extra: it hurt us before, or the bestiary flags it (enrages, huge hits).</summary>
    private bool Feared(IBattleNpc n) => NeverWake(n) || KeptAtRange(n) || FoughtAlone(n) || Brain.IsDangerous(n.BaseId) || Bestiary.IsDangerous(n.NameId, floor);

    /// <summary>Yalms a second on foot, without Sprint.</summary>
    private const float RunSpeed = 6f;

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

    private DateTime misdirectedAt = DateTime.MinValue;

    /// <summary>
    /// Under Temporary Misdirection our walks go nowhere, and a path being followed keeps VBM from walking too. Of 21 Trounces
    /// cast at us under it 9 landed, of 58 without it none.
    /// </summary>
    private bool LeaveItToVbm(DateTime now)
    {
        if (!GameActions.InCombat || Snap.IsBossFloor || !GameActions.Misdirected) return false;
        EndDrag();
        EndDodge();
        steppingOut = running = false;
        if (Navmesh.Busy) Navmesh.Stop();
        if (now - misdirectedAt > TimeSpan.FromSeconds(10)) Note($"Floor {floor}: Temporary Misdirection, {Vbm.BackendName} does the walking until it's over.");
        misdirectedAt = now;
        return true;
    }

    private void EndDodge()
    {
        coverCaster = 0;
        coverSearch = null;
        if (!dodgeHeld) return;
        dodgeHeld = false;
        dodgeCaster = 0;
        hideGoal = null;
        coverHeld = false;
        Vbm.LetWalk();
        wayCheck = null;
        dodgeYielded = false;
        yieldExit = null;
        ForgetWayRound();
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
            if (Bestiary.Get(n.NameId, floor)?.Abilities.Any(a => a.KeepsInterrupt) ?? false) return true;
        }
        return false;
    }

    /// <summary>Two or more monsters within reach with a room-wide blast to interrupt: one interrupt can't stop both, so never both at once.</summary>
    private bool TwoToInterrupt()
        => GameActions.Player is { } player && Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && Vector3.Distance(n.Position, player.Position) < 35f)
            .Count(n => Bestiary.Get(n.NameId, floor)?.Abilities.Any(a => a is { KeepsInterrupt: true, HideFrom: true }) ?? false) > 1;

    // ------------------------------------------------------------------ fight away from the pack

    private bool dragHeld;
    private float dragGap = float.MaxValue;
    private DateTime dragCloserAt = DateTime.MinValue;
    private DateTime dragSince = DateTime.MinValue;
    private DateTime lastDrag = DateTime.MinValue;
    private Vector3 dragGoal;
    private int dragsThisFloor;
    private int patrolDrags;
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

    private Vector3 dragMovedFrom;
    private DateTime dragMovedAt;

    private void DragFromPack(DateTime now)
    {
        var player = GameActions.Player;
        if (player != null) RecordTrail(player);
        var ring = RingComing(now);
        var arriving = player == null ? [] : ArrivingPatrols(player);
        if (player == null || GameActions.IsDead || Snap.IsBossFloor || !GameActions.InCombat
            || GameActions.Transformed || GameActions.Misdirected || dodgeHeld || passageHold || DungeonMovementHold() != null
            // A tank's pack is fought where it stands, but for one just pulled from range and a room with too many.
            || (TankPacks && !dragHeld && pulledOut == 0 && !TooCrowded(player.Position) && !BeastClose()))
        { EndDrag(); return; }
        // One that must never notice us is no part of a pack.
        bool BeastClose()
            => !NeverWakeHandled && (NeverWakes(player.Position, KeepClearRule.Noticed).Count > 0
                                     || arriving.Any(w => Plugin.ObjectTable.SearchById(w.Id) is IBattleNpc n && NeverWake(n)));

        if (ring)
        {
            if (dragHeld) Plugin.Log.Debug("Floor {Floor}: pull-away over, a ring comes after {Cast}", floor, ActionName(Accelerate));
            EndDrag();
            return;
        }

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
        // Standing in one, there already or stopped by something on the way: VBM needs all the time left to get out.
        if (!dragHeld || GameActions.FlatDistance(player.Position, dragMovedFrom) > 0.4f)
        {
            dragMovedFrom = player.Position;
            dragMovedAt = now;
        }
        if (dragHeld && now - dragMovedAt > TimeSpan.FromSeconds(0.3) && casts.Any(c => !c.Zone!.Value.Safe(player.Position)))
        {
            Plugin.Log.Debug("Floor {Floor}: pull-away over, standing in an area being cast", floor);
            EndDrag();
            return;
        }
        if (!dragHeld && casts.Count > 0)
        {
            // One that doesn't reach us is no reason to back into a sleeping monster meanwhile. Under one that does, the dodge comes first.
            if (casts.All(c => c.Zone!.Value.Safe(player.Position))) TurnBack(now, player);
            return;
        }

        // Our preset walks too: once at the spot it went straight back to the monster, next to those asleep.
        if (dragHeld) Vbm.HoldStill(Config.VbmPreset);
        if (TurningBack(now, player)) return;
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
            var cameOver = gap < 5f && (arrived || (SleepersAround(player.Position, AggroReach + 4f).Count == 0
                // As far off a patrol's line as the spot had to be: stopped a step out of it, the next turn brings it in.
                && !FreeWalkers().Any(w => w.Passes(player.Position, AggroReach + 2f, 0f))));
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
        // Witched monsters are nothing to pull away from, but VBM still backs up from them, into whatever is behind us.
        if (witchedFight)
        {
            TurnBack(now, player);
            return;
        }
        if (BackOffAfterPull(now, player) || TurnBack(now, player)) return;
        // Sleepers stay where they are, a patrol is here in a few seconds: it doesn't wait for the rest of the fifteen.
        if (now - lastDrag < TimeSpan.FromSeconds(arriving.Count > 0 ? 3 : 15)) return;
        // VBM can head back toward the same pack after every drag: a few a floor, none once we're behind schedule.
        if (dragFloor != floor) { dragFloor = floor; dragsThisFloor = patrolDrags = 0; }
        if (!LureRule.MayPullAway(behindSchedule, dragsThisFloor, patrolDrags, arriving.Count > 0)) return;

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
        var comers = arriving.Where(a => near.All(n => n.GameObjectId != a.Id)).ToList();
        if ((near.Count == 0 && comers.Count == 0) || !LureRule.MayPullAway(behindSchedule, dragsThisFloor, patrolDrags, comers.Count > 0)) return;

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
        // From one that walks: off its line, not ahead of it.
        foreach (var w in comers)
        {
            var d = player.Position - w.Nearest(player.Position);
            d.Y = 0;
            if (d.LengthSquared() < 1f)
            {
                var line = w.Way[^1] - w.Way[0];
                d = new Vector3(-line.Z, 0, line.X);
            }
            if (d.LengthSquared() > 0.01f) away += Vector3.Normalize(d);
        }
        if (away.LengthSquared() < 0.01f) return;
        away = Vector3.Normalize(away);

        var patrols = FreeWalkers();
        bool ClearOfSleepers(Vector3 spot) => near.All(n =>
        {
            var d = spot - n.Position;
            d.Y = 0;
            return d.Length() > n.HitboxRadius + AggroReach + 6f;
        }) && !patrols.Any(w => w.Passes(spot, AggroReach + 2f, Vector3.Distance(player.Position, spot) / RunSpeed));
        bool MeetsPatrol(IReadOnlyList<Vector3> path) => patrols.Any(w => w.Meets(player.Position, path, AggroReach + 3f, RunSpeed));

        Vector3? goal = null;
        List<Vector3>? goalPath = null;
        // A few steps aside are enough for a patrol; from sleepers, the way we came first.
        if (near.Count == 0)
        {
            Aside();
            if (goal == null) BackAlongTheTrail();
        }
        else
        {
            BackAlongTheTrail();
            if (goal == null) Aside();
        }

        void BackAlongTheTrail()
        {
            // First choice: back along the way we came, toward ground clear of monsters. We walked
            // there out of combat, so it's reachable and woke nobody; the most recent crumb that's clear of every sleeper.
            for (var i = TrailInReach(player.Position) ? trail.Count - 1 : -1; i >= 0 && goal == null; i--)
            {
                var crumb = trail[i];
                var back = TrailBack(i);
                // Discord: it snuck past one monster, pulled the next, then ran back the way it came and woke the first.
                // Going back past a sleeper wakes it: no crumb beyond it either.
                if (AggroOnPath(player.Position, back, crumb).Count > 0) break;
                var d = Vector3.Distance(crumb, player.Position);
                if (d < 8f || d > 35f) continue;
                if (!ClearOfSleepers(crumb)) continue;
                if (SleepersAround(crumb, AggroReach + 1f).Count > 0 || MeetsPatrol(back)) continue;
                goal = crumb;
                goalPath = back;
            }
        }

        void Aside()
        {
            // A patrol's line can be left on either side, and often with fewer steps.
            float[] lengths = near.Count == 0 ? [8f, 12f, 18f, 24f] : [12f, 18f, 24f];
            float[] turns = near.Count == 0 ? [0f, 35f, -35f, 70f, -70f, 110f, -110f, 145f, -145f, 180f] : [0f, 35f, -35f, 70f, -70f];
            foreach (var length in goal == null ? lengths : [])
            {
                foreach (var degrees in turns)
                {
                    var rad = degrees * MathF.PI / 180f;
                    var dir = new Vector3(away.X * MathF.Cos(rad) - away.Z * MathF.Sin(rad), 0, away.X * MathF.Sin(rad) + away.Z * MathF.Cos(rad));
                    var spot = player.Position + dir * length;
                    if (!ClearOfSleepers(spot)) continue;
                    // Not into another sleeping monster's reach.
                    if (SleepersAround(spot, AggroReach + 1f).Count > 0) continue;
                    // Nor past one on the way there.
                    if (AggroOnPath(player.Position, [spot], spot).Count > 0 || MeetsPatrol([spot])) continue;
                    // A straight walk past no wall and no possible trap: a mine takes more than the sleeper would.
                    if (!StraightLineClear(player.Position, spot) || !Walls.Clear(player.Position, spot) || !Navmesh.OnMesh(spot)) continue;
                    goal = spot;
                    // The very line just checked: a planned path can go round by the patrol.
                    goalPath = [spot];
                    break;
                }
                if (goal != null) break;
            }
        }

        if (goal is not { } onMesh)
        {
            Plugin.Log.Debug("Floor {Floor}: no clear spot to pull away to from {Count} sleeping and {Walking} walking monster(s)", floor, near.Count, comers.Count);
            lastDrag = now;
            return;
        }

        dragged = engagedList.Select(n => n.GameObjectId).ToList();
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
        if (comers.Count > 0) patrolDrags++;
        else dragsThisFloor++;
        LastDragFromTrail = trail.Contains(onMesh);
        if (comers.Count > 0)
        {
            Echo.Helped("moved off a patrol");
            Note($"Floor {floor}: EchoAI: {Echo.Arriving?.Name ?? "a monster"} is walking our way, within reach in {Echo.Arriving?.Seconds ?? 0:F0} s{(comers[0].KnownRound ? " (its usual round)" : "")}: taking the fight {Vector3.Distance(player.Position, onMesh):F0}y off its path{(LastDragFromTrail ? ", back the way we came" : "")}.");
            return;
        }
        Note($"Floor {floor}: fighting next to {near.Count} sleeping {(near.Count == 1 ? "monster" : "monsters")} ({string.Join(", ", near.Select(n => n.En()).Distinct())}), pulling ours {Vector3.Distance(player.Position, onMesh):F0}y away from them{(LastDragFromTrail ? ", back the way we came" : "")}.");
    }

    private bool LastDragFromTrail;

    /// <summary>
    /// The walking monsters not in the fight at this moment. EchoAI's list is up to a quarter of a second old: the one we've
    /// just pulled was still in it, and we backed away from our own target.
    /// </summary>
    private List<PatrolWatch.Walker> FreeWalkers()
    {
        var target = Plugin.TargetManager.Target?.GameObjectId;
        return Echo.Patrols.Walkers.Where(w => w.Id != target && Plugin.ObjectTable.SearchById(w.Id) is IBattleNpc { IsDead: false } n && !InFight(n)).ToList();
    }

    /// <summary>The patrols already in the log on this floor.</summary>
    private readonly HashSet<ulong> patrolsTold = [];
    private int patrolsToldFloor;

    /// <summary>The walking monsters about to come within reach of us in this fight, the first to arrive first.</summary>
    private List<PatrolWatch.Walker> ArrivingPatrols(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        Echo.Arriving = null;
        if (!GameActions.InCombat || Snap.IsBossFloor) return [];
        var arriving = FreeWalkers().Select(w => (Walker: w, In: w.Reaches(player.Position, AggroReach)))
            .Where(a => a.In != null && Vector3.Distance(a.Walker.Way[0], player.Position) < 30f)
            .OrderBy(a => a.In).ToList();
        if (arriving.Count > 0)
            Echo.Arriving = ((Plugin.ObjectTable.SearchById(arriving[0].Walker.Id) as IBattleNpc)?.En() ?? "a monster", arriving[0].In!.Value);
        if (patrolsToldFloor != floor) { patrolsToldFloor = floor; patrolsTold.Clear(); }
        foreach (var (w, seconds) in arriving)
            if (patrolsTold.Add(w.Id))
                Plugin.Log.Debug("Floor {Floor}: patrol {Id:X} ({Name}) coming, within reach in {Seconds:F1} s, {Yalms:F0} y away, {Way}{Packs}", floor, w.Id,
                    (Plugin.ObjectTable.SearchById(w.Id) as IBattleNpc)?.En(), seconds, GameActions.FlatDistance(w.Way[0], player.Position),
                    w.KnownRound ? "on its round" : "straight on",
                    TankPacks && !(Plugin.ObjectTable.SearchById(w.Id) is IBattleNpc beast && NeverWake(beast)) ? ", taken with the pack" : "");
        return arriving.Select(a => a.Walker).ToList();
    }

    /// <summary>
    /// The walk itself. Not SafeMoveTo: its path planning is dropped the moment we're in combat (Runner.SafeNav), so
    /// every pull-away would stand still. A trail crumb was walked already; the spots are clear of
    /// every sleeper's reach.
    /// </summary>
    private bool DragWalk(Vector3 goal, List<Vector3>? path = null)
    {
        safeTask = null;
        roundWalls = null;
        bestPath = null;
        // Back along the trail: the very ground we walked without waking anyone, not vnavmesh's shortcut past a sleeper.
        return path is { Count: > 0 } ? Navmesh.Follow(path) : Navmesh.MoveTo(goal);
    }

    /// <summary>
    /// The trail stops where the fight began, and the fight moves us: the straight way back to its last crumb is ground
    /// we haven't walked, so no possible trap may lie on it.
    /// </summary>
    private bool TrailInReach(Vector3 from) => trail.Count > 0 && StraightLineClear(from, trail[^1]);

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
        for (var i = TrailInReach(player.Position) ? trail.Count - 1 : -1; i >= 0 && goal == null; i--)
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
                if (Navmesh.OnMesh(spot) && Clear(spot) && StraightLineClear(player.Position, spot) && AggroOnPath(player.Position, [spot], spot).Count == 0) goal = spot;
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
    /// The same on a floor without potions.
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
        var noPotions = !TankPacks && (GameActions.ItemsBlocked || GameActions.HasStatus(Ids.ItemPenalty));
        Vbm.Set("AutoDDConfig", "MaxPull", (crowded || tooManyWraiths || noPotions || (Plan.MaxPull != 0 && TwoToInterrupt()) ? 0 : pull).ToString());
    }

    private bool wraithCapped;

    /// <summary>Heaven-on-High's are Quivering Coffers.</summary>
    private static bool IsMimic(IBattleNpc n)
        => n.En().Contains("Mimic", StringComparison.OrdinalIgnoreCase) || n.En().Contains("Quivering Coffer", StringComparison.OrdinalIgnoreCase);

    /// <summary>The mandragoras an Alteration makes: they never attack first and die in a hit.</summary>
    private static bool IsMandragora(IBattleNpc n)
        => n.En().Contains("Pygmaioi", StringComparison.OrdinalIgnoreCase) || n.En().EndsWith("korrigan", StringComparison.OrdinalIgnoreCase);

    /// <summary>One that can Scream: Terror, no actions for 10 s. Heaven-on-High's (Ichijama, 71-73) has another name.</summary>
    private static bool IsWraith(IBattleNpc n)
        => n.En().EndsWith("Wraith", StringComparison.OrdinalIgnoreCase) || n.En().EndsWith("Ichijama", StringComparison.OrdinalIgnoreCase);

    /// <summary>Wraiths (Scream: Terror, no actions) alive within the radius, asleep or already on us.</summary>
    private int WraithsAround(Vector3 at, float radius)
        => Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead
            && IsWraith(n)
            && Vector3.Distance(n.Position, at) <= radius);

    private void EndDrag()
    {
        if (!dragHeld) return;
        dragHeld = false;
        turnBack = null;
        turnedBack = false;
        Navmesh.Stop();
        if (!coverHeld && !closingIn) Vbm.LetWalk();
        if (!Halted && DungeonMovementHold() == null && !dodgeHeld) Vbm.Set("AIConfig", "ForbidMovement", "false");
    }
}
