using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using AutoPalace.UI;

namespace AutoPalace.Windows;

/// <summary>
/// Each job's three best title runs, one per installation, from the site's data (shown only here, not on the site):
/// the overlay's Leaderboards button. Installations show as a short hash of their id; ours is marked "You".
/// </summary>
public class LeaderboardWindow : Window
{
    private static string Endpoint => $"{Plugin.WebsiteUrl}/api/{Dungeon.Current.SiteApi}/leaderboard";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Every job the Palace lets in, by role (the site's order).</summary>
    private static readonly (string Role, string[] Jobs)[] PalaceJobs =
    [
        ("Tank", ["PLD", "WAR", "DRK", "GNB"]),
        ("Healer", ["WHM", "SCH", "AST", "SGE"]),
        ("Melee", ["MNK", "DRG", "NIN", "SAM", "RPR", "VPR"]),
        ("Ranged", ["BRD", "MCH", "DNC"]),
        ("Caster", ["BLM", "SMN", "RDM", "PCT"]),
    ];

    private static readonly Vector4[] Medals =
    [
        new(0.91f, 0.78f, 0.42f, 1f), // gold
        new(0.79f, 0.82f, 0.86f, 1f), // silver
        new(0.79f, 0.54f, 0.35f, 1f), // bronze
    ];

    private sealed record Leader(string Job, int Rank, string Tag, int Floor, bool Died, bool TimedOut, DateTime Date, string Version, bool Practice, bool Live);

    private readonly Plugin plugin;
    private Dictionary<string, List<Leader>>? byJob;
    private string? error;
    private bool loading;
    private DateTime loadedAt = DateTime.MinValue;
    private string? ownTag;

    public LeaderboardWindow(Plugin plugin) : base($"Leaderboards###{Dungeon.Current.PluginName}Leaderboards")
    {
        this.plugin = plugin;
        IsOpen = false;
        // A fixed size, worked out from the font each frame so nothing overflows: everything shows, nothing scrolls.
        WindowFlags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
                      | ImGuiWindowFlags.NoCollapse;
        CenterOnAppearing = true;
    }

    /// <summary>Opens it, fetching again when the last copy is over two minutes old.</summary>
    public void Show()
    {
        IsOpen = true;
        if (DateTime.UtcNow - loadedAt > TimeSpan.FromMinutes(2)) Load();
    }

    private void Load()
    {
        if (loading) return;
        loading = true;
        error = null;
        Task.Run(async () =>
        {
            try
            {
                // A fresh copy (the site caches it for two minutes per address).
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{Endpoint}?t={DateTime.UtcNow.Ticks}");
                req.Headers.UserAgent.ParseAdd(Dungeon.Current.PluginName);
                using var res = await Http.SendAsync(req);
                if (!res.IsSuccessStatusCode) { error = $"The site answered {(int)res.StatusCode}."; return; }
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var list = new List<Leader>();
                foreach (var e in doc.RootElement.GetProperty("leaders").EnumerateArray())
                    list.Add(new Leader(
                        e.GetProperty("job").GetString() ?? "?",
                        e.GetProperty("rank").GetInt32(),
                        e.GetProperty("tag").GetString() ?? "",
                        e.GetProperty("floor").GetInt32(),
                        e.GetProperty("died").GetBoolean(),
                        e.GetProperty("timedOut").GetBoolean(),
                        e.TryGetProperty("date", out var d) && d.TryGetDateTime(out var dt) ? dt : DateTime.MinValue,
                        e.GetProperty("version").GetString() ?? "",
                        e.TryGetProperty("practice", out var pr) && pr.ValueKind == JsonValueKind.True,
                        e.TryGetProperty("live", out var lv) && lv.ValueKind == JsonValueKind.True));
                byJob = list.GroupBy(l => l.Job).ToDictionary(g => g.Key, g => g.OrderBy(l => l.Rank).ToList());
                loadedAt = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                error = "Couldn't reach the site.";
                Plugin.Log.Debug("Leaderboards: {Error}", ex.Message);
            }
            finally
            {
                loading = false;
            }
        });
    }

    /// <summary>The short hash the site shows for this installation (sha256 of its id, first 6 hex digits).</summary>
    private string OwnTag()
    {
        if (ownTag != null) return ownTag;
        var id = plugin.Configuration.InstallId;
        if (string.IsNullOrEmpty(id)) return string.Empty;
        ownTag = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToLowerInvariant())))[..6].ToLowerInvariant();
        return ownTag;
    }

    private const int Columns = 5;
    private const int MaxJobs = 6;   // Melee, the longest column

    private static float Line => ImGui.GetTextLineHeight();
    private static float RowH => Line * 0.95f;
    private static float CardH(int rows) => Line * 1.2f + Math.Max(1, rows) * RowH + 8f;
    private static float ColW => Line * 10.5f;
    private const float Gap = 10f;

    protected override void DrawContents()
    {
        BgAlpha = 0.94f;
        var pad = ImGui.GetStyle().WindowPadding;
        var titleBar = ImGui.GetFrameHeight();
        var content = new Vector2(Columns * ColW + (Columns - 1) * Gap,
            40f + 14f + Line + MaxJobs * (CardH(3) + 5f) + 4f);
        ImGui.SetWindowSize(content + pad * 2f + new Vector2(0, titleBar), ImGuiCond.Always);

        var headerTop = ImGui.GetCursorScreenPos();
        Theme.WindowHeader(FontAwesomeIcon.Trophy, "Leaderboards", "Best 3 runs per job · one per player · anonymous");
        // Refresh, on the right of the header.
        var after = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(headerTop.X + content.X - 28f, headerTop.Y + 6f));
        if (Theme.IconButton("##lbRefresh", loading ? FontAwesomeIcon.Hourglass : FontAwesomeIcon.SyncAlt,
                loading ? "Loading..." : "Refresh", size: 28f) && !loading)
            Load();
        // When it was fetched, to the left of the button.
        using (new Theme.FontScale(0.8f))
        {
            var status = loading ? "Updating..." : error ?? (loadedAt != DateTime.MinValue
                ? $"Updated {(DateTime.UtcNow - loadedAt).TotalMinutes:0} min ago"
                : "");
            var sw = ImGui.CalcTextSize(status).X;
            ImGui.GetWindowDrawList().AddText(new Vector2(headerTop.X + content.X - 28f - 8f - sw, headerTop.Y + 6f + (28f - ImGui.GetTextLineHeight()) * 0.5f),
                Theme.U32(error != null ? Theme.Warn : Theme.TextMuted), status);
        }
        ImGui.SetCursorScreenPos(after);

        if (byJob == null)
        {
            if (loading) { ImGui.Dummy(new Vector2(0, 40)); Theme.Spinner(); }
            else Theme.EmptyState(FontAwesomeIcon.Wifi, error ?? "No data yet", "The leaderboards come from the community reports.");
            return;
        }

        var me = OwnTag();
        var top = ImGui.GetCursorScreenPos();
        var bottom = top.Y;
        for (var c = 0; c < PalaceJobs.Length; c++)
        {
            var (role, jobs) = PalaceJobs[c];
            var x = top.X + c * (ColW + Gap);
            ImGui.SetCursorScreenPos(new Vector2(x, top.Y));
            using (new Theme.FontScale(0.8f))
                ImGui.TextColored(Theme.TextMuted, role.ToUpperInvariant());
            var y = top.Y + Line + 4f;
            foreach (var job in jobs)
            {
                var list = byJob.TryGetValue(job, out var t) ? t : [];
                JobCard(new Vector2(x, y), job, list, me, ColW);
                y += CardH(list.Count) + 5f;
            }
            bottom = Math.Max(bottom, y);
        }
        ImGui.SetCursorScreenPos(new Vector2(top.X, bottom));
        ImGui.Dummy(new Vector2(content.X, 1f));
    }

    private static void JobCard(Vector2 p, string job, List<Leader> top, string me, float width)
    {
        var dl = ImGui.GetWindowDrawList();
        var h = CardH(top.Count);
        var mine = top.Any(l => l.Tag == me);
        var accent = top.Count == 0 ? Theme.TextMuted : mine ? Theme.Good : Medals[0];
        dl.AddRectFilled(p, p + new Vector2(width, h), Theme.U32(accent, top.Count == 0 ? 0.03f : 0.07f), 4f);
        dl.AddRect(p, p + new Vector2(width, h), Theme.U32(accent, top.Count == 0 ? 0.15f : 0.3f), 4f);
        dl.AddText(p + new Vector2(7, 4), Theme.U32(top.Count == 0 ? Theme.TextMuted : Theme.Text), job);

        var y = p.Y + 4 + Line * 1.15f;
        if (top.Count == 0)
            using (new Theme.FontScale(0.82f))
                dl.AddText(new Vector2(p.X + 7, y), Theme.U32(Theme.TextMuted, 0.7f), "No data");
        foreach (var l in top)
        {
            using (new Theme.FontScale(0.82f))
            {
                var medal = Medals[Math.Clamp(l.Rank - 1, 0, 2)];
                dl.AddText(new Vector2(p.X + 7, y), Theme.U32(medal), $"#{l.Rank}");
                var you = l.Tag == me;
                dl.AddText(new Vector2(p.X + 7 + Line * 1.5f, y), Theme.U32(you ? Theme.Good : Theme.TextMuted), you ? "You" : l.Tag);
                // No labels on how the run ended: the reports can't always tell. The floor reached and the day.
                var floorText = $"{l.Floor}";
                var fw = ImGui.CalcTextSize(floorText).X;
                dl.AddText(new Vector2(p.X + width - fw - 7, y), Theme.U32(l.Floor >= 200 ? Medals[0] : Theme.Text), floorText);
                if (l.Date != DateTime.MinValue)
                {
                    var dateText = l.Date.ToLocalTime().ToString("d MMM yyyy");
                    var dw = ImGui.CalcTextSize(dateText).X;
                    dl.AddText(new Vector2(p.X + width - fw - dw - 14, y), Theme.U32(Theme.TextMuted, 0.75f), dateText);
                }
            }
            y += RowH;
        }
    }
}
