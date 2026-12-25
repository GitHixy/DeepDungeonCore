using AutoPalace.Dungeons;
using System;
using AutoPalace.Game;
using Dalamud.Game.Chat;

namespace AutoPalace.Engine;

/// <summary>
/// Sustaining Potions over the title attempt, for the overlay: what the bag gains inside the Palace
/// is a drop, what it loses is a drink (ours or VBM's). Purchases happen outside and don't count.
/// And the pieces of the Accursed Hoard taken out of their coffers: the sacks the bag gains. Finding one ("You discover a
/// piece of the Accursed Hoard!", log #7274) only makes its coffer appear.
/// </summary>
public sealed partial class Runner
{
    private int potionsSeen = -1;

    private int sacksSeen;
    private int sacksSeenOn;
    private DateTime hoardOpenedAt = DateTime.MinValue;

    private void CountSacks()
    {
        var now = SacksHeld();
        // The first look on a floor is only where the count starts: they're appraised outside between two sets.
        if (sacksSeenOn == floor && now > sacksSeen)
        {
            hoardOpenedAt = DateTime.UtcNow;
            if (Run?.Kind == RunKind.Title && Config.TitleRun.Active)
            {
                Config.TitleRun.HoardFound += now - sacksSeen;
                Plugin.Log.Info("Floor {Floor}: a piece of the Accursed Hoard ({Count} this attempt)", floor, Config.TitleRun.HoardFound);
            }
        }
        sacksSeen = now;
        sacksSeenOn = floor;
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
    private DateTime hoardSensedAt = DateTime.MinValue;
    private DateTime hoardDugAt = DateTime.MinValue;

    private void OnHoardLogMessage(ILogMessage message)
    {
        if (message.LogMessageId is HoardSensedLog or HoardNotSensedLog)
        {
            var own = usedThisFloor.Contains(Pomander.Intuition);
            if (message.LogMessageId == HoardSensedLog && !own) hoardSensedAt = System.DateTime.UtcNow;
            Plugin.Log.Info("Floor {Floor}: the game says the hoard is {State} ({Source})", floor,
                message.LogMessageId == HoardSensedLog ? "here" : "not here", own ? "our Intuition" : "on its own");
            return;
        }
        if (message.LogMessageId != HoardDiscoveredLog) return;
        hoardDugAt = System.DateTime.UtcNow;
        Plugin.Log.Info("Floor {Floor}: the Accursed Hoard is found, its coffer is there to open", floor);
    }
}
