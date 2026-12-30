using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Stuck going after a target: VBM walks straight at it, and a mob up on a ledge or behind a
/// corner leaves us running into the wall for minutes, hitting nothing.
/// When the character hasn't moved for 6s (5s out of combat) with its target out of reach,
/// vnavmesh walks the real route up to it, with VBM held for that moment.
/// </summary>
public sealed unsafe partial class Runner
{
    private Vector3 combatWatchPos;
    private DateTime combatWatchSince = DateTime.MinValue;
    private DateTime combatWalkUntil = DateTime.MinValue;
    private DateTime combatWalkStarted = DateTime.MinValue;
    private int combatWalks;

    /// <summary>Walking round to the monster of this fight, not away to another one.</summary>
    private bool WalkingToFight => combatWalkUntil != DateTime.MinValue && !escapeWalk;
    private readonly UnseenRule unseen = new();
    /// <summary>The monster we're walking to only to see it: 0 on any other walk.</summary>
    private ulong walkToSee;
    private DateTime lastFarTargetNote = DateTime.MinValue;
    private ulong rangedPullTarget;
    private int rangedPulls;
    private DateTime rangedHoldSince = DateTime.MinValue;
    private const bool RangedPullsEnabled = false;

    /// <summary>Asleep this near the target, one wakes as we walk up to it.</summary>
    private const float SleepersNext = 12f;

    private void EndRangedHold()
    {
        if (rangedHoldSince == DateTime.MinValue) return;
        rangedHoldSince = DateTime.MinValue;
        Halt("ranged pull", false);
    }

    // Fight without progress: the target's HP hasn't moved for a long while.
    private ulong progressTarget;
    private uint progressHp;
    private DateTime progressSince = DateTime.MinValue;
    private int disengages;

    private Vector3 areaAnchor;
    private DateTime areaSince = DateTime.MinValue;
    private DateTime areaWalkAt = DateTime.MinValue;
    private DateTime areaLastCheck = DateTime.MinValue;

    /// <summary>
    /// Back-offs make the character shuffle a few yards, which resets the watchdog every time:
    /// floor 28 spent 3+ minutes like that. Out of combat, 45s within 6 y of the same spot means
    /// stuck, whatever the back-offs say: vnavmesh walks to the Cairn or a coffer (or a point 8 y off).
    /// </summary>
    private bool AreaStuck(DateTime now, Vector3 pos)
    {
        // Not called during a fight (the explore tick returns earlier), so the clock would keep running from where
        // a pack fight began and a long fight would count as being stuck. Any gap in the checks starts it again.
        var gap = now - areaLastCheck > TimeSpan.FromSeconds(2);
        areaLastCheck = now;
        if (gap) areaSince = DateTime.MinValue;
        if (GameActions.InCombat || holdingForRecovery || pinnedOnCairn || Snap.IsBossFloor)
        {
            areaSince = DateTime.MinValue;
            return false;
        }
        // 10 y, not 6: going back and forth through a doorway (5-9 y each way) is still the same spot.
        if (areaSince == DateTime.MinValue || Vector3.Distance(pos, areaAnchor) > 10f)
        {
            areaAnchor = pos;
            areaSince = now;
            return false;
        }
        // 20s, not 45: waiting longer only stands around.
        if (now - areaSince < TimeSpan.FromSeconds(20) || now - areaWalkAt < TimeSpan.FromSeconds(12)) return false;
        if (SafeNavBusy || now < selfWalkBlockedUntil) return false;

        areaWalkAt = now;
        EndBackOff();
        backOffsInARow = 0;
        LeaveCoffersAround(pos);
        // The same spot again (VBM steering for a monster it can't path to, walking off and back for minutes): walk
        // to another monster ourselves.
        var again = now - lastStuckAt < TimeSpan.FromSeconds(90) && Vector3.Distance(pos, lastStuckAnchor) < 12f;
        stuckRepeats = again ? stuckRepeats + 1 : 0;
        lastStuckAt = now;
        lastStuckAnchor = pos;
        // With no possible trap around, only VBM's own choice holds us there, and it takes it again after a step aside.
        var held = !TrapSpots().Any(s => GameActions.FlatDistance(s, pos) < 6f);
        if (((stuckRepeats >= 1 || held) && WalkToAnotherMonster(now, pos))
            || ((stuckRepeats >= 1 || held || !AnyMonsterNear(pos)) && WalkToAnotherRoom(now, pos)))
        {
            areaSince = now;
            areaAnchor = pos;
            return true;
        }
        var goal = PickNudgeTarget(pos);
        if (goal is not { } g) return false;
        Halt("combat-walk", true);
        combatWalkUntil = now + TimeSpan.FromSeconds(8);
        combatWalkStarted = now;
        if (SafeMoveTo(g, StuckWalk, now))
            Note($"Floor {floor}: stuck around the same spot for {(now - areaSince).TotalSeconds:F0}s, walking off with {Navmesh.Name}.");
        areaSince = now;
        areaAnchor = pos;
        return true;
    }

