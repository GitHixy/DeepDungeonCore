using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Ipc;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AutoPalace.Windows;

/// <summary>The "More plugins" tab: the engine every deep dungeon plugin of ours shares, and a card for each plugin.</summary>
internal static class FamilyPage
{
    private const string EngineRepo = "https://github.com/GitHixy/DeepDungeonCore";

    internal const string Free = "Free and open source, every feature for everyone.";
    internal const string Costs = "Behind the plugins there's a database with every floor players share, the site with its records and live counter, "
        + "and many hours of test runs. Donations go towards the upkeep of all that and towards further development: "
        + "more floors learned, better boss fights, the next dungeons.";

    public static void Draw()
    {
        Theme.Callout(FontAwesomeIcon.Cogs, "DeepDungeonCore: one engine, every deep dungeon",
            "Walking, traps, fights, learning and maps come from one core that all these plugins share. "
            + "A fix found in one dungeon reaches the others, and a new plugin starts from thousands of floors already played.", Theme.Gold);
        ImGui.Spacing();
        if (Theme.PrimaryButton("How it works")) Links.Open($"{Plugin.WebsiteUrl}/deep-dungeon-core");
        ImGui.SameLine();
        if (Theme.GhostButton("Source on GitHub")) Links.Open(EngineRepo);
        ImGui.SameLine();
        if (Theme.GhostButton("Discord", tint: Theme.DiscordBlurple)) Links.Open(Plugin.DiscordUrl);

        Theme.Rule();
        Theme.SectionHeader("The plugins", FontAwesomeIcon.Dungeon);
        foreach (var p in Family.All) Card(p);

        Theme.Rule();
        DrawSupport();
    }

    private static void DrawSupport()
    {
        Theme.SectionHeader("Keeping it going", FontAwesomeIcon.Heart);
        ImGui.TextColored(Theme.Text, Free);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);
        ImGui.TextWrapped(Costs);
        ImGui.TextWrapped("Every bit helps, and so does sharing your anonymous stats, reporting a bug or telling a friend. Thank you!");
        ImGui.PopStyleColor();
        ImGui.Spacing();
        if (Theme.GhostButton("Support on Patreon", tint: Theme.PatreonCoral)) Links.Open(Plugin.PatreonUrl);
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextFaint);
        ImGui.TextWrapped("A fan project, not affiliated with or endorsed by Square Enix. FINAL FANTASY XIV is a trademark of Square Enix.");
        ImGui.PopStyleColor();
    }

    private static void Card(FamilyPlugin p)
    {
        var here = p.Name == Dungeon.Current.PluginName;
        var installed = here || Plugin.PluginInterface.InstalledPlugins.Any(i => i.InternalName == p.Name);
        var accent = here ? Theme.Gold : p.Released ? Theme.Crystal : Theme.TextFaint;
        // The name, the dungeon, up to two lines of text and the buttons.
        var height = ImGui.GetTextLineHeightWithSpacing() * 4f + ImGui.GetFrameHeightWithSpacing() + 24f;
        using (var card = Theme.Card($"family{p.Slug}", new Vector2(0, p.Released ? height : height - ImGui.GetFrameHeightWithSpacing()), accentTop: true, accent: accent))
        {
            if (card)
            {
                ImGui.TextColored(p.Released ? Theme.GoldBright : Theme.TextMuted, p.Name);
                ImGui.SameLine();
                Theme.Badge(here ? "This plugin" : installed ? "Installed" : p.Released ? "Available" : "Planned",
                    here ? Theme.Gold : installed ? Theme.Good : p.Released ? Theme.Crystal : Theme.TextMuted);
                ImGui.TextColored(Theme.TextMuted, $"{p.Dungeon} · {p.Floors}");
                ImGui.TextWrapped(p.Pitch);
                if (p.Released)
                {
                    if (!installed && Theme.PrimaryButton($"Install##{p.Slug}")) Dependencies.OpenInstaller(p.Name);
                    if (!installed) ImGui.SameLine();
                    if (Theme.GhostButton($"Its page and records##{p.Slug}")) Links.Open($"{Plugin.WebsiteUrl}/plugins/{p.Slug}");
                }
            }
        }
        ImGui.Spacing();
    }
}
