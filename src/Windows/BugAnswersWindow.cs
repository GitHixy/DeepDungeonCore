using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Learning;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AutoPalace.Windows;

/// <summary>What the developer answered to the reports sent from here, each with where it stands.</summary>
public sealed class BugAnswersWindow : Window
{
    private readonly Plugin plugin;

    public BugAnswersWindow(Plugin plugin) : base($"Answers###{Dungeon.Current.PluginName}BugAnswers")
    {
        this.plugin = plugin;
        WindowFlags = ImGuiWindowFlags.NoCollapse;
        Size = new Vector2(520, 420);
        CenterOnAppearing = true;
    }

    private bool Unread => BugAnswers.Unread(plugin.BugAnswers.All, plugin.Configuration.BugAnswersSeen);

    /// <summary>The bar that opens this window, pulsing for as long as there's an answer not read yet.</summary>
    public void Badge()
    {
        if (!Unread) return;
        var unread = plugin.BugAnswers.All.Where(a => a.AnsweredAt > plugin.Configuration.BugAnswersSeen).ToList();
        if (Theme.PulsingBar(FontAwesomeIcon.Envelope, "THE DEV HAS RESPONDED",
                unread.Count == 1 ? $"To your bug report #{unread[0].Id}: click to read" : $"To {unread.Count} of your bug reports: click to read", Theme.Good)) Show();
        ImGui.Spacing();
    }

    public void Show()
    {
        IsOpen = true;
        if (!Unread) return;
        plugin.Configuration.BugAnswersSeen = plugin.BugAnswers.All.Max(a => a.AnsweredAt);
        plugin.ConfigService.Save();
    }

    protected override void DrawContents()
    {
        Theme.WindowHeader(FontAwesomeIcon.Bug, "Answers to your reports", Dungeon.Current.PluginName);
        foreach (var a in plugin.BugAnswers.All)
        {
            Theme.Badge(a.Standing, a.Status switch { "fixed" => Theme.Good, "open" => Theme.Warn, "closed" => Theme.TextMuted, _ => Theme.Crystal }, filled: a.Status == "fixed");
            ImGui.SameLine();
            var topic = BugReport.Topics.FirstOrDefault(t => t.Key == a.Topic).Label ?? "Other";
            ImGui.TextColored(Theme.TextFaint, $"#{a.Id} · {topic} · sent {a.SentAt.LocalDateTime:d}");
            ImGui.PushTextWrapPos();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);
            ImGui.TextUnformatted(a.Text);
            ImGui.PopStyleColor();
            ImGui.Spacing();
            ImGui.TextColored(Theme.Gold, $"The dev, {a.AnsweredAt.LocalDateTime:d}");
            ImGui.TextUnformatted(a.Reply);
            ImGui.PopTextWrapPos();
            Theme.Rule();
        }
        if (Theme.GhostButton("Report a bug", tint: Theme.Warn)) plugin.BugReportWindow.Show();
        ImGui.SameLine();
        if (Theme.GhostButton("Join the Discord", tint: Theme.DiscordBlurple)) Links.Open(Plugin.DiscordUrl);
    }
}
