using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Walking somewhere ourselves without stepping on traps. vnavmesh knows nothing about traps, so
/// its path is checked against the spots Palantir says a trap can be and re-planned around them.
/// When no clean path turns up: a Pomander of Safety, then a Sight and VBM (which avoids what Sight
/// reveals), then VBM on its own for a while, and only as a last resort the path that crosses the
/// fewest spots.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>
    /// How far a path has to stay from a possible-trap spot (yards, flat).
    /// Traps a Sight has shown are where they are: past them with little to spare (they go off from about 1.6 y),
    /// rather than no way through at all.
    /// </summary>
    private float TrapClearance => pomanderTookEffect.Contains(Pomander.Sight) ? 1.8f : 2.2f;

    private List<Vector3> trapSpots = [];
    private int trapSpotsFloor = -1;

    private Task<List<Vector3>>? safeTask;
    private Vector3 safeGoal;
    private List<Vector3> safeRooms = [];
    private string safeWhat = string.Empty;
    private int safeTries;
    private List<Vector3>? bestPath;
    private int bestHits;
    /// <summary>The trap-free path that wakes the fewest sleeping monsters, and how many.</summary>
    private List<Vector3>? cleanPath;
    private int cleanAggro;
    private int aggroTries;
    private DateTime safeSince = DateTime.MinValue;

    /// <summary>How far down the fallbacks this floor has gone (0 = none used yet).</summary>
    private int safeFallbackLevel;

    /// <summary>After handing a walk over to VBM, don't take it back before this.</summary>
    private DateTime selfWalkBlockedUntil = DateTime.MinValue;

    private bool SafeNavBusy => safeTask != null || (roundWalls != null && roundTrapsSince != null);

    private RendRule.Leap leap;

    /// <summary>
    /// Primal Rend and Primal Ruination as soon as they're ready, next to the target. Never a leap over a possible trap: about to
    /// run out, VBM sends it at a target out of reach, straight over whatever lies between.
    /// </summary>
    private void WarriorLeap()
    {
        const uint innerRelease = 1177, rendReady = 2624, ruinationReady = 3834;
        var want = RendRule.Leap.Vbm;
        if (!GameActions.IsDead && GameActions.Player is { ClassJob.RowId: 21 } player && Plugin.TargetManager.Target is { } target)
        {
            var trap = !Snap.IsBossFloor && TrapsMatter && DodgeSpot.Crosses(player.Position, target.Position, TrapSpots(), TrapClearance);
            var free = player.StatusList.FirstOrDefault(s => s.StatusId == innerRelease);
            want = RendRule.Choose(GameActions.HasStatus(rendReady), GameActions.HasStatus(ruinationReady),
                Vector3.Distance(player.Position, target.Position) <= target.HitboxRadius + player.HitboxRadius + 3f, trap,
                free?.Param ?? 0, free?.RemainingTime ?? 0f, dodgeHeld || HitComing(player.Position));
        }
        if (want == leap) return;
        leap = want;
        if (!Vbm.WarriorLeap(Config.VbmPreset, want switch { RendRule.Leap.Now => "Force", RendRule.Leap.Never => "Forbid", _ => null }))
            Plugin.Log.Debug("Floor {Floor}: VBM didn't take the leap setting", floor);
    }

    private List<Vector3> TrapSpots()
    {
        // After a Sight the real traps are on show: only those count. Palantir's possible spots would otherwise keep
        // every way closed, boxed in for minutes while VBM had already dropped them.
        if (pomanderTookEffect.Contains(Pomander.Sight))
            return Plugin.ObjectTable.Where(o => Dungeon.Current.TrapObjects.Contains(o.BaseId)).Select(o => o.Position).ToList();
        if (trapSpotsFloor == floor) return trapSpots;
        trapSpotsFloor = floor;
        try
        {
            trapSpots = Plugin.PluginInterface.GetIpcSubscriber<ushort, List<Vector3>>("Palantir.GetTraps")
                .InvokeFunc((ushort)GameActions.Territory) ?? [];
        }
        catch
        {
            trapSpots = [];
        }
        if (trapSpots.Count < FewTraps)
        {
            var shared = Learning.TrapMap.Of(GameActions.Territory);
            var known = trapSpots.Count;
            trapSpots = Learning.TrapMap.Fill(trapSpots, shared, GameActions.Player?.Position.Y ?? 0f);
            Plugin.Log.Info("Floor {Floor}: {Known} trap spots from Palantir, {Extra} more from the players' map", floor, known, trapSpots.Count - known);
            tellVbmTraps = trapSpots.Count > known ? DateTime.UtcNow : null;
        }
        return trapSpots;
    }

    private DateTime? tellVbmTraps;

    /// <summary>
    /// VBM walks most of the floor and knows only Palantir's spots: ours reach it the way Palantir announces new ones. A few
    /// seconds into the floor, it asks Palantir itself as the floor starts. Not after a Sight, the real ones show then.
    /// </summary>
    private void TellVbmTraps(DateTime now)
    {
        if (tellVbmTraps is not { } since || trapSpotsFloor != floor || now - since < TimeSpan.FromSeconds(3)) return;
        tellVbmTraps = null;
        if (pomanderTookEffect.Contains(Pomander.Sight)) return;
        try
        {
            Plugin.PluginInterface.GetIpcProvider<List<Vector3>, object>("Palantir.WatchTraps").SendMessage(trapSpots);
        }
        catch (Exception ex)
        {
            Plugin.Log.Info("VBM didn't take the trap spots: {Message}", ex.Message);
        }
    }

    /// <summary>
    /// After a Safety there are no traps on the floor; without Palantir data there's nothing to check.
    /// Only a Safety the game took (its count dropped) counts: a request still in flight leaves the traps armed.
    /// </summary>
    private bool TrapsMatter => !GameActions.HasStatus(Ids.Vanished) && !pomanderTookEffect.Contains(Pomander.Safety) && TrapSpots().Count > 0;

    // ------------------------------------------------------ pomander confirmation

    /// <summary>Pomanders used this floor that the game confirmed (their count went down).</summary>
    private readonly HashSet<Pomander> pomanderTookEffect = [];

    /// <summary>Pomanders asked for and not confirmed yet: count before, when asked.</summary>
    private readonly Dictionary<Pomander, (int Before, DateTime At)> pomanderPending = [];

    /// <summary>How many times each pomander didn't go through on this floor.</summary>
    private readonly Dictionary<Pomander, int> pomanderFailures = [];

    /// <summary>The Safety walk waits for this pomander before moving.</summary>
    private Pomander? safeWaitFor;

    /// <summary>Uses a pomander and starts watching for the game to take it.</summary>
    /// <summary>State when each pending pomander was asked for: to learn why the game drops ~1 in 5.</summary>
    private readonly Dictionary<Pomander, (bool Combat, bool Moving)> pomanderAsked = [];

    private DateTime pomanderStillSince = DateTime.MinValue;
    /// <summary>The last tick a cast or an animation lock kept items from being used.</summary>
    private DateTime lastItemBusy = DateTime.MinValue;
    private DateTime pomanderHaltUntil = DateTime.MinValue;

    private readonly System.Collections.Generic.Dictionary<Pomander, DateTime> pomanderLastUsed = [];
    private readonly HashSet<ulong> witchedIds = [];

    /// <summary>How long a pomander or a stone keeps us in place: half of the recorded ones let go within 1.3 s.</summary>
    private static readonly TimeSpan ItemRoot = TimeSpan.FromSeconds(1.3);

    private DateTime rootedUntil;

    private readonly BagWatch bagWatch = new(PalaceSnapshot.ItemKinds);

    private bool UsePomanderTracked(Pomander p, DateTime now)
    {
        // Already asked and waiting for the game: don't ask twice.
        if (pomanderPending.ContainsKey(p)) return false;
        // The game refused it twice on this floor (e.g. one already in effect): leave it for this floor.
        // Emergencies (Steel, Witching, Raising) get more tries: every refusal seen came back fine later.
        var cap = p is Pomander.Steel or Pomander.Witching or Pomander.Raising ? 4 : 2;
        if (pomanderFailures.GetValueOrDefault(p) >= cap) return false;
        // "The items in your bag have temporarily transformed into worthless stone": no pomander works until it
        // wears off. Serenity is let through to try: it's what lifts the penalty (Maygi).
        if (p != Pomander.Serenity && (GameActions.HasStatus(Ids.ItemPenalty) || GameActions.ItemsBlocked)) return false;
        // Mid-cast or animation-locked, the game drops the request without a word: try next tick.
        if (!GameActions.FreeToUseItem()) return false;
        if (BusyJustNow(now)) return false;
        // Using one roots us for a second and a half, whichever it is: not in an area about to land, nor on the way out of one.
        // Witching and Petrification stop the cast itself.
        if (p is not (Pomander.Witching or Pomander.Petrification) && GameActions.InCombat && GameActions.Player is { } here
            && (dodgeHeld && Navmesh.Busy || HitComing(here.Position)))
            return false;
        // Suspected: the game also drops pomanders used on the move (refused out of combat, right between back-off
        // steps). Out of combat, hold VBM still for a moment first; in a fight wait up to 1.5s for a still moment,
        // then try anyway.
        var moving = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance()->IsPlayerMoving;
        if (moving)
        {
            if (pomanderStillSince == DateTime.MinValue) pomanderStillSince = now;
            if (!GameActions.InCombat && !Navmesh.Busy)
            {
                Halt("pomander", true);
                pomanderHaltUntil = now + TimeSpan.FromSeconds(2);
                if (now - pomanderStillSince < TimeSpan.FromSeconds(3)) return false;
            }
            else if (now - pomanderStillSince < TimeSpan.FromSeconds(1.5)) return false;
        }
        pomanderStillSince = DateTime.MinValue;
        var before = Snap.Count(p);
        if (!Palace.UsePomander(Snap, p)) return false;
        NoteChoice(Learning.ChoiceTopic.Pomander, (int)p);
        lastPomander = now;
        rootedUntil = now + ItemRoot;
        usedThisFloor.Add(p);
        pomanderLastUsed[p] = now;
        // Who this Witching is for: a second one is only for a pack it didn't catch.
        if (p == Pomander.Witching && GameActions.Player is { } me)
            foreach (var n in Plugin.ObjectTable.OfType<Dalamud.Game.ClientState.Objects.Types.IBattleNpc>()
                         .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == me.GameObjectId))
                witchedIds.Add(n.GameObjectId);
        pomanderPending[p] = (before, now);
        pomanderAsked[p] = (GameActions.InCombat, FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance()->IsPlayerMoving);
        return true;
    }

    /// <summary>
    /// The server's lock ends a little after ours: every Witching asked within 0.03 s of the lock ending was dropped
    /// without a word, every one asked later went through. The stones go the same way.
    /// </summary>
    private bool BusyJustNow(DateTime now) => GameActions.InCombat && now - lastItemBusy < TimeSpan.FromSeconds(0.15);

    /// <summary>Each tick: confirms pending pomanders, or forgets them (so they can be tried again) after 8s.</summary>
    private void UpdatePomanderConfirm(DateTime now)
    {
        foreach (var p in bagWatch.SpentByOthers(Snap.Pomanders, floor, now, pomanderPending.ContainsKey))
        {
            usedThisFloor.Add(p);
            pomanderTookEffect.Add(p);
            pomanderLastUsed[p] = lastPomander = now;
            rootedUntil = now + ItemRoot;
            if (p == Pomander.Raising) ArmRaising(true);
            if (p == overcapHeld && overcapCoffer != 0 && overcapFloor == floor && now - overcapAt < TimeSpan.FromSeconds(120)) MadeRoom(p, now);
            Plugin.Log.Debug("Floor {Floor}: {Pomander} used, not by us (now {Count})", floor, p, Snap.Count(p));
        }
        if (!GameActions.FreeToUseItem()) lastItemBusy = now;
        if (pomanderHaltUntil != DateTime.MinValue && (now >= pomanderHaltUntil || pomanderPending.Count == 0 && now >= pomanderHaltUntil - TimeSpan.FromSeconds(1.2)))
        {
            pomanderHaltUntil = DateTime.MinValue;
            Halt("pomander", false);
        }
        foreach (var (p, (before, at)) in pomanderPending.ToList())
        {
            if (Snap.Count(p) < before)
            {
                pomanderPending.Remove(p);
                pomanderTookEffect.Add(p);
                if (p == Pomander.Raising) ArmRaising(true);
                var okAsked = pomanderAsked.GetValueOrDefault(p);
                Plugin.Log.Debug("Floor {Floor}: {Pomander} took effect ({Before} -> {Now}, {Ms:F0} ms; when asked: combat {AskCombat}, moving {AskMoving})", floor, p, before, Snap.Count(p), (now - at).TotalMilliseconds, okAsked.Combat, okAsked.Moving);
                if (safeWaitFor == p) SafeWalkAfterPomander();
            }
            else if (now - at > TimeSpan.FromSeconds(2))
            {
                pomanderPending.Remove(p);
                var reason = PomanderRefusalReason(at);
                if (reason != null && MeansAlreadyActive(reason))
                {
                    // Nothing to fix: it's on already. Don't ask again this floor.
                    pomanderTookEffect.Add(p);
                    if (p == Pomander.Raising) ArmRaising(true);
                    Plugin.Log.Info("Floor {Floor}: {Pomander} is already in effect, not asking again.", floor, p);
                    if (safeWaitFor == p) SafeWalkAfterPomander();
                    continue;
                }
                usedThisFloor.Remove(p);
                pomanderLastUsed.Remove(p);   // not used after all
                pomanderFailures[p] = pomanderFailures.GetValueOrDefault(p) + 1;
                var asked = pomanderAsked.GetValueOrDefault(p);
                var statusSheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
                var statuses = string.Join(", ", (GameActions.Player?.StatusList ?? default!)
                    .Where(st => st.StatusId != 0)
                    .Select(st => $"{statusSheet.GetRowOrDefault(st.StatusId)?.Name.ExtractText()}#{st.StatusId}"));
                Plugin.Log.Warning("Floor {Floor}: statuses when {Pomander} was refused: {Statuses}", floor, p, statuses);
                Plugin.Log.Warning("Floor {Floor}: {Pomander} didn't go through (still {Count}, combat {Combat}, casting {Casting}; when asked: combat {AskCombat}, moving {AskMoving}; game said: {Reason})", floor, p, Snap.Count(p), GameActions.InCombat, GameActions.Player?.IsCasting ?? false, asked.Combat, asked.Moving, reason ?? "nothing");
                if (safeWaitFor == p)
                {
                    safeWaitFor = null;
                    // A Safety turned down without a word usually goes through the second time: one more try before
                    // falling back to a Sight.
                    if (p == Pomander.Safety && reason == null && pomanderFailures.GetValueOrDefault(p) < 2)
                        safeFallbackLevel = 0;
                    SafeNavFallback(now); // on to the next fallback, never straight across the traps
                }
            }
        }
    }

    private void SafeWalkAfterPomander()
    {
        var p = safeWaitFor;
        safeWaitFor = null;
        if (p == Pomander.Safety)
        {
            // No traps left on the floor: the plain path is safe.
            Note($"Floor {floor}: Safety took effect, walking to {safeWhat}.");
            Navmesh.MoveTo(safeGoal);
        }
    }

    private void ResetSafeNav()
    {
        safeTask = null;
        roundWalls = null;
        bestPath = null;
        safeFallbackLevel = 0;
        selfWalkBlockedUntil = DateTime.MinValue;
        straightSteps = 0;
        safeWaitFor = null;
        pomanderPending.Clear();
        pomanderTookEffect.Clear();
        pomanderFailures.Clear();
    }

    /// <summary>
    /// The part of a path before its first possible trap: the waypoints up to there, and the point just short of it.
    /// For walks that only need to get closer (the pull from range), not all the way.
    /// </summary>
    private List<Vector3> PathUpToTraps(Vector3 from, IReadOnlyList<Vector3> path)
    {
        var spots = TrapSpots();
        var safe = new List<Vector3>();
        var prev = from;
        foreach (var wp in path)
        {
            var seg = wp - prev;
            var len = seg.Length();
            // Walk the segment a yard at a time; stop 2y before the first spot within reach of a trap.
            for (var t = 1f; t <= len; t += 1f)
            {
                var p = prev + seg * (t / len);
                if (spots.Any(s => Vector2.Distance(new Vector2(s.X, s.Z), new Vector2(p.X, p.Z)) < TrapClearance + 0.5f))
                {
                    var back = MathF.Max(0f, t - 2f);
                    if (back > 0.5f) safe.Add(prev + seg * (back / len));
                    return safe;
                }
            }
            safe.Add(wp);
            prev = wp;
        }
        return safe;
    }

    /// <summary>A possible trap this near the goal doesn't stop a walk: a coffer or a passage is where it is.</summary>
    private const float AtTheGoal = 2.5f;

    /// <summary>The end of a walk that could as well end elsewhere, off the traps the walk itself wouldn't mind.</summary>
    private Vector3 OffTraps(Vector3 goal)
        => TrapsMatter ? DodgeSpot.OffTraps(goal, TrapSpots(), AtTheGoal + 0.2f, Navmesh.OnMesh) : goal;

    /// <summary>Spots the path passes too close to. Those right at the goal don't count.</summary>
    private List<Vector3> TrapsOnPath(Vector3 from, IReadOnlyList<Vector3> path, Vector3 goal)
    {
        var hits = new List<Vector3>();
        foreach (var spot in TrapSpots())
        {
            if (Vector2.Distance(new Vector2(spot.X, spot.Z), new Vector2(goal.X, goal.Z)) < AtTheGoal) continue;
            var prev = from;
            foreach (var wp in path)
            {
                if (DodgeSpot.SegmentDistance(spot, prev, wp) < TrapClearance)
                {
                    hits.Add(spot);
                    break;
                }
                prev = wp;
            }
        }
        return hits;
    }

    /// <summary>True when a short straight line stays clear of every possible-trap spot.</summary>
    private bool StraightLineClear(Vector3 from, Vector3 to)
        => !TrapsMatter || TrapSpots().All(s => DodgeSpot.SegmentDistance(s, from, to) >= TrapClearance);

    /// <summary>
    /// Set when a walk started with <c>optional: true</c> found no trap-free path: nothing worth
    /// a pomander or a possible trap (the hoard), so the caller gives up.
    /// </summary>
    private bool safeOptionalFailed;
    private bool safeOptional;
    /// <summary>Not worth a long way round or waking anyone (<see cref="CofferDetour.FarWayWorth"/>).</summary>
    private bool safeOnlyIfFree;

    private bool RefuseCostly(Vector3 from, List<Vector3> path)
    {
        if (!safeOnlyIfFree) return false;
        var walk = 0f;
        foreach (var p in path)
        {
            walk += GameActions.FlatDistance(from, p);
            from = p;
        }
        if (CofferDetour.FarWayWorth(walk, cleanAggro)) return false;
        Plugin.Log.Debug("Floor {Floor}: {Walk:F0} y to {What}, waking {Count}: not worth it", floor, walk, safeWhat, cleanAggro);
        safeOptionalFailed = true;
        return true;
    }

    /// <summary>Starts walking to <paramref name="goal"/>, planning around traps first. False if nothing was started.</summary>
    /// <remarks><paramref name="nothingElse"/>: nothing left to do around here, so a way past more possible traps will do.</remarks>
    private bool SafeMoveTo(Vector3 goal, string what, DateTime now, bool optional = false, bool fewTrapsOk = false, bool nothingElse = false, bool onlyIfFree = false)
    {
        if (safeTask != null || safeWaitFor != null || roundWalls != null) return true;
        var player = GameActions.Player;
        if (player == null) return false;

        safeOptional = optional;
        safeFewTrapsOk = fewTrapsOk || nothingElse;
        safeNothingElse = nothingElse;
        safeOptionalFailed = false;
        safeOnlyIfFree = onlyIfFree;
        // No traps to mind and nobody asleep near the way: a plain walk. Not in the Palace, where the path is
        // checked for corridors the floor doesn't have (Runner.Atlas).
        if (!onlyIfFree && !Snap.InPalace && !TrapsMatter && SleepingZones(player.Position, goal).Count == 0)
            return Navmesh.MoveTo(goal);

        safeGoal = goal;
        safeRooms = [];
        safeWhat = what;
        safeTries = 0;
        bumpTries = 0;
        trapsRounded = false;
        bestPath = null;
        bestHits = int.MaxValue;
        cleanPath = null;
        cleanAggro = int.MaxValue;
        cleanDeadly = false;
        aggroTries = 0;
        safeSince = now;
        safeTask = PlanWay(player.Position);
        if (safeTask == null)
        {
            Plugin.Log.Debug("{Walker} wouldn't plan a path to {What}: leaving it to VBM", Navmesh.Name, what);
            return false;
        }
        return true;
    }

    /// <summary>Each tick: picks up finished path plans and walks, re-plans or falls back.</summary>
    private void UpdateSafeNav(DateTime now)
    {
        UpdatePomanderConfirm(now);
        // Waiting for the Safety to land: stand still, the traps are still armed.
        if (safeWaitFor != null && Navmesh.Busy) Navmesh.Stop();
        if (roundWalls != null)
        {
            SearchRoundWalls(now);
            return;
        }
        if (safeTask == null) WatchWalk(now);
        JumpWhenStopped(now);
        if (safeTask == null) return;
        // A walk planned before the fight is over with it; one to the monster we're fighting is needed now.
        if (GameActions.InCombat && !WalkingToFight)
        {
            safeTask = null;
            return;
        }
        if (!safeTask.IsCompleted)
        {
            if (now - safeSince > TimeSpan.FromSeconds(8))
            {
                Plugin.Log.Debug("Path to {What} took too long to plan: leaving it to VBM", safeWhat);
                safeTask = null;
            }
            return;
        }

        var path = safeTask.IsCompletedSuccessfully ? safeTask.Result : null;
        safeTask = null;
        var player = GameActions.Player;
        if (player == null) return;
        if (path == null || path.Count == 0)
        {
            // No way round a monster or a trap spot isn't no way at all: the one found before it, as it is.
            if ((cleanPath ?? bestPath) is not { } known)
            {
                Plugin.Log.Debug("Floor {Floor}: no path to {What}", floor, safeWhat);
                if (safeOptional) safeOptionalFailed = true;
                return;
            }
            if (cleanPath != null) aggroTries = 3;
            else safeTries = 4;
            path = known;
        }

        // Through a corridor this floor doesn't have: room by room through the open doors. No such way, or a wall there
        // too: VBM walks instead.
        if (Snap.InPalace && PathHitsWall(player.Position, path, out var wallAt))
        {
            if (safeRooms.Count == 0 && (safeRooms = RoomsOnTheWay(safeGoal, player.Position.Y)).Count > 0
                && (safeTask = PlanWay(player.Position)) != null) return;
            if (StepStraightOn(player.Position, now)) return;
            NoteWallPath(safeWhat, wallAt);
            if (safeOptional) safeOptionalFailed = true;
            else selfWalkBlockedUntil = now + TimeSpan.FromSeconds(20);
            return;
        }

        // Where something solid the navmesh doesn't have stopped us before: step by step round it, or without such a way the
        // navmesh's own round a circle there, wider each time.
        if (BumpOnPath(player.Position, path) is { } bump && bumpTries < 3)
        {
            if (bumpTries == 0)
            {
                GoRoundWalls(player.Position);
                return;
            }
            bumpTries++;
            var radius = 1.5f * (bumpTries + bumpRounds);
            safeTask = PlanWay(player.Position, bump.At + bump.Heading * (radius + 0.8f), radius);
            if (safeTask != null) return;
        }

        var hits = TrapsMatter ? TrapsOnPath(player.Position, path, safeGoal) : [];
        if (hits.Count < bestHits)
        {
            bestHits = hits.Count;
            bestPath = path;
        }

        if (hits.Count == 0)
        {
            // Trap-free. Does it brush past someone asleep? Then try going round them (3 tries);
            // aggro is never worth a pomander, so after that the path waking the fewest it is.
            var woken = AggroOnPath(player.Position, path, safeGoal);
            var deadly = woken.FindIndex(w => NeverWake(w.Mob));
            if (cleanPath == null || (deadly >= 0, woken.Count).CompareTo((cleanDeadly, cleanAggro)) < 0)
            {
                cleanAggro = woken.Count;
                cleanDeadly = deadly >= 0;
                cleanPath = path;
            }
            if (woken.Count > 0 && aggroTries < 3)
            {
                aggroTries++;
                var z = woken[Math.Max(0, deadly)];
                safeTask = PlanWay(player.Position, z.Center, z.Radius + 1f);
                if (safeTask != null) return;
            }
            if (RefuseDeadly(now)) return;
            // More on us than the one we can't reach is worse than waiting for it, the first times.
            if (GameActions.InCombat && WalkingToFight && cleanAggro > 0 && combatWalks < 3)
            {
                Plugin.Log.Debug("Floor {Floor}: the way round to {What} wakes {Count}, not yet", floor, safeWhat, cleanAggro);
                safeOptionalFailed = true;
                return;
            }
            var walk = cleanPath ?? path;
            if (RefuseCostly(player.Position, walk)) return;
            if (cleanAggro > 0)
                Plugin.Log.Debug("Floor {Floor}: path to {What} wakes {Count} sleeping monster(s), no way round ({Tries} tries)", floor, safeWhat, cleanAggro, aggroTries);
            else if (aggroTries > 0)
                Plugin.Log.Debug("Floor {Floor}: path to {What} goes round the sleeping monsters ({Tries} re-plans)", floor, safeWhat, aggroTries);
            Plugin.Log.Debug("Floor {Floor}: trap-free path to {What} ({Count} waypoints, {Tries} re-plans)", floor, safeWhat, walk.Count, safeTries);
            WalkPath(walk, now);
            return;
        }

        // A re-plan around a monster brought a trap back: the earlier trap-free path will do.
        if (cleanPath != null)
        {
            if (RefuseDeadly(now) || RefuseCostly(player.Position, cleanPath)) return;
            Plugin.Log.Debug("Floor {Floor}: going round a monster crossed a trap spot; trap-free path to {What} waking {Count}", floor, safeWhat, cleanAggro);
            WalkPath(cleanPath, now);
            return;
        }

        // Re-plan around the nearest spot in the way.
        if (safeTries < 4)
        {
            safeTries++;
            var spot = hits.OrderBy(h => Vector3.DistanceSquared(h, player.Position)).First();
            safeTask = PlanWay(player.Position, spot, TrapClearance + (pomanderTookEffect.Contains(Pomander.Sight) ? 0.6f : 1.2f));
            if (safeTask != null) return;
        }

        // The re-plans go round one spot at a time, and miss the way round the other side of a room with several in a row: step
        // by step instead. For a walk that can be given up only after a Sight, when these are traps for certain.
        if (!trapsRounded && (pomanderTookEffect.Contains(Pomander.Sight) || (!GameActions.InCombat && (!safeOptional || safeFewTrapsOk))))
        {
            trapsRounded = true;
            GoRoundWalls(player.Position, roundTraps: true);
            return;
        }
        NoCleanWay(now);
    }

    /// <summary>This walk has already looked for a way step by step between the traps.</summary>
    private bool trapsRounded;

    /// <summary>Every way there passes a trap, possible or real.</summary>
    private void NoCleanWay(DateTime now)
    {
        cleanDeadly = bestPath != null && GameActions.Player is { } p
                      && AggroOnPath(p.Position, bestPath, safeGoal).Any(z => NeverWake(z.Mob));
        if (RefuseDeadly(now)) return;
        // Allowed to (the way round to a monster we're stuck on): past a few possible traps, healthy and
        // up to 100, rather than refusing walk after walk.
        if (safeOptional && safeFewTrapsOk && bestHits <= WalkTraps)
        {
            Note($"Floor {floor}: every way to {safeWhat} passes possible traps; taking the one past the fewest ({bestHits}).");
            WalkBest();
            return;
        }
        if (safeOptional)
        {
            // Not worth a pomander or stepping near a possible trap.
            Plugin.Log.Debug("Floor {Floor}: every way to {What} passes a possible trap ({Hits}), giving it up", floor, safeWhat, bestHits);
            safeOptionalFailed = true;
            return;
        }
        SafeNavFallback(now);
    }

    private bool safeFewTrapsOk;
    private bool safeNothingElse;

    private int BearableTraps => TrapRule.Bearable(floor >= Dungeon.Current.DeepFloor, GameActions.HpRatio, false);

    /// <summary>The same for the walk under way.</summary>
    private int WalkTraps => TrapRule.Bearable(floor >= Dungeon.Current.DeepFloor, GameActions.HpRatio, safeNothingElse, roomRefusedFloor == floor);

    /// <summary>The floor a walk to another room was refused on for its possible traps, with nothing left to do where we were.</summary>
    private int roomRefusedFloor;

    private void SafeNavFallback(DateTime now)
    {
        // Healthy and above the deep floors: at once. Handing over to VBM first costs about a minute, and the same way is
        // taken after that anyway.
        // Not over a trap a Sight has shown: it goes off for certain, and VBM may still find the way round.
        if (floor < Dungeon.Current.DeepFloor && GameActions.HpRatio >= 0.8f && bestHits <= BearableTraps
            && !pomanderTookEffect.Contains(Pomander.Sight))
        {
            Note($"Floor {floor}: no trap-free way to {safeWhat}; taking the path past the fewest possible traps ({bestHits}).");
            WalkBest();
            return;
        }
        safeFallbackLevel++;

        // 1. Safety: stand still until the game takes it, then walk (UpdatePomanderConfirm).
        if (safeFallbackLevel <= 1)
        {
            safeFallbackLevel = 1;
            if (Snap.Count(Pomander.Safety) > 0 && !usedThisFloor.Contains(Pomander.Safety)
                && UsePomanderTracked(Pomander.Safety, now))
            {
                safeWaitFor = Pomander.Safety;
                if (Navmesh.Busy) Navmesh.Stop();
                Note($"Floor {floor}: no trap-free way to {safeWhat}, using a {Palace.Name(Pomander.Safety)} (walking once it lands).");
                return;
            }
            safeFallbackLevel = 2;
        }

        // 2. Sight: the real traps shown, VBM walks around them.
        if (safeFallbackLevel == 2)
        {
            if (Snap.Count(Pomander.Sight) > 0 && !usedThisFloor.Contains(Pomander.Sight)
                && UsePomanderTracked(Pomander.Sight, now))
            {
                selfWalkBlockedUntil = now + TimeSpan.FromSeconds(30);
                Note($"Floor {floor}: no trap-free way to {safeWhat}, using a {Palace.Name(Pomander.Sight)} and letting VBM walk around what it shows.");
                return;
            }
            safeFallbackLevel = 3;
        }

        // Nothing to fight and nowhere else to go: VBM has nothing to walk to either, waiting for it only stands around.
        if (safeNothingElse && bestHits <= WalkTraps && !pomanderTookEffect.Contains(Pomander.Sight))
        {
            Note($"Floor {floor}: nothing left here and no trap-free way to {safeWhat}; taking the path past the fewest possible traps ({bestHits}).");
            WalkBest();
            return;
        }

        // Another room soon, not VBM for half a minute.
        if (safeNothingElse && !pomanderTookEffect.Contains(Pomander.Sight) && GameActions.HpRatio >= 0.9f)
        {
            roomRefusedFloor = floor;
            safeFallbackLevel = 3;
            selfWalkBlockedUntil = now + TimeSpan.FromSeconds(3);
            Note($"Floor {floor}: the way to {safeWhat} passes {bestHits} possible traps, trying another room.");
            Explain("Turning back: the way on passes too many possible traps, trying another room.");
            return;
        }

        if (OutPastTraps(now)) return;

        // 3. VBM on its own for a while: it steers around the possible-trap circles.
        if (safeFallbackLevel == 3)
        {
            selfWalkBlockedUntil = now + TimeSpan.FromSeconds(30);
            Note($"Floor {floor}: no trap-free way to {safeWhat}; leaving it to VBM, which steers around traps.");
            return;
        }

        // 4. VBM had its chance and didn't get there. Past several possible traps is too much (a landmine past 100
        // takes more than half our HP): VBM again, unless the set's clock is running out or the way passes one spot
        // at most. Up to 100 and healthy, up to three: handing back to VBM over and over loses minutes. To an open way out at
        // nearly full HP, up to six: of 274 walks past possible traps 11 set one off and none killed us, while waiting took
        // minutes and often more fights.
        var leaving = safeWhat == PassageWalk && Snap.PassageActive && !pomanderTookEffect.Contains(Pomander.Sight);
        if (bestHits > TrapRule.Bearable(floor >= Dungeon.Current.DeepFloor, GameActions.HpRatio, nothingElse: leaving) && !behindSchedule)
        {
            safeFallbackLevel = 3;
            selfWalkBlockedUntil = now + TimeSpan.FromSeconds(30);
            Note($"Floor {floor}: the only ways to {safeWhat} pass {bestHits} possible traps: leaving it to VBM again.");
            return;
        }
        // The path with the fewest spots it is.
        Note($"Floor {floor}: still no trap-free way to {safeWhat}; taking the path past the fewest possible traps ({bestHits}).");
        WalkBest();
    }

    private void WalkBest()
    {
        if (bestPath is { Count: > 0 } best) WalkPath(best, DateTime.UtcNow);
        else Navmesh.MoveTo(safeGoal);
    }

    private List<Vector3>? walked;
    private Vector3 walkedAt;
    private DateTime walkedMoved;
    private int bumpTries;
    private int bumpRounds;
    private Vector3 jumpFrom;
    private DateTime jumpStill;
    private int jumps;

    /// <summary>
    /// A walk of ours that has stopped for most of a second against something low: over it, twice, before looking for a
    /// way round (the walk goes on, so the jump carries us forward).
    /// </summary>
    private void JumpWhenStopped(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || !Navmesh.Following || GameActions.Occupied || GameActions.Incapacitated
            || GameActions.FlatDistance(player.Position, jumpFrom) > 0.4f)
        {
            if (player != null && GameActions.FlatDistance(player.Position, jumpFrom) > 2f) jumps = 0;
            jumpFrom = player?.Position ?? default;
            jumpStill = now;
            return;
        }
        if (jumps >= 2 || now - jumpStill < TimeSpan.FromSeconds(0.6)) return;
        var ahead = new Vector3(MathF.Sin(player.Rotation), 0, MathF.Cos(player.Rotation));
        if (!Walls.LowObstacle(player.Position, ahead)) return;
        jumps++;
        jumpStill = now;
        // The jump takes about this long: no verdict on the walk before it's over.
        walkedMoved = now + TimeSpan.FromSeconds(0.3);
        GameActions.Jump();
        Note($"Floor {floor}: something low in the way, jumping over it.");
    }

    private const int MaxStraightSteps = 3;
    private const float StraightStep = 20f;
    private int straightSteps;

    /// <summary>
    /// The navmesh has a gap where the floor has none, and sends us round through a closed corridor: with nothing in the
    /// way towards the goal, a few steps straight on get past it. The next plan starts from there.
    /// </summary>
    private bool StepStraightOn(Vector3 from, DateTime now)
    {
        if (straightSteps >= MaxStraightSteps) return false;
        var to = DodgeSpot.Along(from, safeGoal, StraightStep);
        if (!Walls.Clear(from, to) || !Navmesh.OnMesh(to)
            || (TrapsMatter && DodgeSpot.Crosses(from, to, TrapSpots(), TrapClearance)) || DodgeSpot.Wakes(from, to, Sleepers(from))) return false;
        straightSteps++;
        Note($"Floor {floor}: no way to {safeWhat} on the navmesh from here, but nothing in between: straight on for {GameActions.FlatDistance(from, to):F0} y.");
        WalkPath([to], now);
        return true;
    }

    private void WalkPath(List<Vector3> path, DateTime now)
    {
        walked = path;
        walkedAt = GameActions.Player?.Position ?? default;
        walkedMoved = now;
        NoteGuardsOnTheWay(path);
        if (safeWhat == HoardWalk) hoardPath = path;
        Navmesh.Follow(path);
    }

    /// <summary>
    /// The walk under way has stood still for over a second: something solid the navmesh doesn't have. The place is kept
    /// for the floor and the walk planned again round it, instead of the same path again and again.
    /// </summary>
    private void WatchWalk(DateTime now)
    {
        if (walked == null) return;
        var player = GameActions.Player;
        if (player == null || GameActions.InCombat || dodgeHeld || lookingAway || !Navmesh.Following)
        {
            walked = null;
            return;
        }
        if (GameActions.FlatDistance(player.Position, walkedAt) > 0.4f || GameActions.Occupied || GameActions.Incapacitated)
        {
            walkedAt = player.Position;
            walkedMoved = now;
            return;
        }
        if (now - walkedMoved < TimeSpan.FromSeconds(1.2) || GameActions.FlatDistance(player.Position, safeGoal) < 2f) return;
        // Every stop is kept, also one close to another: it was on a different way, and forgotten the search finds that way
        // again. After a few in one place it's the stuck handling's turn.
        var known = bumpsFloor == floor && bumps.Any(b => GameActions.FlatDistance(b.At, player.Position) < 1f);
        bumpRounds = known ? bumpRounds + 1 : 0;
        RememberBump(player.Position, walked);
        walked = null;
        if (bumpRounds > 4) { bumpRounds = 0; return; }
        bumpTries = 0;
        Navmesh.Stop();
        GoRoundWalls(player.Position);
        Note($"Floor {floor}: something solid on the way to {safeWhat}, looking for a way round it.");
    }

    private StepSearch? roundWalls;

    /// <summary>The search under way is for a way between traps, since then. Null for one round walls.</summary>
    private DateTime? roundTrapsSince;

    private void GoRoundWalls(Vector3 from, bool roundTraps = false)
    {
        roundTrapsSince = roundTraps ? DateTime.UtcNow : null;
        var reach = roundTraps && MaybeTraps && bestPath != null ? TrapRule.LongestRound(Length(from, bestPath)) : 60f + 2f * GameActions.FlatDistance(from, safeGoal);
        var goal = safeGoal;
        var shut = roundTraps ? TrapSpots().Where(t => GameActions.FlatDistance(t, goal) >= 2.5f).ToList() : null;
        roundWalls = new(from, reach, StepsFrom(from, reach, shut), spot => GameActions.FlatDistance(spot, goal) < 2.5f, goal);
    }

    /// <summary>The spots are where a trap may be, not where a Sight has shown one.</summary>
    private bool MaybeTraps => !pomanderTookEffect.Contains(Pomander.Sight);

    private static float Length(Vector3 from, IReadOnlyList<Vector3> path)
    {
        var length = 0f;
        foreach (var next in path)
        {
            length += GameActions.FlatDistance(from, next);
            from = next;
        }
        return length;
    }

    /// <summary>Goes on looking for the way round; the navmesh's circles are next when there's none.</summary>
    private void SearchRoundWalls(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.InCombat) { roundWalls = null; return; }
        var started = Stopwatch.GetTimestamp();
        // Between traps, no longer than a few seconds: we stand still meanwhile.
        var late = roundTrapsSince is { } since && now - since > TimeSpan.FromSeconds(MaybeTraps ? 3 : 6);
        if (!roundWalls!.Run(() => Stopwatch.GetElapsedTime(started).TotalMilliseconds > 3) && !late) return;
        var (path, looked) = (roundWalls.Path, roundWalls.Looked);
        roundWalls = null;
        Plugin.Log.Debug("Floor {Floor}: way round the {Of} to {What}: {Path} ({Cells} cells)", floor, roundTrapsSince == null ? "walls" : MaybeTraps ? "possible traps" : "traps shown", safeWhat,
            path == null ? "none" : string.Join(" > ", path.Select(p => $"{p.X:F1}, {p.Z:F1}")), looked);
        if (path != null && roundTrapsSince != null && MaybeTraps && bestPath != null
            && !TrapRule.RoundIsBetter(AggroOnPath(player.Position, path, safeGoal).Count, AggroOnPath(player.Position, bestPath, safeGoal).Count))
        {
            Plugin.Log.Debug("Floor {Floor}: that way round wakes more, not taking it", floor);
            path = null;
        }
        if (path == null && roundTrapsSince != null)
        {
            NoCleanWay(now);
            return;
        }
        if (path == null)
        {
            bumpTries = 1;
            safeSince = now;
            safeRooms = [];
            safeTask = PlanWay(player.Position);
            return;
        }
        if (Walls.StepCost(path[^1], safeGoal) != null) path.Add(safeGoal);
        WalkPath(path, now);
    }

    private DodgeSpot.Bump? BumpOnPath(Vector3 from, List<Vector3> path)
    {
        if (bumpsFloor != floor) return null;
        foreach (var b in bumps)
        {
            var at = from;
            foreach (var next in path)
            {
                if (DodgeSpot.IntoBump(at, next, [b])) return b;
                at = next;
            }
        }
        return null;
    }
}
