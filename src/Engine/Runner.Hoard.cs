using AutoPalace.Dungeons;
using System;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// The Accursed Hoard: a Pomander of Intuition shows where it's buried. Walk there (around the
/// traps), dig it up, then carry on to the Cairn. VBM doesn't go for it on its own.
/// Skipped on boss floors, with a nearly full inventory (the reward would be lost) and after 45s, fights not counted.
/// </summary>
public sealed unsafe partial class Runner
{
    private const float HoardReach = 2f;

    private DateTime hoardSince = DateTime.MinValue;
    private DateTime hoardLook = DateTime.MinValue;
    private bool hoardDone;
    private bool hoardActive;
    private int hoardDigs;

    /// <summary>Where we stood when every way to the hoard passed a possible trap: looked for again from elsewhere.</summary>
    private Vector3? hoardNoWayFrom;
    private int hoardNoWays;

    private void ResetHoard()
    {
        hoardSince = DateTime.MinValue;
        hoardDone = false;
        hoardActive = false;
        hoardDigs = 0;
        hoardNoWayFrom = null;
        hoardNoWays = 0;
    }

    private static IGameObject? FindHoard()
    {
        var player = GameActions.Player;
        if (player == null) return null;
        IGameObject? best = null;
        var bestDist = float.MaxValue;
        foreach (var o in Plugin.ObjectTable)
        {
            if (o.BaseId != Dungeon.Current.HoardObject
                && !o.En().Contains("Accursed Hoard", StringComparison.OrdinalIgnoreCase)) continue;
            var d = GameActions.FlatDistance(o.Position, player.Position);
            if (d < bestDist)
            {
                bestDist = d;
                best = o;
            }
        }
        return best != null && bestDist < 100f ? best : null;
    }

    /// <summary>Shown, not dug up nor given up, and we're going for it.</summary>
    private bool HoardAhead => !hoardDone && hoardNoWayFrom == null && Config.DigHoard && !Snap.IsBossFloor && !behindSchedule && hoardDugAt < floorStart
                               && pomanderTookEffect.Contains(Pomander.Intuition) && FindHoard() != null;

    /// <summary>Out of combat, before the Cairn: true while busy with the hoard.</summary>
    private bool UpdateHoard(DateTime now)
    {
        // Not called during a fight: the time it took is given back.
        if (hoardSince != DateTime.MinValue && now - hoardLook > TimeSpan.FromSeconds(1)) hoardSince += now - hoardLook;
        hoardLook = now;
        // Dug up in passing, during a fight or transformed: its spot can stay in the object table.
        if (hoardDugAt >= floorStart) hoardDone = true;
        // Only once a Pomander of Intuition went through: the hoard object can be in the table
        // before that, and wandering the floor for it unrevealed isn't worth it.
        // Behind schedule the set comes first: a late dig can run the set's clock out.
        if (hoardDone || !Config.DigHoard || Snap.IsBossFloor || behindSchedule || !pomanderTookEffect.Contains(Pomander.Intuition))
            return EndHoard();

        // A transformation lasts seconds and is there for the kills: the hoard waits until it ends.
        // Not given up, and its 45s don't run meanwhile.
        if (Transformation != null || GameActions.HasStatus(Ids.Transfigured))
        {
            if (hoardSince != DateTime.MinValue) hoardSince = now;
            return EndHoard();
        }

        var hoard = FindHoard();
        if (hoard == null)
        {
            // Gone after we went for it: dug up.
            if (hoardActive)
            {
                Note($"Floor {floor}: Accursed Hoard dug up.");
                hoardDone = true;
            }
            return EndHoard();
        }

        // The floor's kills take us round it: the way may be clear from another side.
        if (hoardNoWayFrom is { } from)
        {
            if (GameActions.FlatDistance(from, GameActions.Player!.Position) < 20f) return EndHoard();
            hoardNoWayFrom = null;
            safeOptionalFailed = false;   // another walk's, since then
            hoardSince = now;
        }

        if (hoardSince == DateTime.MinValue)
        {
            hoardSince = now;
            var free = GameActions.FreeBagSlots();
            if (free < 3)
            {
                Note($"Floor {floor}: Accursed Hoard here, but only {free} free inventory slots: leaving it (the reward would be lost).");
                hoardDone = true;
                return EndHoard();
            }
            Note($"Floor {floor}: Accursed Hoard spotted ({GameActions.DistanceTo(hoard.Position):F0} y), digging it up first.");
        }

        if (safeOptionalFailed)
        {
            safeOptionalFailed = false;
            hoardDone = ++hoardNoWays >= 5;
            hoardNoWayFrom = GameActions.Player!.Position;
            if (hoardDone) Note($"Floor {floor}: no trap-free way to the Accursed Hoard from anywhere we've been, leaving it.");
            else if (hoardNoWays == 1) Note($"Floor {floor}: no trap-free way to the Accursed Hoard from here, looking again on the way.");
            return EndHoard();
        }
        if (now - hoardSince > TimeSpan.FromSeconds(45) || hoardDigs >= 3)
        {
            Note($"Floor {floor}: couldn't get to the Accursed Hoard, moving on.");
            hoardDone = true;
            return EndHoard();
        }

        hoardActive = true;
        SetStep(Phase.Exploring, $"Floor {floor}: to the Accursed Hoard ({GameActions.DistanceTo(hoard.Position):F0} y)");
        watchSince = DateTime.MinValue;

        var dist = GameActions.FlatDistance(hoard.Position, GameActions.Player!.Position);
        if (dist > HoardReach)
        {
            if (!Navmesh.Busy && !SafeNavBusy && ActionReady(3))
            {
                ClearTarget();
                SafeMoveTo(hoard.Position, "the Accursed Hoard", now, optional: true);
            }
            return true;
        }

        if (Navmesh.Busy) Navmesh.Stop();
        // Usually it's dug up just by standing there; if it's an object to use, use it.
        if (hoard.IsTargetable && GameActions.Ready && !GameActions.Occupied && ActionReady(2.5))
        {
            hoardDigs++;
            GameActions.Interact(hoard);
        }
        return true;
    }

    private bool EndHoard()
    {
        hoardActive = false;
        return false;
    }
}
