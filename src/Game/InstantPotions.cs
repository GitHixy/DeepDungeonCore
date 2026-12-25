using System.Linq;
using AutoPalace.Dungeons;

namespace AutoPalace.Game;

/// <summary>The instant potions in the bags: one count, normal and high quality together, and the one to drink next.</summary>
public static class InstantPotions
{
    /// <summary>The strongest kind held, or the dungeon's own when there's none.</summary>
    public static (uint Id, string Name) Next
    {
        get
        {
            foreach (var p in Dungeon.Current.InstantPotions)
                if (GameActions.ItemCount(p.Id) > 0) return p;
            return (Dungeon.Current.InstantPotionItem, Dungeon.Current.InstantPotionName);
        }
    }

    public static int Count => Dungeon.Current.InstantPotions.Sum(p => GameActions.ItemCount(p.Id));

    /// <summary>"40 Super-Potions, 63 Max-Potions".</summary>
    public static string Held => string.Join(", ", Dungeon.Current.InstantPotions.Select(p => $"{GameActions.ItemCount(p.Id)} {p.Name}s"));
}
