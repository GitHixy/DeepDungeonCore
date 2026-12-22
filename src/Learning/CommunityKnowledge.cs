using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>
/// What every AutoPalace installation learned, summed up by the plugin site (api/autopalace/knowledge):
/// casts that hurt, monsters that kill, how each play style fares per role and set, how long each set takes.
/// Downloaded at start and every two hours, kept in community.json for offline starts.
///
/// Never trusted over what this installation saw itself: the site only publishes what several different
/// installations agree on (one vote per installation, the median of the votes), and here it only ever adds
/// caution (a cast that hurts, a monster to respect) or fills in where the local brain has nothing yet.
/// </summary>
public static class CommunityKnowledge
{
    private static string Endpoint => $"{Plugin.WebsiteUrl}/api/{Dungeon.Current.SiteApi}/knowledge";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly TimeSpan Every = TimeSpan.FromHours(2);

    public sealed class Hit
    {
        public double Share { get; set; }
        public int Installs { get; set; }
    }

    public sealed class Mob
    {
        public int Installs { get; set; }
        public int KilledInstalls { get; set; }
        public int Deaths { get; set; }
        public double MinHp { get; set; } = 1;
        public List<string> Roles { get; set; } = [];
    }

    public sealed class ArmVote
    {
        public string Role { get; set; } = string.Empty;
        public int Bracket { get; set; }
        public string Arm { get; set; } = string.Empty;
        public int Installs { get; set; }
        public int N { get; set; }
        public int Deaths { get; set; }
        public double Seconds { get; set; }
        public double MinHp { get; set; } = 1;
    }

    public sealed class Pace
    {
        public int Installs { get; set; }
        public double FloorSeconds { get; set; }
        public double BossSeconds { get; set; }
    }

    /// <summary>The emergency HP the installations tuned for a set (median of each one's latest).</summary>
    public sealed class Tune
    {
        public int Installs { get; set; }
        public double EmergencyHp { get; set; }
    }

    /// <summary>How the floors tanks played taking whole packs went in a set.</summary>
    public sealed class PackVote
    {
        public int Installs { get; set; }
        public int N { get; set; }
        public int Deaths { get; set; }
        public double MinHp { get; set; } = 1;
    }

    public sealed class Data
    {
        public DateTime Updated { get; set; }
        public Dictionary<string, Hit> Hits { get; set; } = new();
        /// <summary>The same per set of ten floors (bracket): one name covers weak and strong monsters alike.</summary>
        public Dictionary<string, Dictionary<string, Hit>> SetHits { get; set; } = new();
        public Dictionary<string, Mob> Mobs { get; set; } = new();
        public List<ArmVote> Arms { get; set; } = [];
        public Dictionary<string, Pace> Pace { get; set; } = new();
        public Dictionary<string, Tune> Tuning { get; set; } = new();
        public Dictionary<string, PackVote> TankPacks { get; set; } = new();
    }

    private static Data data = new();
    private static string? path;
    private static Timer? timer;

    public static DateTime Updated => data.Updated;
    public static string Summary => data.Updated == default
        ? "Not downloaded yet."
        : $"{data.Hits.Count} casts ({data.SetHits.Count} sets), {data.Mobs.Count} monsters, {data.Arms.Count} styles, {data.Pace.Count} sets, {data.Tuning.Count} tunings, {data.TankPacks.Count} pack sets (as of {data.Updated.ToLocalTime():g}).";

    public static void Start(string directory)
    {
        path = Path.Combine(directory, "community.json");
        try
        {
            if (File.Exists(path)) data = JsonConvert.DeserializeObject<Data>(File.ReadAllText(path)) ?? new Data();
        }
        catch
        {
            data = new Data();
        }
        timer = new Timer(_ => _ = Refresh(), null, TimeSpan.FromSeconds(20), Every);
    }

    public static void Stop() => timer?.Dispose();

    private static async Task Refresh()
    {
        try
        {
            var json = await Http.GetStringAsync(Endpoint);
            var fresh = JsonConvert.DeserializeObject<Data>(json);
            if (fresh == null) return;
            data = fresh;
            if (path != null) File.WriteAllText(path, json);
            Plugin.Log.Info("Shared knowledge: {Summary}", Summary);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug("Shared knowledge not downloaded: {Error}", ex.Message);
        }
    }

