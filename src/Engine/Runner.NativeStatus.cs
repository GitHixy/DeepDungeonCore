using System;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>
/// The game's Deep Dungeon character info window pops up on every floor: closed 3 s after it shows
/// up at the start of a floor when the option is on. Later on it's left alone, so it can still be opened by hand.
/// </summary>
public sealed partial class Runner
{
    private DateTime nativeStatusCheck = DateTime.MinValue;
    private DateTime nativeStatusSeen = DateTime.MinValue;

    /// <summary>How long it stays up before it's closed.</summary>
    private static readonly TimeSpan NativeStatusShown = TimeSpan.FromSeconds(3);

    private void CloseNativeStatus(DateTime now)
    {
        if (!Config.HideNativeStatus || floor == 0 || now - floorStart > TimeSpan.FromSeconds(20)) return;
        if (now - nativeStatusCheck < TimeSpan.FromSeconds(0.25)) return;
        nativeStatusCheck = now;
        if (!Addons.IsReady(Addons.DeepDungeonStatus))
        {
            nativeStatusSeen = DateTime.MinValue;
            return;
        }
        if (nativeStatusSeen == DateTime.MinValue || nativeStatusSeen < floorStart) nativeStatusSeen = now;
        if (now - nativeStatusSeen < NativeStatusShown) return;
        if (Addons.Close(Addons.DeepDungeonStatus))
            Plugin.Log.Debug("Floor {Floor}: closed the game's character info window", floor);
    }
}
