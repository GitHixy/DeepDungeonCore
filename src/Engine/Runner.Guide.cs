using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Monster tricks from Maygi's PotD handbook that the bestiary (OfDungeonsDeep) writes down but nothing used:
/// - Timed blow-ups: the Slimes (11-20, 111-120) and Bombs (81-90) self-destruct a fixed time into the fight
///   ("used 37 seconds after pull"), killing whatever is close. Still alive near the mark: step out of reach.
/// - Draw-ins on a timer that knockback immunity stops: the Wisent (171-180) at 30 seconds. Arm's Length or
///   Surecast just before.
/// - The Imps' Ice Spikes (151-160): every autoattack or weaponskill on it hits us back hard. Hold off while it lasts.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>When each monster joined the fight: the timed moves count from there.</summary>
    private readonly Dictionary<ulong, DateTime> fightSince = [];
    private readonly HashSet<ulong> sacrificeAnnounced = [];
    private DateTime lastKnockbackGuard = DateTime.MinValue;

    /// <summary>Blows itself up on a timer.</summary>
    private static bool TimedBlowUp(BeastAbility a)
        => a.AfterPullSeconds > 0 && a.Note.Contains("sacrific", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A timed blow-up worth stepping out of. Not the instant ones (Slimes, Bombs): the Slime's reaches about 60y
    /// (VBM's source), so stepping a few yards doesn't save us. Those are killed in time.
    /// </summary>
    private static bool Sacrificial(BeastAbility a)
        => TimedBlowUp(a) && !a.Note.Contains("instant", StringComparison.OrdinalIgnoreCase);

    private static bool StoppedByKnockbackImmunity(BeastAbility a)
        => a.AfterPullSeconds > 0 && a.Note.Contains("knockback immunity", StringComparison.OrdinalIgnoreCase)
                                  && !a.Note.Contains("does not work", StringComparison.OrdinalIgnoreCase);

    /// <summary>Monsters in the fight with us, their join time noted.</summary>
    private List<IBattleNpc> TrackFightTimes(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        var list = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && InFight(n)
                        && Vector3.Distance(n.Position, player.Position) < 40f)
            .ToList();
        if (fightSince.Count > 300) fightSince.Clear();
        foreach (var n in list)
            fightSince.TryAdd(n.GameObjectId, now);
        return list;
    }

    private double SecondsInFight(IBattleNpc n, DateTime now)
        => fightSince.TryGetValue(n.GameObjectId, out var t) ? (now - t).TotalSeconds : 0;

    /// <summary>A monster about to blow itself up (4s before its mark to 3s after), not about to die anyway.</summary>
    private IBattleNpc? DueSacrifice(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        foreach (var n in TrackFightTimes(now, player))
        {
            if (n.MaxHp > 0 && (float)n.CurrentHp / n.MaxHp < 0.12f) continue;
            var beast = Bestiary.Get(n.NameId, floor);
            var blow = beast?.Abilities.FirstOrDefault(Sacrificial);
            if (blow == null) continue;
            var into = SecondsInFight(n, now);
            if (into < blow.AfterPullSeconds - 4 || into > blow.AfterPullSeconds + 3) continue;
            if (sacrificeAnnounced.Add(n.GameObjectId))
                Note($"Floor {floor}: {n.En()} blows itself up {blow.AfterPullSeconds}s into the fight, stepping out of reach.");
            return n;
        }
        return null;
    }

    /// <summary>Arm's Length or Surecast just before a timed draw-in they stop (the Wisent's, 30s in), or a throw onto a trap.</summary>
    private void KnockbackGuard(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead || !GameActions.InCombat
            || GameActions.Transformed || GameActions.HasStatus(Ids.KnockbackPenalty)
            || Snap.IsBossFloor || now - lastKnockbackGuard < TimeSpan.FromSeconds(1)) return;
        foreach (var n in TrackFightTimes(now, player))
        {
            var pull = Bestiary.Get(n.NameId, floor)?.Abilities.FirstOrDefault(StoppedByKnockbackImmunity);
            if (pull == null) continue;
            var into = SecondsInFight(n, now);
            if (into < pull.AfterPullSeconds - 3 || into > pull.AfterPullSeconds + 0.5) continue;
            StandFirm(n, pull.ActionId, now, player);
            return;
        }
        ThrownOntoTraps(now, player);
    }

    /// <summary>A throw about to land whose way goes over a known or possible trap: Arm's Length or Surecast stops it.</summary>
    private void ThrownOntoTraps(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsCasting || CastLeft(n) is <= 0f or > 1.5f || Vector3.Distance(n.Position, player.Position) > 30f) continue;
            if (ThrowRule.Ends(n.CastActionId, player.Position, n.Position, n.HitboxRadius) is not { } end || StraightLineClear(player.Position, end)) continue;
            StandFirm(n, n.CastActionId, now, player);
            return;
        }
    }

    /// <summary>Until when the step off a twister goes on. Its cast ends, and it appears where we stood.</summary>
    private DateTime twisterUntil = DateTime.MinValue;
    private bool steppingOff;

    /// <summary>
    /// On the move as a twister appears. VBM sets off once the cast is over: with a moment's delay on top, it touched us.
    /// </summary>
    private void StepOffTwister(DateTime now)
    {
        var free = GameActions.Player is not null && !GameActions.IsDead && Snap.IsBossFloor && !ManualBoss && !Halted && !dodgeHeld;
        if (steppingOff)
        {
            if (free && (now < twisterUntil || StaysOffTwister(now))) return;
            steppingOff = false;
            if (!coverHeld && pushSpot == null) Vbm.LetWalk();
            if (!Halted && !dodgeHeld && pushSpot == null) Vbm.Set("AIConfig", "ForbidMovement", "false");
            return;
        }
        if (!free || Dungeon.Current.Twister is not { } twister || now < twisterUntil || pushSpot != null) return;
        var boss = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => GameActions.IsEnemy(n) && n.IsCasting
            && twister.Casts.Contains(n.CastActionId) && CastLeft(n) is > 0f and <= BossTwister.SetOff);
        if (boss == null) return;
        var at = GameActions.Player!.Position;
        var hazards = Plugin.ObjectTable.Where(o => twister.Hazards.ContainsKey(o.BaseId))
            .Select(o => new DodgeSpot.Zone(o.Position, twister.Hazards[o.BaseId], StayIn: false)).ToList();
        var areas = OtherAreas(boss).ConvertAll(a => a.Zone);
        if (AreaOf(boss) is { } own) areas.Add(own);
        bool Good(Vector3 spot) => DodgeSpot.Flat(spot, twister.Middle) < twister.Arena - 1f
            && hazards.All(h => !h.Crosses(at, spot) && h.Safe(spot)) && areas.All(z => z.Safe(spot));
        var step = DodgeSpot.StepOff(at, boss.Position, boss.HitboxRadius + 2.5f, BossTwister.Step, Good)
                   ?? DodgeSpot.StepOff(at, boss.Position, boss.HitboxRadius + 2.5f, BossTwister.Step / 2, Good);
        // Nowhere better: VBM's own step after it.
        var left = CastLeft(boss);
        twisterUntil = now + TimeSpan.FromSeconds(left + BossTwister.StepEnds);
        if (step is not { } goal)
        {
            Plugin.Log.Debug("Floor {Floor}: {Cast}, no clear step off it", floor, ActionName(boss.CastActionId));
            return;
        }
        steppingOff = true;
        ownBossMoveUntil = DateTime.UtcNow.AddSeconds(left + BossTwister.StepEnds);
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        Vbm.HoldStill(Config.VbmPreset);
        Navmesh.Follow([goal]);
        Plugin.Log.Debug("Floor {Floor}: {Cast} lands in {Left:F1} s, already stepping {Yalms:F0} y off", floor, ActionName(boss.CastActionId), left, DodgeSpot.Flat(at, goal));
    }

    private bool StaysOffTwister(DateTime now)
    {
        if (Dungeon.Current.Twister is not { } twister || pushSpot != null) return false;
        var at = GameActions.Player!.Position;
        var nearest = Plugin.ObjectTable.Where(o => o.BaseId == twister.Object).Select(o => (float?)DodgeSpot.Flat(at, o.Position)).Min();
        var past = (now - twisterUntil).TotalSeconds;
        var next = Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => GameActions.IsEnemy(n) && n.IsCasting
            && twister.Casts.Contains(n.CastActionId) && CastLeft(n) is > 0f and <= BossTwister.SetOff);
        if (BossTwister.Stays(past, nearest, next))
        {
            if (Navmesh.Busy) return true;
            var areas = AreasBeingCast().Select(a => a.Zone).ToList();
            if (areas.All(z => z.Safe(at))) return true;
            // Something else lands here: out of it ourselves, as VBM's way out can lead through the twister.
            var hazards = Plugin.ObjectTable.Where(o => twister.Hazards.ContainsKey(o.BaseId))
                .Select(o => new DodgeSpot.Zone(o.Position, twister.Hazards[o.BaseId], StayIn: false)).ToList();
            if (DodgeSpot.Nearest(at, 20f, s => DodgeSpot.Flat(s, twister.Middle) < twister.Arena - 1f && areas.All(z => z.Safe(s))
                    && hazards.All(h => h.Safe(s)) && DodgeSpot.ClearOf(at, s, hazards)) is { } spot)
            {
                ownBossMoveUntil = DateTime.UtcNow.AddSeconds(3);
                Navmesh.Follow([spot]);
                Plugin.Log.Debug("Floor {Floor}: out of the next attack, {Yalms:F0} y, round the twister {Nearest:F1} y away", floor, DodgeSpot.Flat(at, spot), nearest);
                return true;
            }
        }
        Plugin.Log.Debug("Floor {Floor}: walking again {Past:F1} s after the twister, the nearest {Nearest} away", floor,
            past + BossTwister.StepEnds, nearest is { } d ? $"{d:F1} y" : "gone");
        return false;
    }

    /// <summary>Where we wait for a boss's push, and until when: we're thrown a second after the cast ends.</summary>
    private Vector3? pushSpot;
    private DateTime pushUntil = DateTime.MinValue;

    /// <summary>
    /// Close to the middle before a boss's push, where it throws us short of the arena's edge and clear of what's on the
    /// ground. Only the movement is taken from VBM: it goes on attacking.
    /// </summary>
    private void BeforeBossPush(DateTime now)
    {
        var player = GameActions.Player;
        var boss = player == null || GameActions.IsDead || !Snap.IsBossFloor || ManualBoss || Dungeon.Current.BossPushes.Count == 0 ? null
            : Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => GameActions.IsEnemy(n) && n.IsCasting
                && Dungeon.Current.BossPushes.ContainsKey(n.CastActionId) && n.TotalCastTime - n.CurrentCastTime is > 0f and <= 2.8f);
        if (boss == null)
        {
            if (pushSpot != null && now >= pushUntil)
            {
                pushSpot = null;
                if (!coverHeld) Vbm.LetWalk();
                if (!Halted && !dodgeHeld) Vbm.Set("AIConfig", "ForbidMovement", "false");
            }
            return;
        }
        var push = Dungeon.Current.BossPushes[boss.CastActionId];
        var left = boss.TotalCastTime - boss.CurrentCastTime;
        var at = player!.Position;
        var hazards = Plugin.ObjectTable.Where(o => push.Hazards.ContainsKey(o.BaseId))
            .Select(o => new DodgeSpot.Zone(o.Position, push.Hazards[o.BaseId], StayIn: false)).ToList();
        var areas = OtherAreas(boss).ConvertAll(a => a.Zone);
        bool Good(Vector3 spot) => DodgeSpot.LandsWell(spot, boss.Position, push.Yalms, push.Arena, hazards) && areas.All(z => z.Safe(spot));

        if (pushSpot is not { } goal || !Good(goal) || (!Navmesh.Busy && (GameActions.FlatDistance(at, goal) > 0.7f || !Good(at))))
        {
            // None in time: short of the edge at least, whose Windburn lasts longer than a puddle's.
            var way = (DodgeSpot.WithRoom(at, boss.Position, 5f, left * 6f, Good, hazards) is { } roomy ? new List<Vector3> { roomy } : null)
                      ?? DodgeSpot.WayTo(at, boss.Position, 5f, left * 6f, Good, hazards)
                      ?? (DodgeSpot.Nearest(at, left * 6f, s => DodgeSpot.LandsWell(s, boss.Position, push.Yalms, push.Arena, []) && areas.All(z => z.Safe(s)))
                          is { } inside ? [inside] : null);
            if (way == null)
            {
                if (!coverHeld) Vbm.LetWalk();
                return;
            }
            goal = way[^1];
            if (pushSpot == null) Note($"Floor {floor}: {ActionName(boss.CastActionId)} is about to throw us, waiting for it near the middle.");
            if (goal != at)
            {
                ownBossMoveUntil = now + TimeSpan.FromSeconds(left);
                Navmesh.Follow(way);
            }
        }
        pushSpot = goal;
        pushUntil = now + TimeSpan.FromSeconds(left + 1);
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        // Its rotation walks too: the two pulled us back and forth, and off the spot.
        Vbm.HoldStill(Config.VbmPreset);
    }

    private void StandFirm(IBattleNpc caster, uint cast, DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        var am = ActionManager.Instance();
        if (am == null || am->AnimationLock > 0.05f) return;
        foreach (var id in new uint[] { 7548, 7559 }) // Arm's Length, Surecast
        {
            if (am->GetActionStatus(ActionType.Action, id, player.GameObjectId) != 0) continue;
            lastKnockbackGuard = now;
            if (am->UseAction(ActionType.Action, id, player.GameObjectId))
                Note($"Floor {floor}: {caster.En()}'s {ActionName(cast)} is due, {(id == 7548 ? "Arm's Length" : "Surecast")} up.");
            return;
        }
    }

    // ------------------------------------------------------------------ kill it before it blows up

    private bool focusForced;
    private DateTime lastBlowUpCheck = DateTime.MinValue;
    private readonly HashSet<ulong> blowUpAnnounced = [];
    /// <summary>One about to go off that would kill us, with no pomander to stop it.</summary>
    private bool blowUpKills;

    /// <summary>
    /// Slimes and Bombs (Maygi: "will instantly explode ... if not killed in time"): the target from the moment they
    /// join, held there (VBM would switch to the closest); still healthy 10s before the mark, Witching (a frog
    /// can't use its skills), Petrification (neither can stone) or Rage (one hit). One left alone because it wasn't the
    /// target goes off. With none of those a stone that clears the floor, then the tanks' invulnerability on the mark: the
    /// Heaven-on-High Kongorei (52-55) hits for 20,000 through a Rampart.
    /// </summary>
    private void KillBlowUpsInTime(DateTime now)
    {
        if (now - lastBlowUpCheck < TimeSpan.FromSeconds(0.3)) return;
        lastBlowUpCheck = now;
        blowUpKills = false;
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead || !GameActions.InCombat || Snap.IsBossFloor || GameActions.Transformed)
        { EndBlowUpFocus(); return; }

        IBattleNpc? due = null;
        BeastAbility? blow = null;
        var left = double.MaxValue;
        foreach (var n in TrackFightTimes(now, player))
        {
            if (n.StatusList.Any(st => Ids.Disabling.Contains(st.StatusId))) continue; // witched: no skills
            var a = Bestiary.Get(n.NameId, floor)?.Abilities.FirstOrDefault(TimedBlowUp);
            if (a == null) continue;
            var l = a.AfterPullSeconds - SecondsInFight(n, now);
            if (l < -3 || l >= left) continue;
            due = n; blow = a; left = l;
        }
        if (due == null || blow == null) { EndBlowUpFocus(); return; }

        if (!focusForced) { focusForced = true; SetFocus(true); }
        if (Plugin.TargetManager.Target?.GameObjectId != due.GameObjectId)
            Plugin.TargetManager.Target = due;
        if (blowUpAnnounced.Add(due.GameObjectId))
            Note($"Floor {floor}: {due.En()} blows itself up {blow.AfterPullSeconds}s into the fight: killing it first.");

        var hp = due.MaxHp > 0 ? (float)due.CurrentHp / due.MaxHp : 1f;
        if (left > 10 || hp < 0.1f) return;
        // Nothing worked so far. It can come a second or two before its mark.
        blowUpKills = left <= 7 && (blow.MaxHpShare <= 0 || blow.MaxHpShare >= GameActions.HpRatio - 0.05);
        if (blowUpKills && left <= 4 && RaiseInvuln(now))
            Note($"Floor {floor}: {due.En()} is about to blow itself up, invulnerability up.");
        if (hp < 0.2f || !Config.AutoPomanders) return;
        if (Snap.Count(Pomander.Witching) > 0 && !(Bestiary.Get(due.NameId, floor)?.WitchingImmune ?? false)
            && UsePomanderTracked(Pomander.Witching, now))
            Note($"Floor {floor}: {due.En()} at {hp:P0} with {left:0}s to go: Witching, a frog can't blow itself up.");
        else if (Snap.Count(Pomander.Petrification) > 0 && UsePomanderTracked(Pomander.Petrification, now))
            Note($"Floor {floor}: {due.En()} at {hp:P0} with {left:0}s to go: Petrification, stone can't blow itself up.");
        else if (Snap.Count(Pomander.Rage) > 0 && !GameActions.HasStatus(Ids.KnockbackPenalty) && GameActions.HpRatio >= 0.3f
                 && UsePomanderTracked(Pomander.Rage, now))
            Note($"Floor {floor}: {due.En()} at {hp:P0} with {left:0}s to go: Rage to finish it.");
    }

    private void EndBlowUpFocus()
    {
        if (!focusForced) return;
        focusForced = false;
        if (!DungeonHoldsFocus()) SetFocus(false);
    }

    // ------------------------------------------------------------------ Ice Spikes

    private bool iceSpikesHeld;
    private static readonly Dictionary<uint, bool> iceSpikeIds = [];

    private static bool IsIceSpikes(uint statusId)
    {
        if (iceSpikeIds.TryGetValue(statusId, out var yes)) return yes;
        var name = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English)
            .GetRowOrDefault(statusId)?.Name.ExtractText() ?? string.Empty;
        yes = name.Contains("Ice Spikes", StringComparison.OrdinalIgnoreCase);
        iceSpikeIds[statusId] = yes;
        return yes;
    }

    private static bool HasIceSpikes(IBattleNpc n) => n.StatusList.Any(st => st.StatusId != 0 && IsIceSpikes(st.StatusId));

    /// <summary>Spells don't set the spikes off: casters and healers keep casting.</summary>
    private static bool PhysicalAttacker(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
        => player.ClassJob.Value.Abbreviation.ExtractText() is not ("BLM" or "THM" or "SMN" or "ACN" or "RDM" or "PCT"
            or "BLU" or "WHM" or "CNJ" or "SCH" or "SGE" or "AST");

    /// <summary>
    /// The Imp's Ice Spikes (Maygi: "click off the mob for the duration"): another monster to hit if there is one,
    /// otherwise no target and VBM held until it wears off. Not when our HP needs VBM's healing more.
    /// </summary>
    private void HoldOffIceSpikes(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead || !GameActions.InCombat || Snap.IsBossFloor || floor < 151
            || GameActions.HpRatio < 0.4f || !PhysicalAttacker(player))
        { EndIceSpikes(); return; }

        var fight = TrackFightTimes(now, player);
        var spiked = fight.Where(HasIceSpikes).ToList();
        if (spiked.Count == 0) { EndIceSpikes(); return; }

        var other = fight.FirstOrDefault(n => !HasIceSpikes(n) && n.IsTargetable);
        if (other != null)
        {
            EndIceSpikes();
            if (Plugin.TargetManager.Target is IBattleNpc t && HasIceSpikes(t))
                Plugin.TargetManager.Target = other;
            return;
        }
        if (!iceSpikesHeld)
        {
            iceSpikesHeld = true;
            Halt("ice spikes", true);
            Note($"Floor {floor}: {spiked[0].En()} put up Ice Spikes, holding off until they're gone.");
            Explain($"No attacks for now: {spiked[0].En()} has Ice Spikes up, and hitting it hurts us.");
        }
        if (Plugin.TargetManager.Target != null) ClearTarget();
    }

    private void EndIceSpikes()
    {
        if (!iceSpikesHeld) return;
        iceSpikesHeld = false;
        Halt("ice spikes", false);
    }
}
