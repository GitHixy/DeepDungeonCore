using System;
using System.Linq;
using AutoPalace.Game;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace AutoPalace.Engine;

/// <summary>
/// Food works inside the Palace (Icy Veins; Maygi's handbook: HQ food for its +10% Vitality, from 151 at
/// the latest). Out of combat, with Well Fed missing or under five minutes left, eat: the food picked in
/// Settings, or else the best Vitality food in the bag (highest item level, HQ when there is one).
/// </summary>
public sealed unsafe partial class Runner
{
    private DateTime lastFoodTry = DateTime.MinValue;
    private bool noFoodSaid;
    private bool foodRefusedSaid;
    private DateTime fedCheckAt = DateTime.MinValue;

    /// <summary>Did the food land? Once, a few seconds after eating.</summary>
    private void CheckFed(DateTime now)
    {
        if (fedCheckAt == DateTime.MinValue || now < fedCheckAt) return;
        fedCheckAt = DateTime.MinValue;
        var fed = GameActions.Player?.StatusList.FirstOrDefault(s => s.StatusId == Ids.WellFed);
        Plugin.Log.Info(fed != null ? "Well Fed: {Min:F0} min." : "Still not Well Fed after eating: the Palace may not take food.", (fed?.RemainingTime ?? 0) / 60);
    }

    private void KeepFed(DateTime now)
    {
        CheckFed(now);
        if (!Config.AutoFood || now - lastFoodTry < TimeSpan.FromSeconds(20)) return;
        if (GameActions.InCombat || GameActions.IsDead || Unseen(now) || GameActions.ItemsBlocked || !GameActions.FreeToUseItem()) return;
        // The meal takes a few seconds and the game drops a pomander used meanwhile: the coffer waiting for one goes first.
        if (overcap != Pomander.None || OvercapPending) return;
        var player = GameActions.Player;
        if (player == null) return;
        var fed = player.StatusList.FirstOrDefault(s => s.StatusId == Ids.WellFed);
        if (fed != null && fed.RemainingTime > 300) return;
        lastFoodTry = now;

        var food = PickFood(out var name);
        if (food == 0)
        {
            if (!noFoodSaid) Note("No food in the bag: bring some HQ Vitality food for +10% HP (Settings, Food).");
            noFoodSaid = true;
            return;
        }
        // The action call can come back false with status 0: the inventory's own Use (how sacks are opened) is
        // the fallback.
        if (GameActions.UseItem(food) || GameActions.UseInventoryItem(food))
        {
            fedCheckAt = now.AddSeconds(4);
            Note($"Floor {floor}: eating {name} ({(fed == null ? "not fed" : $"Well Fed {fed.RemainingTime / 60:F0} min left")}).");
            foodRefusedSaid = false;
        }
        else if (!foodRefusedSaid)
        {
            Plugin.Log.Info("Couldn't eat {Name} now (status {Status}).", name, GameActions.ItemStatus(food));
            foodRefusedSaid = true;
        }
    }

    /// <summary>The configured food when it's in the bag, else the best Vitality meal there; 0 when none.</summary>
    private uint PickFood(out string name)
    {
        name = string.Empty;
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        if (Config.FoodItemId != 0 && GameActions.ItemCount(Config.FoodItemId) > 0)
        {
            name = items.GetRowOrDefault(Config.FoodItemId)?.Name.ExtractText() ?? Config.FoodItemId.ToString();
            return Config.FoodItemId;
        }

        var inv = InventoryManager.Instance();
        if (inv == null) return 0;
        uint best = 0;
        var bestScore = -1;
        foreach (var type in new[] { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4 })
        {
            var c = inv->GetInventoryContainer(type);
            if (c == null) continue;
            for (var i = 0; i < c->Size; i++)
            {
                var slot = c->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0) continue;
                var row = items.GetRowOrDefault(slot->ItemId);
                if (row is not { } item || item.ItemUICategory.RowId != 46) continue; // 46: Meal
                var score = (int)item.LevelItem.RowId * 2 + (HasVitality(item) ? 10_000 : 0)
                            + (slot->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality) ? 1 : 0);
                if (score <= bestScore) continue;
                bestScore = score;
                best = slot->ItemId;
                name = item.Name.ExtractText();
            }
        }
        return best;
    }

    private static bool HasVitality(Item item)
    {
        var action = item.ItemAction.ValueNullable;
        if (action == null) return false;
        var food = Plugin.DataManager.GetExcelSheet<ItemFood>().GetRowOrDefault(action.Value.Data[1]);
        return food != null && food.Value.Params.Any(p => p.BaseParam.RowId == 3); // 3: Vitality
    }
}
