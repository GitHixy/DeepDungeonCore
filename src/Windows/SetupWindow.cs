using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using AutoPalace.Ipc;
using AutoPalace.UI;

namespace AutoPalace.Windows;

/// <summary>
/// The short guide shown before the first start, and again whenever Start finds a plugin missing or in the
/// way: what AutoPalace needs, what fights it and why, and a tip to keep a Dalamud collection for it.
/// Everything is re-checked live, so the player sees each line turn green as they fix it.
/// </summary>
public class SetupWindow : Window
{
    private readonly Plugin plugin;

    public SetupWindow(Plugin plugin) : base($"{Dungeon.Current.PluginName} setup###{Dungeon.Current.PluginName}Setup")
    {
        this.plugin = plugin;
        IsOpen = false;
        Size = new Vector2(600, 620);
        SizeConstraintMin = new Vector2(480, 400);
        SizeConstraintMax = new Vector2(1000, 1200);
        CenterOnAppearing = true;
    }

    private Dependencies Deps => plugin.Runner.Deps;

    protected override void DrawContents()
    {
        Deps.Refresh();
        Theme.WindowHeader(FontAwesomeIcon.ClipboardCheck, "Before the first run", "Three quick checks, re-done live as you fix them");

        var footer = ImGui.GetFrameHeight() + 30f;
        using (var body = Theme.Region("##SetupBody", new Vector2(0, ImGui.GetContentRegionAvail().Y - footer)))
        {
            if (body)
            {
                Theme.UpdateBanner(plugin.Updates.NewerVersion);
                DrawRequired();
                Theme.Rule();
                DrawConflicts();
                Theme.Rule();
                DrawCollectionTip();
            }
        }
        DrawFooter();
    }