    private const string StuckWalk = "away from where we're stuck";

    /// <summary>
    /// Every way out of where we're stuck passes possible traps. VBM is what got stuck there: handing back to it, its circles
    /// still up, only starts the same steps back over.
    /// </summary>
    private bool OutPastTraps(DateTime now)
    {
        if (safeWhat != StuckWalk || pomanderTookEffect.Contains(Pomander.Sight)) return false;
        if (TryUnblockTraps(now))
        {
            selfWalkBlockedUntil = now + TimeSpan.FromSeconds(12);
            return true;
        }
        if (GameActions.HpRatio < 0.9f || bestPath is not { Count: > 0 }) return false;
        Note($"Floor {floor}: still stuck here, taking the path past the fewest possible traps ({bestHits}).");
        WalkBest();
        return true;
    }

    /// <summary>
    /// Often it's VBM going for a coffer it can't reach: VBM opens no more on this floor, we only those away from here. With none in
    /// sight that isn't it, and the floor's coffers stay wanted.
    /// </summary>
    private void LeaveCoffersAround(Vector3 pos)
    {
        if (!Plugin.ObjectTable.Any(o => IsCoffer(o) && o.IsTargetable && Vector3.Distance(o.Position, pos) < SilverRule.Reach)) return;
        coffersGivenUp.Add(pos);
        if (Plan is not { OpenChests: true }) return;
        Plan = Plan with { OpenChests = false };
        chestsOffStuck = true;
        ApplyPlan();
        Note($"Floor {floor}: stuck near the same spot, leaving the coffers around here alone.");
    }

    private DateTime emptyRoomAt = DateTime.MinValue;

    /// <summary>
    /// Standing still with no monster in sight and the passage closed: no wall and no trap is in the way, VBM has nothing to
    /// go for. On to another room at once, before any step back or pomander.
    /// </summary>
    private bool LeaveEmptyRoom(DateTime now, Vector3 pos)
    {
        if (GameActions.InCombat || holdingForRecovery || pinnedOnCairn || Snap.IsBossFloor || Snap.PassageActive || SafeNavBusy
            || now < selfWalkBlockedUntil || now - emptyRoomAt < TimeSpan.FromSeconds(12) || AnyMonsterNear(pos)) return false;
        emptyRoomAt = now;
        EndBackOff();
        if (!WalkToAnotherRoom(now, pos)) return false;
        backOffsInARow = 0;
        LeaveCoffersAround(pos);
        areaWalkAt = areaSince = now;
        areaAnchor = pos;
        return true;
    }

