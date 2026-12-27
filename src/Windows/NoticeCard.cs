using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Models;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace AutoPalace.Windows;

/// <summary>Where a card sits when the sibling plugins show theirs too: each plugin says how tall its own is, and when it last drew it.</summary>
public static class CardStack
{
    /// <summary>A card not drawn for this long is gone.</summary>
    private const long Fresh = 300;

    /// <summary>How far up from the corner ours starts: above those of the plugins that come before it by name.</summary>
    public static float Below(IReadOnlyDictionary<string, long[]> cards, string mine, long now, float gap)
        => cards.Where(c => string.CompareOrdinal(c.Key, mine) < 0 && now - c.Value[1] < Fresh).Sum(c => c.Value[0] + gap);
}

/// <summary>
/// A small card in the bottom right corner that leaves by itself: what's new after an update, or a plugin that's missing.
/// Never in a fight or on a loading screen.
/// </summary>
public sealed class NoticeCard : IDisposable
{
    private const string SharedAs = "GitHixy.DeepDungeon.Cards";
    private const float Width = 330f, Margin = 18f, Gap = 10f;
    private const float Stays = 14f, SlidesIn = 0.35f, FadesOut = 0.3f;

    private readonly record struct Card(FontAwesomeIcon Icon, Vector4 Tint, string Title, string Text, string Button, Action Open, Action Done, Func<bool> StillTrue);

    private readonly Plugin plugin;
    private readonly Queue<Card> waiting = new();
    private readonly Dictionary<string, long[]>? shared;
    private Card? card;
    private float shownFor;
    private float leaving = -1f;
    private DateTime missingSince = DateTime.MinValue;

