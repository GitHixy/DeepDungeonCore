using AutoPalace.Dungeons;
using System;
using AutoPalace.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AutoPalace.Engine;

/// <summary>Outside, before going in: topping up the dungeon's potions at their exchange.</summary>
public sealed unsafe partial class Runner
{
    // Bought with a currency (the Palace) or with an item (Eureka Orthos: an Aetherpool Fragment): the same
    // exchange in two windows.
    private static readonly string[] ShopAddons = ["ShopExchangeCurrency", "ShopExchangeItem"];
    private static readonly string[] ShopDialogs = ["ShopExchangeCurrencyDialog", "ShopExchangeItemDialog"];
    private DateTime menuPickedAt = DateTime.MinValue;
    private bool unknownWindowNoted;
    private string? lastHandOverWhy;
    private bool requestFilled;

    private static bool TryGetShop(string[] names, out AtkUnitBase* addon, out string name)
    {
        foreach (var n in names)
            if (Addons.TryGetReady(n, out addon)) { name = n; return true; }
        addon = null;
        name = string.Empty;
        return false;
    }

    private bool shopDone;
    private DateTime shopSince = DateTime.MinValue;
    private DateTime purchaseAt = DateTime.MinValue;
    private int potionsAtPurchase = -1;
    private int purchases;

    private void ResetShopState()
    {
        shopDone = false;
        restockNoted = false;
        shopSince = DateTime.MinValue;
        purchaseAt = DateTime.MinValue;
        potionsAtPurchase = -1;
        purchases = 0;
        menuPickedAt = DateTime.MinValue;
        unknownWindowNoted = false;
        requestFilled = false;
        lastHandOverWhy = null;
    }

    /// <summary>How many potions to stop buying at.</summary>
    private int PotionTarget => Math.Max(Config.PotionTarget, PotionsWanted);

    /// <summary>Fewer than this and it's off to buy more: the player's setting, and more before the sets that drink them all.</summary>
    private int PotionsWanted => PotionRule.WantedBefore(Config.TitleRun.Active ? Config.TitleRun.NextFloor : 1,
        Dungeon.Current.PotionsDrop, Dungeon.Current.PotionsFreelyFrom, Config.MinSustainingPotions);

    /// <summary>
    /// Between sets, on the way to the next one: potions under the line, buying on and something to trade for
    /// them in the bag (Eureka Orthos drops no potions, only the fragments they're bought with). Out to the
    /// exchange, then back in from the save.
    /// </summary>
    private bool RestockNeeded()
    {
        if (!Config.AutoBuyPotions || PotionShop.Offer is not { } offer) return false;
        return GameActions.ItemCount(Dungeon.Current.PotionItem) < PotionsWanted
               && PotionShop.Currency(offer) >= offer.CostPerPotion;
    }

    private bool restockNoted;

