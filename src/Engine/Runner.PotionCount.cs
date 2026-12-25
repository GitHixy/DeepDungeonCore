using AutoPalace.Dungeons;
using System;
using System.Linq;
using AutoPalace.Game;
using Dalamud.Game.Chat;

namespace AutoPalace.Engine;

/// <summary>
/// Sustaining Potions over the title attempt, for the overlay: what the bag gains inside the Palace
/// is a drop, what it loses is a drink (ours or VBM's). Purchases happen outside and don't count.
/// And the pieces of the Accursed Hoard taken out of their coffers. Finding one ("You discover a
/// piece of the Accursed Hoard!", log #7274) only makes its coffer appear.
/// </summary>
public sealed partial class Runner
{
    private int potionsSeen = -1;

    private DateTime hoardOpenedAt = DateTime.MinValue;
    /// <summary>The coffer of this floor's hoard was there to open, and we stood close to it.</summary>
    private bool hoardCofferNear;
    /// <summary>When the game said we obtained the piece. It can come before the coffer is open.</summary>
    private DateTime hoardObtainedAt = DateTime.MinValue;

    /// <summary>
    /// The hoard's coffer opened, by VBM or by us: closed and next to us a moment ago, not to be opened any more. The bags
    /// can't tell, the sacks come when the set is cleared.
    /// </summary>
    private void WatchHoardCoffer()
    {
        if (hoardDugAt < floorStart || hoardOpenedAt >= floorStart || GameActions.Player is not { } player)
        {
            hoardCofferNear = false;
            return;
        }
        var closed = Plugin.ObjectTable.FirstOrDefault(o => o.BaseId == Dungeon.Current.HoardCoffer && o.IsTargetable);
        if (closed != null) hoardCofferNear = GameActions.FlatDistance(closed.Position, player.Position) < 6f;
        else if (hoardCofferNear) HoardOpened("its coffer is open");
        // Opened before we saw it closed.
        else if (hoardObtainedAt >= floorStart && DateTime.UtcNow - hoardObtainedAt > TimeSpan.FromSeconds(3)) HoardOpened("the game says so");
    }

    private void HoardOpened(string how)
    {
        if (hoardOpenedAt >= floorStart) return;
        hoardOpenedAt = DateTime.UtcNow;
        var title = Run?.Kind == RunKind.Title && Config.TitleRun.Active;
        if (title) Config.TitleRun.HoardFound++;
        Plugin.Log.Info("Floor {Floor}: a piece of the Accursed Hoard ({Count} this attempt): {How}, the game counts {Game} in this set", floor,
            Config.TitleRun.HoardFound, how, Snap.HoardCount);
    }

    private void CountPotions()
    {
        if (Run?.Kind != RunKind.Title || !Config.TitleRun.Active) { potionsSeen = -1; return; }
        var now = GameActions.ItemCount(Dungeon.Current.PotionItem);
        if (potionsSeen >= 0 && now != potionsSeen)
        {
            if (now > potionsSeen) Config.TitleRun.PotionsFound += now - potionsSeen;
            else Config.TitleRun.PotionsUsed += potionsSeen - now;
        }
        potionsSeen = now;
    }

    private const uint HoardDiscoveredLog = 7274, HoardSensedLog = 7272, HoardNotSensedLog = 7273;
    /// <summary>"You obtain a piece of the Accursed Hoard.", and the same for the party.</summary>
    private const uint HoardObtainedLog = 7275, HoardPartyObtainedLog = 7276;
    private DateTime hoardSensedAt = DateTime.MinValue;
    private DateTime hoardDugAt = DateTime.MinValue;

    private void OnHoardLogMessage(ILogMessage message)
    {
        if (!Snap.InPalace) return;
        if (message.LogMessageId is HoardSensedLog or HoardNotSensedLog)
        {
            var own = usedThisFloor.Contains(Pomander.Intuition);
            if (message.LogMessageId == HoardSensedLog && !own) hoardSensedAt = System.DateTime.UtcNow;
            Plugin.Log.Info("Floor {Floor}: the game says the hoard is {State} ({Source})", floor,
                message.LogMessageId == HoardSensedLog ? "here" : "not here", own ? "our Intuition" : "on its own");
            return;
        }
        if (message.LogMessageId is HoardObtainedLog or HoardPartyObtainedLog)
        {
            hoardObtainedAt = DateTime.UtcNow;
            Plugin.Log.Info("Floor {Floor}: the game says the hoard is ours (its coffer {State})", floor,
                Plugin.ObjectTable.Any(o => o.BaseId == Dungeon.Current.HoardCoffer && o.IsTargetable) ? "still closed" : "not there to open");
        }
        if (message.LogMessageId != HoardDiscoveredLog) return;
        hoardDugAt = System.DateTime.UtcNow;
        Plugin.Log.Info("Floor {Floor}: the Accursed Hoard is found, its coffer is there to open", floor);
    }
}