    private static void Step(int number, string title, bool done)
    {
        Theme.Icon(done ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.Circle, done ? Theme.Good : Theme.Gold);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, $"{number}. {title}");
        ImGui.Spacing();
    }

    private void DrawRequired()
    {
        Step(1, $"Install the plugins {Dungeon.Current.PluginName} drives", Deps.RequiredOk);
        ImGui.TextColored(Theme.TextMuted, $"{Dungeon.Current.PluginName} doesn't fight or walk by itself: it tells these three what to do.");
        ImGui.Spacing();
        foreach (var d in Deps.All)
        {
            ImGui.PushID(d.Name);
            var (icon, color, state) = d.State switch
            {
                DependencyState.Ready => (FontAwesomeIcon.CheckCircle, Theme.Good, "ready"),
                DependencyState.NotResponding => (FontAwesomeIcon.ExclamationCircle, Theme.Warn, "loaded, not answering yet"),
                _ => (FontAwesomeIcon.TimesCircle, Theme.Bad, "missing"),
            };
            ImGui.Indent(20);
            Theme.Icon(icon, color);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, d.Name);
            ImGui.SameLine();
            ImGui.TextColored(color, state);
            ImGui.Indent(24);
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.TextFaint, d.Why);
            ImGui.PopTextWrapPos();
            if (!d.Ok)
            {
                if (Theme.GhostButton("Find in the plugin installer"))
                    Dependencies.OpenInstaller(d.Install);
                if (d.RepoUrl != null)
                {
                    ImGui.SameLine();
                    if (Theme.GhostButton("Copy its repository URL"))
                        ImGui.SetClipboardText(d.RepoUrl);
                    if (ImGui.IsItemHovered())
                        Theme.Tooltip($"{d.RepoUrl}\nAdd it in /xlsettings > Experimental > Custom Plugin Repositories, save, then install from /xlplugins.");
                }
                if (Dependencies.RealmSilent(d))
                {
                    if (Theme.GhostButton("Have it answer now")) Dependencies.WakeRealm();
                    if (ImGui.IsItemHovered()) Theme.Tooltip("Types /mtr vnavipc on for you. Needed once if vnavmesh was turned off with the game running.");
                }
                else if (Deps.VbmRobbed(d))
                {
                    ImGui.PushTextWrapPos();
                    ImGui.TextColored(Theme.Warn, $"{Dependencies.VbmHelp}.");
                    ImGui.PopTextWrapPos();
                }
                else if (d.State == DependencyState.NotResponding)
                    ImGui.TextColored(Theme.Warn, "If this lasts, disable and re-enable it in /xlplugins, or update it.");
            }
            ImGui.Unindent(44);
            ImGui.Spacing();
            ImGui.PopID();
        }
    }

    private void DrawConflicts()
    {
        var loaded = Deps.ActiveConflicts.ToList();
        var blocking = loaded.Where(c => c.Blocking).ToList();
        Step(2, "Turn off what would fight it", blocking.Count == 0);
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.TextMuted, "Two plugins pressing buttons or walking the character at once make it stutter, "
                                           + "stand in AoEs and die: the ones in red stop Start until they're off. The others can stay.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (loaded.Count == 0)
        {
            ImGui.Indent(20);
            Theme.Icon(FontAwesomeIcon.CheckCircle, Theme.Good);
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextMuted, "Nothing loaded that could get in the way.");
            ImGui.Unindent(20);
            return;
        }
        foreach (var c in loaded.OrderBy(c => c.Blocking ? 0 : (int)c.Level + 1))
        {
            ImGui.PushID(c.Name);
            var (icon, color, state) = c.Blocking
                ? (FontAwesomeIcon.TimesCircle, Theme.Bad, "turn it off")
                : c.Level == ConflictLevel.Warn
                    ? (FontAwesomeIcon.ExclamationCircle, Theme.Warn, c.Advice ?? "check its settings")
                    : (FontAwesomeIcon.InfoCircle, Theme.TextFaint, "can stay on");
            ImGui.Indent(20);
            Theme.Icon(icon, color);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, c.Name);
            ImGui.SameLine();
            ImGui.TextColored(color, state);
            ImGui.Indent(24);
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.TextFaint, c.Why);
            ImGui.PopTextWrapPos();
            if ((c.Blocking || c.Advice != null) && Theme.GhostButton("Open it in the plugin installer"))
                Dependencies.OpenInstaller(c.InternalNames[^1]);
            ImGui.Unindent(44);
            ImGui.Spacing();
            ImGui.PopID();
        }
    }

    private static void DrawCollectionTip()
    {
        Theme.Icon(FontAwesomeIcon.Lightbulb, Theme.Crystal);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, $"Tip: a collection just for {Dungeon.Current.PluginName}");
        ImGui.Spacing();
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.TextMuted,
            $"Not required. In /xlplugins, open Plugin Collections and make one called {Dungeon.Current.PluginName} with {Dungeon.Current.PluginName}, VBM, Mapping the "
            + "Realm and Palantir, plus anything you like to keep (Pandora's Box, YesAlready). Keep RotationSolver and AutoDuty in your "
            + "everyday collection. Then switch with one chat command, no clicking through the plugin list:");
        ImGui.PopTextWrapPos();
        ImGui.Indent(20);
        CommandLine($"/xlenablecollection \"{Dungeon.Current.PluginName}\"");
        CommandLine($"/xldisablecollection \"{Dungeon.Current.PluginName}\"");
        ImGui.Unindent(20);
    }

    private static void CommandLine(string command)
    {
        ImGui.PushID(command);
        ImGui.TextColored(Theme.Crystal, command);
        ImGui.SameLine();
        if (Theme.GhostButton("Copy")) ImGui.SetClipboardText(command);
        ImGui.PopID();
    }

    private void DrawFooter()
    {
        ImGui.Dummy(new Vector2(0, 2));
        var ready = Deps.ReadyToStart;
        var size = new Vector2(170, ImGui.GetFrameHeight() + 6);
        if (ready)
        {
            if (Theme.PrimaryButton("All set, start", size))
            {
                Done();
                plugin.MainWindow.RequestStart();
            }
        }
        else
        {
            ImGui.BeginDisabled();
            Theme.PrimaryButton("Fix the red lines first", size);
            ImGui.EndDisabled();
        }
        ImGui.SameLine(0, 10);
        if (Theme.GhostButton("Close", new Vector2(110, ImGui.GetFrameHeight() + 6)))
        {
            if (ready) Done();
            IsOpen = false;
        }
    }

    private void Done()
    {
        if (!plugin.Configuration.SetupDone)
        {
            plugin.Configuration.SetupDone = true;
            plugin.ConfigService.Save();
        }
        IsOpen = false;
    }
}
