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

    /// <summary>Arm's Length or Surecast just before a boss's push or a timed draw-in they stop (the Wisent's, 30s in).</summary>
    private void KnockbackGuard(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead || !GameActions.InCombat
            || GameActions.HasStatus(Ids.Transfigured) || GameActions.HasStatus(Ids.KnockbackPenalty)
            || now - lastKnockbackGuard < TimeSpan.FromSeconds(1)) return;
        if (Snap.IsBossFloor)
        {
            // Both last 6s: late enough to cover the push, early enough that VBM doesn't walk off to a spot for it.
            var push = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => GameActions.IsEnemy(n) && n.IsCasting
                && Dungeon.Current.KnockbackCasts.Contains(n.CastActionId) && n.TotalCastTime - n.CurrentCastTime is > 0.2f and <= 4.8f);
            if (push != null && !ImmuneFor(push.TotalCastTime - push.CurrentCastTime + 1f)) StandFirm(push, push.CastActionId, now, player);
            return;
        }
        foreach (var n in TrackFightTimes(now, player))
        {
            var pull = Bestiary.Get(n.NameId, floor)?.Abilities.FirstOrDefault(StoppedByKnockbackImmunity);
            if (pull == null) continue;
            var into = SecondsInFight(n, now);
            if (into < pull.AfterPullSeconds - 3 || into > pull.AfterPullSeconds + 0.5) continue;
            StandFirm(n, pull.ActionId, now, player);
            return;
        }
    }

    /// <summary>Inner Release's own immunity still up that long from now: Arm's Length keeps for the next one.</summary>
    private static bool ImmuneFor(float seconds)
        => GameActions.Player?.StatusList.Any(s => s.StatusId == Ids.InnerStrength && s.RemainingTime >= seconds) ?? false;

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

    /// <summary>
    /// Slimes and Bombs (Maygi: "will instantly explode ... if not killed in time"): the target from the moment they
    /// join, held there (VBM would switch to the closest); still healthy 10s before the mark, Witching (a frog
    /// can't use its skills), or Rage (one hit). One left alone because it wasn't the target goes off.
    /// </summary>
    private void KillBlowUpsInTime(DateTime now)
    {
        if (now - lastBlowUpCheck < TimeSpan.FromSeconds(0.3)) return;
        lastBlowUpCheck = now;
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead || !GameActions.InCombat || Snap.IsBossFloor || GameActions.HasStatus(Ids.Transfigured))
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
        if (left > 10 || hp < 0.2f || !Config.AutoPomanders) return;
        if (Snap.Count(Pomander.Witching) > 0 && !(Bestiary.Get(due.NameId, floor)?.WitchingImmune ?? false)
            && UsePomanderTracked(Pomander.Witching, now))
            Note($"Floor {floor}: {due.En()} at {hp:P0} with {left:0}s to go: Witching, a frog can't blow itself up.");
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
