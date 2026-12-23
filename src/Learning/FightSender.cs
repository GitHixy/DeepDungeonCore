using AutoPalace.Dungeons;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>
/// Sends the finished fight recordings to the plugin site, one at a time, and deletes each once it's there. They wait in
/// the fights folder, at most <see cref="MaxWaiting"/>. Turned off, nothing is written and what was waiting is deleted.
/// </summary>
public sealed class FightSender : IDisposable
{
    /// <summary>The site takes no bigger one (lib/deep-dungeon recording route).</summary>
    public const int MaxFile = 64 * 1024;
    private const int MaxWaiting = 100;
    private static readonly TimeSpan BetweenTwo = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Refused = TimeSpan.FromMinutes(15);

    private static string Endpoint => $"{Plugin.WebsiteUrl}/api/deep-dungeon/recording";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>What the site gets with a recording, kept next to it as JSON.</summary>
    private sealed record Waiting(DateTime PlayedAt, string Version, string Job, string Kind, int Floor, bool Died, string Data);

    private readonly string folder;
    private readonly string installId;
    private readonly Func<bool> enabled;
    private readonly string version;
    private readonly Timer timer;
    private DateTime nextAttempt = DateTime.UtcNow.AddMinutes(1);
    private int busy;

    public string LastResult { get; private set; } = "Nothing sent yet.";

    public FightSender(string directory, string installId, Func<bool> enabled)
    {
        folder = Path.Combine(directory, "fights");
        this.installId = installId;
        this.enabled = enabled;
        version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0";
        timer = new Timer(_ => Tick(), null, BetweenTwo, BetweenTwo);
    }

    public void Dispose() => timer.Dispose();

    /// <summary>Compresses and keeps a floor's recording until it's sent. Off the game's thread.</summary>
    public void Keep(FightRecording recording, double seconds, FloorRecord floor)
    {
        var (time, job, kind, number, died) = (floor.Time, floor.Job, floor.Kind, floor.Floor, floor.Died);
        _ = Task.Run(() =>
        {
            try
            {
                using (recording)
                {
                    var data = recording.Finish(seconds, died);
                    if (!enabled() || data.Length > MaxFile) return;
                    Directory.CreateDirectory(folder);
                    var path = Path.Combine(folder, $"{time.ToUniversalTime():yyyyMMdd-HHmmss-fff}.json");
                    File.WriteAllText(path + ".part", JsonConvert.SerializeObject(new Waiting(time.ToUniversalTime(), version, job, kind, number, died, Convert.ToBase64String(data))));
                    File.Move(path + ".part", path, overwrite: true);
                    foreach (var old in Files().SkipLast(MaxWaiting)) File.Delete(old);
                    Plugin.Log.Debug("Fight recording: floor {Floor}, {Bytes} bytes", number, data.Length);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Couldn't keep the fight recording");
            }
        });
    }

    /// <summary>Oldest first: the names are times.</summary>
    private string[] Files()
        => Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.Ordinal)] : [];

    private void Tick()
    {
        if (DateTime.UtcNow < nextAttempt || Interlocked.Exchange(ref busy, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                if (!enabled())
                    foreach (var f in Files()) File.Delete(f);
                else if (Files().FirstOrDefault() is { } next)
                    await Send(next);
            }
            catch (Exception ex)
            {
                LastResult = $"Couldn't send a recording ({ex.GetType().Name}).";
                nextAttempt = DateTime.UtcNow + Refused;
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        });
    }

    private async Task Send(string path)
    {
        Waiting? w = null;
        try { w = JsonConvert.DeserializeObject<Waiting>(await File.ReadAllTextAsync(path)); }
        catch (JsonException) { /* Cut short by a crash: deleted below. */ }
        if (w == null)
        {
            File.Delete(path);
            return;
        }

        var body = JsonConvert.SerializeObject(new
        {
            plugin = Dungeon.Current.SiteApi, installId, version = w.Version, playedAt = w.PlayedAt,
            job = w.Job, kind = w.Kind, floor = w.Floor, died = w.Died, data = w.Data,
        });
        using var res = await Http.PostAsync(Endpoint, new StringContent(body, Encoding.UTF8, "application/json"));
        if (res.IsSuccessStatusCode) LastResult = $"Sent floor {w.Floor}'s fights at {DateTime.Now:HH:mm}.";
        else
        {
            LastResult = $"The site said {(int)res.StatusCode}, trying again later.";
            nextAttempt = DateTime.UtcNow + Refused;
        }
        // One the site will never take would block those after it.
        if (res.IsSuccessStatusCode || (int)res.StatusCode == 400) File.Delete(path);
    }
}
