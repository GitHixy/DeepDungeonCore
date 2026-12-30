using System.Collections.Generic;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Engine;
using Lumina.Excel.Sheets;

namespace AutoPalace.Game;

/// <summary>The instant potions in the bags: one count, normal and high quality together, and the one to drink next.</summary>
public static class InstantPotions
{
    /// <summary>The kind held that heals us most, or the dungeon's own when there's none.</summary>
    public static (uint Id, string Name) Next
    {
        get
        {
            var best = Best(Dungeon.Current.InstantPotions);
            return best.Id != 0 ? best : (Dungeon.Current.InstantPotionItem, Dungeon.Current.InstantPotionName);
        }
    }

    /// <summary>Of these, the one in the bags that heals us most, the first of equals; id 0 with none held.</summary>
    public static (uint Id, string Name) Best(IReadOnlyList<(uint Id, string Name)> kinds)
        => kinds.Where(p => GameActions.ItemCount(p.Id) > 0).OrderByDescending(p => Heals(p.Id)).FirstOrDefault();

    /// <summary>High quality when one is held: that's the one drunk.</summary>
    private static float Heals(uint item)
    {
        if (Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(item)?.ItemAction.ValueNullable is not { } action) return 0f;
        var data = GameActions.HoldsHq(item) ? action.DataHQ : action.Data;
        return InstantPotionRule.Heals(GameActions.Player?.MaxHp ?? 0, data[0], data[1]);
    }

    public static int Count => Dungeon.Current.InstantPotions.Sum(p => GameActions.ItemCount(p.Id));

    /// <summary>"40 Super-Potions, 63 Max-Potions".</summary>
    public static string Held => string.Join(", ", Dungeon.Current.InstantPotions.Select(p => $"{GameActions.ItemCount(p.Id)} {p.Name}s"));
}
