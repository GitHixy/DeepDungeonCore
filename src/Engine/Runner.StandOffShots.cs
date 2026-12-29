using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>Standing off from the monster we fight, a melee job attacks from where it is instead of waiting (<see cref="RangedTracks"/>).</summary>
public sealed partial class Runner
{
    private RangedTracks.Shot? standOffShot;

    private void ShootWhileStandingOff()
    {
        RangedTracks.Shot? want = null;
        if (GameActions.Player is { } player && GameActions.InCombat && !GameActions.IsDead && !GameActions.Transformed && !dodgeHeld
            && Plugin.TargetManager.Target is IBattleNpc { IsDead: false } target && GameActions.IsEnemy(target) && InFight(target))
            want = RangedTracks.Wanted(player.ClassJob.RowId, KeptAtRange(target), dragHeld, Navmesh.Busy,
                Vector3.Distance(player.Position, target.Position) <= ReachOf(player, target));
        if (want == standOffShot) return;
        EndStandOffShots();
        if (want is not { } shot) return;
        var ok = false;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            ok |= Vbm.SetTransient(preset, shot.Module, shot.Track, shot.Option);
        // Refused or not, asked once a wait.
        standOffShot = shot;
        Plugin.Log.Debug("Floor {Floor}: attacking from range while it isn't in reach: {Ok}", floor, ok);
    }

    private void EndStandOffShots()
    {
        if (standOffShot is not { } shot) return;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            Vbm.ClearTransient(preset, shot.Module, shot.Track);
        standOffShot = null;
    }
}
