using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>
/// Sends the floor history (runs.jsonl) to the plugin site, anonymously: a random install id, the plugin
/// version and the floors themselves. No character name, world or chat is in a FloorRecord.
/// The whole history goes once, 50 floors at a time; after that, new floors every few minutes.
/// What was sent is remembered in reported.txt (the last floor's time), so nothing goes twice.
/// On by default; Settings turns it off.
/// </summary>
public sealed class CommunityReporter : IDisposable
{
    private static string Endpoint => $"{Plugin.WebsiteUrl}/api/{Dungeon.Current.SiteApi}/report";
    private const int Batch = 50;
    private static readonly TimeSpan Backlog = TimeSpan.FromSeconds(150); // 50 floors / 2.5 min stays under the site's 300 / 10 min
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Refused = TimeSpan.FromMinutes(15);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly string historyPath;
    private readonly string markPath;
    private readonly Func<bool> enabled;
    private readonly string installId;
    private readonly string version;
    private readonly Timer timer;
    private DateTime nextAttempt = DateTime.UtcNow.AddSeconds(30);
    private int busy;

    public string LastResult { get; private set; } = "Nothing sent yet.";

    /// <summary>A run that stopped without a KO, to tell the site once its floors are in (job, kind).</summary>
    private (string Job, string Kind)? stopPending;
    private DateTime lastStopFloor = DateTime.MinValue;

    /// <summary>
    /// The run stopped with no KO (Stop pressed, one set at a time): the site announces its last floor if it's
    /// a record nobody announced yet. Once per floor reached: pressing Stop twice on the same floor sends one.
    /// </summary>
    public void RunStopped(string job, string kind)
    {
        if (!enabled() || string.IsNullOrEmpty(job)) return;
        var newest = NewestFloorTime();
        if (newest == DateTime.MinValue || newest == lastStopFloor) return;
        lastStopFloor = newest;
        stopPending = (job, kind);
        nextAttempt = DateTime.UtcNow.AddSeconds(5);
    }

    /// <summary>A boss killed or the run over, which the site may announce: sent within half a minute, not at the next round.</summary>
    public void SendSoon()
    {
        var soon = DateTime.UtcNow.AddSeconds(5);
        if (soon < nextAttempt) nextAttempt = soon;
    }

    private DateTime NewestFloorTime()
    {
        try
        {
            if (!File.Exists(historyPath)) return DateTime.MinValue;
            var line = File.ReadLines(historyPath).LastOrDefault(l => !string.IsNullOrWhiteSpace(l));
            return line == null ? DateTime.MinValue : JsonConvert.DeserializeObject<FloorRecord>(line)?.Time ?? DateTime.MinValue;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    public CommunityReporter(string directory, string installId, Func<bool> enabled)
    {
        historyPath = Path.Combine(directory, "runs.jsonl");
        markPath = Path.Combine(directory, "reported.txt");
        this.installId = installId;
        this.enabled = enabled;
        version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0";
        timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public void Dispose() => timer.Dispose();

    private void Tick()
    {
        if (!enabled() || DateTime.UtcNow < nextAttempt) return;
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try { nextAttempt = DateTime.UtcNow + await SendNext(); }
            catch (Exception ex)
            {
                LastResult = $"Couldn't reach the site ({ex.GetType().Name}).";
                nextAttempt = DateTime.UtcNow + Refused;
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        });
    }

    /// <summary>Sends the next batch; returns how long to wait before the next one.</summary>
    private async Task<TimeSpan> SendNext()
    {
        var sentUpTo = ReadMark();
        var pending = Unsent(sentUpTo);
        if (pending.Count == 0)
        {
            if (stopPending is not { } stop) return Idle;
            // Floors first, then the stop: the site reads the run from the floors it already has.
            var stopBody = JsonConvert.SerializeObject(new { installId, version, floors = Array.Empty<object>(), stop = new { stop.Job, stop.Kind } });
            using var stopRes = await Http.PostAsync(Endpoint, new StringContent(stopBody, Encoding.UTF8, "application/json"));
            if (stopRes.IsSuccessStatusCode || (int)stopRes.StatusCode == 400) stopPending = null;
            return stopPending == null ? Idle : Refused;
        }

        var batch = pending.Take(Batch).ToList();
        var body = JsonConvert.SerializeObject(new { installId, version, floors = batch });
        using var res = await Http.PostAsync(Endpoint, new StringContent(body, Encoding.UTF8, "application/json"));
        if (!res.IsSuccessStatusCode)
        {
            LastResult = $"The site said {(int)res.StatusCode}, trying again later.";
            // A batch the site rejects as a whole would block everything after it: skip it on a 400.
            if ((int)res.StatusCode == 400) WriteMark(batch[^1].Time);
            return Refused;
        }

        WriteMark(batch[^1].Time);
        LastResult = $"Sent {batch.Count} floor{(batch.Count == 1 ? "" : "s")} at {DateTime.Now:HH:mm}.";
        Plugin.Log.Debug("Community stats: sent {Count} floors, {Left} left", batch.Count, pending.Count - batch.Count);
        return pending.Count > Batch ? Backlog : stopPending != null ? TimeSpan.FromSeconds(10) : Idle;
    }

    private List<FloorRecord> Unsent(DateTime after)
    {
        var list = new List<FloorRecord>();
        if (!File.Exists(historyPath)) return list;
        foreach (var line in File.ReadLines(historyPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var r = JsonConvert.DeserializeObject<FloorRecord>(line);
                if (r != null && r.Time.ToUniversalTime() > after && !string.IsNullOrEmpty(r.Job)) list.Add(r);
            }
            catch
            {
                // A broken line is skipped.
            }
        }
        list.Sort((a, b) => a.Time.CompareTo(b.Time));
        return list;
    }

    private DateTime ReadMark()
    {
        try
        {
            return File.Exists(markPath) && DateTime.TryParse(File.ReadAllText(markPath).Trim(), null,
                System.Globalization.DateTimeStyles.RoundtripKind, out var t)
                ? t.ToUniversalTime()
                : DateTime.MinValue;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private void WriteMark(DateTime t) => File.WriteAllText(markPath, t.ToUniversalTime().ToString("O"));
}
