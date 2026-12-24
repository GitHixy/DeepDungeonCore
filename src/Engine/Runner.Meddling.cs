using System;
using System.Linq;

namespace AutoPalace.Engine;

/// <summary>
/// Something else on this PC that keeps switching VBM off. Put right every 4 s, the character walks 3 y and stands still
/// for the rest of them: from the third time on it's put right at once, and the player is told.
/// </summary>
public sealed partial class Runner
{
    private readonly RepeatWatch meddling = new(3, TimeSpan.FromSeconds(20));
    private DateTime vbmMeddledUntil;
    private bool meddlingTold;

    /// <param name="what">What was off, for the player.</param>
    /// <param name="mark">The same for the floor's report, next to the plugins that could be behind it.</param>
    private void NoteMeddling(DateTime now, string what, string mark)
    {
        if (!meddling.Again(now)) return;
        vbmMeddledUntil = now + TimeSpan.FromSeconds(30);
        if (record?.Rivals is { } rivals && !rivals.Contains(mark)) rivals.Add(mark);
        if (meddlingTold) return;
        meddlingTold = true;
        Say($"Another plugin keeps switching VBM's {what} off, and the character stops each time. I switch it back on at once, but better find it and turn it off"
            + (Deps.WatchedLoaded.Count > 0 ? $". Loaded here: {string.Join(", ", Deps.WatchedLoaded)}." : "."));
    }
}
