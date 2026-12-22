using AutoPalace.Dungeons;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AutoPalace.Learning;

/// <summary>
/// The community atlas (api/autopalace/atlas?t=…): for each set of ten floors (one territory), every floor the
/// installations recorded, summed up. Monsters stand on fixed spots (97-98% of sightings on floors 1-150), the Cairn on
/// one of about 108 spots; the corridors are drawn each floor. Downloaded for the territory we're in, kept on disk
/// (atlas/&lt;t&gt;.json) and refreshed every two hours, so the floors played today improve tomorrow's.
/// </summary>
public static class Atlas
{
    private static string Endpoint => $"{Plugin.WebsiteUrl}/api/{Dungeon.Current.SiteApi}/atlas?t=";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly TimeSpan Every = TimeSpan.FromHours(2);
    /// <summary>Recorded this many times (this layout), a floor counts as known.</summary>
    public const int KnownAfter = 20;

    public sealed record Spot(Vector2 Pos, int Floors, float Wander, uint[] Names);

    public sealed class Territory
    {
        public uint Id { get; init; }
        public int Maps { get; init; }
        public Dictionary<string, int> Layouts { get; init; } = [];
        public List<Spot> Spots { get; init; } = [];
        public List<(Vector2 Pos, int Floors)> Cairns { get; init; } = [];
        public DateTime Fetched { get; init; }
    }

    private static readonly ConcurrentDictionary<uint, Territory> loaded = new();
    private static readonly ConcurrentDictionary<uint, DateTime> asked = new();
    private static string? dir;

    public static void Start(string directory)
    {
        dir = Path.Combine(directory, "atlas");
        try { Directory.CreateDirectory(dir); } catch { dir = null; }
    }

    /// <summary>The atlas of <paramref name="territory"/> if we have it; asks for it (from disk, then the site) when we don't or it's old.</summary>
    public static Territory? For(uint territory)
    {
        if (territory == 0) return null;
        loaded.TryGetValue(territory, out var t);
        if (t == null || DateTime.UtcNow - t.Fetched > Every)
        {
            var now = DateTime.UtcNow;
            if (!asked.TryGetValue(territory, out var at) || now - at > TimeSpan.FromMinutes(5))
            {
                asked[territory] = now;
                _ = Task.Run(() => Load(territory, t == null));
            }
        }
        return t;
    }

    private static async Task Load(uint territory, bool fromDisk)
    {
        var file = dir == null ? null : Path.Combine(dir, $"{territory}.json");
        if (fromDisk && file != null && File.Exists(file))
        {
            try
            {
                var cached = Parse(await File.ReadAllTextAsync(file), File.GetLastWriteTimeUtc(file));
                if (cached != null) loaded[territory] = cached;
                if (cached != null && DateTime.UtcNow - cached.Fetched < Every) return;
            }
            catch (Exception ex) { Plugin.Log.Debug("Atlas {T}: cached copy unreadable ({Error})", territory, ex.Message); }
        }
        try
        {
            var json = await Http.GetStringAsync(Endpoint + territory);
            var fresh = Parse(json, DateTime.UtcNow);
            if (fresh == null) return;
            loaded[territory] = fresh;
            if (file != null) await File.WriteAllTextAsync(file, json);
            Plugin.Log.Info("Atlas for territory {T}: {Maps} floors recorded, {Spots} monster spots, {Cairns} Cairn spots",
                territory, fresh.Maps, fresh.Spots.Count, fresh.Cairns.Count);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug("Atlas {T} not downloaded: {Error}", territory, ex.Message);
        }
    }

    internal static Territory? Parse(string json, DateTime fetched)
    {
        var o = JObject.Parse(json);
        if (o["t"] == null) return null;
        var cells = new List<(Vector2 P, int N, float W, Dictionary<uint, int> Names)>();
        foreach (var s in o["spots"] as JArray ?? [])
        {
            var names = new Dictionary<uint, int>();
            foreach (var n in s[4] as JArray ?? []) names[(uint)n[0]!] = (int)n[1]!;
            cells.Add((new Vector2((float)s[0]!, (float)s[1]!), (int)s[2]!, (float)s[3]!, names));
        }
        // The site snaps to a 2 y grid: one spot can straddle cells. Busiest first, the others within 3 y join it.
        var spots = new List<Spot>();
        var used = new bool[cells.Count];
        var order = Enumerable.Range(0, cells.Count).OrderByDescending(i => cells[i].N).ToList();
        foreach (var i in order)
        {
            if (used[i]) continue;
            used[i] = true;
            var (p, n, w, names) = cells[i];
            var sum = p * n;
            var total = n;
            var wander = w * n;
            var merged = new Dictionary<uint, int>(names);
            foreach (var j in order)
            {
                if (used[j] || Vector2.Distance(cells[j].P, p) > 3f) continue;
                used[j] = true;
                sum += cells[j].P * cells[j].N;
                total += cells[j].N;
                wander += cells[j].W * cells[j].N;
                foreach (var (k, v) in cells[j].Names) merged[k] = merged.GetValueOrDefault(k) + v;
            }
            spots.Add(new Spot(sum / total, total, wander / total, merged.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(3).ToArray()));
        }
        var cairns = (o["cairns"] as JArray ?? []).Select(c => (new Vector2((float)c[0]!, (float)c[1]!), (int)c[2]!)).ToList();
        return new Territory
        {
            Id = (uint)o["t"]!,
            Maps = (int?)o["maps"] ?? 0,
            Layouts = o["layouts"]?.ToObject<Dictionary<string, int>>() ?? [],
            Spots = spots,
            Cairns = cairns,
            Fetched = fetched,
        };
    }

    /// <summary>How many recorded floors share this layout (the director's ActiveLayoutIndex and LayoutInitializationType).</summary>
    public static int LayoutMaps(Territory t, int layout, int init) => t.Layouts.GetValueOrDefault($"{layout}-{init}");
}
