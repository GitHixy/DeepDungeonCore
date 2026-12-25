using System;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace AutoPalace.Engine;

/// <summary>
/// After a Concealment neither monsters nor traps notice us, until we act or something hits us. Used for the way out: past
/// the monsters asleep on it and onto the passage, with no coffer, rest or pull in between that would end it.
/// </summary>
public sealed partial class Runner
{
    /// <summary>How long we count on it, and how far the passage may be to get there in that time.</summary>
    private const double UnseenLasts = 18;
    private const float UnseenWalk = 70f;
    private DateTime foughtAt = DateTime.MinValue;
    private DateTime unseenNotedFor = DateTime.MinValue;

    private bool Unseen(DateTime now)
        => pomanderLastUsed.TryGetValue(Pomander.Concealment, out var at) && at >= floorStart && foughtAt < at
           && (now - at).TotalSeconds < UnseenLasts;

    /// <summary>Monsters asleep by the open passage or on the way to it, too many to walk past: a Concealment saves pulling them.</summary>
    private int GuardsAhead(IPlayerCharacter player)
    {
        if (!Snap.PassageActive || Snap.IsBossFloor || GameActions.InCombat || UnsureExit) return 0;
        var passage = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
        return passage == null || GameActions.FlatDistance(passage.Position, player.Position) > UnseenWalk ? 0 : GuardsOfTheWayOut(player).Guards.Count;
    }

    /// <summary>Between fights: true while walking to the open passage unseen.</summary>
    private bool WalkOutUnseen(DateTime now, IPlayerCharacter player)
    {
        if (!Unseen(now) || !Snap.PassageActive || Snap.IsBossFloor) return false;
        var passage = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
        // On it, the ordinary wait for the transference takes over.
        if (passage == null || GameActions.FlatDistance(passage.Position, player.Position) < 2.2f) return false;

        ReleaseRecoveryHold();
        EndSeek();
        EndLookout();
        EndDrop(retry: true);
        EndCairnCoffer();
        EndLure();
        BlockChests(true);
        UpdateTrapAvoidance(now);
        KeepPassageSafe(now);
        TrySprint(now);
        NoteUnseenTime(now);
        SetStep(Phase.Exploring, $"Floor {floor}: to {PassageWalk}, unseen");
        if (!Navmesh.Busy && !SafeNavBusy && safeWaitFor == null && ActionReady(1))
            SafeMoveTo(passage.Position, PassageWalk, now, optional: true, fewTrapsOk: true);
        return true;
    }

    /// <summary>Once a Concealment: what the game puts on us, and for how long.</summary>
    private void NoteUnseenTime(DateTime now)
    {
        var used = pomanderLastUsed[Pomander.Concealment];
        if (unseenNotedFor == used || now - used < TimeSpan.FromSeconds(1.5)) return;
        unseenNotedFor = used;
        Plugin.Log.Info("Floor {Floor}: unseen, our statuses: {Statuses}", floor, string.Join(", ", GameActions.Player!.StatusList
            .Where(s => s.StatusId != 0 && s.RemainingTime is > 0 and < 120)
            .Select(s => $"{s.GameData.ValueNullable?.Name.ExtractText()}#{s.StatusId} {s.RemainingTime:F0} s")));
    }
}
