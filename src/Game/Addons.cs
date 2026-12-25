using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;


namespace AutoPalace.Game;

/// <summary>Finding the game's windows and answering them.</summary>
public static unsafe class Addons
{
    public const string DeepDungeonMenu = "DeepDungeonMenu";
    public const string DeepDungeonSaveData = "DeepDungeonSaveData";
    public const string DeepDungeonResult = "DeepDungeonResult";
    public const string SelectYesno = "SelectYesno";
    public const string SelectString = "SelectString";
    public const string SelectIconString = "SelectIconString";
    public const string Talk = "Talk";
    /// <summary>The appraiser's list of sealed items ("Lockbox"): a row index picks one.</summary>
    public const string ItemInspectionList = "ItemInspectionList";
    /// <summary>What one appraisal gave; 0 goes on to the next.</summary>
    public const string ItemInspectionResult = "ItemInspectionResult";
    public const string ContentsFinderConfirm = "ContentsFinderConfirm";
    /// <summary>The Deep Dungeon character info window (aetherpool, pomanders) the game opens on each floor.</summary>
    public const string DeepDungeonStatus = "DeepDungeonStatus";

    /// <summary>Closes a window if it's open. True if it was.</summary>
    public static bool Close(string name)
    {
        var addon = Get(name);
        if (addon == null || !addon->IsVisible) return false;
        addon->Close(true);
        return true;
    }

