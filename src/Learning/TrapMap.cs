using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Threading.Tasks;
using AutoPalace.Dungeons;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>
/// Where traps can be, from the players themselves: shown by a Pomander of Sight or set off. One map ships with the plugin
/// (data/trap-spots.json, made by AutoPalace's tools/trap-map.py), the site's has the reports since then too. For
/// installations whose Palantir has no shared map, and for dungeons it knows little about: fewer spots than Palantir's,
/// but the ones walked over most.
/// </summary>
public static class TrapMap
{
    private static readonly Lazy<Dictionary<uint, float[][]>> Shipped = new(Load);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);
    private static volatile Dictionary<uint, float[][]> downloaded = [];

    /// <summary>The spots of a territory: the ones that shipped and the site's that aren't among them.</summary>
    public static IReadOnlyList<Vector2> Of(uint territory) => Merge(Shipped.Value.GetValueOrDefault(territory), downloaded.GetValueOrDefault(territory));

    /// <summary>One list out of several, spots under a yalm apart counted once.</summary>
    internal static IReadOnlyList<Vector2> Merge(params float[][]?[] maps)
    {
        var spots = new List<Vector2>();
        foreach (var s in maps.Where(m => m != null).SelectMany(m => m!).Where(s => s is { Length: >= 2 }))
        {
            var at = new Vector2(s[0], s[1]);
            if (spots.All(k => Vector2.Distance(k, at) >= 1f)) spots.Add(at);
        }
        return spots;
    }

    /// <summary>The copy on disk now, the site's when that's older than a few hours. Without a connection the last one stays.</summary>
    public static void Start(string directory) => _ = Task.Run(() => Refresh(Path.Combine(directory, "traps.json")));

    private static async Task Refresh(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                downloaded = Parse(await File.ReadAllTextAsync(file)) ?? [];
                if (downloaded.Count > 0 && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Every) return;
            }
            var json = await Http.GetStringAsync($"{Plugin.WebsiteUrl}/api/deep-dungeon/traps?plugin={Dungeon.Current.SiteApi}");
            if (Parse(json) is not { } fresh) return;
            downloaded = fresh;
            await File.WriteAllTextAsync(file, json);
            Plugin.Log.Info("Trap map: {Spots} spots in {Places} sets of floors", fresh.Values.Sum(s => s.Length), fresh.Count);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug("Trap map not downloaded: {Error}", ex.Message);
        }
    }

    internal static Dictionary<uint, float[][]>? Parse(string json)
    {
        try { return JsonConvert.DeserializeObject<Dictionary<uint, float[][]>>(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>The spots already known plus the ones that aren't among them.</summary>
    public static List<Vector3> Fill(IReadOnlyList<Vector3> known, IReadOnlyList<Vector2> extra, float height)
        => [.. known, .. extra.Where(e => known.All(k => Vector2.Distance(new(k.X, k.Z), e) >= 1f)).Select(e => new Vector3(e.X, height, e.Y))];

    private static Dictionary<uint, float[][]> Load()
    {
        using var s = typeof(TrapMap).Assembly.GetManifestResourceStream("trap-spots.json");
        if (s == null) return [];
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd()) ?? [];
    }
}
