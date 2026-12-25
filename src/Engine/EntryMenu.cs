using System;
using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>Reading the entry NPC's menu: its texts are a title, the character and the aetherpool, then the lines to click.</summary>
public static class EntryMenu
{
    /// <summary>The line that resets a save, counted from "Enter ..." as the menu's answers are; -1 when it isn't there.</summary>
    public static int ResetLine(IReadOnlyList<string> texts)
    {
        var first = -1;
        for (var i = 0; i < texts.Count; i++)
        {
            if (first < 0)
            {
                if (texts[i].StartsWith("Enter ", StringComparison.OrdinalIgnoreCase)) first = i;
            }
            else if (texts[i].StartsWith("Reset ", StringComparison.OrdinalIgnoreCase)) return i - first;
        }
        return -1;
    }
}
