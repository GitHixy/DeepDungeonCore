using AutoPalace.Dungeons;
using System;
using AutoPalace.Game;

namespace AutoPalace.Engine;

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

    private DateTime lastTransformOff = DateTime.MinValue;

    /// <summary>
    /// Back to normal form: under 40% HP on any floor (VBM transforms too), to heal, and at a boss with the form for
    /// kills still on from the floor before, since a boss takes next to nothing from it and it can't drink.
    /// </summary>
    private void LeaveUselessForm(DateTime now)
    {
        var atBoss = Snap.IsBossFloor && InKillForm;
        if (!GameActions.Transformed || (GameActions.HpRatio >= 0.4f && !atBoss) || GameActions.IsDead
            || now - lastTransformOff < TimeSpan.FromSeconds(1)) return;
        lastTransformOff = now;
        if (FFXIVClientStructs.FFXIV.Client.Game.StatusManager.ExecuteStatusOff(GameActions.HasStatus(Ids.VotiveForm) ? Ids.VotiveForm : Ids.Transfigured))
            Note(atBoss
                ? $"Floor {floor}: still transformed at the boss, back to normal form for the fight."
                : $"Floor {floor}: HP {GameActions.HpRatio:P0} while transformed, back to normal form to heal.");
    }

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
