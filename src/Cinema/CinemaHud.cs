using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AutoPalace.Cinema;

/// <summary>
/// The game's windows out of the picture, all but the numbers and messages of a fight. Only what they draw is turned off:
/// each stays open and shown for the game, and for whoever reads or answers it.
/// </summary>
public sealed unsafe class CinemaHud
{
    private static readonly string[] Kept = ["ScreenLog", "FlyText", "PopUp", "WideText", "ScreenText", "AreaText", "LocationTitle", "TextChain", "BattleTalk", "_Image"];

    private readonly HashSet<ushort> hidden = [];
    private bool begun, hiddenBefore;

    public static bool Stays(string window) => Kept.Any(k => window.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>To be called every frame: windows open and come back by themselves.</summary>
    public void Hide()
    {
        if (!begun) Begin();
        Each(hide: true);
    }

    /// <summary>
    /// Other plugins leave the picture when the game says its interface is hidden. It says so, and then goes on drawing: the
    /// fight's numbers are part of that interface.
    /// </summary>
    private void Begin()
    {
        var atk = RaptureAtkModule.Instance();
        if (atk == null) return;
        begun = true;
        hiddenBefore = !atk->IsUiVisible;
        atk->IsUiVisible = false;
        atk->RaptureAtkUnitManager.AtkUnitManager.Flags &= ~AtkUnitManagerFlags.UiHidden;
        KeepHitSpark(true);
    }

    public void Show()
    {
        Each(hide: false);
        var atk = RaptureAtkModule.Instance();
        if (begun && atk != null)
        {
            atk->RaptureAtkUnitManager.AtkUnitManager.Flags |= AtkUnitManagerFlags.UiHidden;
            atk->IsUiVisible = !hiddenBefore;
        }
        if (begun) KeepHitSpark(false);
        begun = false;
        hidden.Clear();
    }

    /// <summary>HitSpark draws the fight's numbers in the game's place: they stay too.</summary>
    private static void KeepHitSpark(bool keep)
    {
        try
        {
            var call = Plugin.PluginInterface.GetIpcSubscriber<bool, object>("HitSpark.KeepVisible");
            if (call.HasAction) call.InvokeAction(keep);
        }
        catch (Exception e)
        {
            Plugin.Log.Debug($"Cinematic camera: HitSpark didn't answer ({e.Message})");
        }
    }

    private void Each(bool hide)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return;
        var windows = manager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows.Entries[i].Value;
            if (window == null || window->RootNode == null) continue;
            if (!hide)
            {
                if (hidden.Contains(window->Id)) window->RootNode->ToggleVisibility(true);
            }
            else if (window->IsVisible && window->RootNode->IsVisible() && !Stays(window->NameString))
            {
                window->RootNode->ToggleVisibility(false);
                hidden.Add(window->Id);
            }
        }
    }
}
