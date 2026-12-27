using System;
using System.Text.Json.Nodes;

namespace AutoPalace.Ipc;

/// <summary>
/// The job rotations' own "Targeting". On Auto every skill that hits more than one goes to whoever within its range gives the most hits,
/// and sleeping monsters count. On Manual every skill goes to our target.
/// </summary>
public static class TargetingTrack
{
    private const string Jobs = "BossMod.Autorotation.xan.";
    private const string Track = "Targeting";

    public static string Module(string job) => Jobs + job;

    private static bool IsTank(string module)
        => module is Jobs + "PLD" or Jobs + "WAR" or Jobs + "DRK" or Jobs + "GNB";

    /// <summary>Every skill on our target. Without <paramref name="tanks"/> theirs is left as it is: they pull packs.</summary>
    public static void OurTargetOnly(JsonObject modules, bool tanks)
    {
        foreach (var (key, node) in modules)
        {
            if (node is not JsonArray tracks || (!tanks && IsTank(key))) continue;
            var had = false;
            for (var i = tracks.Count - 1; i >= 0; i--)
                if (tracks[i]?["Track"]?.GetValue<string>() == Track) { tracks.RemoveAt(i); had = true; }
            // xan's job rotations have the track even when the preset doesn't list it (default Auto).
            var job = key.StartsWith(Jobs, StringComparison.Ordinal) && key.Length == Jobs.Length + 3;
            if (had || job) tracks.Add(new JsonObject { ["Track"] = Track, ["Option"] = "Manual" });
        }
    }
}
