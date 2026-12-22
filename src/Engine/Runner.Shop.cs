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
    private const string ShopAddon = "ShopExchangeCurrency";
    private const string ShopDialog = "ShopExchangeCurrencyDialog";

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
    }

    /// <summary>How many potions to stop buying at.</summary>
    private int PotionTarget => Math.Max(Config.PotionTarget, Config.MinSustainingPotions);

    /// <summary>
    /// Between sets, on the way to the next one: potions under the line, buying on and something to trade for
    /// them in the bag (Eureka Orthos drops no potions, only the fragments they're bought with). Out to the
    /// exchange, then back in from the save.
    /// </summary>
    private bool RestockNeeded()
    {
        if (!Config.AutoBuyPotions || PotionShop.Offer is not { } offer) return false;
        return GameActions.ItemCount(Dungeon.Current.PotionItem) < Config.MinSustainingPotions
               && PotionShop.Currency(offer) >= offer.CostPerPotion;
    }

    private bool restockNoted;

    /// <summary>Buys potions when they're low. True while it's busy with it.</summary>
    private bool UpdateShopping(DateTime now)
    {
        if (shopDone || !Config.AutoBuyPotions) return false;

        var offer = PotionShop.Offer;
        var potions = GameActions.ItemCount(Dungeon.Current.PotionItem);
        var shopOpen = Addons.IsReady(ShopAddon);

        if (offer == null)
        {
            FinishShopping($"the game data has no {Dungeon.Current.PotionName} exchange; buying skipped");
            return false;
        }
        if (!shopOpen && potions >= Config.MinSustainingPotions)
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
        if (Addons.TryGetReady(ShopDialog, out var dialog))
        {
            SetStep(Phase.Travelling, "Confirming the exchange");
            if (ActionReady(0.8)) ClickExchange(dialog);
            return true;
        }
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

        if (Addons.TryGetReady(ShopAddon, out var shop))
        {
            SetStep(Phase.Travelling, $"Buying {Dungeon.Current.PotionName}s ({potions}/{PotionTarget})");
            if (purchaseAt != DateTime.MinValue)
            {
                var landed = potions > potionsAtPurchase;
                if (!landed && (TransactionPending(offer.ShopId) || now - purchaseAt < TimeSpan.FromSeconds(5)))
                    return true;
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
                Addons.Callback(shop, false, 0, index, qty);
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
            return true;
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
        captainSince = DateTime.MinValue;
        if (why != null) Note($"Potions: {why}.");
    }

    private void CloseShopWindows()
    {
        foreach (var name in new[] { ShopDialog, ShopAddon, Addons.SelectIconString, Addons.SelectString })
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

    private static void ClickExchange(AtkUnitBase* dialog)
    {
        var button = dialog->GetComponentButtonById(17);
        if (button == null || !button->IsEnabled) return;
        var evt = new AtkEvent { Listener = &dialog->AtkEventListener, Target = &AtkStage.Instance()->AtkEventTarget };
        var data = new AtkEventData();
        dialog->ReceiveEvent(AtkEventType.ButtonClick, (int)button->AtkComponentBase.OwnerNode->AtkResNode.NodeId, &evt, &data);
    }
}
