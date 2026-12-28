using System;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace AutoPalace.Engine;

/// <summary>
/// After a Concealment neither monsters nor traps notice us, until we act or something hits us. Used for the way out: past
/// the monsters asleep on it and onto the passage. VBM is off and nothing is used on the way: any action would end it.
/// </summary>
public sealed partial class Runner
{
    private const string UnseenHalt = "unseen";
    /// <summary>It lasts a minute. The passage no farther than this, for the walk and the transference.</summary>
    private const float UnseenWalk = 120f;
    private DateTime foughtAt = DateTime.MinValue;

    /// <summary>From the moment we ask for it: the status takes a moment to come.</summary>
    private bool Unseen(DateTime now)
        => pomanderLastUsed.TryGetValue(Pomander.Concealment, out var at) && at >= floorStart && foughtAt < at && at > vanishedForCoffer
           && (now - at < TimeSpan.FromSeconds(2) || GameActions.HasStatus(Ids.Vanished));

    /// <summary>Monsters asleep by the open passage or on the way to it, too many to walk past: a Concealment saves pulling them.</summary>
    private int GuardsAhead(IPlayerCharacter player)
    {
        if (!Snap.PassageActive || Snap.IsBossFloor || GameActions.InCombat || UnsureExit) return 0;
        var passage = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
        return passage == null || GameActions.FlatDistance(passage.Position, player.Position) > UnseenWalk ? 0 : GuardsOfTheWayOut(player).Guards.Count;
    }

    /// <summary>Between fights: true from the Concealment to the next floor, or until something ends it.</summary>
    private bool WalkOutUnseen(DateTime now, IPlayerCharacter player)
    {
        var passage = Unseen(now) && Snap.PassageActive && !Snap.IsBossFloor
            ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) : null;
        if (passage == null)
        {
            Halt(UnseenHalt, false);
            return false;
        }

        if (!halts.Contains(UnseenHalt))
        {
            // The pull it replaces had a target, a walk to it and VBM set to fight.
            pullingGuard = false;
            ReleaseRecoveryHold();
            EndSeek();
            EndLookout();
            EndDrop(retry: true);
            EndCairnCoffer();
            EndLure();
            Halt(UnseenHalt, true);
            Navmesh.Stop();
            safeTask = null;
            roundWalls = null;
            bestPath = null;
        }
        if (Plugin.TargetManager.Target != null) ClearTarget();
        watchSince = DateTime.MinValue;
        areaSince = DateTime.MinValue;
        UpdateTrapAvoidance(now);

        var d = GameActions.FlatDistance(passage.Position, player.Position);
        SetStep(Phase.Exploring, d < 2.2f ? $"Floor {floor}: on {PassageWalk}, unseen" : $"Floor {floor}: to {PassageWalk}, unseen");
        if (d < 0.7f)
        {
            if (Navmesh.Busy) Navmesh.Stop();
        }
        else if (GameActions.HasStatus(Ids.Vanished) && !Navmesh.Busy && !SafeNavBusy && safeWaitFor == null && ActionReady(1))
        {
            if (d < 2.2f) Navmesh.MoveTo(passage.Position);
            else SafeMoveTo(passage.Position, PassageWalk, now, optional: true, fewTrapsOk: true);
        }
        return true;
    }
}
