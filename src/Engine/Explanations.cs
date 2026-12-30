using System;
using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>
/// What the overlay says about a decision that looks odd from outside, one at a time. Each stays long enough to be read, and
/// the same one isn't said again for a while.
/// </summary>
public sealed class Explanations
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan Least = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan Again = TimeSpan.FromSeconds(90);

    /// <summary>One that waited longer than this is about something already over.</summary>
    private static readonly TimeSpan Waits = TimeSpan.FromSeconds(8);

    private readonly Dictionary<string, DateTime> said = [];
    private (string Key, string Text, DateTime At)? shown;
    private (string Key, string Text, DateTime At)? next;

    /// <param name="key">What kind of decision it is: the same kind counts as the same one, whatever numbers are in the text.</param>
    public void Say(string key, string text, DateTime now)
    {
        if (shown is { } s && s.Key == key && now - s.At < Fresh)
        {
            shown = s with { Text = text };
            return;
        }
        if (said.TryGetValue(key, out var at) && now - at < Again) return;
        if (shown is { } current && now - current.At < Least) next = (key, text, now);
        else Show(key, text, now);
    }

    /// <summary>The latest one and how long ago it was first shown; null before the first.</summary>
    public (string Text, TimeSpan Age)? Latest(DateTime now)
    {
        if (next is { } n && (shown is not { } s || now - s.At >= Least))
        {
            next = null;
            if (now - n.At <= Waits) Show(n.Key, n.Text, now);
        }
        return shown is { } l ? (l.Text, now - l.At) : null;
    }

    private void Show(string key, string text, DateTime now)
    {
        shown = (key, text, now);
        said[key] = now;
        next = null;
    }
}