    /// <summary>The set (bracket) the player is on, so a cast's figure is the one measured on these floors.</summary>
    public static int Bracket { get; private set; } = -1;

    public static void SetFloor(int floor) => Bracket = floor > 0 ? (floor - 1) / 10 : -1;

    /// <summary>
    /// Share of max HP the other installations saw this cast take (median of their worst) on this set of floors,
    /// or over all floors when this set has too few reports; 0 if unknown.
    /// </summary>
    public static double ExpectedHit(string castName)
    {
        if (string.IsNullOrEmpty(castName)) return 0;
        if (Bracket >= 0 && data.SetHits.TryGetValue(Bracket.ToString(), out var set)
            && set.TryGetValue(castName, out var s) && s.Installs >= 3)
            return Math.Clamp(s.Share, 0, 1);
        return data.Hits.TryGetValue(castName, out var h) && h.Installs >= 3 ? Math.Clamp(h.Share, 0, 1) : 0;
    }

    /// <summary>For a tank's packs: three or more installations died with it, and it leaves them low (median under 60%).</summary>
    public static bool BreaksPacks(uint baseId)
        => data.Mobs.TryGetValue(baseId.ToString(), out var m) && m.KilledInstalls >= 3 && m.MinHp < 0.6;

    /// <summary>A monster at least two other installations died with, or that leaves most of them under 40% HP.</summary>
    public static bool IsDangerous(uint baseId)
        => data.Mobs.TryGetValue(baseId.ToString(), out var m) && (m.KilledInstalls >= 2 || (m.Installs >= 3 && m.MinHp < 0.4));

    /// <summary>
    /// The other installations' record with a play style in a set, as brain stats. Weighed like at most ten
    /// floors of our own, however many they played: enough to start from, never enough to outvote us.
    /// </summary>
    public static ArmStats? ArmPrior(string role, int bracket, string arm)
    {
        ArmVote? vote = null;
        foreach (var a in data.Arms)
            if (a.Bracket == bracket && a.Arm == arm && a.Role == role && a.Installs >= 3) { vote = a; break; }
        if (vote == null || vote.N <= 0) return null;
        var n = Math.Min(vote.N, 10);
        var deathRate = (double)vote.Deaths / vote.N;
        var alive = 1 - 0.6 * (1 - Math.Clamp(vote.MinHp, 0, 1)) - 0.3 * Math.Clamp(vote.Seconds / 300.0, 0, 1);
        var mean = deathRate * -1 + (1 - deathRate) * alive;
        return new ArmStats
        {
            N = n,
            Deaths = deathRate * n,
            SumReward = mean * n,
            SumSq = (mean * mean + 0.05) * n,
            SumSeconds = vote.Seconds * n,
            SumMinHp = vote.MinHp * n,
        };
    }

    /// <summary>The emergency HP other installations tuned for this set, when three or more agree; null otherwise.</summary>
    public static double? EmergencyHp(int bracket)
        => data.Tuning.TryGetValue(bracket.ToString(), out var t) && t.Installs >= 3 && t.EmergencyHp is >= 0.2 and <= 0.7
            ? t.EmergencyHp
            : null;

    /// <summary>How the other installations' tank packs went in this set: death rate and median low HP, once three
    /// installations and ten packed floors are in; null before.</summary>
    public static (double DeathRate, double MinHp)? PackFigures(int bracket)
        => data.TankPacks.TryGetValue(bracket.ToString(), out var p) && p.Installs >= 3 && p.N >= 10
            ? ((double)p.Deaths / p.N, Math.Clamp(p.MinHp, 0, 1))
            : null;

    /// <summary>How long a floor and the boss of this set (bracket 0 = floors 1-10) take on a good title run, if known.</summary>
    public static (double Floor, double Boss)? SetPace(int bracket)
        => data.Pace.TryGetValue(bracket.ToString(), out var p) && p.Installs >= 3 && p.FloorSeconds > 0
            ? (p.FloorSeconds, p.BossSeconds)
            : null;
}