    /// <summary>The names of the windows on screen (for logs when an expected one doesn't show).</summary>
    public static List<string> OpenWindows()
    {
        var names = new List<string>();
        var mgr = RaptureAtkUnitManager.Instance();
        if (mgr == null) return names;
        var list = mgr->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list.Count; i++)
        {
            var u = list.Entries[i].Value;
            if (u != null && u->IsVisible) names.Add(u->NameString);
        }
        return names;
    }

    public static AtkUnitBase* Get(string name)
    {
        var mgr = RaptureAtkUnitManager.Instance();
        return mgr == null ? null : mgr->GetAddonByName(name);
    }

    /// <summary>The window exists, is shown and has finished loading.</summary>
    public static bool IsReady(AtkUnitBase* addon)
        => addon != null && addon->IsVisible && addon->UldManager.LoadedState == AtkLoadState.Loaded;

    public static bool IsReady(string name) => IsReady(Get(name));

    public static bool TryGetReady(string name, out AtkUnitBase* addon)
    {
        addon = Get(name);
        return IsReady(addon);
    }

    /// <summary>Sends integer values back to a window, like clicking one of its buttons.</summary>
    public static void Callback(AtkUnitBase* addon, bool close, params int[] values)
    {
        if (addon == null) return;
        var atk = stackalloc AtkValue[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            atk[i].Type = AtkValueType.Int;
            atk[i].Int = values[i];
        }
        Plugin.Log.Debug("Callback {Addon} [{Values}]", addon->NameString, string.Join(", ", values));
        addon->FireCallback((uint)values.Length, atk, close);
    }

    /// <summary>Every string the window carries, e.g. a prompt or the options of a menu.</summary>
    public static List<string> Strings(AtkUnitBase* addon)
    {
        var result = new List<string>();
        if (addon == null || addon->AtkValues == null) return result;
        for (var i = 0; i < addon->AtkValuesCount; i++)
        {
            var v = addon->AtkValues[i];
            if (v.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString)
            {
                try
                {
                    var text = v.String.Value != null
                        ? Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)v.String.Value).TextValue
                        : v.GetValueAsString();
                    text = PlainText(text);
                    if (!string.IsNullOrWhiteSpace(text))
                        result.Add(text);
                }
                catch
                {
                    // A string we can't decode is just skipped.
                }
            }
        }
        return result;
    }

    /// <summary>
    /// A window's text without the game's markup: an item link or a colour is a payload from 0x02 to
    /// 0x03 that otherwise shows up as stray characters. The words between payloads stay.
    /// </summary>
    public static string PlainText(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\u0002')
            {
                var end = text.IndexOf('\u0003', i + 1);
                if (end < 0) break;
                i = end;
                continue;
            }
            if (char.IsControl(c) || c == '\uFFFD' || char.IsSurrogate(c) || (c >= '\uE000' && c <= '\uF8FF')) continue;
            sb.Append(c);
        }
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>The buttons of a window from top to bottom, by their text.</summary>
    public static List<string> Buttons(AtkUnitBase* addon)
    {
        var found = new List<(float Y, string Text)>();
        if (addon == null) return [];
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || !node->IsVisible()) continue;
            var button = node->GetAsAtkComponentButton();
            if (button == null || button->ButtonTextNode == null) continue;
            var text = PlainText(button->ButtonTextNode->NodeText.ToString());
            if (text.Length > 0) found.Add((node->ScreenY, text));
        }
        found.Sort((a, b) => a.Y.CompareTo(b.Y));
        return found.ConvertAll(f => f.Text);
    }

    /// <summary>The question a Yes/No box is asking.</summary>
    public static string YesnoText(AtkUnitBase* addon)
    {
        var strings = Strings(addon);
        return strings.Count > 0 ? strings[0] : string.Empty;
    }

    public static void ClickYes(AtkUnitBase* addon) => Callback(addon, true, 0);
    public static void ClickNo(AtkUnitBase* addon) => Callback(addon, true, 1);

    /// <summary>Clicks a row of the appraiser's list as the mouse would: a callback alone isn't taken.</summary>
    public static bool ClickInspectionRow(AtkUnitBase* addon, int row)
    {
        if (addon == null || !IsReady(addon)) return false;
        var list = addon->GetComponentListById(7);
        if (list == null) return false;
        list->SelectItem(row, true);
        AtkComponentListItemRenderer* renderer = null;
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var node = list->UldManager.NodeList[i]->GetAsAtkComponentNode();
            var r = node != null ? node->GetAsAtkComponentListItemRenderer() : null;
            if (r != null && r->ListItemIndex == row) { renderer = r; break; }
        }
        if (renderer == null) return false;
        var data = new AtkEventData();
        data.ListItemData.ListItemRenderer = renderer;
        data.ListItemData.SelectedIndex = row;
        data.ListItemData.MouseButtonId = 0;
        var evt = new AtkEvent { Node = renderer->AtkResNode, Listener = (AtkEventListener*)addon, Param = 0 };
        Plugin.Log.Debug("Click {Addon} row {Row}", addon->NameString, row);
        addon->ReceiveEvent(AtkEventType.ListItemClick, 0, &evt, &data);
        return true;
    }

    /// <summary>Picks an option of a SelectString menu.</summary>
    public static void SelectOption(AtkUnitBase* addon, int index) => Callback(addon, true, index);

    /// <summary>Clicks through one page of an NPC's dialogue.</summary>
    public static void AdvanceTalk(AtkUnitBase* addon)
    {
        if (addon == null) return;
        if (!IsReady(addon)) return;
        var stage = AtkStage.Instance();
        if (stage == null) return;

        // The game reads the event's listener and target: an empty event crashes it.
        var evt = new AtkEvent
        {
            Listener = &addon->AtkEventListener,
            Target = &stage->AtkEventTarget,
        };
        var data = new AtkEventData();
        addon->ReceiveEvent(AtkEventType.MouseClick, 0, &evt, &data);
    }

    /// <summary>Closes a window as if Escape was pressed.</summary>
    public static void Close(AtkUnitBase* addon)
    {
        if (addon != null)
            addon->Close(true);
    }

    /// <summary>The options of a SelectString or SelectIconString menu, in click order.</summary>
    public static List<string> MenuEntries(AtkUnitBase* addon, bool iconMenu)
    {
        var result = new List<string>();
        if (addon == null) return result;
        PopupMenu* menu = iconMenu
            ? &((AddonSelectIconString*)addon)->PopupMenu.PopupMenu
            : &((AddonSelectString*)addon)->PopupMenu.PopupMenu;
        for (var i = 0; i < menu->EntryCount; i++)
        {
            var ptr = menu->EntryNames[i].Value;
            result.Add(ptr == null ? string.Empty : Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)ptr).TextValue);
        }
        return result;
    }

    /// <summary>Index of the first option whose text contains <paramref name="needle"/>, or -1.</summary>
    public static int FindOption(List<string> options, Func<string, bool> match)
    {
        for (var i = 0; i < options.Count; i++)
            if (match(options[i]))
                return i;
        return -1;
    }
}
