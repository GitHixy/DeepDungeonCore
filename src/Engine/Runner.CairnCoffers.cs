using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Once the Cairn is open, VBM heads straight for it and walks past coffers lying right next to it.
/// A gold coffer (pomanders) or a silver one (aetherpool) a few yards from the Cairn is worth the
/// seconds: walk there around the traps and the sleeping monsters, open it, then on to the Cairn.
/// Not when the set is short of time, on boss floors or in a fight; each coffer gets one go.
/// </summary>
public sealed partial class Runner
{
    private const float CofferNearCairn = 15f;
    private const float CofferReach = 2.5f;

    private readonly HashSet<ulong> cairnCoffersTried = [];
    /// <summary>Where we were stuck, often on the way to a coffer: the ones around there are left alone.</summary>
    private readonly List<Vector3> coffersGivenUp = [];
    private const float GivenUpAround = 20f;
    /// <summary>VBM opens no more coffers on this floor since we got stuck: the ones away from there are ours to open.</summary>
    private bool chestsOffStuck;
    private ulong cairnCoffer;
    private DateTime cairnCofferSince = DateTime.MinValue;
    private DateTime cairnCofferInteract = DateTime.MinValue;

    private void ResetCairnCoffers()
    {
        EndCairnCoffer();
        cairnCoffersTried.Clear();
        coffersGivenUp.Clear();
        chestsOffStuck = false;
    }

    private void EndCairnCoffer()
    {
        if (cairnCoffer == 0) return;
        cairnCoffer = 0;
        Halt("coffer", false);
    }

    /// <summary>Out of combat, Cairn open: true while busy with a coffer next to it.</summary>
    private bool CairnCoffer(DateTime now, IGameObject cairn)
    {
        var player = GameActions.Player;
        if (player == null || behindSchedule || Snap.IsBossFloor || !(chestsOffStuck || (Plan?.OpenChests ?? false))
            || GameActions.Transformed)
        {
            EndCairnCoffer();
            return false;
        }

        IGameObject? coffer = null;
        if (cairnCoffer != 0)
        {
            coffer = Plugin.ObjectTable.SearchById(cairnCoffer);
            // Opened (it goes untargetable), gone, a full stack we leave in it (it would be
            // reopened over and over), or taking too long: done with it.
            if (overcapLeftAt >= cairnCofferSince)
            {
                Plugin.Log.Debug("Floor {Floor}: the coffer by the Cairn holds a pomander we're full on, leaving it", floor);
                EndCairnCoffer();
                return false;
            }
            if (coffer == null || !coffer.IsTargetable || now - cairnCofferSince > TimeSpan.FromSeconds(25))
            {
                Plugin.Log.Debug("Floor {Floor}: coffer by the Cairn {State}", floor, coffer == null || !coffer.IsTargetable ? "opened" : "given up");
                EndCairnCoffer();
                return false;
            }
        }
        else
        {
            var zones = SleepingZones(player.Position, cairn.Position);
            coffer = Plugin.ObjectTable
                .Where(o => (o.BaseId == Dungeon.Current.GoldCoffer || o.BaseId == Dungeon.Current.SilverCoffer) && o.IsTargetable
                            && !SilverUseless(o) && !(o.BaseId == Dungeon.Current.SilverCoffer && SilverTooRisky(player))
                            && !cairnCoffersTried.Contains(o.GameObjectId) && !packedCoffersLeft.Contains(o.GameObjectId)
                            && SleepersAround(o.Position, GuardRadius).Count < CofferGuards
                            && GameActions.FlatDistance(o.Position, cairn.Position) <= CofferNearCairn
                            && GameActions.FlatDistance(o.Position, player.Position) <= 35f
                            // Not where it would wake someone.
                            && !zones.Any(z => InZone(z, o.Position)))
                .OrderBy(o => GameActions.FlatDistance(o.Position, player.Position))
                .FirstOrDefault();
            if (coffer == null) return false;
            cairnCoffersTried.Add(coffer.GameObjectId);
            cairnCoffer = coffer.GameObjectId;
            cairnCofferSince = now;
            // Left over from another walk, it would turn this one down before any path was looked for.
            safeOptionalFailed = false;
            Halt("coffer", true);
            Note($"Floor {floor}: a {(coffer.BaseId == Dungeon.Current.GoldCoffer ? "gold" : "silver")} coffer {GameActions.FlatDistance(coffer.Position, cairn.Position):F0} y from the {Dungeon.Current.PassageName}, opening it on the way.");
            Explain($"A coffer near the {Dungeon.Current.PassageName}: opening it on the way out.");
        }

        var d = GameActions.FlatDistance(coffer!.Position, player.Position);
        SetStep(Phase.Exploring, $"Floor {floor}: coffer by the {Dungeon.Current.PassageName} ({d:F0} y)");
        if (d > CofferReach)
        {
            // No trap-free way there: not worth a pomander or a trap.
            if (safeOptionalFailed)
            {
                safeOptionalFailed = false;
                Plugin.Log.Debug("Floor {Floor}: no trap-free way to the coffer by the Cairn, skipping it", floor);
                EndCairnCoffer();
                return false;
            }
            if (!Navmesh.Busy && !SafeNavBusy && ActionReady(2))
                SafeMoveTo(coffer.Position, PassageCofferWalk, now, optional: true);
            return true;
        }

        if (Navmesh.Busy) Navmesh.Stop();
        // HP lost on the way: it could blow up.
        if (coffer.BaseId == Dungeon.Current.SilverCoffer && SilverTooRisky(player))
        {
            Plugin.Log.Debug("Floor {Floor}: HP {Hp:P0}, not enough for the silver coffer by the Cairn", floor, GameActions.HpRatio);
            EndCairnCoffer();
            return false;
        }
        if (OvercapPending) return true;
        if (now - cairnCofferInteract > TimeSpan.FromSeconds(2) && GameActions.Ready && !GameActions.Occupied)
        {
            cairnCofferInteract = now;
            GameActions.Interact(coffer);
        }
        return true;
    }
}
