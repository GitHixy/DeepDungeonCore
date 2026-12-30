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
/// Pulling one monster out of a group instead of walking in:
/// - A coffer with three or more monsters asleep around it: VBM walks straight in for it and wakes the lot.
///   Ranged jobs and healers pull them out one at a time; tanks and melee shoot their ranged attack
///   (Monk, with none, leaves that coffer) and back off along the way they came.
/// - Any monster VBM is about to pull with others asleep next to it: pulled from out of the others' reach
///   instead of walking up to it.
/// The pull: walk toward the monster along the real path (round walls and traps) until it's in reach and we're
/// clear of the others, then VBM opens on it with its feet held; the fight comes to us.
/// </summary>
public sealed partial class Runner
{
    private const int PackSize = 3;
    /// <summary>Monsters asleep around a coffer for it to count as guarded.</summary>
    private const int CofferGuards = 2;
    private const float GuardRadius = 14f;
    private const float LureDistance = 20f;

    private readonly HashSet<ulong> packedCoffersLeft = [];
    /// <summary>Monsters a pull from range didn't work on: VBM goes for them its own way.</summary>
    private readonly HashSet<ulong> lureFailed = [];
    private int lureKills;
    private bool chestsBlocked;
    /// <summary>They're off only for one that isn't worth opening, or not to be gone near: the others are fine.</summary>
    private bool chestsOffForOne;
    private bool silverSkipNoted;
    private ulong lureTarget;
    private DateTime lureSince = DateTime.MinValue;
    private DateTime lureAtSpotSince = DateTime.MinValue;
    /// <summary>The wait our own shot was already sent in.</summary>
    private DateTime lureOwnShotAt;
    private DateTime lureTick = DateTime.MinValue;
    private DateTime lureProgressAt = DateTime.MinValue;
    private DateTime lureWalkAt = DateTime.MinValue;
    private float lureBest = float.MaxValue;
    private bool lureHeld;
    /// <summary>Tank and melee: shots of the job's ranged attack at the monster being pulled.</summary>
    private int lureShots;
    /// <summary>The farthest to pull from after the game turned a shot down: closer than where that one was tried.</summary>
    private float lureFrom = float.MaxValue;

    /// <summary>A shot was refused with a wall between us: on toward it until we see it.</summary>
    private bool lureNeedsSight;

    /// <summary>The monster a possible trap right on the way kept us from, where we stood then, and how many times.</summary>
    private ulong lureBlockedFor;
    private Vector3 lureBlockedAt;
    private int lureBlocks;
    private DateTime lureShotAt = DateTime.MinValue;
    /// <summary>The monster a tank or melee just shot at from range: Runner.Dodge backs off so it comes to us.</summary>
    private ulong pulledOut;
    private DateTime pulledOutAt = DateTime.MinValue;
    private int lureFloor;
    /// <summary>The patrol being pulled before the sleepers it walks among.</summary>
    private ulong patrolFirst;

    private enum LureState { Busy, Failed }

    /// <summary>A coffer left for the monsters asleep around it is a coffer like any other once they're gone.</summary>
    private void ForgetGuardsGone()
        => packedCoffersLeft.RemoveWhere(id => Plugin.ObjectTable.SearchById(id) is { } o && GameActions.Player is { } player
            && GameActions.FlatDistance(o.Position, player.Position) < 40f && SleepersAround(o.Position, GuardRadius).Count < CofferGuards);

    /// <summary>Worth a walk to open: the coffers, and the votive candelabras.</summary>
    private static bool IsCoffer(IGameObject o)
        => o.IsTargetable && (o.ObjectKind == ObjectKind.Treasure && !OpenedAlready(o)
                              || o.ObjectKind == ObjectKind.EventObj && (o.BaseId == Dungeon.Current.SilverCoffer || o.BaseId == Dungeon.Current.GoldCoffer
                                                                     || IsVotive(o)));

    private static bool IsVotive(IGameObject o) => Dungeon.Current.VotiveObject != 0 && o.BaseId == Dungeon.Current.VotiveObject;

    /// <summary>A bronze coffer can still be targeted once it's open. The gold and silver ones can't.</summary>
    private static unsafe bool OpenedAlready(IGameObject o)
        => ((FFXIVClientStructs.FFXIV.Client.Game.Object.Treasure*)o.Address)->Flags != 0;

