using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AutoPalace.Ipc;

/// <summary>
/// Knightshopper only buys for plugins the player has put on its list. That permission is the player's to give, so its
/// file is read to say what's missing and never written.
/// </summary>
public static class KnightshopperConsent
{
    public const string AddUs = "type {0} in the plugin name box and press Add";
    public const string Switch = "turn on \"Allow other plugins to trigger your list purchases\"";

    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(3);
    private static (DateTime At, string? Missing) last;

    /// <summary>What the player still has to do in Knightshopper's settings; null when nothing, or when its file can't tell.</summary>
    public static string? Missing(string plugin)
    {
        if (DateTime.UtcNow - last.At < Fresh) return last.Missing;
        string? missing = null;
        try
        {
            if (Plugin.PluginInterface.ConfigDirectory.Parent is { } configs)
            {
                var file = Path.Combine(configs.FullName, "Knightshopper", "IpcSettings.json");
                if (File.Exists(file)) missing = Read(File.ReadAllText(file), plugin);
            }
        }
        catch (IOException) { /* Being saved right now: read again in a moment. */ }
        last = (DateTime.UtcNow, missing);
        return missing;
    }

    /// <summary>The same from the file's text.</summary>
    public static string? Read(string json, string plugin)
    {
        JsonNode? settings;
        try { settings = JsonNode.Parse(json); }
        catch (JsonException) { return null; }
        if (settings is not JsonObject o || o["AllowGeneralIpcs"] is not JsonValue general || !general.TryGetValue<bool>(out var on)
            || o["AllowedPlugins"] is not JsonArray allowed)
            return null;
        var listed = allowed.Any(p => p is JsonValue v && v.TryGetValue<string>(out var name) && string.Equals(name, plugin, StringComparison.OrdinalIgnoreCase));
        var add = string.Format(AddUs, plugin);
        return (on, listed) switch
        {
            (true, true) => null,
            (true, false) => add,
            (false, true) => Switch,
            _ => $"{Switch}, then {add}",
        };
    }
}
