using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Walking to the next monster worth it, not just the closest: a tank taking packs to the next group of sleeping monsters instead of the next monster. Out of combat VBM heads for the closest monster, so a lone one in front of a group of three made a
/// one-at-a-time fight, then another for the group. Most of the floor is in the object table within seconds of
/// arriving (82% of monsters in the first 5 s, 593 recorded maps), so the groups are picked from what's in sight.
/// Only when the closest monster is on its own and a group is not much farther; never dangerous monsters, Wraiths
/// or Mimics (nor groups with one), and only with HP and both defensives ready. VBM is held while we walk there and
/// gets the fight back as soon as something wakes.
/// </summary>
public sealed partial class Runner
{
    private const float PackRadius = 10f;
    private ulong seekTarget;
    private DateTime seekSince = DateTime.MinValue;
    private DateTime seekProgressAt = DateTime.MinValue;
    private DateTime seekWalkAt = DateTime.MinValue;
    private DateTime seekNextLook = DateTime.MinValue;
    private float seekBest = float.MaxValue;
    private int seekFloor;
    private readonly HashSet<ulong> seekSkip = [];
    private ulong preyWalked;
    private int preyWalks;

    /// <summary>True while walking to the next monster we chose (the rest of the exploring waits).</summary>
    private bool SeekPack(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (seekFloor != floor) { seekFloor = floor; seekSkip.Clear(); EndSeek(); }
        // Late or hurt, only for those that die in a hit.
        var onlyEasy = floorOverdue || behindSchedule || GameActions.HpRatio < (TankPacks ? 0.9f : 0.75f);
        if (Plan == null || Snap.PassageActive || (onlyEasy && !EasyPreyAround(player)) || dodgeHeld || lookingAway)
        {
            EndSeek();
            return false;
        }

        var target = seekTarget == 0 ? null : Plugin.ObjectTable.OfType<IBattleNpc>()
            .FirstOrDefault(n => n.GameObjectId == seekTarget && !n.IsDead && n.CurrentHp > 0 && !InFight(n));
        if (onlyEasy && target != null && !IsMandragora(target)) target = null;
        if (target == null)
        {
            if (seekTarget != 0) EndSeek();
            if (now < seekNextLook) return false;
            seekNextLook = now.AddSeconds(2);
            var why = string.Empty;
            target = PickEasyPrey(player, out var easyWhy);
            if (target != null) why = easyWhy;
            else if (!onlyEasy) target = PickSeek(player, out why);
            if (target == null) return false;
            seekTarget = target.GameObjectId;
            seekSince = seekProgressAt = now;
            seekBest = float.MaxValue;
            Note($"Floor {floor}: {why}: going there first.");
        }

        // The way there was refused (a trap in the way, or a corridor this floor doesn't have): not standing there for
        // 25 s before giving up and handing back to VBM.
        if (safeOptionalFailed && !SafeNavBusy && now - seekWalkAt < TimeSpan.FromSeconds(15))
        {
            safeOptionalFailed = false;
            Note($"Floor {floor}: no clear way to {target.En()}, back to the closest monster.");
            seekSkip.Add(seekTarget);
            EndSeek();
            return false;
        }
        var d = Vector3.Distance(target.Position, player.Position) - target.HitboxRadius;
        // Close enough to wake it: VBM takes it from here. A mandragora sleeps on, so VBM is told which one it is.
        if (d < (IsMandragora(target) ? AlterRule.HitFrom(MeleeReach) : AggroReach - 1f))
        {
            if (IsMandragora(target))
            {
                Plugin.TargetManager.Target = target;
                if (preyWalked != target.GameObjectId) (preyWalked, preyWalks) = (target.GameObjectId, 0);
                if (++preyWalks >= AlterRule.Walks) seekSkip.Add(target.GameObjectId);
            }
            EndSeek();
            return false;
        }
        // Still planning the way there is not "no way there".
        if (d < seekBest - 1f || SafeNavBusy) { seekBest = Math.Min(seekBest, d); seekProgressAt = now; }
        if (now - seekProgressAt > TimeSpan.FromSeconds(4) || now - seekSince > TimeSpan.FromSeconds(25))
        {
            Note($"Floor {floor}: no way to {target.En()}, back to the closest monster.");
            seekSkip.Add(seekTarget);
            EndSeek();
            return false;
        }
        SetStep(Phase.Exploring, $"Floor {floor}: to {target.En()}");
        watchSince = DateTime.MinValue;
        areaSince = DateTime.MinValue;
        Halt(SeekHalt, true);
        if (!Navmesh.Busy && !SafeNavBusy && safeWaitFor == null && now - seekWalkAt > TimeSpan.FromSeconds(1))
        {
            seekWalkAt = now;
            SafeMoveTo(target.Position, "the monster to pull", now, optional: true);
        }
        return true;
    }