    private static bool CanPullFromRange(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
        => player.ClassJob.Value.Role is 3 or 4;

    /// <summary>Out of combat on an ordinary floor: true while pulling a monster out of a group.</summary>
    private bool PackedCoffer(DateTime now)
    {
        var player = GameActions.Player;
        if (lureFloor != floor)
        {
            lureFloor = floor;
            packedCoffersLeft.Clear();
            lureFailed.Clear();
            onTheWay.Clear();
            wokenOnTheWay.Clear();
            lureBlockedFor = 0;
            silverSkipNoted = false;
            EndLure();
            chestsBlockedAt = DateTime.MinValue;
            BlockChests(false);
        }
        // One monster fewer: what couldn't be pulled on its own before may be now.
        if (lureKills != (record?.Kills ?? 0))
        {
            lureKills = record?.Kills ?? 0;
            lureFailed.Clear();
            lureSpotFor = 0;
        }
        // Transformed, coffers can't be opened: VBM is told to leave them.
        if (GameActions.Transformed)
        {
            EndLure();
            BlockChests(true);
            return false;
        }
        // The Cairn's coffer walk has its own way there (and skips guarded coffers): not both at once.
        if (player == null || Snap.IsBossFloor || GameActions.Transformed || GameActions.InCombat || cairnCoffer != 0)
        {
            EndLure();
            EndSeek();
            return false;
        }
        // Tanks and melee too: pull with the ranged attack and back off.
        var canLure = (CanPullFromRange(player) || GameActions.HasRangedPull) && Vbm.HasFocusPreset;
        // A tank on 1-50 takes the pack as it is (TankPacks): nothing to pull out, no coffer left for its guards.
        // It walks to the next group instead (Runner.PackSeek).
        if (canLure && OutOfTheCrowd(now, player)) return true;
        ForgetGuardsGone();
        if (canLure && GuardedPrize(now, player)) return true;
        if (TankPacks) { EndLure(); BlockChests(SilverTooRisky(player)); return SeekPack(now, player); }
        // Already walking to the monster we chose (Runner.PackSeek): carry on. Those that die in a hit come before any coffer.
        if (seekTarget != 0) return SeekPack(now, player);
        if (lureTarget == 0 && EasyPreyAround(player) && SeekPack(now, player)) return true;

        // ------------------------------------------------ a coffer guarded by a pack
        var coffer = (Plan?.OpenChests ?? false) && !behindSchedule
            ? Plugin.ObjectTable
                .Where(o => IsCoffer(o) && Vector3.Distance(o.Position, player.Position) < 40f)
                .OrderBy(o => Vector3.Distance(o.Position, player.Position))
                .FirstOrDefault()
            : null;
        // Aetherpool at 99/99: a silver coffer has nothing left for us, and could be a mimic.
        if (coffer != null && SilverUseless(coffer))
        {
            if (!silverSkipNoted)
            {
                silverSkipNoted = true;
                Note($"Floor {floor}: aetherpool at 99, leaving the silver coffers.");
                Explain("Aetherpool is at +99: silver coffers have nothing left for us, so they stay closed.");
            }
            BlockChests(true);
            chestsOffForOne = true;
        }
        // A coffer next to a monster that must not notice us stays there.
        else if (coffer != null && NeverWakes(coffer.Position, KeepClearRule.TurnAt).Count > 0)
        {
            BlockChests(true);
            chestsOffForOne = true;
        }
        else if (SilverTooRisky(player)) BlockChests(true);
        else if (coffer != null)
        {
            var guards = SleepersAround(coffer.Position, GuardRadius);
            if (guards.Count >= CofferGuards)
            {
                // Cairn open: no pull for a coffer, the floor is done.
                // A tank under Amnesia has no defensive for the ones that come along.
                var bare = GameActions.Role == "Tank" && GameActions.HasStatus(Ids.Amnesia) && guards.Count > CofferGuards;
                if (!canLure || bare || packedCoffersLeft.Contains(coffer.GameObjectId) || Snap.PassageActive)
                {
                    if (packedCoffersLeft.Add(coffer.GameObjectId))
                    {
                        Explain($"Leaving a coffer: {guards.Count} monsters sleep around it.");
                        Note($"Floor {floor}: a coffer with {guards.Count} monsters asleep around it{(Snap.PassageActive ? " and the Cairn open" : bare ? " and no defensives (Amnesia)" : "")}, leaving it.");
                    }
                    BlockChests(true);
                }
                else
                {
                    // Keep VBM away from the coffer while we pull: it would walk straight in.
                    BlockChests(true);
                    var guard = guards.FirstOrDefault(n => n.GameObjectId == lureTarget)
                                ?? guards.OrderByDescending(n => n.IsTargetable).ThenBy(n => Vector3.Distance(n.Position, player.Position)).First();
                    if (Lure(now, player, guard, $"{guards.Count} monsters asleep around a coffer") == LureState.Busy) return true;
                    packedCoffersLeft.Add(coffer.GameObjectId);
                    Note($"Floor {floor}: leaving that coffer.");
                    return false;
                }
            }
            else BlockChests(packedCoffersLeft.Contains(coffer.GameObjectId));
        }
        else BlockChests(false);

        // One on the way out rather than the closest off it (Runner.PackSeek), before going after the closest one's group.
        if (lureTarget == 0 && !(Plugin.TargetManager.Target is IBattleNpc { IsDead: false } aimed && Opening(aimed)) && SeekPack(now, player)) return true;

        // ------------------------------------------------ the monster VBM is about to pull, with company
        // Only while VBM is out pulling (once the Cairn is open it heads there and pulls nothing).
        if (canLure && !Snap.PassageActive && (Plugin.TargetManager.Target ?? GroupPull()) is IBattleNpc picked && GameActions.IsEnemy(picked) && !picked.IsDead
            && picked.IsTargetable && !InFight(picked) && OneOfItsGroup(picked, player.Position) is { } next
            && Vector3.Distance(next.Position, player.Position) < 45f)
        {
            var companyList = SleepersAround(next.Position, next.HitboxRadius + AggroReach + 4f)
                .Where(n => n.GameObjectId != next.GameObjectId).ToList();
            var company = companyList.Count;
            var patrol = next.GameObjectId == patrolFirst;
            if (patrol || (company > 0 && (WorthLuring(companyList) || NeverTogether(next, companyList))))
            {
                if (Lure(now, player, next, patrol ? "it walks about near the others" : $"{company} more asleep next to it") == LureState.Busy)
                {
                    groupPull = next.GameObjectId;
                    return true;
                }
                lureFailed.Add(next.GameObjectId);
                return false;
            }
        }

        EndLure();
        // Nothing to lure: the next monster on the way to the Cairn rather than just the closest (Runner.PackSeek).
        return SeekPack(now, player);
    }

    private ulong groupPull;

    /// <summary>The one we're pulling out of its group, while nothing is targeted: VBM drops its target when it's told to stand still.</summary>
    private Dalamud.Game.ClientState.Objects.Types.IGameObject? GroupPull()
        => lureTarget != 0 && lureTarget == groupPull ? Plugin.ObjectTable.SearchById(groupPull) : null;

    /// <summary>
    /// The way out open, and a votive candelabra or a gold coffer still kept by one or two asleep: they're pulled away one by one
    /// first. The candelabra comes first and is for tanks too. True while at it.
    /// </summary>
    private bool GuardedPrize(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (!Snap.PassageActive || behindSchedule) return false;
        var gold = GameActions.Role != "Tank" && (Plan?.OpenChests ?? false);
        var votives = !VotiveRule.Late(SetTime, 8 - (floor - 1) % 10);
        var (prize, guards) = Plugin.ObjectTable
            .Where(o => IsCoffer(o) && !packedCoffersLeft.Contains(o.GameObjectId)
                        && (IsVotive(o) ? votives && !dropTried.Contains(o.GameObjectId) : gold && o.BaseId == Dungeon.Current.GoldCoffer)
                        && Vector3.Distance(o.Position, player.Position) < (IsVotive(o) ? VotiveRule.GuardedReach : DropReach)
                        && NeverWakes(o.Position, KeepClearRule.TurnAt).Count == 0)
            .OrderByDescending(IsVotive).ThenBy(o => Vector3.Distance(o.Position, player.Position))
            .Select(o => (Prize: o, Guards: SleepersAround(o.Position, GuardRadius)))
            .FirstOrDefault(c => (IsVotive(c.Prize) ? VotiveRule.GuardsWorth(c.Guards.Count, floor, GameActions.HpRatio)
                                     : CofferDetour.GuardsWorth(c.Guards.Count, floor, Dungeon.Current.GuardedGoldUpTo, setToSpare, GameActions.HpRatio))
                                 && !c.Guards.Any(n => Feared(n) || IsMimic(n) || KeptAtRange(n) || lureFailed.Contains(n.GameObjectId)));
        if (prize == null) return false;
        EndSeek();
        var what = IsVotive(prize) ? "votive candelabra" : "gold coffer";
        var guard = guards.FirstOrDefault(n => n.GameObjectId == lureTarget) ?? guards.OrderByDescending(n => n.IsTargetable).ThenBy(n => Vector3.Distance(n.Position, player.Position)).First();
        if (Lure(now, player, guard, $"next to a {what}, {guards.Count} in all and the {Dungeon.Current.PassageName} open") == LureState.Busy) return true;
        // With one guard the coffer itself is forgotten and looked at again: the monster is what says it was tried.
        lureFailed.Add(guard.GameObjectId);
        packedCoffersLeft.Add(prize.GameObjectId);
        Note($"Floor {floor}: leaving that {what}.");
        return false;
    }

    /// <summary>A tank taking packs, and more monsters around that spot than a pack: asleep or walking, not in the fight yet.</summary>
    private bool TooCrowded(Vector3 at, ulong except = 0)
        => TankPacks && CrowdRule.TooMany(floor, Dungeon.Current.TankCrowdsFrom,
            SleepersAround(at, CrowdRule.Around).Count(n => n.GameObjectId != except), GameActions.HasStatus(Ids.Anointed));

    /// <summary>
    /// A mimic with others asleep in reach is pulled out on its own, by tanks too: each has a Malice to interrupt or stun, and
    /// two at once are one too many. The same for one of a crowd (<see cref="CrowdRule"/>). True while at it.
    /// </summary>
    private bool OutOfTheCrowd(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (Snap.PassageActive || Plugin.TargetManager.Target is not IBattleNpc picked || !GameActions.IsEnemy(picked) || picked.IsDead
            || !picked.IsTargetable || InFight(picked) || lureFailed.Contains(picked.GameObjectId) || Vector3.Distance(picked.Position, player.Position) >= 45f) return false;
        var company = SleepersAround(picked.Position, picked.HitboxRadius + AggroReach + 4f).Where(n => n.GameObjectId != picked.GameObjectId).ToList();
        if (company.Count == 0 || !(IsMimic(picked) || TooCrowded(picked.Position, picked.GameObjectId) || NeverTogether(picked, company))) return false;
        EndSeek();
        if (Lure(now, player, picked, $"{company.Count} more asleep next to it") == LureState.Busy) return true;
        lureFailed.Add(picked.GameObjectId);
        return false;
    }

    /// <summary>
    /// The monster itself, or the one next to it that hits much harder. When that one couldn't be pulled out of a crowd, the nearest of the others that may be: given
    /// up on, VBM walks in among them all.
    /// </summary>
    private IBattleNpc? OneOfItsGroup(IBattleNpc picked, Vector3 at)
    {
        // VBM is opening on it: another one now, and both come.
        if (Opening(picked)) return MayLure(picked, at) ? picked : null;
        if (PatrolNear(picked, at) is { } patrol) return patrol;
        if (MayLure(picked, at))
        {
            // The one that hits hardest first, while our HP and defensives are at their best.
            var threat = ThreatOf(picked);
            return SleepersAround(picked.Position, picked.HitboxRadius + AggroReach + 4f)
                .Where(n => n.GameObjectId != picked.GameObjectId && ThreatRule.PullInstead(threat, ThreatOf(n)) && n.IsTargetable && MayLure(n, at) && !NeverWake(n)
                            && !KeptAtRange(n) && !IsMimic(n) && Vector3.Distance(n.Position, at) < Vector3.Distance(picked.Position, at) + 10f)
                .MaxBy(ThreatOf) ?? picked;
        }
        var group = SleepersAround(picked.Position, picked.HitboxRadius + AggroReach + 4f).Where(n => n.GameObjectId != picked.GameObjectId).ToList();
        if (!LureRule.TryAnother(group.Count, group.Count(n => lureFailed.Contains(n.GameObjectId)))) return null;
        return group.Where(n => n.IsTargetable && MayLure(n, at) && !NeverWake(n)).OrderBy(n => n.GameObjectId == lureTarget ? 0f : Vector3.Distance(n.Position, at)).FirstOrDefault();
    }

    /// <summary>The first shot at it has gone, or can at any moment: we stand where we pull it from.</summary>
    private bool Opening(IBattleNpc picked)
        => (lureTarget == picked.GameObjectId && lureAtSpotSince != DateTime.MinValue)
           || GameActions.Player is { IsCasting: true }
           || (outOfCombatSince != DateTime.MinValue && LureRule.ShotGone(GameActions.GcdElapsed, (DateTime.UtcNow - outOfCombatSince).TotalSeconds));

    /// <summary>One that walks about in the same room as the monster we're about to pull. The one chosen stays chosen while it stops.</summary>
    private IBattleNpc? PatrolNear(IBattleNpc picked, Vector3 at)
    {
        var chosen = lureTarget != 0 && lureTarget == patrolFirst ? patrolFirst : 0;
        patrolFirst = 0;
        if (behindSchedule) return null;
        var walking = Echo.Patrols.Walkers.Select(w => w.Id).ToHashSet();
        if (chosen == 0 && walking.Contains(picked.GameObjectId)) return null;
        var patrol = SleepersAround(picked.Position, 25f)
            .Where(n => (chosen != 0 ? n.GameObjectId == chosen : n.GameObjectId != picked.GameObjectId && walking.Contains(n.GameObjectId))
                        && n.IsTargetable && MayLure(n, at) && !NeverWake(n) && !KeptAtRange(n) && !IsMimic(n)
                        && LureRule.PatrolFirst(GameActions.Role == "Tank", GameActions.FlatDistance(at, picked.Position), GameActions.FlatDistance(at, n.Position),
                            GameActions.FlatDistance(picked.Position, n.Position))
                        && (n.GameObjectId == picked.GameObjectId || !Walls.SightBlocked(picked.Position, n.Position)))
            .MinBy(n => GameActions.FlatDistance(at, n.Position));
        patrolFirst = patrol?.GameObjectId ?? 0;
        return patrol;
    }

    /// <summary>
    /// The pull from range slows the run where it isn't needed (a run of 155 pulls lost 12 minutes, 44% of them given
    /// up): only with three or more together, or a pair where two at once are too much (<see cref="LureRule"/>).
    /// </summary>
    private bool WorthLuring(List<IBattleNpc> company)
        // One that can't be seen yet comes from any side: never fight next to it.
        => (GameActions.Role != "Tank" && company.Any(GameActions.HidesUntilNear))
           || company.Count >= LureRule.Company(GameActions.ItemsBlocked, GameActions.NoNaturalRegen, GameActions.Role == "Tank", behindSchedule, floor, Dungeon.Current.PairsApartFrom);

    private static bool NeverTogether(IBattleNpc n, List<IBattleNpc> company)
        => LureRule.NeverTogether(GameActions.Role == "Tank", FoughtAlone(n), company.Count, company.Any(FoughtAlone));

    /// <summary>
    /// Not given up on. One that a possible trap kept us from is tried again, twice at most, once VBM has walked on: it
    /// steps round the circles more finely than a path does.
    /// </summary>
    private bool MayLure(IBattleNpc n, Vector3 at)
    {
        if (!lureFailed.Contains(n.GameObjectId)) return true;
        if (lureBlockedFor != n.GameObjectId || lureBlocks > 2 || GameActions.FlatDistance(at, lureBlockedAt) < 5f) return false;
        lureFailed.Remove(n.GameObjectId);
        return true;
    }

    /// <summary>One monster out of its group: walk until it's in reach and the others aren't, then pull it.</summary>
    private LureState Lure(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, IBattleNpc guard, string why)
    {
        // Time spent recovering HP in between doesn't count against the pull.
        if (lureTick != DateTime.MinValue && now - lureTick > TimeSpan.FromSeconds(2))
        {
            lureSince += now - lureTick;
            lureProgressAt = now;
        }
        lureTick = now;
        if (lureTarget != guard.GameObjectId)
        {
            lureTarget = guard.GameObjectId;
            lureSince = now;
            lureAtSpotSince = DateTime.MinValue;
            lureBest = float.MaxValue;
            lureProgressAt = now;
            lureShots = 0;
            lureNeedsSight = false;
            lureShotAt = DateTime.MinValue;
            lureFrom = float.MaxValue;
            Note($"Floor {floor}: {guard.En()} ({why}): pulling it out on its own from range.");
            Explain($"Pulling {guard.En()} from range, so the others around it stay asleep.");
        }

        SetStep(Phase.Exploring, $"Floor {floor}: pulling {guard.En()} out of the group");
        // VBM opens what's next to us meanwhile: one blowing up (70% of max HP) as the fight starts is too much.
        if (SilverNear(player.Position)) BlockChests(true);
        watchSince = DateTime.MinValue;
        areaSince = DateTime.MinValue;

        // Close enough to hit it, and clear of the others' reach: pull from right here (a spot worked out in a
        // straight line can sit behind a wall).
        var shooter = !CanPullFromRange(player);
        var pullReach = MathF.Min(shooter ? GameActions.RangedPullReach - 1f : LureDistance + 2f, lureFrom);
        var reachToGuard = Vector3.Distance(player.Position, guard.Position) - guard.HitboxRadius;
        var clearHere = !SleepersAround(player.Position, AggroReach + (lureSpotTight && lureSpotFor == guard.GameObjectId ? LureRule.TightSpot : LureRule.WideSpot) - 0.5f).Any(n => n.GameObjectId != guard.GameObjectId);
        // A caster's range often starts behind a corner: on until the monster is in sight.
        var unseen = !guard.IsTargetable || GameActions.HidesFromPull(guard) || ((lureNeedsSight || !shooter) && Walls.SightBlocked(guard.Position, player.Position));
        // It walked behind something while we stood there: on until it shows again, instead of waiting for a shot that can't go.
        if (unseen && lureAtSpotSince != DateTime.MinValue && now - lureAtSpotSince > TimeSpan.FromSeconds(0.5) && !player.IsCasting)
        {
            lureAtSpotSince = DateTime.MinValue;
            lureBest = float.MaxValue;
            lureProgressAt = now;
        }
        if (lureAtSpotSince == DateTime.MinValue && (reachToGuard > pullReach || !clearHere || unseen))
        {
            if (!clearHere && StepBackToPull(now, player, guard, pullReach))
            {
                lureProgressAt = now;
                return LureState.Busy;
            }
            if (!clearHere && reachToGuard <= pullReach)
                return Fail($"no spot to pull {guard.En()} from without waking the others");
            // Walk toward it along the real path (round walls and traps) until it's in reach.
            if (reachToGuard < lureBest - 1f) { lureBest = reachToGuard; lureProgressAt = now; }
            // Give up soon, the pull is only worth it when it's quick: 3.5s without getting closer, 20s in all.
            if (now - lureProgressAt > TimeSpan.FromSeconds(3.5) || now - lureSince > TimeSpan.FromSeconds(20))
                return Fail($"no way to get {guard.En()} in reach");
            Halt("lure", true);
            // Every path to the monster may cross a possible trap, and giving up re-planned over and over standing
            // still. We only need to get closer: the path up to the trap.
            if (safeOptionalFailed && bestPath is { Count: > 0 } && !Navmesh.Busy)
            {
                safeOptionalFailed = false;
                var part = PathUpToTraps(player.Position, bestPath);
                bestPath = null;
                if (part.Count > 0 && Vector3.Distance(part[^1], player.Position) > 2f)
                {
                    Plugin.Log.Debug("Floor {Floor}: lure walk up to the first possible trap ({Count} waypoints)", floor, part.Count);
                    Navmesh.Follow(part);
                    lureWalkAt = now;
                    return LureState.Busy;
                }
                lureBlocks = lureBlockedFor == guard.GameObjectId ? lureBlocks + 1 : 1;
                lureBlockedFor = guard.GameObjectId;
                lureBlockedAt = player.Position;
                return Fail($"a possible trap right on the way to {guard.En()}");
            }
            if (!Navmesh.Busy && safeTask == null && safeWaitFor == null && now - lureWalkAt > TimeSpan.FromSeconds(1))
            {
                lureWalkAt = now;
                SafeMoveTo(guard.Position, "the monster to pull", now, optional: true);
            }
            return LureState.Busy;
        }

        // In reach: stop, VBM back on with its feet held and a target that sticks; its rotation opens on the monster.
        if (lureAtSpotSince == DateTime.MinValue)
        {
            lureAtSpotSince = now;
            Navmesh.Stop();
            safeTask = null;
            roundWalls = null;
            bestPath = null;
        }
        if (Plugin.TargetManager.Target?.GameObjectId != guard.GameObjectId)
            Plugin.TargetManager.Target = guard;
        if (shooter)
        {
            // Tank or melee: VBM stays quiet (its action hook keeps ours out, floors 63-68) and we shoot the job's
            // ranged attack ourselves. Once it lands the monster is in the fight and Runner.Dodge backs us off.
            Halt("lure", true);
            if (now - lureAtSpotSince > TimeSpan.FromSeconds(0.5) && now - lureShotAt > TimeSpan.FromSeconds(1.5))
            {
                if (lureShots >= 4)
                    return Fail($"the ranged attack wouldn't land on {guard.En()}");
                lureShotAt = now;
                lureShots++;
                var shot = GameActions.RangedPull(guard, out var status);
                Plugin.Log.Debug("Floor {Floor}: ranged pull on {Name} at {Dist:F0} y: {Result}, status {Status} ({Job})",
                    floor, guard.En(), reachToGuard, shot ? "sent" : "refused", status, GameActions.JobAbbreviation);
                // Ready (status 0) and still turned down: no line of sight from here (floors 32, 36, 39: three refusals
                // each, then VBM walked in). On along the path until
                // no wall is between us, or a few yards closer when none shows, and again.
                lureNeedsSight = !shot && status == 0 && Walls.SightBlocked(guard.Position, player.Position);
                // It has walked off out of range while we stood there: after it.
                var walkedOff = !shot && reachToGuard > pullReach;
                if (lureNeedsSight || walkedOff || (!shot && status == 0 && LureRule.Closer(reachToGuard) != null))
                {
                    if (!lureNeedsSight && !walkedOff) lureFrom = LureRule.Closer(reachToGuard) ?? lureFrom;
                    lureAtSpotSince = DateTime.MinValue;
                    lureBest = float.MaxValue;
                    lureProgressAt = now;
                }
            }
            return LureState.Busy;
        }
        // One pull in twelve VBM doesn't open at all: after a while, the first shot ourselves, with VBM quiet for it.
        var waited = now - lureAtSpotSince;
        var ownShot = LureRule.OwnShot(waited.TotalSeconds, player.IsCasting) && GameActions.HasFirstShot;
        Halt("lure", ownShot);
        if (ownShot && waited > TimeSpan.FromSeconds(3) && lureOwnShotAt != lureAtSpotSince)
        {
            lureOwnShotAt = lureAtSpotSince;
            var sent = GameActions.FirstStrike(guard, out var refused);
            Plugin.Log.Debug("Floor {Floor}: VBM isn't opening on {Name} at {Dist:F0} y, our own shot: {Result}, status {Status}",
                floor, guard.En(), reachToGuard, sent ? "sent" : "refused", refused);
            // Ready and turned down: something too small for our rays hides it. From closer, not again from here.
            if (!sent && refused == 0 && LureRule.Closer(reachToGuard) is { } closer)
            {
                lureFrom = closer;
                lureAtSpotSince = DateTime.MinValue;
                lureBest = float.MaxValue;
                lureProgressAt = now;
                return LureState.Busy;
            }
        }
        if (lureHeld && !ownShot) Vbm.Set("AIConfig", "ForbidMovement", "true");
        if (!lureHeld)
        {
            lureHeld = true;
            SetFocus(true);
            Vbm.Set("AIConfig", "ForbidMovement", "true");
            Vbm.HoldStill(Config.VbmPreset);
        }
        if (Plugin.TargetManager.Target?.GameObjectId != guard.GameObjectId)
            Plugin.TargetManager.Target = guard;
        // Nothing landed in 5 s. A spell still on its way out gets to finish.
        if (waited > TimeSpan.FromSeconds(player.IsCasting ? 8 : 5))
        {
            Plugin.Log.Debug("Floor {Floor}: no hit on {Name} from {Dist:F0} y in {S:F1} s: casting {Cast}, wall between {Wall}",
                floor, guard.En(), reachToGuard, waited.TotalSeconds, player.IsCasting ? player.CastActionId : 0u, Walls.SightBlocked(guard.Position, player.Position));
            return Fail($"{guard.En()} couldn't be hit from out here");
        }
        return LureState.Busy;

        LureState Fail(string what)
        {
            Note($"Floor {floor}: {what}.");
            EndLure();
            return LureState.Failed;
        }
    }

    private bool SilverUseless(IGameObject o)
        => o.BaseId == Dungeon.Current.SilverCoffer && SilverUseless();

    private bool SilverUseless()
        => SilverRule.Useless(Snap.WeaponLevel, Snap.ArmorLevel, Dungeon.Current.SilverHoldsStones, Snap.Stones.Count(s => s == 0)) && !CanSwapStone;

    /// <summary>A silver coffer near, and not enough HP left to walk away well from it blowing up.</summary>
    private bool SilverTooRisky(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
        => player.CurrentHp < player.MaxHp * SilverRule.OpenFrom(HuntingSilver) && SilverNear(player.Position);

    private bool HuntingSilver
        => SilverRule.Hunting(floor, Dungeon.Current.SilverHunt, Dungeon.Current.StoneHunt, Run?.Kind == RunKind.Title, Snap.Stones.Count(s => s == 0));

    private static bool SilverNear(Vector3 at)
        => Plugin.ObjectTable.Any(o => o.BaseId == Dungeon.Current.SilverCoffer && o.IsTargetable && Vector3.Distance(o.Position, at) < 40f);

    private List<IBattleNpc> SleepersAround(Vector3 at, float radius)
        => StoneRule.Safe(StoneLeft(DateTime.UtcNow)) || Unseen(DateTime.UtcNow) ? [] : Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && GameActions.IsAround(n) && n.CurrentHp > 0 && !InFight(n) && !IsMandragora(n)
                        && Vector3.Distance(n.Position, at) < radius + n.HitboxRadius)
            .ToList();

    private DateTime chestsBlockedAt = DateTime.MinValue;

    /// <summary>
    /// Off stays off for ten seconds: where a coffer to leave comes in and out of range, VBM went back and forth between
    /// it and the way out several times a second.
    /// </summary>
    private void BlockChests(bool on)
    {
        if (on) chestsBlockedAt = DateTime.UtcNow;
        else if (DateTime.UtcNow - chestsBlockedAt < TimeSpan.FromSeconds(10)) on = true;
        // Sent every time (Vbm.Set skips repeats): a new plan mid-floor puts the coffers back on.
        Vbm.SetChests(!on && (Plan?.OpenChests ?? false));
        if (chestsBlocked == on) return;
        chestsBlocked = on;
        chestsOffForOne = false;
        Plugin.Log.Debug("Floor {Floor}: coffers {State}", floor, on ? "off for now" : "back on");
    }

    private void EndLure()
    {
        // The shot landed (we're in the fight now): back off and let it come.
        if (lureTarget != 0 && lureShots > 0 && GameActions.InCombat)
        {
            pulledOut = lureTarget;
            pulledOutAt = DateTime.Now;
        }
        lureShots = 0;
        lureTarget = 0;
        lureTick = DateTime.MinValue;
        lureAtSpotSince = DateTime.MinValue;
        Halt("lure", false);
        if (!lureHeld) return;
        lureHeld = false;
        if (!coverHeld) Vbm.LetWalk();
        if (!Halted && DungeonMovementHold() == null && !dragHeld && !dodgeHeld) Vbm.Set("AIConfig", "ForbidMovement", "false");
        if (!GameActions.InCombat) SetFocus(false);
    }
}
