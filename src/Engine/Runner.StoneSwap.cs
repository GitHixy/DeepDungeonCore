using System;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.Chat;

namespace AutoPalace.Engine;

/// <summary>
/// Three stones held and a silver coffer with another one: the game says so and the coffer stays. Using a spare one clears
/// the floor, and the coffer's takes its place.
/// </summary>
public sealed partial class Runner
{
    /// <summary>The game's "you cannot carry any more" for magicite (VBM reads the same row), and the one that came after it.</summary>
    private const uint StoneFullLog = 9208, LaterStoneFullLog = 10287;

    private DateTime stoneFullAt = DateTime.MinValue;
    private DateTime stoneRoomAt = DateTime.MinValue;
    private ulong stoneFullCoffer;
    private int stoneFullFloor;

    /// <summary>With the way out still far enough from open for a cleared floor to be worth something.</summary>
    private bool CanSwapStone
        => StoneSwapRule.Can(Snap.Stones.Count(s => s == 0), Snap.Stones.Any(Dungeon.Current.StoneIsSpare), Run?.Kind == RunKind.Title && Config.AutoPomanders,
               stoneUsed != 0 || stoneTries >= StoneTriesAllowed, Snap.PassageActive, Snap.PassageProgress)
           && !Snap.IsBossFloor && !GameActions.HasAnyStatus(Ids.StonePenalties);

    private bool StoneRoomWanted
        => stoneFullFloor == floor && DateTime.UtcNow - stoneFullAt < TimeSpan.FromSeconds(30) && (CanSwapStone || stoneAsked != null)
           && GameActions.Player is { } me && Plugin.ObjectTable.SearchById(stoneFullCoffer) is { IsTargetable: true } coffer
           && GameActions.FlatDistance(coffer.Position, me.Position) < 10f;

    /// <summary>At the coffer: no opening while one is about to be used, nor while its animation plays.</summary>
    private bool StoneSwapPending(ulong coffer)
        => coffer == stoneFullCoffer && (StoneRoomWanted || DateTime.UtcNow - stoneRoomAt < CofferAfterPomander);

    private void OnStoneFullLogMessage(ILogMessage message)
    {
        // Each plugin of the family hears every dungeon's messages.
        if (message.LogMessageId is not (StoneFullLog or LaterStoneFullLog) || !Snap.InPalace || GameActions.Player is not { } me) return;
        stoneFullAt = DateTime.UtcNow;
        stoneFullFloor = floor;
        stoneFullCoffer = Plugin.ObjectTable.Where(o => o.BaseId == Dungeon.Current.SilverCoffer && o.IsTargetable && GameActions.FlatDistance(o.Position, me.Position) < 5f)
            .OrderBy(o => GameActions.FlatDistance(o.Position, me.Position)).FirstOrDefault()?.GameObjectId ?? 0;
        Plugin.Log.Info("Floor {Floor}: the silver coffer holds a stone and we have three (to spare: {Spare})", floor, CanSwapStone);
    }
}
