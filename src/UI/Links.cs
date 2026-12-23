using System;
using System.Diagnostics;

namespace AutoPalace.UI;

/// <summary>Opens a web page in the player's browser.</summary>
internal static class Links
{
    public static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Failed to open {Url}", url);
        }
    }
}
