using System.Collections.Concurrent;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Excel.Sheets;

namespace AutoPalace.Game;

/// <summary>
/// The English name of a monster, whatever the client's language. Every tactic matches English names ("Nybeth", "Corse",
/// "Hornet"...): on a Japanese client Nybeth is 屍術師ニバス and none of them fired. English clients get the name on screen, as before.
/// </summary>
public static class EnglishNames
{
    private static readonly ConcurrentDictionary<uint, string> Cache = new();

    public static string En(this IGameObject o)
    {
        if (Plugin.ClientState.ClientLanguage == ClientLanguage.English || o is not IBattleNpc npc || npc.NameId == 0)
            return o.Name.TextValue;
        return Cache.GetOrAdd(npc.NameId, id =>
        {
            var row = Plugin.DataManager.GetExcelSheet<BNpcName>(ClientLanguage.English).GetRowOrDefault(id);
            var s = row?.Singular.ExtractText();
            if (string.IsNullOrEmpty(s)) return npc.Name.TextValue;
            // The sheet keeps most names lower case ("palace hornet"): title case, as the English client shows them.
            var words = s.Split(' ');
            for (var i = 0; i < words.Length; i++)
                if (words[i].Length > 0 && words[i] is not ("of" or "the")) words[i] = char.ToUpperInvariant(words[i][0]) + words[i][1..];
            return string.Join(' ', words);
        });
    }
}
