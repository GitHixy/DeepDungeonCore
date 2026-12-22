using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace AutoPalace.Game;

/// <summary>One exchange that hands out the dungeon's potion, read from the game's data.</summary>
/// <param name="CostPerPotion">What one exchange costs (despite the name: per exchange, not per potion).</param>
/// <param name="PerPurchase">Potions one exchange gives: Eureka Orthos's node gives 20 for a fragment.</param>
public sealed record PotionOffer(uint ShopId, string ShopName, uint CostItemId, string CostItemName, uint CostPerPotion, uint PerPurchase = 1);

/// <summary>
/// Where the dungeon's potions come from: an exchange (Gelmorran Potsherds in Quarrymill, Orthos Aetherpool Fragments
/// in Mor Dhona) found in the game's own sheets, so the vendor and the menu entry are right in every client language.
/// </summary>
public static class PotionShop
{
    private static List<PotionOffer>? offers;
    private static readonly Dictionary<uint, bool> vendorCache = new();

    /// <summary>Every special shop that gives the dungeon's potion.</summary>
    public static IReadOnlyList<PotionOffer> Offers
    {
        get
        {
            if (offers != null) return offers;
            offers = [];
            try
            {
                var items = Plugin.DataManager.GetExcelSheet<Item>();
                foreach (var shop in Plugin.DataManager.GetExcelSheet<SpecialShop>())
                {
                    foreach (var entry in shop.Item)
                    {
                        if (!entry.ReceiveItems.Any(r => r.Item.RowId == Dungeon.Current.PotionItem)) continue;
                        var per = entry.ReceiveItems.First(r => r.Item.RowId == Dungeon.Current.PotionItem).ReceiveCount;
                        var cost = entry.ItemCosts.FirstOrDefault(c => c.ItemCost.RowId != 0);
                        var costId = cost.ItemCost.RowId;
                        var costName = items.GetRowOrDefault(costId)?.Name.ExtractText() ?? $"item {costId}";
                        // A shop run from a talk script has no name of its own: the menu line comes from the profile.
                        var shopName = shop.Name.ExtractText();
                        if (shopName.Length == 0) shopName = Dungeon.Current.PotionMenuEntry;
                        offers.Add(new PotionOffer(shop.RowId, shopName, costId, costName, Math.Max(1u, cost.CurrencyCost), Math.Max(1u, per)));
                        break;
                    }
                }
                Plugin.Log.Info("potion exchanges: {Offers}", string.Join(", ", offers.Select(o => $"{o.ShopName} ({o.ShopId}): {o.PerPurchase} for {o.CostPerPotion} {o.CostItemName}")));
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Couldn't read the potion exchanges from the game data");
            }
            return offers;
        }
    }

    public static PotionOffer? Offer => Offers.FirstOrDefault();

    /// <summary>
    /// How many exchanges reach <paramref name="target"/> from <paramref name="have"/>: rounded up (20 at a time,
    /// 5 short is one), within the currency, a stack of 999 and the shop's 99 a purchase.
    /// </summary>
    public static int Exchanges(int have, int target, long currency, PotionOffer offer)
    {
        if (have >= target) return 0;
        var per = (int)offer.PerPurchase;
        var want = (target - have + per - 1) / per;
        var afford = (int)Math.Min(int.MaxValue, currency / offer.CostPerPotion);
        var room = (999 - have) / per;
        return Math.Max(0, Math.Min(Math.Min(want, afford), Math.Min(room, 99)));
    }

    /// <summary>The currency (potsherds, fragments) held for the offer.</summary>
    public static unsafe int Currency(PotionOffer offer)
    {
        var inv = InventoryManager.Instance();
        var fromBags = inv == null ? 0 : inv->GetInventoryItemCount(offer.CostItemId);
        var cm = CurrencyManager.Instance();
        var fromCurrency = cm == null ? 0 : (int)cm->GetItemCount(offer.CostItemId);
        return Math.Max(fromBags, fromCurrency);
    }

    /// <summary>The vendor standing nearby that runs one of the exchanges, if any.</summary>
    public static IGameObject? FindVendor()
    {
        var offer = Offer;
        if (offer == null) return null;
        var shopIds = Offers.Select(o => o.ShopId).ToHashSet();
        var player = GameActions.Player;
        if (player == null) return null;

        IGameObject? best = null;
        var bestDist = float.MaxValue;
        foreach (var o in Plugin.ObjectTable)
        {
            if (o.ObjectKind != ObjectKind.EventNpc) continue;
            if (!IsVendor(o.BaseId, shopIds)) continue;
            var d = System.Numerics.Vector3.Distance(o.Position, player.Position);
            if (d < bestDist)
            {
                best = o;
                bestDist = d;
            }
        }
        return best;
    }

    private static bool IsVendor(uint baseId, HashSet<uint> shopIds)
    {
        if (vendorCache.TryGetValue(baseId, out var known)) return known;
        var result = false;
        try
        {
            // The shop is on the NPC itself (the potsherd exchange), or behind its talk script (Eureka Orthos's
            // synthesis node runs the exchange from a CustomTalk).
            var talks = Plugin.DataManager.GetExcelSheet<CustomTalk>();
            if (Plugin.DataManager.GetExcelSheet<ENpcBase>().GetRowOrDefault(baseId) is { } npc)
                result = npc.ENpcData.Any(d => shopIds.Contains(d.RowId)
                    || (talks.GetRowOrDefault(d.RowId) is { } talk && talk.Script.Any(sc => shopIds.Contains(sc.ScriptArg))));
        }
        catch
        {
            // Not an ENpc we can read: not our vendor.
        }
        vendorCache[baseId] = result;
        return result;
    }
}