    /// <summary>Buys potions when they're low. True while it's busy with it.</summary>
    private bool UpdateShopping(DateTime now)
    {
        if (shopDone || !Config.AutoBuyPotions) return false;

        var offer = PotionShop.Offer;
        var potions = GameActions.ItemCount(Dungeon.Current.PotionItem);
        var shopOpen = TryGetShop(ShopAddons, out _, out _);

        if (offer == null)
        {
            FinishShopping($"the game data has no {Dungeon.Current.PotionName} exchange; buying skipped");
            return false;
        }
        if (!shopOpen && potions >= PotionsWanted)
        {
            shopDone = true;
            return false;
        }

        var currency = PotionShop.Currency(offer);
        if (!shopOpen && currency < offer.CostPerPotion)
        {
            FinishShopping($"no {offer.CostItemName} left to trade for potions ({potions} in the bags)");
            return false;
        }

        if (shopSince == DateTime.MinValue) shopSince = now;
        if (now - shopSince > TimeSpan.FromSeconds(90))
        {
            CloseShopWindows();
            FinishShopping("the exchange took too long; carrying on without buying");
            return false;
        }

        // A purchase in flight: answer its confirmations and wait for the bags to update.
        if (TryGetShop(ShopDialogs, out var dialog, out var dialogName))
        {
            SetStep(Phase.Travelling, "Confirming the exchange");
            if (ActionReady(0.8))
            {
                // The currency dialog: its Exchange button. The item one answers to a callback (as YesAlready does).
                if (dialogName == ShopDialogs[0]) ClickExchange(dialog, 17);
                else Addons.Callback(dialog, true, 0);
            }
            return true;
        }
        // The item exchange asks for the fragment in a "Request" window: put it in, then hand it over.
        if (Addons.IsReady(TurnIn.Request))
        {
            SetStep(Phase.Travelling, $"Handing over the {offer.CostItemName}");
            if (!ActionReady(0.8)) return true;
            if (!requestFilled)
            {
                requestFilled = TurnIn.Fill(offer.CostItemId);
                Plugin.Log.Debug("Potions: {Item} {Result} the request slot", offer.CostItemName, requestFilled ? "put in" : "not put in");
                if (requestFilled) return true;
            }
            if (TurnIn.HandOver() is { } why)
            {
                if (why != lastHandOverWhy) Plugin.Log.Debug("Potions: Hand Over not pressed ({Why})", why);
                lastHandOverWhy = why;
            }
            else Plugin.Log.Debug("Potions: handed over");
            return true;
        }
        requestFilled = false;
        if (Addons.TryGetReady(Addons.SelectYesno, out var yesno))
        {
            SetStep(Phase.Travelling, "Confirming the exchange");
            if (ActionReady(0.8))
            {
                Note($"Yes to \"{Addons.YesnoText(yesno)}\"");
                Addons.ClickYes(yesno);
            }
            return true;
        }

        if (TryGetShop(ShopAddons, out var shop, out var shopName))
        {
            SetStep(Phase.Travelling, $"Buying {Dungeon.Current.PotionName}s ({potions}/{PotionTarget})");
            if (purchaseAt != DateTime.MinValue)
            {
                var landed = potions > potionsAtPurchase;
                if (!landed && (TransactionPending(offer.ShopId) || now - purchaseAt < TimeSpan.FromSeconds(5)))
                    return true;
                if (!landed)
                    Plugin.Log.Warning("Potions: the exchange didn't land; open windows: {Windows}", string.Join(", ", Addons.OpenWindows()));
                if (landed) Note($"Bought {potions - potionsAtPurchase} {Dungeon.Current.PotionName}s ({potions} now).");
                purchaseAt = DateTime.MinValue;
            }

            var qty = PotionShop.Exchanges(potions, PotionTarget, currency, offer);
            if (qty <= 0 || purchases >= 5)
            {
                if (ActionReady(1))
                {
                    Addons.Callback(shop, true, -1);
                    FinishShopping(null);
                }
                return true;
            }

            var index = ShopIndex(offer.ShopId);
            if (index < 0)
            {
                Addons.Callback(shop, true, -1);
                FinishShopping("the potion isn't listed in the exchange that opened");
                return true;
            }

            if (ActionReady(1.2))
            {
                potionsAtPurchase = potions;
                purchaseAt = now;
                purchases++;
                // The item exchange only takes the request with the window's state updated.
                Addons.Callback(shop, shopName == ShopAddons[1], 0, index, qty);
                Plugin.Log.Info("Exchanging {Qty} {Cost} for {Potions} potions", qty * offer.CostPerPotion, offer.CostItemName, qty * offer.PerPurchase);
            }
            return true;
        }

        // The vendor's menu: pick the exchange by its name from the game data.
        foreach (var menuName in new[] { Addons.SelectIconString, Addons.SelectString })
        {
            if (!Addons.TryGetReady(menuName, out var menu)) continue;
            SetStep(Phase.Travelling, "Opening the exchange");
            if (!ActionReady(1)) return true;
            var entries = Addons.MenuEntries(menu, menuName == Addons.SelectIconString);
            var pick = Addons.FindOption(entries, e => e.Equals(offer.ShopName, StringComparison.OrdinalIgnoreCase));
            if (pick < 0) pick = Addons.FindOption(entries, e => e.Contains(offer.ShopName, StringComparison.OrdinalIgnoreCase) || offer.ShopName.Contains(e, StringComparison.OrdinalIgnoreCase));
            // A nameless shop (run from a talk script) has only the profile's English line to go by: on other
            // clients the menu's first line, where these exchanges list their shop.
            if (pick < 0 && entries.Count > 1 && offer.ShopName == Dungeon.Current.PotionMenuEntry)
            {
                pick = 0;
                Note($"\"{offer.ShopName}\" isn't in the vendor's menu [{string.Join(" | ", entries)}]: taking its first line");
            }
            if (pick < 0)
            {
                Addons.Close(menu);
                FinishShopping($"\"{offer.ShopName}\" isn't in the vendor's menu [{string.Join(" | ", entries)}]");
                return true;
            }
            Addons.SelectOption(menu, pick);
            menuPickedAt = now;
            return true;
        }

        // The exchange was picked but no window we know opened: name what did, for the next fix.
        if (menuPickedAt != DateTime.MinValue && now - menuPickedAt > TimeSpan.FromSeconds(6) && !unknownWindowNoted)
        {
            unknownWindowNoted = true;
            Plugin.Log.Warning("Potions: no exchange window after the menu; open windows: {Windows}", string.Join(", ", Addons.OpenWindows()));
        }

        if (Addons.TryGetReady(Addons.Talk, out var talk))
        {
            if (ActionReady(0.4)) Addons.AdvanceTalk(talk);
            return true;
        }

        // Walk up to the vendor; it stands next to the entry NPC.
        var vendor = PotionShop.FindVendor();
        var target = vendor?.Position ?? Dungeon.Current.EntryNpcPosition;
        var dist = GameActions.DistanceTo(target);
        // The vendor's area is reached through the warp NPC (Eureka Orthos: behind the Crystal Gate): the entry
        // NPC's flow takes it, and shopping picks up again on arrival.
        if (vendor == null && dist > WarpFrom && Dungeon.Current.EntryWarpNpc != 0)
            return false;
        if (vendor == null && dist < 8)
        {
            FinishShopping($"couldn't find the potion vendor near {Dungeon.Current.EntryNpcName}");
            return false;
        }
        if (dist > 4f)
        {
            SetStep(Phase.Travelling, $"{(GameActions.Mounted ? "Riding" : "Walking")} to the potion vendor ({dist:F0} y)");
            TravelTo(target, dist, now);
            return true;
        }

        if (Navmesh.Busy) Navmesh.Stop();
        if (!OnFoot(now)) return true;
        SetStep(Phase.Travelling, $"Talking to {vendor!.En()}");
        if (!GameActions.Occupied && GameActions.Ready && !GameActions.InCombat && ActionReady(2.5))
            GameActions.Interact(vendor);
        return true;
    }

