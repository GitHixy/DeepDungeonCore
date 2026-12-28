using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Learning;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AutoPalace.Windows;

/// <summary>
/// "Report a bug": what happened in the player's words, and the plugin's log up to the moment they pressed the button
/// (typing takes longer than the log goes back).
/// </summary>
public sealed class BugReportWindow : Window
{
    private readonly Plugin plugin;
    private int topic;
    private string text = string.Empty;
    private string contact = string.Empty;
    private bool withLog = true;

    private string head = string.Empty;
    private List<string> lines = [];
    private string job = string.Empty;
    private int floor;

    private volatile bool sending;
    private volatile bool sent;
    private volatile string? error;

    public BugReportWindow(Plugin plugin) : base($"Report a bug###{Dungeon.Current.PluginName}BugReport")
    {
        this.plugin = plugin;
        WindowFlags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize;
        CenterOnAppearing = true;
    }

    private static float Wide => ImGui.GetFontSize() * 30f;

    /// <summary>Opens it with the log as it is now. Text left from before is kept.</summary>
    public void Show()
    {
        if (IsOpen) return;
        var name = GameActions.Player?.Name.TextValue;
        head = BugReport.WithoutNames(plugin.MainWindow.StateReport(), name);
        lines = [.. Plugin.Log.ForReport().Select(e => BugReport.WithoutNames(e.Format(), name))];
        job = GameActions.JobAbbreviation is { Length: 3 } j ? j : string.Empty;
        floor = plugin.Runner.Snap.InPalace ? plugin.Runner.Snap.Floor : 0;
        sent = false;
        error = null;
        IsOpen = true;
    }

    protected override void DrawContents()
    {
        ImGui.Dummy(new Vector2(Wide, 0));
        Theme.WindowHeader(FontAwesomeIcon.Bug, "Report a bug", $"{Dungeon.Current.PluginName} {Changelog.CurrentVersion}{(floor > 0 ? $" · floor {floor}" : string.Empty)}{(job != "" ? $" · {job}" : string.Empty)}");
        if (sent) Thanks();
        else Form();
        if (plugin.BugAnswers.All.Count > 0 && Theme.GhostButton($"Answers to your reports ({plugin.BugAnswers.All.Count})", tint: Theme.Good)) plugin.BugAnswersWindow.Show();
        Theme.Rule();
        Support();
    }

    private static void Thanks()
    {
        Theme.Callout(FontAwesomeIcon.CheckCircle, "Sent, thank you!",
            "Your report will be read and considered. When there's an answer, a badge in the overlay and in the main window opens it.", Theme.Good);
        ImGui.Spacing();
    }

    private void Form()
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Wide);
        ImGui.TextColored(Theme.TextMuted, "Every report is read and considered. The core behind these plugins is a large, ongoing piece of work: "
            + "four dungeons, every job, hundreds of monsters. A clear description of what went wrong is the most direct way to improve it, "
            + "and a fix made for one plugin usually reaches them all.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();

        ImGui.TextColored(Theme.TextMuted, "What is it about?");
        Theme.SegmentedControl("bugTopic", ref topic, [.. BugReport.Topics.Select(t => t.Label)]);
        ImGui.Spacing();

        ImGui.TextColored(Theme.TextMuted, "What happened, and what should have happened?");
        ImGui.InputTextMultiline("##bugText", ref text, BugReport.MaxText, new Vector2(Wide, ImGui.GetTextLineHeight() * 8f));
        ImGui.Spacing();

        ImGui.TextColored(Theme.TextMuted, "Your Discord name, in case we need a detail (optional)");
        ImGui.SetNextItemWidth(Wide * 0.6f);
        ImGui.InputText("##bugContact", ref contact, BugReport.MaxContact);
        ImGui.Spacing();

        Theme.ToggleRow("Attach the plugin's log", ref withLog,
            "What the plugin did up to when you opened this form, and before the last death: floor, job, monsters, pomanders, the plugins it depends on. "
            + "Your character name and Windows user name are taken out, and chat is never in it. It's what makes most bugs fixable.");
        ImGui.Spacing();

        var ready = !sending && text.Trim().Length >= BugReport.MinText;
        ImGui.BeginDisabled(!ready);
        if (Theme.PrimaryButton(sending ? "Sending..." : "Send")) Send();
        ImGui.EndDisabled();
        if (error is { } e)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Wide);
            ImGui.TextColored(Theme.Bad, e);
            ImGui.PopTextWrapPos();
        }
    }

    private void Send()
    {
        sending = true;
        error = null;
        var (id, key, said, who, log) = (plugin.Configuration.InstallId, BugReport.Topics[topic].Key, text, contact, withLog);
        _ = Task.Run(async () =>
        {
            var problem = await BugReport.Send(id, key, said, who, job, floor, log ? BugReport.Pack(head, lines) : null);
            error = problem;
            if (problem == null)
            {
                plugin.Configuration.LastBugReport = DateTime.UtcNow;
                plugin.ConfigService.Save();
                sent = true;
                text = string.Empty;
            }
            sending = false;
        });
    }

    private static void Support()
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Wide);
        ImGui.TextColored(Theme.TextMuted, FamilyPage.Free);
        ImGui.TextColored(Theme.TextFaint, FamilyPage.Costs);
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (Theme.GhostButton("Join the Discord", tint: Theme.DiscordBlurple)) Links.Open(Plugin.DiscordUrl);
        ImGui.SameLine();
        if (Theme.GhostButton("Support on Patreon", tint: Theme.PatreonCoral)) Links.Open(Plugin.PatreonUrl);
    }
}
