using AutoPalace.Dungeons;
using System;
using System.Linq;
using AutoPalace.Game;
using AutoPalace.Models;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace AutoPalace.Engine;

/// <summary>
/// Main-stat potions (Gemdraughts, Tinctures) work inside the Palace (Maygi's handbook: they "boost your damage by a
/// fair amount" for 30 s; they share the Max-Potion's cooldown, not the Sustaining Potion's). Eureka Orthos's Hyper-Potion
/// is on that cooldown too: with any in the bag it's kept free for them, 30 s of damage cost 270 s without healing.
/// Drunk in a fight where the extra damage pays most: a boss, a pack of three or more past floor 50, or any fight
/// when the set clock runs late. Only potions of the job's own main stat, the best in the bag (HQ when there is one).
/// </summary>
public sealed unsafe partial class Runner
{
    private const uint Medicated = 49;
    private DateTime lastStatPotionTry = DateTime.MinValue;
    private bool noStatPotionSaid;

    private void StatPotion(DateTime now)
    {
        if (now - lastStatPotionTry < TimeSpan.FromSeconds(3)) return;
        if (Run?.Kind != RunKind.Title || !GameActions.InCombat || GameActions.IsDead || GameActions.ItemsBlocked
            || !GameActions.FreeToUseItem() || GameActions.HasStatus(Medicated) || GameActions.HasStatus(Ids.Transfigured)) return;
        var player = GameActions.Player;
        if (player == null || (Dungeon.Current.InstantPotionItem is > 0 and var instant && GameActions.ItemCount(instant) > 0)) return;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && InFight(n));
        var late = behindSchedule || (floor >= Dungeon.Current.DeepFloor && SetTime > TimeSpan.FromMinutes(((floor - 1) % 10 + 1) * 4.2));
        string why;
        if (Snap.IsBossFloor && bossEngaged)
        {
            // Lust first: transformed, the potion can't be drunk and does nothing for the succubus, so with a Lust
            // still to come it waits until the Lust is over. Not past 20% of the boss: whatever the Lust is waiting for
            // (Gudanna's 25%) has come by then, or isn't coming.
            var boss = Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.GameObjectId == bossActorId);
            var bossHp = boss is { MaxHp: > 0 } ? (float)boss.CurrentHp / boss.MaxHp : 1f;
            if (Snap.Count(Pomander.Lust) > 0 && !usedThisFloor.Contains(Pomander.Lust) && bossHp > 0.2f) return;
            why = usedThisFloor.Contains(Pomander.Lust) ? "boss, after the Lust" : "boss";
        }
        else if (floor > 50 && onUs >= 3) why = $"{onUs} on us";
        else if (late && onUs >= 1) why = "the set clock runs late";
        else return;
        lastStatPotionTry = now;

        var potion = PickStatPotion(player.ClassJob.Value.PrimaryStat, out var name);
        if (potion == 0)
        {
            if (!noStatPotionSaid) Plugin.Log.Info("No main-stat potion in the bag (Gemdraught/Tincture): bring some for bosses and packs.");
            noStatPotionSaid = true;
            return;
        }
        var status = GameActions.ItemStatus(potion);
        if (status != 0)
        {
            // Why it waits goes in the debug log: a potion ready for a long time and drunk late needs explaining.
            Plugin.Log.Debug("Floor {Floor}: {Name} not drunk ({Why}): status {Status}, {Recast}", floor, name, why, status, GameActions.ItemRecastInfo(potion));
            return;
        }
        if (GameActions.UseItem(potion))
            Note($"Floor {floor}: {name} ({why}).");
    }

    /// <summary>The strongest potion of this main stat in the bag (by item level, HQ first); 0 when none.</summary>
    private static uint PickStatPotion(byte mainStat, out string name)
    {
        name = string.Empty;
        if (mainStat == 0) return 0;
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        var foods = Plugin.DataManager.GetExcelSheet<ItemFood>();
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
                if (items.GetRowOrDefault(slot->ItemId) is not { } item || item.ItemUICategory.RowId != 44) continue; // 44: Medicine
                var action = item.ItemAction.ValueNullable;
                // Stat potions give Medicated (status 49), their figures in the ItemFood row.
                if (action == null || action.Value.Data[0] != Medicated) continue;
                var stats = foods.GetRowOrDefault(action.Value.Data[1]);
                if (stats == null || !stats.Value.Params.Any(p => p.BaseParam.RowId == mainStat)) continue;
                var score = (int)item.LevelItem.RowId * 2 + (slot->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality) ? 1 : 0);
                if (score <= bestScore) continue;
                bestScore = score;
                best = slot->ItemId;
                name = item.Name.ExtractText();
            }
        }
        return best;
    }
}