    /// <summary>
    /// Standing still in the opening between two rooms: on into the one we were coming to, before any step back, which only
    /// ends in the same opening.
    /// </summary>
    private bool ThroughDoorway(DateTime now, Vector3 pos)
    {
        if (GameActions.InCombat || holdingForRecovery || pinnedOnCairn || Snap.IsBossFloor || SafeNavBusy || backingOff
            || now < selfWalkBlockedUntil) return false;
        if (mapRecorder.Doorway.Onward(new Vector2(pos.X, pos.Z)) is not { } room || mapRecorder.Middle(room) is not { } middle) return false;
        var way = new Vector3(middle.X - pos.X, 0, middle.Y - pos.Z);
        if (way.Length() < 3f) return false;
        var inside = pos + Vector3.Normalize(way) * Math.Min(DoorwayRule.Inside, way.Length());
        var exit = Snap.PassageActive ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false)?.Position ?? PredictedCairn(pos) : null;
        var toExit = !DoorwayRule.TowardExit(new Vector2(pos.X, pos.Z), middle, exit is { } e ? new Vector2(e.X, e.Z) : null);
        if (Navmesh.Near(toExit ? exit!.Value : inside, 6f) is not { } goal) return false;
        Halt("combat-walk", true);
        combatWalkUntil = now + TimeSpan.FromSeconds(8);
        combatWalkStarted = now;
        escapeWalk = true;
        if (!SafeMoveTo(toExit ? goal : OffTraps(goal), toExit ? PassageWalk : "through the doorway", now, optional: true, fewTrapsOk: toExit))
        {
            combatWalkUntil = DateTime.MinValue;
            escapeWalk = false;
            Halt("combat-walk", false);
            return false;
        }
        Note(toExit ? $"Floor {floor}: standing still in the doorway to room {room} with the {Dungeon.Current.PassageName} open the other way, walking there."
            : $"Floor {floor}: standing still in the doorway to room {room}, walking on into it.");
        return true;
    }

    private Vector3 lastStuckAnchor;
    private DateTime lastStuckAt = DateTime.MinValue;
    private int stuckRepeats;
    private int stuckSkipFloor;
    private readonly System.Collections.Generic.HashSet<ulong> stuckSkip = [];

    /// <summary>
    /// Stuck at the same spot twice: VBM's monster (the closest one, as far as we can tell) is out of its reach. That one
    /// is skipped from now on and the next closest that is safe to wake gets walked to on the real route, with VBM held
    /// until something wakes. With the Cairn open, the Cairn instead.
    /// </summary>
    private bool WalkToAnotherMonster(DateTime now, Vector3 pos)
    {
        if (stuckSkipFloor != floor) { stuckSkipFloor = floor; stuckSkip.Clear(); }
        Vector3 goal;
        string what;
        var cairn = Snap.PassageActive ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) : null;
        if (cairn != null)
        {
            goal = cairn.Position;
            what = $"the {Dungeon.Current.PassageName}";
        }
        else
        {
            var all = Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable
                            && Vector3.Distance(n.Position, pos) < 80f && !stuckSkip.Contains(n.GameObjectId))
                .OrderBy(n => Vector3.Distance(n.Position, pos))
                .ToList();
            if (all.Count == 0) return false;
            stuckSkip.Add(all[0].GameObjectId);
            // The form for kills has nothing to fear from the ones that hit hard.
            var next = all.Skip(1).FirstOrDefault(n => !(InKillForm ? NeverWake(n) : Feared(n))
                                                       && !IsMimic(n)
                                                       && !IsWraith(n));
            if (next == null) return false;
            goal = next.Position;
            what = $"{next.En()} ({Vector3.Distance(next.Position, pos):F0} y; {all[0].En()} looks out of reach)";
        }
        Halt("combat-walk", true);
        combatWalkUntil = now + TimeSpan.FromSeconds(25);
        combatWalkStarted = now;
        escapeWalk = true;
        // To the exit, past a possible trap or two: refused, we stood there until the ordinary walk took the same way.
        if (!SafeMoveTo(goal, what, now, optional: true, fewTrapsOk: cairn != null, nothingElse: stuckRepeats >= 2))
        {
            combatWalkUntil = DateTime.MinValue;
            escapeWalk = false;
            Halt("combat-walk", false);
            return false;
        }
        Note($"Floor {floor}: stuck at the same spot{(stuckRepeats > 0 ? " again" : "")}, walking to {what} myself.");
        return true;
    }

    private bool escapeWalk;
    /// <summary>The walk under way goes to another room for something to fight.</summary>
    private bool roomWalk;
    private readonly System.Collections.Generic.HashSet<ulong> roomPrey = [];
    private int roomsTriedFloor;
    private readonly System.Collections.Generic.HashSet<int> roomsTried = [];

    private static bool AnyMonsterNear(Vector3 pos)
        => Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable
                                                           && Vector3.Distance(n.Position, pos) < 80f);

    /// <summary>
    /// The passage still closed and nothing left to kill around here: the monsters that open it are in a room out of
    /// sight. A different one each time, until something wakes on the way.
    /// </summary>
    private bool WalkToAnotherRoom(DateTime now, Vector3 pos)
    {
        if ((Snap.PassageActive && !mapRecorder.RoomHidden) || mapRecorder.Room is not (>= 0 and < 25 and var mine)) return false;
        if (roomsTriedFloor != floor) { roomsTriedFloor = floor; roomsTried.Clear(); roomPrey.Clear(); }
        if (CairnGrid.NextRoom(mapRecorder.Rooms, mine, roomsTried) is not { } room)
        {
            roomsTried.Clear();
            return false;
        }
        roomsTried.Add(room);
        if (mapRecorder.Middle(room) is not { } middle || Navmesh.Near(new Vector3(middle.X, pos.Y, middle.Y), 25f) is not { } goal) return false;
        Halt("combat-walk", true);
        combatWalkUntil = now + TimeSpan.FromSeconds(40);
        combatWalkStarted = now;
        escapeWalk = true;
        if (!SafeMoveTo(OffTraps(goal), $"room {room}", now, nothingElse: true))
        {
            combatWalkUntil = DateTime.MinValue;
            escapeWalk = false;
            Halt("combat-walk", false);
            return false;
        }
        roomWalk = !Snap.PassageActive;
        // The ones in sight already are what we're leaving.
        foreach (var seen in Prey(pos).ToList()) roomPrey.Add(seen.GameObjectId);
        Note($"Floor {floor}: nothing left to fight here and the {Dungeon.Current.PassageName} {(Snap.PassageActive ? "not in sight" : "still closed")}, on to room {room}, {CairnGrid.Describe(room, mine)}.");
        return true;
    }

    /// <summary>One to fight in sight on the way to another room: from here on it's the usual pull, one at a time when it has company.</summary>
    private bool RoomHasPrey(Vector3 pos)
    {
        if (!roomWalk || Snap.PassageActive || InKillForm) return false;
        if (Prey(pos).FirstOrDefault() is not { } prey) return false;
        // Once for each: one that nobody goes for would stop every walk past it.
        roomPrey.Add(prey.GameObjectId);
        Plugin.Log.Info("Floor {Floor}: {Name} in sight {Distance:F0} y away on the way to that room, stopping here to choose the pull.", floor,
            prey.En(), Vector3.Distance(prey.Position, pos));
        return true;
    }

    private System.Collections.Generic.IEnumerable<IBattleNpc> Prey(Vector3 pos)
        => Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable
            && Vector3.Distance(n.Position, pos) is var d && d < RoomWalkRule.StopAt && !NeverWake(n)
            && !stuckSkip.Contains(n.GameObjectId) && !roomPrey.Contains(n.GameObjectId) && RoomWalkRule.Found(d, !Walls.SightBlocked(pos, n.Position), mapRecorder.RoomHidden, Feared(n)));

    private void ResetCombatStuck()
    {
        roomWalk = false;
        areaSince = DateTime.MinValue;
        if (combatWalkUntil != DateTime.MinValue) Halt("combat-walk", false);
        escapeWalk = false;
        combatWatchSince = DateTime.MinValue;
        combatWalkUntil = DateTime.MinValue;
        combatWalks = 0;
        progressSince = DateTime.MinValue;
        progressTarget = 0;
        disengages = 0;
        walkToSee = 0;
        unseen.Seen();
    }

    private static bool MeleeReach => GameActions.Role is "Tank" or "Melee";

    private static float ReachOf(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, IBattleNpc target)
        => target.HitboxRadius + player.HitboxRadius + (MeleeReach ? 3f : 24f);

    private bool InSight(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, IBattleNpc target)
        => !OutOfSight(target) && Vector3.Distance(player.Position, target.Position) <= ReachOf(player, target);

    private readonly HiddenRule hidden = new();

    /// <summary>The game says so when asked, or said so a moment ago when an attack was tried from here.</summary>
    private bool OutOfSight(IBattleNpc target)
        => GameActions.HidesFromPull(target) || (GameActions.Player is { } me && hidden.From(target.GameObjectId, new(me.Position.X, me.Position.Z), DateTime.UtcNow));

    /// <summary>
    /// In reach of the target and out of its sight, a corner between us: it hits and we can't. Round to it, until the game
    /// says we see it. A ranged job doesn't when others sleep next to it.
    /// </summary>
    private bool WalkIntoSight(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (GameActions.Incapacitated || player.IsCasting || SafeNavBusy || Plugin.TargetManager.Target is not IBattleNpc target || target.IsDead
            || !GameActions.IsEnemy(target) || !InFight(target) || KeptAtRange(target)
            || Vector3.Distance(player.Position, target.Position) > ReachOf(player, target) + 0.5f || !OutOfSight(target))
        {
            unseen.Seen();
            return false;
        }
        if (!unseen.Due(target.GameObjectId, new(player.Position.X, player.Position.Z), MeleeReach, now)) return false;
        return WalkToSee(target, player, now);
    }

    /// <summary>Round what hides it from us, until the game says we see it.</summary>
    private bool WalkToSee(IBattleNpc target, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, DateTime now)
    {
        if (!MeleeReach && SleepersAround(target.Position, SleepersNext).Any(n => n.GameObjectId != target.GameObjectId)) return false;
        if (TrapsMatter)
        {
            if (!SafeMoveTo(target.Position, target.En(), now, optional: true, fewTrapsOk: true)) return false;
        }
        else Navmesh.MoveTo(target.Position);
        Halt("combat-walk", true);
        combatWalkUntil = now + TimeSpan.FromSeconds(6);
        combatWalkStarted = now;
        watchSince = DateTime.MinValue;
        walkToSee = target.GameObjectId;
        Note($"Floor {floor}: {target.En()} is {Vector3.Distance(player.Position, target.Position):F0} y away and out of sight, walking round to it.");
        return true;
    }

    /// <summary>Counted as already waited once the area has landed: two seconds are left for VBM to walk back in.</summary>
    private static readonly TimeSpan AfterStandingOff = TimeSpan.FromSeconds(4);

    /// <summary>
    /// VBM leaves an area at the start of its cast. One slowed by Lethargy goes on for up to 13 s, and our own dodge, which
    /// keeps the way round from starting, only begins near its end.
    /// </summary>
    private bool StandingOff(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (Snap.IsBossFloor || Plugin.TargetManager.Target is not IBattleNpc target || target.IsDead) return false;
        var away = player.Position - target.Position;
        away.Y = 0;
        if (away.Length() < 0.5f) return false;
        var nextToIt = target.Position + Vector3.Normalize(away) * (target.HitboxRadius + 2.5f);
        return SlowCastRule.StandingOff(Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && !KnownMild(n))
            .Select(n => AreaOf(n) ?? (BlastRadius(n, 0f) is > 0f and var blast ? new DodgeSpot.Zone(n.Position, blast, StayIn: false) : null))
            .OfType<DodgeSpot.Zone>(), player.Position, nextToIt);
    }

    /// <summary>Each explore tick, in or out of combat. True while walking the way round.</summary>
    private bool UpdateCombatStuck(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || lookingAway || (GameActions.InCombat && GameActions.Misdirected)) { EndRangedHold(); combatWatchSince = DateTime.MinValue; return false; }
        // Never leave VBM quiet: the pull takes half a second, anything longer means it went elsewhere.
        if (rangedHoldSince != DateTime.MinValue && now - rangedHoldSince > TimeSpan.FromSeconds(2)) EndRangedHold();
        var inCombat = GameActions.InCombat;

        // Standing clear of a cast isn't being stuck, and the way round leads back into it: no walk starts, and one under
        // way gives the fight back to VBM with the movement still the dodge's.
        if (dodgeHeld)
        {
            unseen.Seen();
            if (combatWalkUntil != DateTime.MinValue)
            {
                combatWalkUntil = DateTime.MinValue;
                escapeWalk = false;
                roomWalk = false;
                walkToSee = 0;
                safeTask = null;
                roundWalls = null;
                Halt("combat-walk", false);
                Vbm.Set("AIConfig", "ForbidMovement", "true");
            }
            combatWatchSince = now;
            combatWatchPos = player.Position;
            return false;
        }

        // Walking the route to the target: give it a few seconds, then VBM again.
        if (combatWalkUntil != DateTime.MinValue)
        {
            // Walking to another monster: once something is on us, the fight is VBM's.
            if (escapeWalk && (inCombat || FormPreyInReach(player))) combatWalkUntil = now;
            if (now < combatWalkUntil && RoomHasPrey(player.Position)) combatWalkUntil = now;
            if (walkToSee != 0 && (Plugin.ObjectTable.SearchById(walkToSee) is not IBattleNpc { IsDead: false } hidden || InSight(player, hidden))) combatWalkUntil = now;
            if (now < combatWalkUntil && (Navmesh.Busy || SafeNavBusy || roundWalls != null || now - combatWalkStarted < TimeSpan.FromSeconds(2)))
            {
                watchSince = DateTime.MinValue;
                return true;
            }
            combatWalkUntil = DateTime.MinValue;
            escapeWalk = false;
            roomWalk = false;
            walkToSee = 0;
            formPrey = 0;
            if (Navmesh.Busy) Navmesh.Stop();
            Halt("combat-walk", false);
            combatWatchSince = now;
            combatWatchPos = player.Position;
            return false;
        }

        // Backing off on purpose (Runner.Dodge): waiting for the monster to come isn't being stuck, and walking back
        // would put us next to the sleepers again.
        if (dragHeld)
        {
            combatWatchSince = now;
            combatWatchPos = player.Position;
            return false;
        }

        if (inCombat && StandingOff(player))
        {
            Explain("Waiting outside an attack's area: back to the monster once it has gone off.");
            unseen.Seen();
            combatWatchSince = now - AfterStandingOff;
            combatWatchPos = player.Position;
            return false;
        }

        if (inCombat && WalkIntoSight(now, player)) return true;
        if (inCombat && NoProgress(now, player)) return true;
        if (FormWalk(now, player)) return true;

        if (combatWatchSince == DateTime.MinValue || Vector3.Distance(player.Position, combatWatchPos) > 1.5f)
        {
            combatWatchSince = now;
            combatWatchPos = player.Position;
            return false;
        }
        // Standing still with a target in reach is just fighting, and with none there's nowhere to be stuck from: none of
        // that time counts, or the next target far off would look stuck the moment this one dies.
        var melee = GameActions.Role is "Tank" or "Melee";
        if (Plugin.TargetManager.Target is not IBattleNpc target || (inCombat && KeptAtRange(target)) || target.IsDead || !GameActions.IsEnemy(target)
            || Vector3.Distance(player.Position, target.Position)
               <= target.HitboxRadius + player.HitboxRadius + (!inCombat ? 6f : melee ? 3.5f : 24f))
        {
            combatWatchSince = now;
            return false;
        }
        if (now - combatWatchSince < TimeSpan.FromSeconds(inCombat ? 6 : 5) || combatWalks >= 6) return false;
        // Out of combat the passage walk and the Cairn have their own helpers.
        if (!inCombat && (Snap.PassageActive || SafeNavBusy || Navmesh.Busy || backingOff || holdingForRecovery)) return false;

        // In a fight, never walk over to one still asleep (VBM may pick a sleeper far off and the walk ends in its
        // group with the current fight still on us): the ones awake first.
        if (inCombat && !InFight(target))
        {
            var awake = Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsTargetable && InFight(n))
                .OrderBy(n => Vector3.Distance(n.Position, player.Position))
                .FirstOrDefault();
            if (awake != null)
            {
                Plugin.TargetManager.Target = awake;
                Plugin.Log.Debug("Floor {Floor}: target {Old} is asleep, on {New} instead", floor, target.En(), awake.En());
                combatWatchSince = now;
                combatWatchPos = player.Position;
                return false;
            }
        }
        var dist = Vector3.Distance(player.Position, target.Position);

        // Out of a fight, never on foot into a group we meant to pull one out of: VBM shoots at it from here, or another
        // one is found.
        if (!inCombat && !TankPacks && !InKillForm && !InFight(target)
            && SleepersAround(target.Position, SleepersNext).Where(n => n.GameObjectId != target.GameObjectId).ToList() is { Count: > 0 } company && WorthLuring(company))
        {
            if (now - lastFarTargetNote > TimeSpan.FromSeconds(20))
            {
                lastFarTargetNote = now;
                Note($"Floor {floor}: {target.En()} has {company.Count} more asleep next to it, not walking into them.");
            }
            combatWatchSince = now;
            combatWatchPos = player.Position;
            return false;
        }

        // In a fight: one awake close by first, and never a walk up to a far one with sleepers around it (it's awake,
        // it comes to us; the walk would wake its group too).
        if (inCombat && dist > 15f)
        {
            var enemies = Plugin.ObjectTable.OfType<IBattleNpc>().Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0).ToList();
            var closer = enemies.Where(n => n.GameObjectId != target.GameObjectId && n.IsTargetable && InFight(n)
                                            && Vector3.Distance(n.Position, player.Position) < dist - 8f)
                .OrderBy(n => Vector3.Distance(n.Position, player.Position)).FirstOrDefault();
            if (closer != null)
            {
                Plugin.TargetManager.Target = closer;
                Plugin.Log.Debug("Floor {Floor}: target {Old} is {Dist:F0} y off, on {New} instead (closer, in the fight)",
                    floor, target.En(), dist, closer.En());
                combatWatchSince = now;
                combatWatchPos = player.Position;
                return false;
            }
            var sleepers = enemies.Count(n => n.GameObjectId != target.GameObjectId && !InFight(n)
                                              && (n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) == 0
                                              && Vector3.Distance(n.Position, target.Position) < 15f);
            if (sleepers > 0)
            {
                if (now - lastFarTargetNote > TimeSpan.FromSeconds(20))
                {
                    lastFarTargetNote = now;
                    Note($"Floor {floor}: {target.En()} is {dist:F0} y off with {sleepers} asleep around it: waiting for it to come, not walking into them.");
                }
                combatWatchSince = now;
                combatWatchPos = player.Position;
                return false;
            }
        }

        // A target past a field of known traps: VBM won't cross them and there may be no trap-free way round.
        // Players pull with the ranged attack and let the monster come over the traps. Twice per target, then the walk.
        // The game turns the attack down while VBM's AI is on (its action hook keeps anything but its own rotation
        // out), so VBM goes quiet for half a second first.
        // OFF: on DRG the game answered 582 "Not yet ready" to every call, at any range, with VBM paused and the
        // action unlocked. Kept for when the cause is known; the walk round does the job meanwhile.
        if (RangedPullsEnabled && melee && GameActions.CanRangedPull(target) && (target.GameObjectId != rangedPullTarget || rangedPulls < 2))
        {
            if (target.GameObjectId != rangedPullTarget) { rangedPullTarget = target.GameObjectId; rangedPulls = 0; }
            if (rangedHoldSince == DateTime.MinValue)
            {
                rangedHoldSince = now;
                Halt("ranged pull", true);
                return true;
            }
            if (now - rangedHoldSince < TimeSpan.FromSeconds(0.5)) return true;
            var pulled = GameActions.RangedPull(target, out var pullStatus);
            EndRangedHold();
            rangedPulls++; // a refused one counts too: twice, then the walk
            if (!pulled)
                Plugin.Log.Debug("Floor {Floor}: ranged pull on {Name} at {Dist:F0} y refused, status {Status} (job {Job}, role {Role})",
                    floor, target.En(), dist, pullStatus, GameActions.JobAbbreviation, GameActions.Role);
            if (pulled)
            {
                combatWatchSince = now;
                combatWatchPos = player.Position;
                watchSince = DateTime.MinValue;
                Note($"Floor {floor}: {target.En()} is {dist:F0} y away, pulling it with a ranged attack instead of walking over the traps.");
                return true;
            }
        }

        // Floors 6/12/14/15 (attempts 13-14): VBM stops at its possible-trap circles short of a mob, the
        // walks round fail, and ~50s later the stuck-spot helper pops a Sight, after which VBM walks
        // straight there (the circles go once the real traps show). Two failed walks are enough to know.
        if (combatWalks >= 2 && TrapsMatter && !usedThisFloor.Contains(Pomander.Sight) && !usedThisFloor.Contains(Pomander.Safety)
            // Before the wall only from a stack of two: the last Sight is for 81-99.
            && Snap.Count(Pomander.Sight) >= (floor >= 81 ? 1 : 2) && UsePomanderTracked(Pomander.Sight, now))
        {
            combatWalks++;
            combatWatchSince = now;
            combatWatchPos = player.Position;
            Note($"Floor {floor}: {target.En()} is past the possible-trap circles, using a {Palace.Name(Pomander.Sight)} so VBM can see the real ones.");
            return true;
        }

        // Never a blind walk while traps can be anywhere (a straight line can end on a landmine): around the trap
        // spots or not at all.
        combatWalks++;
        if (TrapsMatter)
        {
            // Above the deep floors a possible trap or two costs less than waiting for a second try at the same map.
            // With Sight up the spots are real traps: the second try only.
            var atOnce = floor < Dungeon.Current.DeepFloor && !pomanderTookEffect.Contains(Pomander.Sight);
            if (!SafeMoveTo(target.Position, target.En(), now, optional: true, fewTrapsOk: combatWalks >= 2 || atOnce)) return false;
            combatWalkUntil = now + TimeSpan.FromSeconds(6);
            combatWalkStarted = now;
            Halt("combat-walk", true);
        }
        else
        {
            combatWalkUntil = now + TimeSpan.FromSeconds(5);
            combatWalkStarted = now;
            Halt("combat-walk", true);
            Navmesh.MoveTo(target.Position);
        }
        watchSince = DateTime.MinValue;
        Note($"Floor {floor}: stuck {dist:F0} y from {target.En()}{(inCombat ? " in a fight" : string.Empty)}, walking the way round ({combatWalks}).");
        return true;
    }

    /// <summary>
    /// A target on the other side of a wall can be close enough never to count as out of reach while we can't hit
    /// it, for minutes, potions going down. If the target's HP hasn't dropped in 45s, walk off (VBM held) to the Cairn or
    /// somewhere else so it leashes, and let VBM pick a fight it can actually have.
    /// </summary>
    private bool NoProgress(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (Plugin.TargetManager.Target is not IBattleNpc target || target.IsDead || !GameActions.IsEnemy(target))
        {
            progressSince = DateTime.MinValue;
            return false;
        }
        if (progressSince == DateTime.MinValue || target.GameObjectId != progressTarget || target.CurrentHp < progressHp)
        {
            progressTarget = target.GameObjectId;
            progressHp = target.CurrentHp;
            progressSince = now;
            return false;
        }
        if (now - progressSince < TimeSpan.FromSeconds(45) || disengages >= 8 || SafeNavBusy) return false;

        disengages++;
        progressSince = now;
        // Seen once: many minutes in one spot with no weaponskill at all, every walk-off planned and nothing moving.
        // Cause unknown: write down everything that could explain it.
        Plugin.Log.Info("Floor {Floor}: no progress on {Name}: {Dist:F1} y (hitbox {Hb:F1}, height {Dy:F1}), our statuses [{Statuses}], " +
                        "VBM ai {Ai} preset {Preset}, navmesh busy {Busy}, halted {Halted}, dodge {Dodge}, gaze {Gaze}",
            floor, target.En(), Vector3.Distance(target.Position, player.Position), target.HitboxRadius,
            target.Position.Y - player.Position.Y,
            string.Join(", ", player.StatusList.Where(st => st.StatusId != 0).Select(st => $"{st.GameData.Value.Name.ExtractText()}#{st.StatusId}")),
            Vbm.AiEnabled, Vbm.ActivePreset ?? "?", Navmesh.Busy, Halted, dodgeHeld, lookingAway);

        // A monster standing among possible-trap circles: VBM won't step into them, stays out of melee range and
        // never swings, and walking off doesn't shake it. Every other try, switch the circles off for a few seconds
        // so VBM can close in and land hits.
        var tp = new Vector2(target.Position.X, target.Position.Z);
        if (TrapsMatter && disengages % 2 == 1 && TrapSpots().Any(sp => Vector2.Distance(new Vector2(sp.X, sp.Z), tp) < 6f))
        {
            trapHintsOffUntil = now + TimeSpan.FromSeconds(10);
            boxedInAt = null;
            UpdateTrapAvoidance(now);
            Note($"Floor {floor}: {target.En()}'s HP hasn't moved in 45s and it stands among trap circles: ignoring them for 10s to get to it ({disengages}).");
            return false;
        }

        var goal = PickNudgeTarget(player.Position) ?? player.Position;
        Halt("combat-walk", true);
        combatWalkUntil = now + TimeSpan.FromSeconds(12);
        combatWalkStarted = now;
        var started = TrapsMatter ? SafeMoveTo(goal, "away from a fight going nowhere", now, optional: true) : Navmesh.MoveTo(goal) || true;
        Note($"Floor {floor}: {target.En()}'s HP hasn't moved in 45s, walking off so it gives up ({disengages}){(started ? string.Empty : ", no clean way")}.");
        if (!started)
        {
            combatWalkUntil = DateTime.MinValue;
            Halt("combat-walk", false);
            return false;
        }
        return true;
    }
}