    private void FinishShopping(string? why)
    {
        shopDone = true;
        // The vendor's menu comes back when its exchange closes: shut it too.
        if (Addons.TryGetReady(Addons.SelectString, out var menu)) Addons.Close(menu);
        captainSince = DateTime.MinValue;
        if (why != null) Note($"Potions: {why}.");
    }

    private void CloseShopWindows()
    {
        foreach (var name in new[] { TurnIn.Request, ShopDialogs[0], ShopDialogs[1], ShopAddons[0], ShopAddons[1], Addons.SelectIconString, Addons.SelectString })
            if (Addons.TryGetReady(name, out var a))
                Addons.Close(a);
    }

    private static SpecialShopEventHandler* ShopHandler(uint shopId)
    {
        var ef = EventFramework.Instance();
        return ef == null ? null : (SpecialShopEventHandler*)ef->GetEventHandlerById(shopId);
    }

    private static bool TransactionPending(uint shopId)
    {
        var h = ShopHandler(shopId);
        return h != null && h->WaitingForTransactionToFinish;
    }

    /// <summary>Position of the potion in the open exchange's visible list, or -1.</summary>
    private static int ShopIndex(uint shopId)
    {
        var h = ShopHandler(shopId);
        if (h == null) return -1;
        var count = h->Items.LongCount;
        for (var pos = 0; pos < h->VisibleItems.LongCount; pos++)
        {
            var k = h->VisibleItems[pos];
            if (k < count && h->Items[k].ReceiveItemIds[0] == Dungeon.Current.PotionItem)
                return pos;
        }
        return -1;
    }

    private static void ClickExchange(AtkUnitBase* dialog, uint buttonId)
    {
        var button = dialog->GetComponentButtonById(buttonId);
        if (button == null || !button->IsEnabled) return;
        var evt = new AtkEvent { Listener = &dialog->AtkEventListener, Target = &AtkStage.Instance()->AtkEventTarget };
        var data = new AtkEventData();
        dialog->ReceiveEvent(AtkEventType.ButtonClick, (int)button->AtkComponentBase.OwnerNode->AtkResNode.NodeId, &evt, &data);
    }
}
