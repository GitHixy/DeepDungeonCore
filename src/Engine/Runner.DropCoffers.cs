using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Coffers monsters drop (more of them under Fortune), with no monster around, are always opened (a calculated risk);
/// the floor's own coffers are left to VBM until the way out is open: from then on VBM walks past them, and the ones a
/// short detour from the way there are opened too (<see cref="CofferDetour"/>). VBM opens them most of the time; when one sits within
/// reach and VBM isn't getting any closer to it, we walk over and open it ourselves. Not transformed (it can't be
/// opened), not in a fight, not with a monster asleep around it or along the way, not when the set is short of time,
/// one try per coffer. Above floor 180 only the ones close by. Silver ones off the way too on the floors the dungeon says
/// (<see cref="SilverRule"/>), and gold ones farther off with plenty of time, or while a Steel is missing for the boss.
/// </summary>
public sealed partial class Runner
{
    private const float DropReach = 30f;
    private const float DropReachHigh = 15f;
    private readonly Dictionary<ulong, DateTime> dropSeen = [];
    /// <summary>Per coffer: the closest we've been to it, and when that last got closer.</summary>
    private readonly Dictionary<ulong, (float Best, DateTime At)> dropCloser = [];
    private readonly HashSet<ulong> dropTried = [];
    /// <summary>Of those, the ones left for a possible trap on every way there: tried again once a Safety or a Sight has cleared that up.</summary>
    private readonly HashSet<ulong> dropTrapped = [];
    /// <summary>Where we stood when every way to a coffer passed a possible trap: tried again from somewhere else.</summary>
    private readonly Dictionary<ulong, Vector3> dropNoWayFrom = [];
    private readonly Dictionary<ulong, int> dropNoWays = [];
    private const float DropAnotherWay = 10f;
    private const int DropWays = 5;
    private readonly HashSet<ulong> cofferFirstSeen = [];
    private readonly HashSet<ulong> droppedByMobs = [];
    private readonly Dictionary<ulong, string> silverWhy = [];
    /// <summary>A silver coffer close by that only wants more HP: rest up to it.</summary>
    private bool silverWaits;
    /// <summary>Coffers and candelabras we've had in plain sight on this floor: their room is one we were in, or looked into.</summary>
    private readonly HashSet<ulong> coffersMet = [];
    private int metFloor;
    private DateTime metAt = DateTime.MinValue;
    private ulong dropGoing;
    private DateTime dropGoingSince = DateTime.MinValue;
    /// <summary>The one we're on is in another room, fetched only because there's time: see <see cref="CofferDetour.Far"/>.</summary>
    private bool dropFar;
    private DateTime dropInteractAt = DateTime.MinValue;
    /// <summary>Tries at opening the one we're on: a gold coffer with a pomander we have 3 of stays shut.</summary>
    private int dropInteracts;
    private int dropFloor;

    /// <summary>Notes the coffers in sight, in a fight too: running from a monster can end rooms away from them.</summary>
    private void NoteCoffersMet(DateTime now)
    {
        if (metFloor != floor)
        {
            metFloor = floor;
            coffersMet.Clear();
        }
        if (now - metAt < TimeSpan.FromSeconds(0.5) || GameActions.Player is not { } me) return;
        metAt = now;
        foreach (var o in Plugin.ObjectTable)
            if (IsCoffer(o) && !coffersMet.Contains(o.GameObjectId) && Vector3.Distance(o.Position, me.Position) < SilverRule.Reach
                && !Walls.WalkBlocked(me.Position, o.Position))
                coffersMet.Add(o.GameObjectId);
    }

    /// <summary>Back to a room we were in: the planned way says whom it would wake, not the straight line through other rooms.</summary>
    private bool BackByPath(IGameObject o, Vector3 from)
        => FromAfar(o) && (Vector3.Distance(o.Position, from) >= SilverRule.Reach || SleeperOnTheWay(from, o.Position));

    /// <summary>Fetched from farther than the others: seen before, or a candelabra once there's only the way out left.</summary>
    private bool FromAfar(IGameObject o) => coffersMet.Contains(o.GameObjectId) || (Snap.PassageActive && IsVotive(o));

