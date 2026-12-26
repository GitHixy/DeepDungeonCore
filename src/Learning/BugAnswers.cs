using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>A bug report the developer answered.</summary>
public sealed record BugAnswer(long Id, DateTimeOffset SentAt, string Topic, string Text, string Status, string Reply, DateTimeOffset AnsweredAt)
{
    /// <summary>Where the report stands, in the player's words for it.</summary>
    public string Standing => Status switch { "open" => "In review", "fixed" => "Fixed", "closed" => "Closed", _ => "Received" };
}

/// <summary>
/// Asks the plugin site for answers to the reports sent from here: at the start and every half hour, and only for a
/// while after a report. Without one it asks once, at the start and only with the anonymous stats on: older versions
/// didn't note when a report left.
/// </summary>
public sealed class BugAnswers : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(30);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly CancellationTokenSource cts = new();
    private readonly Func<DateTime?> lastReport;
    private readonly Func<bool> sharing;
    private readonly string installId;

    public IReadOnlyList<BugAnswer> All { get; private set; } = [];

    public BugAnswers(string installId, Func<DateTime?> lastReport, Func<bool> sharing)
    {
        this.sharing = sharing;
        this.installId = installId;
        this.lastReport = lastReport;
        _ = Task.Run(() => Loop(cts.Token));
    }

    /// <summary>Answers are waited for this long after the last report.</summary>
    public static bool Waiting(DateTime? lastReport, DateTime now) => lastReport is { } at && now - at < TimeSpan.FromDays(60);

    public static bool Unread(IEnumerable<BugAnswer> answers, DateTimeOffset seen) => answers.Any(a => a.AnsweredAt > seen);

    public static IReadOnlyList<BugAnswer> Read(string json)
        => JsonConvert.DeserializeObject<Reply>(json, new JsonSerializerSettings { DateParseHandling = DateParseHandling.DateTimeOffset })?.Answers ?? [];

    private async Task Loop(CancellationToken token)
    {
        try
        {
            if (lastReport() == null && sharing()) await Ask(token);
            while (!token.IsCancellationRequested)
            {
                if (Waiting(lastReport(), DateTime.UtcNow)) await Ask(token);
                await Task.Delay(Every, token);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task Ask(CancellationToken token)
    {
        try
        {
            var body = JsonConvert.SerializeObject(new { plugin = Dungeon.Current.SiteApi, installId });
            using var res = await Http.PostAsync($"{Plugin.WebsiteUrl}/api/deep-dungeon/bug/answers", new StringContent(body, Encoding.UTF8, "application/json"), token);
            if (res.IsSuccessStatusCode) All = Read(await res.Content.ReadAsStringAsync(token));
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Plugin.Log.Debug("Bug answers: couldn't reach the site ({Error})", ex.GetType().Name);
        }
    }

    public void Dispose()
    {
        cts.Cancel();
        cts.Dispose();
    }

    private sealed record Reply(List<BugAnswer> Answers);
}
