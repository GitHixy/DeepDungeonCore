using System;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Learning;

namespace AutoPalace.Engine;

/// <summary>
/// The decisions, written into the floor's recording with what they were taken on: EchoAI learns from them. Nothing
/// here decides anything.
/// </summary>
public sealed unsafe partial class Runner
{
    private int notedPull = -1;
    private bool notedRest;
    private DateTime lastStateLook = DateTime.MinValue;

    private void ForgetDecisions()
    {
        notedPull = -1;
        notedRest = false;
        lastStateLook = DateTime.MinValue;
    }

    /// <summary>Each tick, before the recorder's own: the choices that last, and what there is to choose with.</summary>
    private void WatchDecisions(DateTime now)
    {
        if (!fightRecorder.Recording) return;
        if (now - lastStateLook >= TimeSpan.FromSeconds(0.5))
        {
            lastStateLook = now;
            fightRecorder.State(StateNow());
        }
        if (TankPacks && lastTankPull >= 0 && lastTankPull != notedPull) NoteChoice(ChoiceTopic.Pull, notedPull = lastTankPull);
        if (holdingForRecovery != notedRest) NoteChoice(ChoiceTopic.Rest, (notedRest = holdingForRecovery) ? 1 : 0);
    }

    private void NoteChoice(ChoiceTopic topic, int value)
    {
        if (fightRecorder.Recording) fightRecorder.Choice(topic, value, StateNow());
    }

    private DecisionState StateNow()
    {
        if (GameActions.Player is not { } player) return default;
        var (_, big, _) = TankKit(player.ClassJob.RowId, player.Level);
        var flags = StateFlags.None;
        if (big != 0 && IsReady(Rampart)) flags |= StateFlags.Rampart;
        if (IsReady(big)) flags |= StateFlags.BigDefensive;
        if (IsReady(InvulnFor(player.ClassJob.RowId, player.Level))) flags |= StateFlags.Invulnerable;
        if (GameActions.ItemsBlocked) flags |= StateFlags.ItemsBlocked;
        if (HeadingOut) flags |= StateFlags.HeadingOut;
        if (TrapsKnown) flags |= StateFlags.TrapsKnown;
        return new DecisionState
        {
            Level = player.Level,
            Weapon = Snap.WeaponLevel,
            Armor = Snap.ArmorLevel,
            InstantPotions = InstantPotions.Count,
            RegenPotions = GameActions.ItemCount(Dungeon.Current.PotionItem),
            PotionIn = (int)MathF.Ceiling(GameActions.ItemRecastLeft(InstantPotions.Next.Id)),
            SetSeconds = (int)SetTime.TotalSeconds,
            Passage = Snap.PassageProgress,
            Flags = flags,
            Pomanders = DecisionState.Pack(Snap.Pomanders),
            Stones = (Snap.Stones[0], Snap.Stones[1], Snap.Stones[2]),
        };
    }

    private static bool IsReady(uint action) => action != 0 && GameActions.Unlocked(action) && RecastLeft(action) <= 0f;
}
