using System;
using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>Tells once from a habit: the same thing seen so many times within a while.</summary>
public sealed class RepeatWatch(int times, TimeSpan within)
{
    private readonly Queue<DateTime> seen = [];

    /// <summary>Seen again now: true from the given number of times within the while on.</summary>
    public bool Again(DateTime now)
    {
        seen.Enqueue(now);
        while (now - seen.Peek() > within) seen.Dequeue();
        return seen.Count >= times;
    }
}
