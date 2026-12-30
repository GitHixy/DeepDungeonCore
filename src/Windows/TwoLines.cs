using System;

namespace AutoPalace.Windows;

/// <summary>Breaks a text over two lines at a space: as much as fits on the first, the rest on the second.</summary>
public static class TwoLines
{
    public static (string First, string Second) Split(string text, Func<string, bool> fits)
    {
        if (fits(text)) return (text, "");
        for (var at = text.LastIndexOf(' '); at > 0; at = text.LastIndexOf(' ', at - 1))
            if (fits(text[..at])) return (text[..at], text[(at + 1)..]);
        return (text, "");
    }
}