    /// <summary>Under this HP share not even those that die in a hit: the walk may wake something else.</summary>
    private const float EasyPreyHp = 0.5f;

    /// <summary>
    /// A room changed by an Alteration: mandragoras that die in a hit and count for the way out like any other kill (three of
    /// them, 3 to 6 on the count in five seconds). Those with nobody else asleep around them nor on the way.
    /// </summary>
    private IEnumerable<IBattleNpc> EasyPrey(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
        => GameActions.HpRatio < EasyPreyHp || Snap.PassageActive ? [] : Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => IsMandragora(n) && GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable && !InFight(n) && !seekSkip.Contains(n.GameObjectId)
                        && Vector3.Distance(n.Position, player.Position) < 70f
                        && SleepersAround(n.Position, GuardRadius).Count == 0 && !SleeperOnTheWay(player.Position, n.Position));

    private bool EasyPreyAround(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player) => EasyPrey(player).Any();

    private IBattleNpc? PickEasyPrey(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, out string why)
    {
        var prey = EasyPrey(player).OrderBy(n => WalkDistance(n, player.Position)).FirstOrDefault();
        why = prey == null ? string.Empty : $"{prey.En()} {WalkDistance(prey, player.Position):F0} y away, dies in a hit";
        return prey;
    }

    /// <summary>
    /// The monster worth walking to instead of the closest one, VBM's pick. Scored by how far it is, less 12 y for every
    /// sleeper with it when a tank takes packs (groups of two to its pull size), plus 0.6 of its distance from the Cairn
    /// while the Cairn is closed (kill near the Cairn or on the way, so we're there when it opens), and less for one that
    /// sleeps next to a votive candelabra. Only monsters
    /// that are safe to take: never dangerous ones (but alone, with the closest dangerous too), Wraiths or Mimics, nor anything next to them, and for everyone but a
    /// tank taking packs no more company than the plan's pull allows. Worth it only when it scores 10 y better than the
    /// closest and is at most 30 y farther away. Never for a DPS: passing the closest one leaves it behind our back.
    /// </summary>
    private IBattleNpc? PickSeek(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, out string why)
    {
        why = string.Empty;
        var all = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable
                        && Math.Abs(n.Position.Y - player.Position.Y) < 6f && Vector3.Distance(n.Position, player.Position) < 70f)
            .ToList();
        if (all.Count < 2) return null;
        var packs = TankPacks && Plan is { MaxPull: > 0 } && TankPullNow() >= 3;
        var maxGroup = packs ? TankPullNow() : Math.Max(1, Plan?.MaxPull ?? 1);
        // Not in sight yet: where the director's map and the atlas say it is (Runner.Atlas).
        var cairn = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false)?.Position ?? PredictedCairn(player.Position);
        if (!packs && (cairn == null || ClearsAsItGoes)) return null;
        bool Risky(IBattleNpc n) => Feared(n)
                                    || IsWraith(n)
                                    || IsMimic(n);
        // On foot, not as the crow flies: through a wall the closest monster can be the farthest (Runner.Atlas).
        float Score(IBattleNpc n, int size)
            => WalkDistance(n, player.Position) - (packs ? 12f * (size - 1) : 0f)
               + (cairn is { } cp ? 0.6f * Vector3.Distance(n.Position, cp) : 0f)
               - (ByAVotive(n) ? VotiveRule.GuardWorth : 0f);
        // Killed anyway to open the way out: the ones asleep next to a candelabra first, then it can be lit.
        var votives = VotiveRule.Late(SetTime, 8 - (floor - 1) % 10) ? []
            : Plugin.ObjectTable.Where(o => IsVotive(o) && o.IsTargetable && !dropTried.Contains(o.GameObjectId)).Select(o => o.Position).ToList();
        bool ByAVotive(IBattleNpc n) => votives.Any(v => Vector3.Distance(v, n.Position) < GuardRadius);
        List<IBattleNpc> Group(IBattleNpc n) => all.Where(o => Vector3.Distance(o.Position, n.Position) < PackRadius).ToList();

        var closest = all.OrderBy(n => Vector3.Distance(n.Position, player.Position)).First();
        if (InFight(closest)) return null;
        var nearest = Vector3.Distance(closest.Position, player.Position);
        var closestScore = Score(closest, Group(closest).Count);
        var closestRisky = !packs && Risky(closest);
        // Never one that must not notice us, is fought from afar, or looks like a coffer.
        bool Dangerous(IBattleNpc n) => Risky(n) && !(!NeverWake(n) && !KeptAtRange(n) && !IsWraith(n) && !IsMimic(n)
            && LureRule.DangerousInstead(closestRisky, SleepersAround(n.Position, n.HitboxRadius + AggroReach + 4f).Count(o => o.GameObjectId != n.GameObjectId)));

        IBattleNpc? best = null;
        var bestScore = float.MaxValue;
        var bestSize = 0;
        foreach (var n in all)
        {
            if (seekSkip.Contains(n.GameObjectId) || InFight(n) || Dangerous(n) || n.GameObjectId == closest.GameObjectId) continue;
            var group = Group(n);
            if (group.Count > maxGroup || (packs && group.Count < 2 && !ByAVotive(n))
                || group.Any(o => o.GameObjectId != n.GameObjectId && (Risky(o) || InFight(o)))) continue;
            if (TooCrowded(n.Position, n.GameObjectId)) continue;
            if (all.Any(o => o.GameObjectId != n.GameObjectId && Brain.IsDangerous(o.BaseId) && Vector3.Distance(o.Position, n.Position) < 12f + PackRadius / 2)) continue;
            if (Vector3.Distance(n.Position, player.Position) > nearest + 30f) continue;
            var score = Score(n, group.Count);
            if (score < bestScore) { bestScore = score; best = n; bestSize = group.Count; }
        }
        if (best == null || bestScore > closestScore - 10f) return null;
        var dist = WalkDistance(best, player.Position);
        var toCairn = ByAVotive(best) ? ", next to a votive candelabra" : cairn is { } cq ? $", {Vector3.Distance(best.Position, cq):F0} y from the {Dungeon.Current.PassageName}" : "";
        why = bestSize >= 2
            ? $"a group of {bestSize} asleep {dist:F0} y away{toCairn} (the closest monster is {nearest:F0} y away)"
            : $"{best.En()} {dist:F0} y away{toCairn}, on the way (the closest monster, {nearest:F0} y, is off it)";
        return best;
    }

    /// <summary>
    /// What the overlay says while we walk there, for every job ("pack" read as a tank's pack pull on a healer); a
    /// tank's next group is also its next monster.
    /// </summary>
    private const string SeekHalt = "next monster";

    private void EndSeek()
    {
        if (seekTarget != 0 && Navmesh.Busy && !GameActions.InCombat) Navmesh.Stop();
        seekTarget = 0;
        Halt(SeekHalt, false);
    }
}