    public NoticeCard(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            shared = Plugin.PluginInterface.GetOrCreateData(SharedAs, () => new Dictionary<string, long[]>());
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "No shared list of cards: ours may cover a sibling's");
        }
    }

    /// <summary>The notes since the version last seen.</summary>
    public void Updated(IReadOnlyList<Release> releases)
    {
        if (releases.Count == 0) return;
        var notes = releases.Sum(r => r.Notes.Length);
        waiting.Enqueue(new Card(FontAwesomeIcon.Gift, Theme.Gold, $"{Dungeon.Current.PluginName} {Changelog.CurrentVersion}",
            $"{releases[0].Headline} · {notes} {(notes == 1 ? "change" : "changes")}", "What's new",
            () => plugin.ChangelogWindow.ShowReleases(releases), plugin.ChangelogWindow.MarkSeen, () => true));
    }

    /// <summary>A plugin we need isn't there. After a login the others can still be loading: it's told only if it lasts.</summary>
    public void MissingPlugin() => missingSince = DateTime.UtcNow;

    public void Draw()
    {
        if (missingSince != DateTime.MinValue && DateTime.UtcNow - missingSince > TimeSpan.FromSeconds(15))
        {
            missingSince = DateTime.MinValue;
            var deps = plugin.Runner.Deps;
            if (!deps.RequiredOk)
                waiting.Enqueue(new Card(FontAwesomeIcon.Plug, Theme.Warn, Dungeon.Current.PluginName, $"Missing: {deps.MissingSummary}", "Show me",
                    plugin.MainWindow.ShowDependencies, () => { }, () => !plugin.Runner.Deps.RequiredOk));
        }
        if (!Plugin.ClientState.IsLoggedIn || GameActions.Player == null || GameActions.InCombat || GameActions.BetweenAreas) return;
        if (card is { } old && !old.StillTrue()) card = null;
        if (card == null)
        {
            if (!waiting.TryDequeue(out var next)) return;
            if (!next.StillTrue()) return;
            card = next;
            (shownFor, leaving) = (0f, -1f);
        }
        Draw(card.Value);
    }

    private void Draw(Card now)
    {
        var step = Math.Min(ImGui.GetIO().DeltaTime, 0.1f);
        var line = ImGui.GetTextLineHeight();
        var height = line * 2f + ImGui.GetFrameHeight() + 38f;
        var name = Dungeon.Current.PluginName;
        var ticks = Environment.TickCount64;
        var below = 0f;
        if (shared != null)
            lock (shared)
            {
                shared[name] = [(long)height, ticks];
                below = CardStack.Below(shared, name, ticks, Gap);
            }

        // It slides in from the edge and fades where it is.
        var into = Math.Clamp(shownFor / SlidesIn, 0f, 1f);
        into = 1f - (1f - into) * (1f - into) * (1f - into);
        var fade = leaving < 0 ? into : Math.Clamp(1f - leaving / FadesOut, 0f, 1f);
        var vp = ImGui.GetMainViewport();
        var corner = vp.Pos + vp.Size - new Vector2(Margin - (1f - into) * 60f, Margin + below);

        using var theme = Theme.Push();
        using var see = ImRaii.PushStyle(ImGuiStyleVar.Alpha, Math.Max(fade, 0.01f));
        ImGui.SetNextWindowPos(corner - new Vector2(Width, height));
        ImGui.SetNextWindowSize(new Vector2(Width, height));
        var open = false;
        var close = false;
        var hovered = false;
        if (ImGui.Begin($"###{name}Notice", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
                                            | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking))
        {
            Theme.DrawWindowBackdrop();
            hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
            var dl = ImGui.GetWindowDrawList();
            var p = ImGui.GetWindowPos();
            var max = p + new Vector2(Width, height);
            dl.AddRectFilled(p, new Vector2(p.X + 3f, max.Y), Theme.U32(now.Tint, 0.9f), Theme.RadiusLarge, ImDrawFlags.RoundCornersLeft);

            var crest = p + new Vector2(28f, 14f + line);
            Theme.DrawDiamond(dl, crest, 14f, Theme.U32(now.Tint, 0.18f), Theme.U32(now.Tint, 0.85f), 1.4f);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var glyph = now.Icon.ToIconString();
                dl.AddText(crest - ImGui.CalcTextSize(glyph) * 0.5f, Theme.U32(Theme.Lighten(now.Tint, 0.35f)), glyph);
            }

            var x = p.X + 52f;
            Theme.ClipText(dl, new Vector2(x, p.Y + 12f), max.X - x - 38f, now.Title, Theme.U32(Theme.Text));
            Theme.ClipText(dl, new Vector2(x, p.Y + 14f + line), max.X - x - 14f, now.Text, Theme.U32(Theme.TextMuted));

            ImGui.SetCursorScreenPos(new Vector2(max.X - 30f, p.Y + 9f));
            close = Theme.IconButton("##close", FontAwesomeIcon.Times, size: 20f);
            ImGui.SetCursorScreenPos(new Vector2(x, max.Y - ImGui.GetFrameHeight() - 12f));
            open = Theme.GhostButton(now.Button, tint: now.Tint);

            // How long it stays: the hairline runs out, and waits while the cursor is on the card.
            var left = Math.Clamp(1f - shownFor / Stays, 0f, 1f);
            dl.AddLine(new Vector2(p.X + 10f, max.Y - 3f), new Vector2(p.X + 10f + (Width - 20f) * left, max.Y - 3f), Theme.U32(now.Tint, 0.6f), 1.5f);
        }
        ImGui.End();

        if (leaving >= 0) leaving += step;
        else if (!hovered || shownFor < SlidesIn) shownFor += step;
        if (open)
        {
            card = null;
            now.Done();
            now.Open();
        }
        else if (leaving < 0 && (close || shownFor >= Stays))
        {
            leaving = 0f;
            now.Done();
        }
        else if (leaving >= FadesOut) card = null;
    }

    public void Dispose()
    {
        if (shared == null) return;
        lock (shared) shared.Remove(Dungeon.Current.PluginName);
        Plugin.PluginInterface.RelinquishData(SharedAs);
    }
}
