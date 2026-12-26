using System.Globalization;
using System.Text.RegularExpressions;

namespace AutoPalace.Learning;

/// <summary>When a timed move comes, from the bestiary's note about it.</summary>
public static class MoveTimer
{
    /// <summary>The share of its HP an enrage comes at, 0 when the note gives none: "enrage; used at 15% HP", "below 30% HP".</summary>
    public static float EnrageAt(string note)
        => note.Contains("enrage", System.StringComparison.OrdinalIgnoreCase) && Regex.Match(note, @"(\d+)% HP") is { Success: true } m
            ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100f : 0f;

    /// <summary>
    /// Seconds into the fight, 0 when the note gives none: "used 37 seconds after pull", "used about 1 minute after pull",
    /// "Used after 55 seconds", "used after 25s".
    /// </summary>
    public static int AfterPull(string note)
    {
        var m = Regex.Match(note, @"(\d+)\s*(seconds?|minutes?)\s*after\s*pull|used\s*after\s*(\d+)\s*s(?:econds?)?\b", RegexOptions.IgnoreCase);
        if (!m.Success) return 0;
        if (m.Groups[3].Success) return int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)
               * (m.Groups[2].Value.StartsWith("m", System.StringComparison.OrdinalIgnoreCase) ? 60 : 1);
    }
}
