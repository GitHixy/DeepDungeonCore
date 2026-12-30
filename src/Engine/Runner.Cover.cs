using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>Getting out of sight of a cast that covers the room (Ecliptic Meteor, Quake, Self-detonate).</summary>
public sealed unsafe partial class Runner
{
    /// <summary>New walks to cover for the same cast before giving up on it.</summary>
    private const int CoverTries = 6;

    /// <summary>
    /// Seconds left on a cast when we go for cover: as many as Ecliptic Meteor lasts. Lethargy makes casts three times as
    /// long (Self-detonate 30 s instead of 10): until then we go on hitting the caster.
    /// </summary>
    private const float CoverLead = 12.5f;

    private ulong coverCaster;
    private StepSearch? coverSearch;
    private bool noCover;
    /// <summary>The spot looked for is out of the way of every such cast, not of this one alone.</summary>
    private bool coverFromAll;
    private int coverTries;
    private long coverTicks;
    private Vector3? hideGoal;
    private bool coverHeld;
    private ulong waitedOut;

    /// <summary>
    /// The movement is ours for as long as this cast is dodged. In cover VBM's walking is paused as well: it would go back
    /// out to its own spot as soon as we stand still.
    /// </summary>
    private void HoldFor(IBattleNpc caster, Vector3 at, DateTime now, bool cover = false)
    {
        coverHeld = cover;
        if (cover) Vbm.HoldStill(Config.VbmPreset);
        else Vbm.LetWalk();
        if (dodgeHeld && dodgeCaster == caster.GameObjectId) return;
        dodgeHeld = true;
        dodgeCaster = caster.GameObjectId;
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        Vbm.Set("AIConfig", "ForbidMovement", "true");
    }

    /// <summary>
    /// This is the spot: the goal of an earlier dodge would count as the one we're on our way to, and every walk out of another
    /// attack was called off a tick after it began (<see cref="YieldToArea"/>).
    /// </summary>
    private void StayPut()
    {
        if (Navmesh.Busy) Navmesh.Stop();
        if (GameActions.Player is { } player) dodgeGoal = player.Position;
    }

    /// <summary>
    /// Walks to the nearest cover, or out of its range, that we can get to before the cast ends. Stopped on the way, or there and still in sight: the
    /// search starts again from where we are, knowing what stopped us. Without any cover we stay in the fight: the cast
    /// ends with its caster, and running in the open saves nobody.
    /// </summary>
    private void TakeCover(IBattleNpc caster, Vector3 at, DateTime now)
    {
        // Two at once (a pair of Forgiven Corruptions, a third of a second apart): cover from both, if there is any.
        List<IBattleNpc> others = coverCaster == caster.GameObjectId && !coverFromAll ? [] : OthersToHideFrom(caster);
        var safe = OutOfItsWay(caster.Position, at, caster.CastActionId) && others.All(o => OutOfItsWay(o.Position, at, o.CastActionId));
        // Cover starts at the corner, where a step aside gives it away: on to the spot chosen while there's time. It's
        // judged again on the way, a monster still takes a step or two after its cast began.
        if (coverCaster == caster.GameObjectId && hideGoal is { } chosen && Navmesh.Following && !DodgeStalled(at, now))
        {
            if (InCover(caster.Position, chosen, caster.CastActionId) && others.All(o => InCover(o.Position, chosen, o.CastActionId)))
            {
                if (!safe || GameActions.FlatDistance(at, chosen) / RunSpeed < CastLeft(caster) - 0.5f) return;
            }
            else if (!safe && coverTries < CoverTries)
            {
                coverTries++;
                hideGoal = null;
                Plugin.Log.Debug("Cover: it moved, the spot is in its sight now");
                Search();
            }
        }
        // Out of its way without having run from it: the floor goes on until it's about to land. Any step into its sight
        // before that has us turn back.
        if (safe && !GameActions.InCombat && coverCaster != caster.GameObjectId && !LastStandRule.StayHidden(CastLeft(caster)))
        {
            if (dodgeHeld) EndDodge();
            return;
        }
        if (safe)
        {
            if (hiddenNoted != caster.GameObjectId)
            {
                hiddenNoted = caster.GameObjectId;
                Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, {(ThroughWalls(caster.CastActionId) ? "out of its reach" : coverCaster == caster.GameObjectId ? "in cover" : "a wall already between us")}: staying.");
            }
            HoldFor(caster, at, now, cover: true);
            StayPut();
            return;
        }

        if (coverCaster != caster.GameObjectId)
        {
            // Whatever walk was being planned would take us off this one.
            if (!GameActions.InCombat)
            {
                safeTask = null;
                safeWaitFor = null;
                roundWalls = null;
                bestPath = null;
            }
            HoldFor(caster, at, now, cover: true);
            coverCaster = caster.GameObjectId;
            noCover = false;
            coverFromAll = true;
            coverTries = 0;
            hiddenNoted = 0;
            hideGoal = null;
            blockedHides.Clear();
            Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()}, {(ThroughWalls(caster.CastActionId) ? "no interrupt for it, out of its reach" : "looking for cover")}.");
            Search();
        }
        // Behind the edge of a wall with the cast about to land, or with nothing better: that may do, moving won't.
        if ((noCover || CastLeft(caster) < 1.5f) && !ThroughWalls(caster.CastActionId) && Hidden(caster.Position, at))
        {
            HoldFor(caster, at, now, cover: true);
            StayPut();
            return;
        }
        if (noCover)
        {
            EndCoverHold();
            PullToEnd(caster, now);
            return;
        }
        if (hideGoal is { } goal)
        {
            var stalled = DodgeStalled(at, now);
            if (!stalled && Navmesh.Following) return;
            var there = GameActions.FlatDistance(at, goal) < 0.5f;
            if (there) blockedHides.Add(goal);
            else if (stalled) RememberBump(at, hidePath);
            hideGoal = null;
            if (++coverTries > CoverTries) { GiveUp(); return; }
            Note($"Floor {floor}: {(there ? "still in its sight here" : stalled ? "something in the way to cover" : "the walk to cover ended early")}, looking again.");
            Search();
        }