    private bool QuietToFetch(IGameObject o, Vector3 from)
        => SleepersAround(o.Position, GuardRadius).Count == 0 && (FromAfar(o) || !SleeperOnTheWay(from, o.Position));

    /// <summary>True while walking to, or opening, a coffer VBM left behind.</summary>
    private bool OpenDroppedCoffers(DateTime now)
    {
        if (dropFloor != floor)
        {
            dropFloor = floor;
            dropSeen.Clear();
            dropCloser.Clear();
            dropTried.Clear();
            cofferFirstSeen.Clear();
            droppedByMobs.Clear();
            silverWhy.Clear();
            dropTrapped.Clear();
            dropNoWayFrom.Clear();
            dropNoWays.Clear();
            silverWaits = false;
            EndDrop();
        }
        // Late: VBM opens none any more. We take the ones right next to us or to the way out, or with time to spare on
        // the set the ones a short walk off as well.
        var hurry = CofferDetour.Hurry(DeepTitleFloor && !SteelWanted, floorOverdue || behindSchedule, setToSpare);
        var goldHurry = CofferDetour.HurryForGold(DeepTitleFloor || floorOverdue || behindSchedule, setToSpare);
        // Only what's right next to our way then, and the votives.
        var shortOfTime = behindSchedule && goldHurry;
        var lateForVotive = Dungeon.Current.VotiveObject == 0 || VotiveRule.Late(SetTime, 8 - (floor - 1) % 10);
        var player = GameActions.Player;
        if (player == null || Snap.IsBossFloor || GameActions.InCombat || GameActions.IsDead
            || GameActions.Transformed || !GameActions.Ready
            || !(floorOverdue || behindSchedule || chestsOffStuck || (Plan?.OpenChests ?? false)) || cairnCoffer != 0 || lureTarget != 0)
        {
            // Cut short (a monster jumped us on the way): not a try, it's gone back for after the fight.
            EndDrop(retry: true);
            return false;
        }

        var reach = Snap.Floor > 180 ? DropReachHigh : DropReach;
        // Only coffers a monster dropped: one that turns up close to us during a fight or in the seconds after it. The floor's own coffers are VBM's.
        foreach (var c in Plugin.ObjectTable.Where(IsCoffer))
        {
            if (!cofferFirstSeen.Add(c.GameObjectId)) continue;
            var fresh = now - floorStart > TimeSpan.FromSeconds(6)
                        && (GameActions.InCombat || (outOfCombatSince != DateTime.MinValue && now - outOfCombatSince < TimeSpan.FromSeconds(10)))
                        && Vector3.Distance(c.Position, player.Position) < 15f;
            if (fresh) droppedByMobs.Add(c.GameObjectId);
        }
        if (dropTrapped.Count > 0 && TrapsKnown)
        {
            dropTried.ExceptWith(dropTrapped);
            dropTrapped.Clear();
        }
        foreach (var (id, from) in dropNoWayFrom.ToList())
        {
            if (GameActions.FlatDistance(from, player.Position) < DropAnotherWay) continue;
            dropNoWayFrom.Remove(id);
            dropTried.Remove(id);
        }
        ForgetGuardsGone();
        silverWaits = false;
        LookAround();
        var coffers = Plugin.ObjectTable
            // The one we're on stays in whatever the clock says: chosen as one next to us, it isn't untried any more.
            .Where(o => IsCoffer(o) && !SilverUseless(o) && (!shortOfTime || o.GameObjectId == dropGoing || (IsVotive(o) && !lateForVotive) || NextToUs(o) || (o.BaseId == Dungeon.Current.GoldCoffer && OnTheWayOut(o)))
                        && !coffersGivenUp.Any(p => GameActions.FlatDistance(p, o.Position) < GivenUpAround)
                        && Vector3.Distance(o.Position, player.Position) < (o.GameObjectId == dropGoing && dropFar ? CofferDetour.FarWalk
                            : Far(o) ? CofferDetour.FarReach : Cleared(o) || FetchSilver(o) || FetchVotive(o) ? CofferDetour.Reach(FromAfar(o)) : Wanted(o) ? SilverRule.Reach : reach)
                        && (o.GameObjectId == dropGoing || Owed(o) || FetchSilver(o) || FetchVotive(o) || OnTheWayOut(o) || FreeWhileOff(o) || NextToUs(o) || Far(o) || Cleared(o)
                            || (droppedByMobs.Contains(o.GameObjectId)
                                && (!hurry || CofferDetour.Worth(GameActions.FlatDistance(player.Position, o.Position), null, null, hurry: true))))
                        && !(o.BaseId == Dungeon.Current.SilverCoffer && SilverTooRisky(player)))
            .ToList();
        foreach (var c in coffers)
        {
            dropSeen.TryAdd(c.GameObjectId, now);
            var d = Vector3.Distance(c.Position, player.Position);
            if (!dropCloser.TryGetValue(c.GameObjectId, out var b) || d < b.Best - 1f)
                dropCloser[c.GameObjectId] = (d, now);
        }

        // The one we're on: open it when there, give up after 15 s.
        if (dropGoing != 0)
        {
            var target = coffers.FirstOrDefault(o => o.GameObjectId == dropGoing);
            if (target == null)
            {
                // HP dropped on the way to a silver one: it's gone back for once they're up.
                EndDrop(retry: SilverTooRisky(player));
                return false;
            }
            if (now - dropGoingSince > TimeSpan.FromSeconds(dropFar ? 30 : target.BaseId == Dungeon.Current.SilverCoffer && HuntingSilver ? 20 : 15))
            {
                Note($"Floor {floor}: couldn't get to the coffer, leaving it.");
                Navmesh.Stop();
                EndDrop();
                return false;
            }
            var toTarget = GameActions.FlatDistance(target.Position, player.Position);
            if (VotiveRule.Lighting(IsVotive(target), player.IsCasting || GameActions.Occupied, toTarget))
            {
                safeTask = null;
                Navmesh.Stop();
                return true;
            }
            if (toTarget < 2.5f)
            {
                Navmesh.Stop();
                if (now - dropInteractAt > TimeSpan.FromSeconds(1.5) && !GameActions.Occupied)
                {
                    if (StoneSwapPending(target.GameObjectId)) return true;
                    // A gold coffer with a pomander we have 3 of: Runner.Overcap uses one of ours when that isn't a
                    // waste, then we open it again; when it would be one (Rage, Lust…) the coffer is left.
                    if (overcapLeftAt >= dropGoingSince || dropInteracts >= 2)
                    {
                        EndDrop();
                        return false;
                    }
                    if (OvercapPending) return true;
                    dropInteracts++;
                    dropInteractAt = now;
                    GameActions.Interact(target);
                }
                return true;
            }
            // A patrol got there first.
            if (dropFar && SleepersAround(target.Position, GuardRadius).Count > 0)
            {
                Note($"Floor {floor}: a monster by that coffer now, leaving it.");
                Explain("Leaving a coffer: a monster is next to it now.");
                Navmesh.Stop();
                EndDrop();
                return false;
            }
            // Only a trap-free way: a coffer isn't worth a trap (FewTrapsForCoffers aside).
            if (safeOptionalFailed)
            {
                var ways = dropNoWays[dropGoing] = dropNoWays.GetValueOrDefault(dropGoing) + 1;
                if (ways < DropWays) dropNoWayFrom[dropGoing] = player.Position;
                if (ways == 1) Note($"Floor {floor}: no {(dropFar ? "short and quiet" : "trap-free")} way to that coffer from here, looking again on the way.");
                else if (ways == DropWays)
                {
                    Note($"Floor {floor}: no {(dropFar ? "short and quiet" : "trap-free")} way to that coffer from anywhere we've been, leaving it.");
                    Explain(dropFar ? "Leaving a coffer: no short and safe way there." : "Leaving a coffer: every way there passes a possible trap.");
                }
                if (!TrapsKnown) dropTrapped.Add(dropGoing);
                EndDrop();
                return false;
            }
            if (!Navmesh.Busy && !SafeNavBusy) SafeMoveTo(target.Position, "a coffer", now, optional: true, fewTrapsOk: FewTrapsForCoffers, onlyIfFree: dropFar);
            return true;
        }

        // A coffer seen for 4 s that we haven't got any closer to in 3 s: VBM isn't going for it (walking elsewhere,
        // or idle). One getting closer is VBM on its way there: let it.
        var left = coffers
            .Where(o => !dropTried.Contains(o.GameObjectId) && !packedCoffersLeft.Contains(o.GameObjectId)
                        // On the way out VBM has stopped opening them: no waiting to see whether it does.
                        && (floorOverdue || Owed(o) || !droppedByMobs.Contains(o.GameObjectId)
                            || (now - dropSeen[o.GameObjectId] > TimeSpan.FromSeconds(4)
                                && now - dropCloser[o.GameObjectId].At > TimeSpan.FromSeconds(3)))
                        // Within reach already: VBM's to open, as long as it still opens them.
                        && (floorOverdue || behindSchedule || chestsBlocked || chestsOffStuck || Owed(o) || Snap.PassageActive || Vector3.Distance(o.Position, player.Position) >= 2.5f)
                        && (Owed(o) ? FreeToFetch(o, player.Position)
                            : QuietToFetch(o, player.Position)))
            .OrderByDescending(Owed).ThenBy(o => Vector3.Distance(o.Position, player.Position))
            .FirstOrDefault();
        if (left == null) return false;

        dropFar = (!Owed(left) && BackByPath(left, player.Position)) || !(Owed(left) || FetchSilver(left) || FetchVotive(left) || OnTheWayOut(left) || FreeWhileOff(left) || NextToUs(left) || droppedByMobs.Contains(left.GameObjectId));
        dropTried.Add(left.GameObjectId);
        dropGoing = left.GameObjectId;
        dropGoingSince = now;
        dropInteracts = 0;
        Note($"Floor {floor}: a {(IsVotive(left) ? "votive candelabra" : "coffer")} {Vector3.Distance(left.Position, player.Position):F0} y away{(coffersMet.Contains(left.GameObjectId) ? dropFar ? " in a room we were in" : "" : dropFar && !Cleared(left) ? " in another room" : "")} with no monster around, {(IsVotive(left) ? "lighting" : "opening")} it.");
        Explain($"{(IsVotive(left) ? "Lighting a candelabra" : "Opening a coffer")} {Vector3.Distance(left.Position, player.Position):F0} yalms away: no monster around it.");
        Halt("dropped coffer", true);
        // The walk to the way out would go on, and the one to the coffer never start.
        Navmesh.Stop();
        safeTask = null;
        roundWalls = null;
        // Left over from the coffer before, it would turn this one down before any path was looked for.
        safeOptionalFailed = false;
        return true;

        // Too long on this floor is no hurry while the set has minutes to spare, as for the other coffers.
        bool LateForSilver() => LateForCoffers;

        // Why each silver coffer and votive in reach is or isn't fetched, once per reason: the log is all there is to judge
        // the rules by. Where only HP is missing for a silver one, a few seconds of rest first.
        void LookAround()
        {
            foreach (var o in Plugin.ObjectTable)
            {
                var votive = IsVotive(o);
                if (!(votive || (HuntingSilver && o.BaseId == Dungeon.Current.SilverCoffer)) || !o.IsTargetable || o.GameObjectId == dropGoing) continue;
                var d = Vector3.Distance(o.Position, player.Position);
                var met = FromAfar(o);
                if (d >= CofferDetour.Reach(met)) continue;
                var why = !votive && SilverUseless(o) ? "the aetherpool is full"
                    : dropTried.Contains(o.GameObjectId) ? "tried already"
                    : packedCoffersLeft.Contains(o.GameObjectId) ? "left for its guards"
                    : coffersGivenUp.Any(p => GameActions.FlatDistance(p, o.Position) < GivenUpAround) ? "given up around there"
                    : (votive ? lateForVotive : LateForSilver()) ? "late"
                    : now - onCairnAt <= TimeSpan.FromSeconds(10) ? "on the way out already"
                    : SleepersAround(o.Position, GuardRadius).Count is > 0 and var guards ? $"{guards} asleep next to it"
                    : !met && SleeperOnTheWay(player.Position, o.Position) ? "one asleep on the way"
                    : !votive && player.CurrentHp < player.MaxHp * SilverRule.OpenFrom(true) ? "HP too low"
                    : "free to fetch";
                if (why == "HP too low" && (met || d < SilverRule.RestFor)) silverWaits = true;
                if (silverWhy.TryGetValue(o.GameObjectId, out var last) && last == why) continue;
                silverWhy[o.GameObjectId] = why;
                Plugin.Log.Debug("Floor {Floor}: {What} at {X:F0},{Z:F0}, {D:F0} y: {Why}", floor, votive ? "votive candelabra" : "silver coffer", o.Position.X, o.Position.Z, d, why);
            }
        }

        // Out of the way for the aetherpool, unless the transference has started.
        bool FetchSilver(IGameObject o)
            => o.BaseId == Dungeon.Current.SilverCoffer && now - onCairnAt > TimeSpan.FromSeconds(10)
               && SilverRule.WorthTheWalk(HuntingSilver, Vector3.Distance(o.Position, player.Position),
                   (float)player.CurrentHp / player.MaxHp, LateForSilver(), coffersMet.Contains(o.GameObjectId));

        // VBM lights one only when the walk happens to end next to it.
        bool FetchVotive(IGameObject o) => IsVotive(o) && !lateForVotive && now - onCairnAt > TimeSpan.FromSeconds(10);

        // VBM opens all of them or none: with one left to the monsters asleep around it, a silver one with nothing for us, or
        // where we got stuck, the others nearby are ours.
        bool FreeWhileOff(IGameObject o)
            => CofferDetour.OursToOpen(chestsBlocked && (chestsOffForOne || packedCoffersLeft.Count > 0), chestsOffStuck, goldHurry) && o.BaseId == Dungeon.Current.GoldCoffer && !SilverTooRisky(player)
               && NeverWakes(o.Position, KeepClearRule.TurnAt).Count == 0;

        // Late, with the way out still closed: only one we're passing.
        bool NextToUs(IGameObject o)
            => (floorOverdue || behindSchedule) && !dropTried.Contains(o.GameObjectId)
               && now - onCairnAt > TimeSpan.FromSeconds(10)
               && (o.BaseId == Dungeon.Current.GoldCoffer
                       && CofferDetour.Worth(GameActions.FlatDistance(player.Position, o.Position), null, null, hurry: true)
                   || o.BaseId == Dungeon.Current.SilverCoffer
                       && SilverRule.WorthItLate(floor, Dungeon.Current.LateSilverFrom, Snap.Stones.Count(s => s == 0),
                           GameActions.FlatDistance(player.Position, o.Position), (float)player.CurrentHp / player.MaxHp))
               && !Walls.WalkBlocked(player.Position, o.Position);

        bool Wanted(IGameObject o) => o.BaseId == Dungeon.Current.GoldCoffer && (SteelWanted || CofferDetour.Plenty(setToSpare));

        bool Cleared(IGameObject o)
            => o.BaseId == Dungeon.Current.GoldCoffer && OpensCoffers && NeverWakes(o.Position, KeepClearRule.TurnAt).Count == 0
               && CofferDetour.Cleared(GameActions.Role == "Tank", Snap.PassageActive, LateForCoffers, Vector3.Distance(o.Position, player.Position), coffersMet.Contains(o.GameObjectId));

        bool Far(IGameObject o)
            => o.BaseId == Dungeon.Current.GoldCoffer && Snap.PassageActive && now - onCairnAt > TimeSpan.FromSeconds(10) && !dropTried.Contains(o.GameObjectId)
               && CofferDetour.Far(floor >= Dungeon.Current.DeepFloor, setToSpare, Vector3.Distance(o.Position, player.Position), GameActions.HpRatio);

        // The way out open, and we're not standing on it already.
        bool OnTheWayOut(IGameObject o)
        {
            if (!Snap.PassageActive || now - onCairnAt < TimeSpan.FromSeconds(10) || dropTried.Contains(o.GameObjectId)) return false;
            var exit = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false)?.Position;
            var toCoffer = GameActions.FlatDistance(player.Position, o.Position);
            var noTime = o.BaseId == Dungeon.Current.GoldCoffer ? goldHurry : hurry;
            return CofferDetour.Worth(toCoffer, exit is { } e ? GameActions.FlatDistance(o.Position, e) : null,
                       exit is { } x ? GameActions.FlatDistance(player.Position, x) : null, noTime, Wanted(o))
                   && !Walls.WalkBlocked(player.Position, o.Position);
        }
    }

    /// <summary>
    /// Something free to open before the next monster (<see cref="CofferDetour.Cleared"/>): gold, silver where it's gone out of the
    /// way for, a votive candelabra. That last one for tanks too, before the next pack.
    /// </summary>
    private bool ClearedRoomFirst
        => !Snap.PassageActive && GameActions.Player is { } me && Plugin.ObjectTable.Any(o => IsCoffer(o)
            && (o.GameObjectId == dropGoing || (FirstHere(o, me) && !dropTried.Contains(o.GameObjectId) && !packedCoffersLeft.Contains(o.GameObjectId) && QuietToFetch(o, me.Position))));

    private bool LateForCoffers => CofferDetour.TooLate(behindSchedule, DateTime.UtcNow - floorStart - FloorLimit, setToSpare);

    /// <summary>Past the floor's limit VBM opens none any more, and they're ours.</summary>
    private bool OpensCoffers => floorOverdue || (Plan?.OpenChests ?? false);

    private bool FirstHere(IGameObject o, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter me)
    {
        var d = Vector3.Distance(o.Position, me.Position);
        var met = coffersMet.Contains(o.GameObjectId);
        if (IsVotive(o)) return d < CofferDetour.Reach(met) && !VotiveRule.Late(SetTime, 8 - (floor - 1) % 10);
        var late = LateForCoffers;
        if (late) return o.BaseId == Dungeon.Current.GoldCoffer && CofferDetour.Worth(d, null, null, hurry: true) && !Walls.WalkBlocked(me.Position, o.Position);
        if (!OpensCoffers || !CofferDetour.Cleared(GameActions.Role == "Tank", false, false, d, met)) return false;
        return o.BaseId == Dungeon.Current.GoldCoffer
               || (o.BaseId == Dungeon.Current.SilverCoffer && !SilverUseless(o) && SilverRule.WorthTheWalk(HuntingSilver, d, 1f, false, met));
    }

    private bool SteelWanted => Run?.Kind == RunKind.Title && CofferDetour.SteelWanted(Dungeon.Current.SteelHunt, floor, Snap.Count(Pomander.Steel), setToSpare);

    /// <summary>No more guessing where the traps are: disarmed or on show.</summary>
    private bool TrapsKnown => pomanderTookEffect.Contains(Pomander.Safety) || pomanderTookEffect.Contains(Pomander.Sight);

    /// <summary>A monster asleep within its reach of the straight line there.</summary>
    private bool SleeperOnTheWay(Vector3 from, Vector3 to)
    {
        var sleepers = SleepersAround((from + to) / 2, Vector3.Distance(from, to) / 2 + AggroReach + 4f);
        foreach (var n in sleepers)
        {
            var ab = to - from;
            var t = ab.LengthSquared() < 0.01f ? 0f : Math.Clamp(Vector3.Dot(n.Position - from, ab) / ab.LengthSquared(), 0f, 1f);
            if (Vector3.Distance(n.Position, from + ab * t) < AggroReach + 4f + n.HitboxRadius) return true;
        }
        return false;
    }

    private void EndDrop(bool retry = false)
    {
        if (retry && dropGoing != 0) dropTried.Remove(dropGoing);
        if (dropGoing != 0 && !GameActions.InCombat) Navmesh.Stop();
        dropGoing = 0;
        Halt("dropped coffer", false);
    }
}
