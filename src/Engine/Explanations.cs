using System;
using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>What the overlay says about our latest decisions, newest first. The same kind of decision doesn't fill the list.</summary>
public sealed class Explanations
{
    /// <param name="At">When it was decided.</param>
    /// <param name="Last">When it was last said: later than <paramref name="At"/> while it goes on.</param>
    public readonly record struct Entry(string Key, string Text, DateTime At, DateTime Last)
    {
        /// <summary>Just decided, or still going on.</summary>
        public bool Live(DateTime now) => now - At < Fresh || now - Last < GoesOn;
    }

    /// <summary>How many the list holds.</summary>
    public const int Kept = 5;
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(8);

    /// <summary>Said again this soon, it's the same decision still going on.</summary>
    private static readonly TimeSpan GoesOn = TimeSpan.FromSeconds(2);

    /// <summary>One of the same kind takes the place of the one before for this long.</summary>
    private static readonly TimeSpan SameKind = TimeSpan.FromSeconds(45);

    private readonly List<Entry> latest = [];

    public IReadOnlyList<Entry> Latest => latest;

    /// <param name="key">What kind of decision it is, whatever numbers are in the text.</param>
    public void Say(string key, string text, DateTime now)
    {
        var i = latest.FindIndex(e => e.Key == key && now - e.Last < SameKind);
        if (i >= 0)
        {
            var before = latest[i];
            if (now - before.Last < GoesOn)
            {
                latest[i] = before with { Text = text, Last = now };
                return;
            }
            latest.RemoveAt(i);
        }
        latest.Insert(0, new Entry(key, text, now, now));
        if (latest.Count > Kept) latest.RemoveAt(Kept);
    }
}