        // A short cast leaves no time to look in small bites: Quake's 5 s are just enough to run out of it.
        var bite = CastLeft(caster) < 6f ? 15 : 3;
        var started = Stopwatch.GetTimestamp();
        var done = coverSearch!.Run(() => Stopwatch.GetElapsedTime(started).TotalMilliseconds > bite);
        coverTicks += Stopwatch.GetTimestamp() - started;
        if (!done) return;
        var path = coverSearch.Path;
        Plugin.Log.Debug("Cover: {Cells} cells in {Ms:F0} ms, {Path}", coverSearch.Looked, coverTicks * 1000.0 / Stopwatch.Frequency,
            path == null ? "none in reach" : string.Join(" > ", path.Select(p => $"{p.X:F1}, {p.Y:F1}, {p.Z:F1}")));
        if (path == null && others.Count > 0)
        {
            coverFromAll = false;
            others = [];
            Search();
            return;
        }
        if (path == null) { GiveUp(); return; }

        var length = path.Prepend(at).Zip(path, GameActions.FlatDistance).Sum();
        if (AreaAcross(caster, at, path) is { } area && StepOutRule.LetItLand(CastLeft(area), length / RunSpeed, CastLeft(caster)))
        {
            HoldFor(caster, at, now, cover: true);
            StayPut();
            if (waitedOut == area.GameObjectId) return;
            waitedOut = area.GameObjectId;
            Note($"Floor {floor}: {ActionName(area.CastActionId)} from the {area.En()} is across the way to cover, letting it land first.");
            return;
        }
        waitedOut = 0;

        hidePath = [at, .. path];
        hideGoal = dodgeGoal = path[^1];
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        Note($"Floor {floor}: cover {length:F0} y away, {CastLeft(caster):F0} s left.");
        if (length > 12f) GameActions.Sprint(inFight: true);
        ownBossMoveUntil = now + TimeSpan.FromSeconds(CastLeft(caster));
        Navmesh.Follow(path);

        void Search()
        {
            Navmesh.Stop();
            coverTicks = 0;
            coverSearch = NewCoverSearch(caster, at, others);
        }

        void GiveUp()
        {
            Note($"Floor {floor}: no cover from {ActionName(caster.CastActionId)} in reach, staying in the fight.");
            noCover = true;
            if (!Hidden(caster.Position, at)) EndCoverHold();
        }

