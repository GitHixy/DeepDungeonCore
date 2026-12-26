using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AutoPalace.Dungeons;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>A bug the player describes in game, sent to the plugin site when they press Send. The limits are the site's too (api/deep-dungeon/bug).</summary>
public static class BugReport
{
    public const int MinText = 10;
    public const int MaxText = 1500;
    public const int MaxContact = 60;
    public const int MaxLog = 128 * 1024;

    /// <summary>What it's about: the site's word for it, and the form's.</summary>
    public static readonly (string Key, string Label)[] Topics =
    [
        ("stuck", "Stuck"), ("death", "Death"), ("items", "Items"), ("display", "Display"), ("other", "Other"),
    ];

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly Regex UserFolder = new(@"([\\/]Users[\\/])[^\\/\r\n]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The log without the Windows user name in its paths and without the character's name.</summary>
    public static string WithoutNames(string log, string? character)
    {
        log = UserFolder.Replace(log, "$1...");
        if (string.IsNullOrWhiteSpace(character)) return log;
        return log.Replace(character, "(you)", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The head and as many of the last lines as fit in <paramref name="max"/> bytes once compressed.</summary>
    public static byte[] Pack(string head, IReadOnlyList<string> lines, int max = MaxLog)
    {
        for (var keep = lines.Count; ; keep /= 2)
        {
            var packed = Gzip(head + "\n" + string.Join("\n", lines.Skip(lines.Count - keep)));
            if (packed.Length <= max || keep == 0) return packed;
        }
    }

    private static byte[] Gzip(string text)
    {
        using var to = new MemoryStream();
        using (var zip = new GZipStream(to, CompressionLevel.Optimal)) zip.Write(Encoding.UTF8.GetBytes(text));
        return to.ToArray();
    }

    /// <summary>Null when it arrived, otherwise what to tell the player.</summary>
    public static async Task<string?> Send(string installId, string topic, string text, string contact, string job, int floor, byte[]? log)
    {
        try
        {
            var body = JsonConvert.SerializeObject(new
            {
                plugin = Dungeon.Current.SiteApi, installId, version = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0",
                topic, text = text.Trim(), contact = contact.Trim(), job, floor, log = log == null ? null : Convert.ToBase64String(log),
            });
            using var res = await Http.PostAsync($"{Plugin.WebsiteUrl}/api/deep-dungeon/bug", new StringContent(body, Encoding.UTF8, "application/json"));
            if (res.IsSuccessStatusCode) return null;
            Plugin.Log.Debug("Bug report: the site said {Status}", (int)res.StatusCode);
            return (int)res.StatusCode switch
            {
                429 => "That's five reports in an hour: try again a little later.",
                503 => "The site can't take more reports right now. Discord always works.",
                _ => $"The site didn't take it ({(int)res.StatusCode}). Try again, or tell us on Discord.",
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug("Bug report not sent: {Error}", ex.Message);
            return "Couldn't reach the site. Your text is still here: try again.";
        }
    }
}
