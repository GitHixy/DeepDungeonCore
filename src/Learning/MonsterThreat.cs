using System;
using System.IO;
using AutoPalace.Dungeons;
using Newtonsoft.Json.Linq;

namespace AutoPalace.Learning;

/// <summary>
/// How hard each monster hits, measured on the players' fight recordings (data/monster-threat.json, made by AutoPalace's
/// tools/monster-threat.py): thousandths of our max HP in ten seconds on us.
/// </summary>
public static class MonsterThreat
{
    private static readonly Lazy<JObject?> Data = new(Load);

    /// <summary>The measure for this monster in this dungeon, or the dungeon's average for one hardly met.</summary>
    public static float Of(uint nameId) => Of(Dungeon.Current.PluginName, nameId);

    public static float Of(string plugin, uint nameId)
        => Data.Value?[plugin] is JObject all ? all[nameId.ToString()]?.Value<float>() ?? all["0"]?.Value<float>() ?? 1f : 1f;

    private static JObject? Load()
    {
        using var s = typeof(MonsterThreat).Assembly.GetManifestResourceStream("monster-threat.json");
        if (s == null) return null;
        using var r = new StreamReader(s);
        return JObject.Parse(r.ReadToEnd());
    }
}