        void EndCoverHold()
        {
            if (!dodgeHeld) return;
            EndDodge();
            coverCaster = caster.GameObjectId;
            noCover = true;
        }
    }

    /// <summary>The caster of the area we'd walk into on that path, standing clear of it now: the last of them to land.</summary>
    private IBattleNpc? AreaAcross(IBattleNpc hiddenFrom, Vector3 at, List<Vector3> path)
        => OtherAreas(hiddenFrom).Where(a => a.Zone.Safe(at) && path.Prepend(at).Zip(path).Any(s => !a.Zone.Safe(s.Second) || a.Zone.Crosses(s.First, s.Second)))
            .Select(a => a.Caster).MaxBy(CastLeft);

    /// <summary>
    /// No way out of a cast that ends once its caster is pulled: that, then. VBM goes quiet for half a second first, its action
    /// hook keeps anything but its own rotation out.
    /// </summary>
    private void PullToEnd(IBattleNpc caster, DateTime now)
    {
        if (InFight(caster) || Bestiary.Ability(caster.CastActionId) is not { EndsWhenPulled: true }) return;
        if (rangedHoldSince == DateTime.MinValue)
        {
            rangedHoldSince = now;
            Halt("ranged pull", true);
            return;
        }
        if (now - rangedHoldSince < TimeSpan.FromSeconds(0.5)) return;
        var sent = GameActions.FirstStrike(caster, out var status);
        EndRangedHold();
        Note($"Floor {floor}: no cover from {ActionName(caster.CastActionId)}, pulling the {caster.En()} to end it ({(sent ? "sent" : $"refused, status {status}")}).");
    }

    /// <summary>The other casts to hide from that land with this one or soon after.</summary>
    private static List<IBattleNpc> OthersToHideFrom(IBattleNpc caster)
        => Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => n.GameObjectId != caster.GameObjectId && GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && n.CastActionId != 0
                        && CastLeft(n) < CastLeft(caster) + 4f && Bestiary.Ability(n.CastActionId) is { HideFrom: true })
            .ToList();

    private StepSearch NewCoverSearch(IBattleNpc caster, Vector3 at, List<IBattleNpc> others)
    {
        var cast = caster.CastActionId;
        // Half a second to spare: Quake's 5 s are just enough to run out of its 30 y.
        var left = Math.Max(0f, CastLeft(caster) - 0.5f);
        var reach = left * RunSpeed + (GameActions.SprintReady ? Math.Min(left, 10f) * RunSpeed * 0.3f : 0f);
        return new(at, reach, StepsFrom(at, reach), spot => blockedHides.All(b => GameActions.FlatDistance(b, spot) >= 1.5f) && InCover(caster.Position, spot, cast)
            && others.All(o => InCover(o.Position, spot, o.CastActionId)));
    }

    /// <summary>A spot to wait the cast out: out of its range, or a little past the corner of a wall, the cast's edge reaches round its end.</summary>
    private static bool InCover(Vector3 caster, Vector3 spot, uint cast)
    {
        if (GameActions.FlatDistance(caster, spot) >= HideRadius(cast) + 1f) return true;
        var away = new Vector3(spot.X - caster.X, 0, spot.Z - caster.Z);
        return !ThroughWalls(cast) && away.LengthSquared() > 1f && Covered(caster, spot) && Hidden(caster, spot + Vector3.Normalize(away) * 2f);
    }

    /// <summary>The steps of a <see cref="StepSearch"/> here: past no wall and nothing that stopped us, dearer by a possible trap or a sleeping monster.</summary>
    /// <param name="shut">Traps known to be there: no step over these at any price.</param>
    private Func<Vector3, Vector3, (Vector3 At, float Cost)?> StepsFrom(Vector3 at, float reach, IReadOnlyList<Vector3>? shut = null)
    {
        const float TrapPenalty = 10f, SleeperPenalty = 3f, Climb = 1.8f;
        var traps = TrapsMatter ? TrapSpots() : [];
        var sleepers = SleepersAround(at, reach + AggroReach).ConvertAll(n => n.Position);
        return (a, b) =>
        {
            if (Navmesh.Ground(b) is not { } ground) return null;
            // From not far above: a lintel over a doorway is no ground.
            var to = Walls.Standing(ground, 2f);
            if (Math.Abs(to.Y - a.Y) > Climb || (bumpsFloor == floor && DodgeSpot.ThroughBump(a, to, bumps))) return null;
            if (Walls.StepCost(a, to) is not { } cost) return null;
            if (shut != null && DodgeSpot.Crosses(a, to, shut, TrapClearance)) return null;
            if (DodgeSpot.Crosses(a, to, traps, TrapClearance)) cost += TrapPenalty;
            if (sleepers.Any(s => GameActions.FlatDistance(s, to) < AggroReach)) cost += SleeperPenalty;
            return (to, cost);
        };
    }
}
