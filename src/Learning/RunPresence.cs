using AutoPalace.Dungeons;
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>
/// Tells the plugin site a run is going on, for its live counter: when it starts, every 2 minutes after that, and when
/// it stops. Only the plugin's name and the random install id are sent, and nothing with "Share anonymous stats" off.
/// Nothing is sent on unload: an update picks the run back up, and the site drops a run it hasn't heard from in 5 minutes.
/// </summary>
public sealed class RunPresence : IDisposable
{
    private static string Endpoint => $"{Plugin.WebsiteUrl}/api/deep-dungeon/running";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly string installId;
    private readonly Func<bool> running;
    private readonly PresenceClock clock = new();
    private readonly Timer timer;
    private int busy;

    /// <param name="running">A run is going on and may be shared.</param>
    public RunPresence(string installId, Func<bool> running)
    {
        this.installId = installId;
        this.running = running;
        timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public void Dispose() => timer.Dispose();

    private void Tick()
    {
        var now = DateTime.UtcNow;
        var going = running();
        if (!clock.Due(going, now) || Interlocked.Exchange(ref busy, 1) == 1) return;
        clock.Tried(now);
        _ = Task.Run(async () =>
        {
            try
            {
                var body = JsonConvert.SerializeObject(new { plugin = Dungeon.Current.SiteApi, installId, running = going });
                using var res = await Http.PostAsync(Endpoint, new StringContent(body, Encoding.UTF8, "application/json"));
                if (res.IsSuccessStatusCode) clock.Told(going);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug("Live counter: couldn't reach the site ({Error})", ex.GetType().Name);
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        });
    }
}
