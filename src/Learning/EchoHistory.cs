using System;
using System.Collections.Generic;

namespace AutoPalace.Learning;

/// <summary>What something was at each moment of the last <paramref name="kept"/>.</summary>
public sealed class EchoHistory<T>(TimeSpan kept)
{
    private readonly List<(DateTime At, T Value)> values = [];

    public void Add(DateTime at, T value)
    {
        values.Add((at, value));
        // The last one older than that stays: it's what the value was back then.
        while (values.Count > 1 && at - values[1].At >= kept) values.RemoveAt(0);
    }

    /// <summary>What it was so many seconds ago; false when that's before the first one.</summary>
    public bool Ago(DateTime now, double seconds, out T value)
    {
        // Half a look of slack: looks a second apart come a few milliseconds early or late.
        var then = now - TimeSpan.FromSeconds(seconds - 0.05);
        var i = values.FindLastIndex(v => v.At <= then);
        value = i >= 0 ? values[i].Value : default!;
        return i >= 0;
    }

    public void Clear() => values.Clear();
}
