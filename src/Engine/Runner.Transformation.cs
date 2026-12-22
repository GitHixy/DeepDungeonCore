using AutoPalace.Dungeons;
using System;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>
/// The dungeon's transformations (the profile's list). In the one made for kills (Rage's manticore, Dread's
/// dreadnaught: a couple of hits for anything but a boss) there's nothing to walk round, it just kills them: no
/// detours round sleeping monsters, no sneaking past sound aggro, and VBM may pull as many as it meets.
/// </summary>
public sealed partial class Runner
{
    private const int KillFormPull = 10;
    private bool killFormPullApplied;

    /// <summary>Transformed, and the last transformation we took is the one for kills.</summary>
    private bool InKillForm => Dungeon.Current.KillTransformation is { } kill && CurrentTransformation == kill;

    /// <summary>Which transformation we're in: the last one taken, while transformed. Null when not transformed.</summary>
    private Pomander? CurrentTransformation
    {
        get
        {
            if (!GameActions.HasStatus(Ids.Transfigured)) return null;
            Pomander? last = null;
            var when = DateTime.MinValue;
            foreach (var p in Dungeon.Current.Transformations)
                if (pomanderLastUsed.TryGetValue(p, out var at) && at > when) { when = at; last = p; }
            return last;
        }
    }

    private void TransformForKills()
    {
        var on = InKillForm && !Snap.IsBossFloor;
        if (on == killFormPullApplied) return;
        killFormPullApplied = on;
        if (on)
        {
            Vbm.Set("AutoDDConfig", "MaxPull", KillFormPull.ToString());
            Plugin.Log.Info("Floor {Floor}: {Form} on: no walking round monsters, VBM pulls what it meets", floor, Palace.Name(Dungeon.Current.KillTransformation!.Value));
        }
        else ApplyPlan(); // the floor plan's pull limit back
    }
}
