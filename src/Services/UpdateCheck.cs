using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace AutoPalace.Services;

/// <summary>
/// Tells the player when the custom repository has a newer AutoPalace than the one running: a bot that
/// plays the title run should never fight with last week's fixes. Checked after login and every two hours;
/// one chat line and a toast per new version, nothing is downloaded.
/// </summary>
public sealed class UpdateCheck : IDisposable
{
    private const string RepoUrl = "https://raw.githubusercontent.com/GitHixy/GitHixy-CustomRepo-FFXIV/main/repo.json";
    private readonly CancellationTokenSource cts = new();
    private string announced = string.Empty;

    /// <summary>The newer version on the repository, or null when this one is current (or unknown).</summary>
    public string? NewerVersion { get; private set; }

    public UpdateCheck() => _ = Task.Run(() => Loop(cts.Token));

    private async Task Loop(CancellationToken token)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"{Dungeon.Current.PluginName}-UpdateCheck");
        try
        {
            while (!token.IsCancellationRequested)
            {
                // The chat line only reaches a logged-in player.
                while (!Plugin.ClientState.IsLoggedIn && !token.IsCancellationRequested)
                    await Task.Delay(TimeSpan.FromSeconds(10), token);
                await CheckOnce(http, token);
                await Task.Delay(TimeSpan.FromHours(2), token);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task CheckOnce(HttpClient http, CancellationToken token)
    {
        try
        {
            var json = JArray.Parse(await http.GetStringAsync(RepoUrl, token));
            var entry = json.OfType<JObject>().FirstOrDefault(p => (string?)p["InternalName"] == Dungeon.Current.PluginName);
            if (entry == null || !Version.TryParse((string?)entry["AssemblyVersion"], out var latest)) return;
            var current = typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0);
            if (latest <= current) { NewerVersion = null; return; }

            NewerVersion = $"{latest.Major}.{latest.Minor}.{latest.Build}";
            if (announced == NewerVersion) return;
            announced = NewerVersion;
            var text = $"{Dungeon.Current.PluginName} {NewerVersion} is out (you have {current.Major}.{current.Minor}.{current.Build}). "
                       + "Update it from /xlplugins before the next run: it carries fixes for the deeper floors.";
            Plugin.Log.Info("Update available: {Latest} (running {Current})", latest, current);
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                Plugin.ChatGui.PrintError(text, Dungeon.Current.PluginName);
                Plugin.ToastGui.ShowQuest($"{Dungeon.Current.PluginName} {NewerVersion} is available: update it from /xlplugins.");
            });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Plugin.Log.Debug("Update check failed: {Message}", ex.Message);
        }
    }

    public void Dispose()
    {
        cts.Cancel();
        cts.Dispose();
    }
}
