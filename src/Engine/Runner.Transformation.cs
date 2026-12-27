using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>What a transformation is worth, and who started it.</summary>
public static class TransformationRule
{
    /// <summary>The form for kills does nothing to a boss, nor on a floor with knockbacks disabled.</summary>
    public static bool Useless(bool formForKills, bool bossFloor, bool knockbackPenalty) => formForKills && (bossFloor || knockbackPenalty);

    /// <summary>
    /// HP under which we go back to normal to heal. In a fight the form for kills stays longer: it's what ends the fight. Left at 40%,
    /// half of those taken between 40% and 50% were gone within a second or so, wasted.
    /// </summary>
    public static float LeaveUnder(bool formForKills, bool inCombat) => formForKills && inCombat ? 0.25f : 0.4f;

    /// <summary>One left the bag as we transformed, and we hadn't asked for it: VBM's Auto-poms or the player used it.</summary>
    public static bool NotOurs(DateTime leftBag, DateTime transformed, DateTime? asked)
        => (leftBag - transformed).Duration() < TimeSpan.FromSeconds(5) && (asked == null || leftBag - asked > TimeSpan.FromSeconds(10));
}

/// <summary>
/// The dungeon's transformations (the profile's list). In the one made for kills (Rage's manticore, Dread's
/// dreadnaught: a couple of hits for anything but a boss) there's nothing to walk round, it just kills them: no
/// detours round sleeping monsters, no sneaking past sound aggro, and VBM may pull as many as it meets.
/// </summary>
public sealed unsafe partial class Runner
{
    private const int KillFormPull = 10;
    private bool killFormPullApplied;

    /// <summary>Transformed, and the last transformation we took is the one for kills.</summary>
    private bool InKillForm => GameActions.HasStatus(Ids.VotiveForm) || (Dungeon.Current.KillTransformation is { } kill && CurrentTransformation == kill);

    /// <summary>Which transformation we're in: the last one taken, while transformed. Null when not transformed.</summary>
    private Pomander? CurrentTransformation
    {
        get
        {
            if (!GameActions.Transformed) return null;
            Pomander? last = null;
            var when = DateTime.MinValue;
            foreach (var p in Dungeon.Current.Transformations)
                if (pomanderLastUsed.TryGetValue(p, out var at) && at > when) { when = at; last = p; }
            return last;
        }
    }

    private readonly System.Collections.Generic.Dictionary<Pomander, int> formCounts = [];
    private readonly System.Collections.Generic.Dictionary<Pomander, DateTime> formLeftBag = [];
    private DateTime? transformedAt;

    /// <summary>Which form we're in when it wasn't us who used the pomander: the one that left the bag as we transformed.</summary>
    private void NoticeForm(DateTime now)
    {
        foreach (var p in Dungeon.Current.Transformations)
        {
            var count = Snap.Count(p);
            if (formCounts.TryGetValue(p, out var before) && count == before - 1) formLeftBag[p] = now;
            formCounts[p] = count;
        }
        if (!GameActions.Transformed) { transformedAt = null; return; }
        transformedAt ??= now;
        foreach (var (p, left) in formLeftBag)
        {
            if (!TransformationRule.NotOurs(left, transformedAt.Value, pomanderLastUsed.TryGetValue(p, out var asked) ? asked : null)) continue;
            pomanderLastUsed[p] = left;
            Plugin.Log.Info("Floor {Floor}: {Pomander} was used, not by us (VBM's Auto-poms, or by hand)", floor, p);
        }
    }

    private DateTime lastTransformOff = DateTime.MinValue;

    /// <summary>
    /// Back to normal form: low on HP on any floor (VBM transforms too), to heal, and in the form for kills where it's
    /// useless: at a boss, which takes next to nothing from it, and with knockbacks disabled. It can't drink either. A
    /// votive's form also ends for a coffer close by, once the way out is open.
    /// </summary>
    private void LeaveUselessForm(DateTime now)
    {
        NoticeForm(now);
        // What a votive's form does with knockbacks disabled isn't known: it stays.
        var noKnockback = GameActions.HasStatus(Ids.KnockbackPenalty) && !GameActions.HasStatus(Ids.VotiveForm);
        var useless = TransformationRule.Useless(InKillForm, Snap.IsBossFloor, noKnockback);
        var forCoffer = !useless && GameActions.HasStatus(Ids.VotiveForm) && !Snap.IsBossFloor
                        && VotiveRule.FormDone(Snap.PassageActive, GameActions.InCombat, floorOverdue || behindSchedule, CofferForUs());
        if (!GameActions.Transformed || (GameActions.HpRatio >= TransformationRule.LeaveUnder(InKillForm, GameActions.InCombat) && !useless && !forCoffer) || GameActions.IsDead
            || now - lastTransformOff < TimeSpan.FromSeconds(1)) return;
        lastTransformOff = now;
        if (FFXIVClientStructs.FFXIV.Client.Game.StatusManager.ExecuteStatusOff(GameActions.HasStatus(Ids.VotiveForm) ? Ids.VotiveForm : Ids.Transfigured))
            Note(useless
                ? Snap.IsBossFloor ? $"Floor {floor}: still transformed at the boss, back to normal form for the fight."
                    : $"Floor {floor}: knockbacks are disabled here and this form kills nothing, back to normal form."
                : forCoffer ? $"Floor {floor}: the way out is open and a coffer is close, back to normal form to open it."
                : $"Floor {floor}: HP {GameActions.HpRatio:P0} while transformed, back to normal form to heal.");
    }

    /// <summary>A gold coffer or a silver one of use close by, with no monster asleep next to it.</summary>
    private bool CofferForUs()
        => Plan is { OpenChests: true } && GameActions.Player is { } player && Plugin.ObjectTable
            .Any(o => (o.BaseId == Dungeon.Current.GoldCoffer || (o.BaseId == Dungeon.Current.SilverCoffer && !SilverUseless(o) && !SilverTooRisky(player)))
                      && o.IsTargetable && Vector3.Distance(o.Position, player.Position) < DropReach
                      && !coffersGivenUp.Any(p => GameActions.FlatDistance(p, o.Position) < GivenUpAround)
                      && SleepersAround(o.Position, GuardRadius).Count == 0);

    private void TransformForKills()
    {
        var on = InKillForm && !Snap.IsBossFloor;
        if (on == killFormPullApplied) return;
        killFormPullApplied = on;
        if (on)
        {
            Vbm.Set("AutoDDConfig", "MaxPull", KillFormPull.ToString());
            Plugin.Log.Info("Floor {Floor}: {Form} on: no walking round monsters, VBM pulls what it meets", floor,
                Dungeon.Current.KillTransformation is { } form ? Palace.Name(form) : "a votive's form");
        }
        else ApplyPlan(); // the floor plan's pull limit back
    }
}
