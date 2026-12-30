using AutoPalace.Dungeons;
using System.Collections.Generic;
using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Engine;
using AutoPalace.Game;
using AutoPalace.Learning;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AutoPalace.Windows;

/// <summary>
/// A compact card shown while a run is going: the fixed badges, the set clock, the Cairn, the stats, the pomanders,
/// NOW and the badges that come and go, BUFFS, DANGER, LEARNING (how this way of playing has gone here, what the brain
/// changed lately, the risk EchoAI sees) and the footer (plan, buttons). Every line is clipped
/// to the card's width, so nothing spills.
/// </summary>
public sealed class StatusOverlay
{
    private const float Width = 380f;

    private static readonly (Pomander P, string Name, FontAwesomeIcon Icon, Func<Vector4> Color, string What)[] AllPomanders =
    [
        // Two rows of eight, by theme: what keeps us alive, what hits harder, the floor, the loot and the next floor.
        // Each dungeon has sixteen of these (its profile's items).
        (Pomander.Steel, "Steel", FontAwesomeIcon.ShieldAlt, () => Theme.Crystal, "less damage taken"),
        (Pomander.Raising, "Raising", FontAwesomeIcon.Ankh, () => Theme.Good, "back up after a KO"),
        (Pomander.Witching, "Witching", FontAwesomeIcon.HatWizard, () => Theme.Crystal, "turns monsters into frogs and imps"),
        (Pomander.Purity, "Purity", FontAwesomeIcon.Tint, () => Theme.Crystal, "cures Pox"),
        (Pomander.Strength, "Strength", FontAwesomeIcon.FistRaised, () => Theme.Gold, "more damage dealt"),
        (Pomander.Rage, "Rage", FontAwesomeIcon.Dragon, () => Theme.Bad, "manticore form"),
        (Pomander.Lust, "Lust", FontAwesomeIcon.Heart, () => Theme.Bad, "succubus form"),
        (Pomander.Resolution, "Resolution", FontAwesomeIcon.Crown, () => Theme.Bad, "kuribu form"),
        (Pomander.Dread, "Dread", FontAwesomeIcon.Robot, () => Theme.Bad, "dreadnaught form"),
        (Pomander.Storms, "Storms", FontAwesomeIcon.Bolt, () => Theme.Gold, "every monster on the floor down to a few HP"),
        (Pomander.Lethargy, "Lethargy", FontAwesomeIcon.HourglassHalf, () => Theme.Crystal, "slows every monster on the floor"),
        (Pomander.Frailty, "Frailty", FontAwesomeIcon.HeartBroken, () => Theme.Gold, "weakens every monster on the floor"),
        (Pomander.Petrification, "Petrification", FontAwesomeIcon.Gem, () => Theme.Gold, "turns every monster on the floor to stone"),
        (Pomander.Concealment, "Concealment", FontAwesomeIcon.UserSecret, () => Theme.Crystal, "unseen by monsters and traps"),
        (Pomander.Haste, "Haste", FontAwesomeIcon.Running, () => Theme.Gold, "faster attacks and spells"),
        (Pomander.Purification, "Purification", FontAwesomeIcon.HandSparkles, () => Theme.Crystal, "removes ailments and blocks the next one"),
        (Pomander.Devotion, "Devotion", FontAwesomeIcon.PrayingHands, () => Theme.GoldBright, "a votive candelabra on the next floor"),
        (Pomander.Safety, "Safety", FontAwesomeIcon.Broom, () => Theme.Good, "disarms the floor's traps"),
        (Pomander.Sight, "Sight", FontAwesomeIcon.Eye, () => Theme.Good, "shows the traps and the map"),
        (Pomander.Serenity, "Serenity", FontAwesomeIcon.Dove, () => Theme.Good, "removes enchantments"),
        (Pomander.Intuition, "Intuition", FontAwesomeIcon.Search, () => Theme.Good, "shows an Accursed Hoard"),
        (Pomander.Affluence, "Affluence", FontAwesomeIcon.Coins, () => Theme.GoldBright, "more coffers next floor"),
        (Pomander.Fortune, "Fortune", FontAwesomeIcon.Gift, () => Theme.GoldBright, "coffers from kills"),
        (Pomander.Flight, "Flight", FontAwesomeIcon.Feather, () => Theme.CrystalBright, "fewer monsters next floor"),
        (Pomander.Alteration, "Alteration", FontAwesomeIcon.ExchangeAlt, () => Theme.CrystalBright, "a room of mimics or mandragoras next floor"),
    ];

    /// <summary>The cards this dungeon shows: its own items, in the order above.</summary>
    private static readonly (Pomander P, string Name, FontAwesomeIcon Icon, Func<Vector4> Color, string What)[] Pomanders =
        AllPomanders.Where(p => Array.IndexOf(Dungeon.Current.Items, p.P) >= 0).ToArray();

    private static readonly System.Collections.Generic.Dictionary<Pomander, (int Count, DateTime At, bool Gained)> pomSeen = [];
    private const double PomFlashSeconds = 2.5;

    /// <summary>How bright a card's flash is (1 when the count just changed, fading to 0), and whether it went up.</summary>
    private static (float Flash, bool Gained) PomFlash(Pomander pom, int count, bool inPalace)
    {
        var now = DateTime.UtcNow;
        // Outside the Palace the counts read 0: forget them, so going in doesn't light every card.
        if (!inPalace) { pomSeen.Remove(pom); return (0f, false); }
        if (!pomSeen.TryGetValue(pom, out var seen)) { pomSeen[pom] = (count, DateTime.MinValue, false); return (0f, false); }
        if (count != seen.Count) pomSeen[pom] = seen = (count, now, count > seen.Count);
        var age = (now - seen.At).TotalSeconds;
        if (age >= PomFlashSeconds) return (0f, seen.Gained);
        // A quick double pulse, then the fade.
        var fade = (float)(1 - age / PomFlashSeconds);
        var pulse = 0.75f + 0.25f * MathF.Cos((float)age * 9f);
        return (fade * pulse, seen.Gained);
    }

    /// <summary>Names that fit a card an eighth of the overlay wide.</summary>
    private static readonly System.Collections.Generic.Dictionary<Pomander, string> Short = new()
    {
        [Pomander.Raising] = "Raise", [Pomander.Witching] = "Witch", [Pomander.Strength] = "Str",
        [Pomander.Resolution] = "Resol", [Pomander.Serenity] = "Seren", [Pomander.Intuition] = "Intuit",
        [Pomander.Affluence] = "Afflu", [Pomander.Fortune] = "Fortn", [Pomander.Alteration] = "Alter",
        [Pomander.Lethargy] = "Leth", [Pomander.Petrification] = "Petrif", [Pomander.Concealment] = "Conceal",
        [Pomander.Purification] = "Purif", [Pomander.Devotion] = "Devot",
    };

    private readonly Plugin plugin;
    private float contentHeight = 320f;
    private float footerHeight = 40f;

    /// <summary>What can't be dragged away: the title, the explanations, the buttons and a little of the rest.</summary>
    private float leastHeight = 320f;

    /// <summary>The window's size last frame, zero before the first.</summary>
    private Vector2 windowSize;
    private bool heightDragged;

    /// <summary>
    /// Room kept above the buttons, so the overlay doesn't jump as badges and timers come and go: it grows at once, and shrinks only after the content has stayed shorter for a while.
    /// </summary>
    private float bodyHeight;
    private DateTime shorterSince = DateTime.MinValue;
    private const double ShrinkAfterSeconds = 6;

    public StatusOverlay(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var cfg = plugin.Configuration;
        var runner = plugin.Runner;
        if (!cfg.ShowOverlay || !runner.Running) return;
        if (Plugin.ClientState.IsGPosing) return;

        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoFocusOnAppearing
                    | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse;
        if (cfg.OverlayLocked) flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;

        using var theme = Theme.Push();
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new Vector2(vp.Pos.X + vp.Size.X * 0.5f, vp.Pos.Y + 70), ImGuiCond.FirstUseEver, new Vector2(0.5f, 0));
        // Both edges can be dragged. The height follows the content (last frame's) until it's dragged shorter; dragged back to all of it, it
        // follows again. While an edge is held the size is the mouse's.
        var held = ImGui.GetIO().WantCaptureMouse && ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (windowSize.X <= 0) ImGui.SetNextWindowSize(new Vector2(Width, contentHeight), ImGuiCond.FirstUseEver);
        else if (!held) ImGui.SetNextWindowSize(new Vector2(windowSize.X, OverlaySize.Height(cfg.OverlayHeight, contentHeight, leastHeight)), ImGuiCond.Always);
        ImGui.SetNextWindowSizeConstraints(new Vector2(300, Math.Min(leastHeight, contentHeight)), new Vector2(1000, contentHeight));
        ImGui.SetNextWindowBgAlpha(0.9f);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 3));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10));
        if (ImGui.Begin($"{Dungeon.Current.PluginName} status###{Dungeon.Current.PluginName}OverlayV4", flags))
        {
            // Top to bottom: the fixed badges, the set clock, the Cairn, the job and aetherpool, potions-hoard-floor
            // time, the pomanders, NOW and the badges that come and go, the buffs, the dangerous moves, LEARNING.
            var size = ImGui.GetWindowSize();
            if (held && windowSize.X > 0 && Math.Abs(size.Y - windowSize.Y) > 0.5f)
            {
                cfg.OverlayHeight = OverlaySize.Dragged(size.Y, contentHeight);
                heightDragged = true;
            }
            else if (!held && heightDragged)
            {
                heightDragged = false;
                plugin.ConfigService.Save();
            }
            windowSize = size;
            Header(runner);
            Theme.UpdateBanner(plugin.Updates.NewerVersion, compact: true);
            plugin.BugAnswersWindow.Badge();
            var shortened = size.Y < contentHeight - 1.5f;
            float body;
            var top = ImGui.GetCursorPosY();
            if (shortened)
            {
                // The middle scrolls; the buttons and the explanations stay in sight under it.
                var room = size.Y - top - footerHeight - ImGui.GetStyle().WindowPadding.Y - ImGui.GetStyle().ItemSpacing.Y;
                ImGui.BeginChild("##body", new Vector2(0, Math.Max(20f, room)));
                Body(runner, cfg, whyBelow: true);
                body = top + ImGui.GetCursorPosY();
                ImGui.EndChild();
            }
            else
            {
                Body(runner, cfg, whyBelow: false);
                body = ImGui.GetCursorPosY();
            }
            var footerFrom = ImGui.GetCursorPosY();
            if (shortened && runner.Snap.InPalace && cfg.ExplainInOverlay) WhyCard(runner);
            var pinned = ImGui.GetCursorPosY() - footerFrom;
            body += pinned;
            var now = DateTime.UtcNow;
            if (foldChanged)
            {
                (bodyHeight, foldChanged) = (0f, false);
                plugin.ConfigService.Save();
            }
            if (body >= bodyHeight - 0.5f) { bodyHeight = body; shorterSince = DateTime.MinValue; }
            else if (shorterSince == DateTime.MinValue) shorterSince = now;
            else if ((now - shorterSince).TotalSeconds >= ShrinkAfterSeconds) { bodyHeight = body; shorterSince = DateTime.MinValue; }
            if (!shortened)
            {
                var gap = bodyHeight - body - ImGui.GetStyle().ItemSpacing.Y;
                if (gap > 0.5f) ImGui.Dummy(new Vector2(0, gap));
                else if (bodyHeight > body) ImGui.SetCursorPosY(bodyHeight);
            }
            var buttonsFrom = ImGui.GetCursorPosY();
            Footer(runner, cfg);
            var buttons = ImGui.GetCursorPosY() - buttonsFrom;
            footerHeight = pinned + buttons;
            leastHeight = top + (runner.Snap.InPalace && cfg.ExplainInOverlay ? whyHeight : 0f) + buttons + 60f;
            contentHeight = bodyHeight + buttons + ImGui.GetStyle().WindowPadding.Y;
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    private static void Body(Runner runner, Models.Configuration cfg, bool whyBelow)
    {
        if (runner.Snap.InPalace)
        {
            SetClock(runner);
            CairnBar(runner);
            Stats(runner, cfg);
            PomanderPanel(runner);
            Stones(runner);
            Now(runner, cfg);
            Buffs(runner);
            Dangers(runner, cfg);
        }
        else Line(runner.Step, Theme.Text);
        Learning(runner, cfg, whyBelow);
    }

    private float besideHeight = 600f;

    /// <summary>The same card for the cinematic camera: on the left, see-through, only to look at, with the latest events.</summary>
    public void DrawBeside()
    {
        var runner = plugin.Runner;
        using var theme = Theme.Push();
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos + new Vector2(28, MathF.Max(20f, (vp.Size.Y - besideHeight) * 0.5f)));
        ImGui.SetNextWindowSize(new Vector2(Width * 1.3f, besideHeight));
        ImGui.SetNextWindowBgAlpha(0.5f);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 3));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10));
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, 0.92f);
        if (ImGui.Begin($"{Dungeon.Current.PluginName} film###{Dungeon.Current.PluginName}Film", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs
                | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings))
        {
            Header(runner);
            Body(runner, plugin.Configuration, whyBelow: false);
            Section("LATEST");
            foreach (var (at, text) in runner.Events.TakeLast(6).Reverse())
                Line($"{at:HH:mm:ss}  {text}", Theme.Text with { W = Math.Clamp(1f - (float)(DateTime.Now - at).TotalSeconds / 60f, 0.4f, 1f) });
            besideHeight = ImGui.GetCursorPosY() + ImGui.GetStyle().WindowPadding.Y;
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    // ------------------------------------------------------------------ helpers

    private static float W => ImGui.GetContentRegionAvail().X;

    /// <summary>One line of text, cut with an ellipsis at the card's edge.</summary>
    private static void Line(string text, Vector4 color, float indent = 0)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        Theme.ClipText(dl, new Vector2(p.X + indent, p.Y), W - indent, text, Theme.U32(color));
        ImGui.Dummy(new Vector2(W, ImGui.GetTextLineHeight()));
    }

    /// <summary>A caption on the left and a value on the right of the same line.</summary>
    private static void Pair(string caption, string value, Vector4 valueColor)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var vw = Math.Min(ImGui.CalcTextSize(value).X, W * 0.62f);
        Theme.ClipText(dl, p, W - vw - 8, caption, Theme.U32(Theme.TextMuted));
        Theme.ClipText(dl, new Vector2(p.X + W - vw, p.Y), vw, value, Theme.U32(valueColor));
        ImGui.Dummy(new Vector2(W, ImGui.GetTextLineHeight()));
    }

    private static void Section(string title)
    {
        ImGui.Dummy(new Vector2(0, 3));
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var ts = ImGui.CalcTextSize(title);
        dl.AddText(p, Theme.U32(Theme.GoldDim), title);
        var y = p.Y + ts.Y * 0.55f;
        dl.AddLine(new Vector2(p.X + ts.X + 6, y), new Vector2(p.X + W, y), Theme.U32(Theme.LineSoft), 1f);
        ImGui.Dummy(new Vector2(W, ts.Y));
    }

    /// <summary>A section just opened or closed: the overlay takes its new height at once.</summary>
    private static bool foldChanged;

    /// <summary>A section's title that opens and closes it with a click. True while it's open; closed, <paramref name="gist"/> stands for it on the same line.</summary>
    private static bool Fold(string key, string title, Models.Configuration cfg, string gist, Vector4 gistColor)
    {
        ImGui.Dummy(new Vector2(0, 3));
        var open = !cfg.FoldedSections.Contains(key);
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var h = ImGui.GetTextLineHeight();
        var width = W;
        if (ImGui.InvisibleButton($"##fold{key}", new Vector2(width, h)))
        {
            if (open) cfg.FoldedSections.Add(key);
            else cfg.FoldedSections.Remove(key);
            foldChanged = true;
        }
        var over = ImGui.IsItemHovered();
        if (over)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Theme.Tooltip(open ? "Click to close this section." : "Click to open this section.");
        }
        var color = Theme.U32(over ? Theme.GoldBright : Theme.GoldDim);
        var mid = new Vector2(p.X + 5, p.Y + h * 0.5f);
        if (open) dl.AddTriangleFilled(mid + new Vector2(-4, -2), mid + new Vector2(4, -2), mid + new Vector2(0, 3), color);
        else dl.AddTriangleFilled(mid + new Vector2(-2, -4), mid + new Vector2(3, 0), mid + new Vector2(-2, 4), color);
        var x = p.X + 14;
        dl.AddText(new Vector2(x, p.Y), color, title);
        x += ImGui.CalcTextSize(title).X + 6;
        if (!open && gist.Length > 0) Theme.ClipText(dl, new Vector2(x + 4, p.Y), p.X + width - x - 4, gist, Theme.U32(gistColor));
        else dl.AddLine(new Vector2(x, p.Y + h * 0.55f), new Vector2(p.X + width, p.Y + h * 0.55f), Theme.U32(Theme.LineSoft), 1f);
        return open;
    }

    // ------------------------------------------------------------------ blocks

    private static void Header(Runner runner)
    {
        var (badge, color) = runner.Phase switch
        {
            Phase.Dead => ("KO", Theme.Bad),
            Phase.Error => ("Error", Theme.Bad),
            Phase.Boss => ("Boss", Theme.Warn),
            _ => (runner.Phase.ToString(), Theme.Crystal),
        };
        var w = W;
        Theme.Icon(FontAwesomeIcon.Dungeon, Theme.Gold);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Gold, Dungeon.Current.PluginName);
        ImGui.SameLine();
        if (runner.Run?.Kind == RunKind.Title)
        {
            // The title run by its time: as wide as at its longest, so nothing moves.
            Theme.Badge(RunClock.Text(runner.RunTime), Theme.Crystal, minWidth: ImGui.CalcTextSize("00h 00m").X + 14);
            if (ImGui.IsItemHovered()) Theme.Tooltip($"Title run: the time spent in {Dungeon.Current.Inside} since floor 1. Pauses between sessions don't count.");
        }
        else ImGui.TextColored(Theme.TextFaint, runner.Run != null ? "practice" : string.Empty);

        // Floor and phase as two badges on the right.
        var floor = runner.Snap.InPalace ? $"Floor {runner.Floor}" : null;
        // Do we know this floor? Left of the floor, always the same width so nothing moves.
        var atlas = floor != null ? runner.AtlasBadge : null;
        var atlasW = ImGui.CalcTextSize("Known x0000").X + 14;
        var right = ImGui.CalcTextSize(badge).X + 14 + (floor != null ? ImGui.CalcTextSize(floor).X + 14 + 6 : 0)
                    + (atlas != null ? atlasW + 6 : 0);
        ImGui.SameLine(w - right + 12);
        if (atlas is { } a)
        {
            Theme.Badge(a.Label, a.Level switch { 2 => Theme.Good, 1 => Theme.Crystal, 0 => Theme.Warn, _ => Theme.TextMuted },
                a.Level == 2, atlasW);
            if (ImGui.IsItemHovered()) Theme.Tooltip(a.Tip);
            ImGui.SameLine(0, 6);
        }
        if (floor != null)
        {
            Theme.Badge(floor, Theme.Gold, filled: true);
            ImGui.SameLine(0, 6);
        }
        Theme.Badge(badge, color, filled: true);
    }

    /// <summary>The set's hour: the time left, amber under 20 minutes, red under 10.</summary>
    private static void SetClock(Runner runner)
    {
        var done = (runner.Floor - 1) % 10;
        ImGui.Dummy(new Vector2(0, 2));
        var left = TimeSpan.FromMinutes(60) - runner.SetTime;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        var color = left.TotalMinutes < 10 ? Theme.Bad : left.TotalMinutes < 20 ? Theme.Warn : Theme.Good;
        // Drains as the hour goes; a notch per floor; breathes once under ten minutes.
        Theme.Gauge(FontAwesomeIcon.Hourglass, $"Set · floor {done + 1}/10", $"{left:mm\\:ss} left",
            Math.Clamp((float)(left.TotalMinutes / 60.0), 0f, 1f), W, color, notches: 10, pulse: left.TotalMinutes < 10);
        if (ImGui.IsItemHovered()) Theme.Tooltip($"The hour {Dungeon.Current.Inside} gives each set of ten floors.");
    }

    /// <summary>How close the Cairn is to opening.</summary>
    private static void CairnBar(Runner runner)
    {
        if (runner.PassageLine == null) return;
        // A notch per kill up to the most a Cairn can need (8), lit kill by kill; the stretch from the third kill,
        // where it can open (the quota is random, 3-8), is marked. Full and glowing once it's open.
        var open = runner.Snap.PassageActive;
        var quota = Math.Max(runner.CairnQuota, runner.CairnKills + 1);
        var kills = runner.CairnKills;
        ImGui.Dummy(new Vector2(0, 1));
        Theme.Gauge(FontAwesomeIcon.Dungeon, $"{Dungeon.Current.PassageName}", open ? "open" : $"{kills} kill{(kills == 1 ? "" : "s")}",
            open ? 1f : Math.Min(kills / (float)quota, 0.97f), W, open ? Theme.Good : Theme.Crystal, notches: quota, pulse: open,
            zoneFrom: open ? -1f : (Runner.CairnQuotaMin - 1) / (float)quota);
    }

    /// <summary>Two rows of tiles: the job and the aetherpool, then potions, the hoard and the floor's time.</summary>
    private static void Stats(Runner runner, Models.Configuration cfg)
    {
        var arm = runner.Snap.WeaponLevel;
        var armor = runner.Snap.ArmorLevel;
        var lvl = AutoPalace.Game.GameActions.Player?.Level ?? 0;
        TileRow(
            w => Theme.Tile(FontAwesomeIcon.UserShield, AutoPalace.Game.GameActions.JobAbbreviation, $"level {lvl}",
                lvl >= Dungeon.Current.LevelCap ? Theme.Good : Theme.Crystal, w, valueColor: Theme.GoldBright,
                tip: $"The job, and the level {Dungeon.Current.Inside} has taken it to ({Dungeon.Current.LevelCap} is the cap down here)."),
            w => Theme.Tile(FontAwesomeIcon.Khanda, $"+{arm}", "arm", arm >= 99 ? Theme.Good : Theme.Crystal, w, meter: arm / 99f,
                tip: "Aetherpool arm: the weapon's strength down here (99 is the cap)."),
            w => Theme.Tile(FontAwesomeIcon.ShieldAlt, $"+{armor}", "armor", armor >= 99 ? Theme.Good : Theme.Crystal, w, meter: armor / 99f,
                tip: "Aetherpool armor: the gear's defence down here (99 is the cap)."));

        var t = runner.TitleState;
        var bag = AutoPalace.Game.GameActions.ItemCount(AutoPalace.Dungeons.Dungeon.Current.PotionItem);
        var net = t.PotionsFound - t.PotionsUsed;
        var pace = t.Active ? runner.RunPace() : default;
        var good = pace.Floors > 0 && pace.Stuck == 0 && pace.AvgSeconds < 120;
        var instant = AutoPalace.Game.InstantPotions.Next.Id;
        var tiles = new List<Action<float>>();
        // The bar under a potion's name fills up while it recharges, and goes away once it's ready.
        var regenBar = AutoPalace.Game.GameActions.ItemRecastDone(Dungeon.Current.PotionItem);
        var regenWait = RechargeTip(Dungeon.Current.PotionItem);
        if (Dungeon.Current.PotionsDrop)
            tiles.Add(w => Theme.Tile(FontAwesomeIcon.Flask, $"{bag} in bag", t.Active ? $"+{t.PotionsFound} / -{t.PotionsUsed} ({(net >= 0 ? "+" : "")}{net})" : "potions",
                !t.Active || net >= 0 ? Theme.Good : Theme.Warn, w, meter: regenBar, meterColor: Theme.Warn,
                tip: $"{Dungeon.Current.PotionName}s this attempt: found in coffers, drunk, and what's in the bag.{regenWait}"));
        else
            tiles.Add(w => Theme.Tile(FontAwesomeIcon.Flask, $"{bag}", "regen", bag >= cfg.MinSustainingPotions ? Theme.Good : Theme.Warn, w, meter: regenBar, meterColor: Theme.Warn,
                tip: $"{Dungeon.Current.PotionName}s in the bag, a regen, bought outside."
                     + (t.Active ? $" This attempt: {t.PotionsUsed} drunk, {t.PotionsFound} found in coffers." : "") + regenWait));
        if (instant != 0)
        {
            var count = AutoPalace.Game.InstantPotions.Count;
            var kinds = Dungeon.Current.InstantPotions.Count;
            tiles.Add(w => Theme.Tile(FontAwesomeIcon.Bolt, $"{count}", kinds > 1 ? "instant" : Dungeon.Current.InstantPotionName.Split('-')[0].ToLowerInvariant(),
                count > 0 ? Theme.Crystal : Theme.TextMuted, w, meter: AutoPalace.Game.GameActions.ItemRecastDone(instant), meterColor: Theme.Warn,
                tip: $"In the bag, normal and high quality: {AutoPalace.Game.InstantPotions.Held}. They heal at once: drunk under half HP, sooner the more there are.{RechargeTip(instant)}"));
        }
        tiles.AddRange([
            w => Theme.Tile(FontAwesomeIcon.Gem, $"{t.HoardFound}", instant != 0 ? "hoard" : "accursed hoard", t.HoardFound > 0 ? Theme.Gold : Theme.TextMuted, w,
                valueColor: t.HoardFound > 0 ? Theme.GoldBright : Theme.Text, tip: "Pieces of the Accursed Hoard taken out of their coffers this attempt."),
            w => Theme.Tile(FontAwesomeIcon.Stopwatch, $"{runner.FloorTime:m\\:ss}",
                pace.Floors > 0 ? $"avg {TimeSpan.FromSeconds(pace.AvgSeconds):m\\:ss} · stuck {pace.Stuck}" : "this floor",
                good ? Theme.Good : Theme.Crystal, w,
                tip: pace.Floors > 0
                    ? $"This floor's time. The attempt: {TimeSpan.FromSeconds(pace.AvgSeconds):m\\:ss} a floor on average, slowest floor {pace.SlowestFloor} ({TimeSpan.FromSeconds(pace.Slowest):m\\:ss}), stuck {pace.Stuck} times."
                    : "This floor's time."),
        ]);
        // Two short numbers for the potions leave the room to the others.
        TileRow([.. tiles], instant != 0 ? [2, 2, 2.6f, 3.4f] : null);
    }

    /// <summary>" Ready again in 23 s." while a potion recharges, for its tile's tooltip.</summary>
    private static string RechargeTip(uint item)
    {
        var left = AutoPalace.Game.GameActions.ItemRecastLeft(item);
        return left > 0f ? $" Ready again in {Math.Ceiling(left):0} s." : "";
    }

    /// <summary>Tiles side by side, sharing the width equally.</summary>
    private static void TileRow(params Action<float>[] tiles) => TileRow(tiles, null);

    /// <summary>Tiles side by side, sharing the width by <paramref name="shares"/> (equally without).</summary>
    private static void TileRow(Action<float>[] tiles, float[]? shares)
    {
        const float gap = 5f;
        var room = W - gap * (tiles.Length - 1);
        ImGui.Dummy(new Vector2(0, 1));
        for (var i = 0; i < tiles.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0, gap);
            tiles[i](shares == null ? room / tiles.Length : room * shares[i] / shares.Sum());
        }
    }

    /// <summary>Who's in charge right now: VBM fighting, AutoPalace holding it for something, the walker and its mesh.</summary>
    private static void Badges(Runner runner)
    {
        var list = new List<(string Label, Vector4 Color, bool Filled, string Tip)>();
        // AntiStuck first, always there and always the same width so nothing after it moves: the nearest wall live from the game's collision, filled while stepping away from one.
        var wall = runner.NearestWall;
        {
            var stepping = DateTime.UtcNow - runner.LastWallEscape < TimeSpan.FromSeconds(3);
            var near = wall < 0 ? Theme.TextMuted : wall < 1f ? Theme.Bad : wall < 3f ? Theme.Warn : Theme.Good;
            var value = wall < 0 ? " -- " : wall >= 10f ? " 10+ " : $" {wall:0.0} ";
            var count = runner.WallEscapesThisFloor + runner.StuckThisFloor;
            list.Add(($"AntiStuck{value}y", stepping ? Theme.Warn : near, stepping,
                "The nearest wall around the character, from the game's collision (16 directions, up to 10 y). Pressed against a wall "
                + $"for 1.5 s, {Dungeon.Current.PluginName} steps a few yards to the most open side (the badge fills while it does)."
                + (count > 0 ? $" This floor: {count} time{(count == 1 ? "" : "s")} out of a wall or a stuck spot." : string.Empty)));
        }
        list.Add(MeshBadge(runner.Navmesh));
        var halts = runner.HaltReasons;
        if (halts.Count > 0)
        {
            list.Add(("VBM paused", Theme.Warn, false, $"{Dungeon.Current.PluginName} has switched VBM's AI off for a moment."));
            list.Add(($"{Dungeon.Current.PluginName}: {string.Join(", ", halts)}", Theme.Gold, true, $"What {Dungeon.Current.PluginName} is doing itself while VBM is paused."));
        }
        else if (runner.VbmAiOn)
        {
            list.Add(("VBM in control", Theme.Good, false, "VBM fights, dodges and explores the floor."));
            if (runner.MovementHold is { } hold)
                list.Add(($"{Dungeon.Current.PluginName}: {hold}", Theme.Gold, true, $"VBM still fights, but {Dungeon.Current.PluginName} decides where the character stands."));
        }
        else
        {
            list.Add(("VBM off", Theme.Bad, false, "VBM's AI isn't running."));
        }
        if (runner.HeldTarget is { } held)
            list.Add(($"Target: {held}", Theme.Crystal, true, $"Two or more on us: {Dungeon.Current.PluginName} picked who dies first and every action goes on it."));
        if (runner.DangerName is { } danger)
            list.Add(($"Danger: {danger}", Theme.Bad, true, "A monster the brain, the bestiary or the community flags as a killer is close."));
        if (GameActions.HasStatus(Ids.ItemPenalty) || GameActions.ItemsBlocked)
            list.Add(("No items", Theme.Bad, true, "Item Penalty: potions and pomanders can't be used for now."));
        if (GameActions.HasPox)
            list.Add(("Pox", Theme.Bad, true, "Accursed Pox: HP doesn't come back by resting, for 10 minutes or until a Purity."));
        else if (GameActions.NoNaturalRegen)
            list.Add(("No regen", Theme.Warn, false, "This floor's enchantment stops natural HP regeneration."));
        if (runner.Snap.InPalace)
        {
            // The Cairn's own gauge says when it's open; boss floors have none.
            if (wall < 0 && runner.StuckThisFloor > 0)
                list.Add(($"Stuck x{runner.StuckThisFloor}", Theme.Warn, false, "Times the character got stuck on this floor and had to work its way out."));
            if (runner.Snap.RoomsTotal > 0)
                list.Add(($"Map {runner.Snap.RoomsRevealed}/{runner.Snap.RoomsTotal}", Theme.TextMuted, false,
                    "Rooms revealed out of this floor's rooms. The layout, the route and what stood where go to the community atlas."));
        }

        var avail = W;
        var first = true;
        // The first two badges are as wide as their widest value, so nothing after them moves.
        var at = 0;
        var pinned = new[] { ImGui.CalcTextSize("AntiStuck 00.0 y").X + 14, ImGui.CalcTextSize($"{runner.Navmesh.ShortName}: mesh ready").X + 14 };
        foreach (var (label, color, filled, tip) in list)
        {
            var min = at < pinned.Length ? pinned[at++] : 0f;
            var width = Math.Max(ImGui.CalcTextSize(label).X + 14, min);
            if (!first)
            {
                if (avail - width - 6 > 0) ImGui.SameLine(0, 6);
                else avail = W;
            }
            Theme.Badge(label, color, filled, min);
            if (ImGui.IsItemHovered()) Theme.Tooltip(tip);
            avail -= width + 6;
            first = false;
        }
    }

    /// <summary>What walks the character and the ground it plans on: ready, being built, or a route under way.</summary>
    private static (string Label, Vector4 Color, bool Filled, string Tip) MeshBadge(Ipc.Navmesh walker)
    {
        var (ready, progress) = walker.Mesh;
        var plugin = Dungeon.Current.PluginName;
        if (walker.Busy)
            return ($"{walker.ShortName}: walking", Theme.Crystal, true, $"{walker.Name} is walking a route {plugin} planned (around traps and sleeping monsters).");
        if (ready)
            return ($"{walker.ShortName}: mesh ready", Theme.Good, false, $"{walker.Name} knows the ground here (its mesh): {plugin} can plan routes on it.");
        return progress >= 0
            ? ($"{walker.ShortName}: mesh {progress:P0}", Theme.Warn, true, $"{walker.Name} is still building the ground here (its mesh). Until it's done VBM does the walking.")
            : ($"{walker.ShortName}: no mesh", Theme.Bad, false, $"{walker.Name} has no ground (mesh) for this place yet, so {plugin} can't plan routes: VBM does the walking.");
    }

    /// <summary>Pomanders: mini cards by theme, a pip per one held.</summary>
    private static void PomanderPanel(Runner runner)
    {
        ImGui.Dummy(new Vector2(0, 3));
        const int perRow = 8;
        const float gap = 4f;
        var cw = (W - gap * (perRow - 1)) / perRow;
        for (var i = 0; i < Pomanders.Length; i++)
        {
            var (pom, name, icon, color, what) = Pomanders[i];
            if (i % perRow != 0) ImGui.SameLine(0, gap);
            else if (i > 0) ImGui.Dummy(new Vector2(0, 1));
            var n = runner.Snap.Count(pom);
            var key = pom is Pomander.Raising or Pomander.Steel or Pomander.Strength;
            var (flash, gained) = PomFlash(pom, n, runner.Snap.InPalace);
            Theme.PomCard(icon, Short.TryGetValue(pom, out var sh) ? sh : name, n, 3, color(), cw, key, $"{Palace.Name(pom)}: {n} of 3.\n{char.ToUpper(what[0]) + what[1..]}.",
                flash, gained ? Theme.Good : color());
        }
    }

    /// <summary>
    /// The three slots beside the pomanders: how many are full, what each holds, and the one used on this floor in the
    /// first free one.
    /// </summary>
    private static void Stones(Runner runner)
    {
        var word = Dungeon.Current.StoneWord;
        if (word.Length == 0) return;
        var slots = runner.Snap.Stones;
        var used = runner.StoneUsed;
        var usedAt = used == 0 ? -1 : Array.IndexOf(slots, (byte)0);
        var held = slots.Count(s => s != 0);
        Action<float> count = w => Theme.Tile(FontAwesomeIcon.LayerGroup, $"{held}/{slots.Length}", "held", held > 0 ? Theme.Gold : Theme.TextMuted, w,
            valueColor: held > 0 ? Theme.GoldBright : Theme.TextMuted, tip: $"{char.ToUpper(word[0]) + word[1..]}: {held} held, {slots.Length} at most.");
        TileRow([count, .. Enumerable.Range(0, slots.Length).Select(i => (Action<float>)(w =>
        {
            if (slots[i] == 0 && i != usedAt)
            {
                Theme.Tile(FontAwesomeIcon.UserPlus, "-", word, Theme.TextMuted, w, valueColor: Theme.TextMuted,
                    tip: $"No {word} in this slot. They come from silver coffers.");
                return;
            }
            var (name, what) = Dungeon.Current.Stone(slots[i] == 0 ? used : slots[i]);
            if (slots[i] == 0)
                Theme.Tile(FontAwesomeIcon.UserCheck, name, "used here", Theme.Good, w, valueColor: Theme.Good, tip: $"{name}, used on this floor: {what}.");
            else
                Theme.Tile(FontAwesomeIcon.UserPlus, name, word, Theme.Gold, w, valueColor: Theme.GoldBright, tip: $"{name}: {what}.");
        }))], [0.65f, .. slots.Select(_ => 1f)]);
    }

    /// <summary>What it's doing and why, then the badges that come and go (who's in control, the target, warnings).</summary>
    private static void Now(Runner runner, Models.Configuration cfg)
    {
        if (!Fold("now", "NOW", cfg, StepText(runner), Theme.TextMuted)) return;
        NowCard(runner);
        ImGui.Dummy(new Vector2(0, 1));
        // Two rows kept for them whatever is showing, so the overlay doesn't grow and shrink.
        var y0 = ImGui.GetCursorPosY();
        Badges(runner);
        KeepRows(y0, ImGui.GetTextLineHeight() + 5f, 2);
    }

    /// <summary>Pads a block that started at <paramref name="y0"/> to <paramref name="rows"/> rows of <paramref name="rowH"/>.</summary>
    private static void KeepRows(float y0, float rowH, int rows)
    {
        var sp = ImGui.GetStyle().ItemSpacing.Y;
        var want = y0 + rows * rowH + (rows - 1) * sp + sp;
        var gap = want - ImGui.GetCursorPosY() - sp;
        if (gap > 0.5f) ImGui.Dummy(new Vector2(0, gap));
    }

    /// <summary>Longest time each buff has shown this time round, so its bar runs from full.</summary>
    private static readonly Dictionary<string, float> buffTotal = [];

    private static (bool On, string? Value, float Fraction) Timed(string key, float left)
    {
        if (left <= 0) { buffTotal.Remove(key); return (false, null, 0f); }
        var total = buffTotal.TryGetValue(key, out var t) && t >= left ? t : left;
        buffTotal[key] = total;
        return (true, left >= 3600 ? null : TimeSpan.FromSeconds(left).ToString(left >= 60 ? @"m\:ss" : @"s\s"), left / total);
    }

    /// <summary>
    /// The buffs up right now, ours first, then the floor's, each with its timer.
    /// </summary>
    private static void Buffs(Runner runner)
    {
        Section("BUFFS");
        var y0 = ImGui.GetCursorPosY();
        BuffCells(runner);
        // Two rows kept whatever is up, so the overlay doesn't grow and shrink.
        KeepRows(y0, ImGui.GetTextLineHeight() + 7f + ImGui.GetStyle().ItemSpacing.Y / 2f, 2);
    }

    private static float AuspiceLeft(uint status)
        => Dungeon.Current.Auspices.Values.Contains(status) ? GameActions.StatusLeft(status) : 0f;

    private static void BuffCells(Runner runner)
    {
        var fx = runner.FloorEffectList().Select(e => e.Key).ToHashSet();
        var steel = Timed("Steel", GameActions.BuffLeft(Ids.Steel, "Steel"));
        var strength = Timed("Strength", GameActions.BuffLeft(Ids.Strength, "Strength"));
        var form = runner.Transformation;
        var formT = Timed("Form", runner.Transformed
            ? Math.Max(GameActions.BuffLeft(Ids.Transfigured, "Transfigured"), GameActions.BuffLeft(Ids.VotiveForm, "Transfigured")) : 0f);
        var hoardKey = fx.Contains("Hoard") ? "Hoard taken" : fx.Contains("HoardShown") || fx.Contains("HoardHere") ? "Hoard here"
            : fx.Contains("HoardSearch") ? "No hoard" : "Hoard";
        var hoardOn = hoardKey is "Hoard dug" or "Hoard here";
        var food = Timed("Food", GameActions.StatusLeft(Ids.WellFed));
        var tincture = Timed("Gemdraught", GameActions.StatusLeft(Ids.Medicated));
        var komainu = Timed("Komainu", AuspiceLeft(Ids.KomainuFavor));
        var inugami = Timed("Inugami", AuspiceLeft(Ids.InugamiFavor));
        var senri = Timed("Senri", AuspiceLeft(Ids.SenriFavor));
        var haste = Timed("Haste", Dungeon.Current.Items.Contains(Pomander.Haste) ? GameActions.BuffLeft(0, "Haste") : 0f);
        var votive = Dungeon.Current.VotiveEffects.TryGetValue(runner.Snap.CurrentEnchantment, out var lit) ? lit : default;
        var cells = new (FontAwesomeIcon Icon, string Label, Vector4 Color, bool On, string? Value, float F, string Tip)[]
        {
            (FontAwesomeIcon.ShieldAlt, "Steel", Theme.Crystal, steel.On, steel.Value, steel.Fraction, $"{Palace.Name(Pomander.Steel)}: less damage taken."),
            (FontAwesomeIcon.FistRaised, "Strength", Theme.Gold, strength.On, strength.Value, strength.Fraction, $"{Palace.Name(Pomander.Strength)}: more damage dealt."),
            (FontAwesomeIcon.Forward, "Haste", Theme.Gold, haste.On, haste.Value, haste.Fraction, $"{Palace.Name(Pomander.Haste)}: weaponskills, spells and auto-attacks come faster."),
            (FontAwesomeIcon.HandSparkles, "Pure", Theme.Good, GameActions.HasStatus(Ids.Pure), "ready", 1f, $"{Palace.Name(Pomander.Purification)}: the next ailment is blocked."),
            (FontAwesomeIcon.Heartbeat, "Balm", Theme.Good, GameActions.HasStatus(Ids.Balm), "floor", 1f, "Barkbalm: twice the HP, and Feo Ul fights beside us."),
            (FontAwesomeIcon.Fire, votive.Name ?? "", votive.Bad ? Theme.Bad : Theme.Gold, votive.Name != null, "floor", 1f, $"A votive candelabra lit on the last floor: {votive.What}."),
            (FontAwesomeIcon.Ankh, "Raising", Theme.Good, runner.RaisingReady, runner.RaisingReady ? "ready" : null, 1f,
                $"A {Palace.Name(Pomander.Raising)} armed: one KO gets us back up."),
            (form switch { Pomander.Rage => FontAwesomeIcon.Dragon, Pomander.Lust => FontAwesomeIcon.Heart, Pomander.Resolution => FontAwesomeIcon.Crown, Pomander.Dread => FontAwesomeIcon.Robot, _ => FontAwesomeIcon.Magic },
                form switch { Pomander.Rage => "Rage", Pomander.Lust => "Lust", Pomander.Resolution => "Resol", Pomander.Dread => "Dread", _ => "Form" }, Theme.Bad, formT.On, formT.Value, formT.Fraction,
                $"A transformation ({string.Join(", ", Dungeon.Current.Transformations.Select(Palace.Name))}): no healing or potions until it ends."),
            (FontAwesomeIcon.Flask, "Draught", Theme.Gold, tincture.On, tincture.Value, tincture.Fraction, "Medicated: a gemdraught or tincture raises the job's main stat."),
            (FontAwesomeIcon.Utensils, "Food", Theme.Good, food.On, food.Value, food.Fraction, "Well Fed: the food's bonus is on."),
            (FontAwesomeIcon.Paw, "Komainu", Theme.Gold, komainu.On, komainu.Value, komainu.Fraction, "Komainu's Favor, from the creature on the floor: more damage dealt."),
            (FontAwesomeIcon.Paw, "Inugami", Theme.Crystal, inugami.On, inugami.Value, inugami.Fraction, "Inugami's Favor, from the creature on the floor: less damage taken."),
            (FontAwesomeIcon.Paw, "Senri", Theme.Good, senri.On, senri.Value, senri.Fraction, "Senri's Favor, from the creature on the floor: HP coming back over time."),
            (FontAwesomeIcon.Broom, "No traps", Theme.Good, fx.Contains("Safety"), "floor", 1f, $"{Palace.Name(Pomander.Safety)}: this floor's traps are gone."),
            (FontAwesomeIcon.Eye, "Traps seen", Theme.Good, fx.Contains("Sight"), "floor", 1f, $"{Palace.Name(Pomander.Sight)}: this floor's traps are shown."),
            (FontAwesomeIcon.Coins, "Affluence", Theme.Gold, fx.Contains("Affluence"), "floor", 1f, $"{Palace.Name(Pomander.Affluence)} (last floor): more coffers here."),
            (FontAwesomeIcon.Feather, "Flight", Theme.Crystal, fx.Contains("Flight"), "floor", 1f, $"{Palace.Name(Pomander.Flight)} (last floor): fewer monsters here."),
            (FontAwesomeIcon.Gift, "Fortune", Theme.Gold, fx.Contains("Fortune"), "floor", 1f, $"{Palace.Name(Pomander.Fortune)}: kills drop coffers."),
            (FontAwesomeIcon.Dove, "Serenity", Theme.Good, fx.Contains("Serenity"), "floor", 1f, $"{Palace.Name(Pomander.Serenity)}: the floor's enchantments are off."),
            (FontAwesomeIcon.Gem, hoardKey, Theme.GoldBright, hoardOn, hoardOn ? "floor" : null, 1f,
                hoardKey == "No hoard" ? "Intuition looked and found no Accursed Hoard on this floor." : "An Accursed Hoard on this floor (Intuition)."),
            (FontAwesomeIcon.Map, "Map", Theme.Crystal, fx.Contains("Map"), "floor", 1f, "The whole map is known (Sight, or every room seen)."),
        };
        // Only the ones up, four to a row.
        var up = cells.Where(c => c.On).ToList();
        if (up.Count == 0) { Line("None up.", Theme.TextFaint); return; }
        const int perRow = 4;
        const float gap = 4f;
        var cw = (W - gap * (perRow - 1)) / perRow;
        for (var i = 0; i < up.Count; i++)
        {
            if (i % perRow != 0) ImGui.SameLine(0, gap);
            else if (i > 0) ImGui.Dummy(new Vector2(0, 0));
            var c = up[i];
            Theme.BuffCell(c.Icon, c.Label, c.Color, cw, true, c.Value, c.F, c.Tip);
        }
    }

    /// <summary>The monsters' timed moves on us (blow-ups, enrages, draw-ins, hornets' Final Sting) as countdown bars.</summary>
    private static void Dangers(Runner runner, Models.Configuration cfg)
    {
        var timers = runner.SkillTimers.Take(3).ToList();
        var gist = timers.Count > 0 ? $"{timers[0].Skill} in {timers[0].Left:0} s" : runner.DangerName is { } near ? $"{near} is close" : "";
        if (!Fold("danger", "DANGER", cfg, gist, Theme.Bad)) return;
        if (timers.Count == 0)
        {
            if (runner.DangerName is { } danger) Line($"A killer is close: {danger}", Theme.Bad);
            else Line(GameActions.InCombat ? "No timed moves on us." : "Nothing on us.", Theme.TextFaint);
            return;
        }
        foreach (var t in timers)
        {
            Theme.DangerBar(t.Skill, t.Monster, t.Left, Math.Max(t.Total, t.Left), t.Witched, W);
            ImGui.Dummy(new Vector2(0, 0));
        }
    }

    /// <summary>EchoAI's part of its section: the risk it sees, what raises it, and how many dangers it saw coming. Not there in a build without the model.</summary>
    private static void Echo(Runner runner)
    {
        if (!EchoAI.Available) return;
        var echo = runner.Echo;
        var risk = echo.Risk ?? 0;
        var color = echo.Risk == null ? Theme.TextMuted : EchoTrace.Tone(risk);
        EchoTrace.Draw(echo, color, W);
        if (ImGui.IsItemHovered())
            Theme.Tooltip("How likely HP is to fall under 30% in the next ten seconds, learned from the fights players share. "
                          + $"The line is the last minute. It runs on this PC, ten looks a second. Red, past the dashed line at {EchoAI.Serious:P0}: likely to go badly. From about 10% a tank's short defensive and a spare instant potion can go in sooner.");
        EchoNumbers(echo);
        // Every line below is always there, so the overlay keeps its height as fights come and go.
        Line(!echo.Fighting ? "Waiting for a fight."
                : echo.Reasons.Count > 0 ? $"Because of: {string.Join(", ", echo.Reasons.Take(3))}" : "Nothing raises the risk.",
            echo.Risk >= EchoAI.Serious ? Theme.Text : Theme.TextMuted);
        var walking = echo.Patrols.Walkers.Count;
        if (echo.Arriving is { } patrol)
            Line($"Patrol: {patrol.Name} {(patrol.Seconds < 1 ? "is here" : $"in {patrol.Seconds:0} s")}", Theme.Warn);
        else
            Line((echo.Fighting ? $"Sees: {echo.Sees}" : $"{echo.Looks} looks on this floor") + (walking > 0 ? $", {walking} walking about" : ""), Theme.TextFaint);
        if (echo.Help is not { Times: > 0 } help) Pair("Helped", "not yet", Theme.TextMuted);
        else
        {
            var ago = TimeSpan.FromMilliseconds(Environment.TickCount64 - help.At);
            Pair("Helped", $"{help.What}, {(ago.TotalMinutes < 1 ? $"{ago.TotalSeconds:0} s" : $"{ago.TotalMinutes:0} min")} ago ({help.Times} in all)", ago.TotalSeconds < 10 ? Theme.Crystal : Theme.TextMuted);
            if (ImGui.IsItemHovered()) Theme.Tooltip("What EchoAI did that the usual rules wouldn't have: a defensive or a potion sooner, a fight moved off a patrol's path. Counted since the plugin started.");
        }
        var score = echo.Score;
        Pair("Dangers it saw coming", score.Dangers == 0 ? "none yet" : $"{score.Right} of {score.Dangers}", Theme.TextMuted);
        if (ImGui.IsItemHovered())
            Theme.Tooltip($"Times HP fell under 30% in a fight, and those it had warned of within the ten seconds before, since this model came. "
                          + $"It warned {score.Warnings} times in all: a danger a potion or a pomander stopped in time doesn't count as one.");
    }

    /// <summary>Under the line, side by side: where the risk is going, the worst of this fight and how long it has lasted.</summary>
    private static void EchoNumbers(EchoAI echo)
    {
        var rise = echo.Rise;
        (string Caption, string Value, Vector4 Color)[] cells =
        [
            ("Trend", echo.Risk == null ? "-" : Math.Abs(rise) < 0.01 ? "steady" : $"{(rise > 0 ? "up" : "down")} {Math.Abs(rise):P0}",
                echo.Risk == null || Math.Abs(rise) < 0.01 ? Theme.TextMuted : rise > 0 ? Theme.Warn : Theme.Good),
            (echo.Fighting ? "Peak" : "Last peak", echo.Peak > 0 ? $"{echo.Peak:P0}" : "-", echo.Peak > 0 ? EchoTrace.Tone(echo.Peak) : Theme.TextMuted),
            ("In fight", echo.Fighting ? $"{TimeSpan.FromSeconds(echo.InFight):m\\:ss}" : "-", Theme.TextMuted),
        ];
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var width = W / cells.Length;
        var line = ImGui.GetTextLineHeight();
        for (var i = 0; i < cells.Length; i++)
        {
            var x = p.X + i * width;
            Theme.ClipText(dl, new Vector2(x, p.Y), width - 6, cells[i].Caption, Theme.U32(Theme.TextFaint));
            Theme.ClipText(dl, new Vector2(x, p.Y + line), width - 6, cells[i].Value, Theme.U32(cells[i].Color));
        }
        ImGui.Dummy(new Vector2(W, line * 2 + 2));
    }

    /// <summary>The step without its "Floor N:", which the badge has.</summary>
    private static string StepText(Runner runner)
    {
        var step = System.Text.RegularExpressions.Regex.Replace(runner.Step ?? string.Empty, @"^Floor \d+:\s*", string.Empty);
        return step.Length > 0 ? char.ToUpperInvariant(step[0]) + step[1..] : step;
    }

    /// <summary>
    /// What's happening, as a card: an icon for what we're doing, the step without its "Floor N:" (the badge has it),
    /// and under it the plan as a small pill (amber when playing it safe) with the reason in muted text.
    /// </summary>
    private static void NowCard(Runner runner)
    {
        var step = StepText(runner);
        var fighting = GameActions.InCombat;
        var (icon, accent) = runner.Phase == Phase.Boss ? (FontAwesomeIcon.Skull, Theme.Warn)
            : fighting ? (FontAwesomeIcon.FistRaised, Theme.Bad)
            : runner.Snap.PassageActive ? (FontAwesomeIcon.DoorOpen, Theme.Good)
            : (FontAwesomeIcon.Compass, Theme.Crystal);

        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var width = W;
        var line = ImGui.GetTextLineHeight();
        var plan = runner.Plan;
        var h = line * (plan != null ? 2f : 1f) + 9f;
        var max = new Vector2(p.X + width, p.Y + h);
        dl.AddRectFilled(p, max, Theme.U32(Theme.Surface, 0.85f), Theme.Radius);
        dl.AddRectFilledMultiColor(p + new Vector2(3, 0), new Vector2(p.X + width * 0.5f, max.Y),
            Theme.U32(accent, 0.12f), Theme.U32(accent, 0f), Theme.U32(accent, 0f), Theme.U32(accent, 0.12f));
        dl.AddRectFilled(p, new Vector2(p.X + 3, max.Y), Theme.U32(accent, 0.9f), Theme.Radius, ImDrawFlags.RoundCornersLeft);

        ImGui.PushFont(UiBuilder.IconFont);
        var iconText = icon.ToIconString();
        var isz = ImGui.CalcTextSize(iconText);
        dl.AddText(new Vector2(p.X + 10, p.Y + (h - isz.Y) * 0.5f), Theme.U32(accent), iconText);
        ImGui.PopFont();

        var x = p.X + 10 + isz.X + 8;
        Theme.ClipText(dl, new Vector2(x, p.Y + 4), max.X - x - 6, step, Theme.U32(Theme.Text));
        if (plan != null)
        {
            var careful = plan.Caution || runner.Caution;
            var name = plan.Arm.Label.Split(':')[0];
            var pc = careful ? Theme.Warn : Theme.Crystal;
            ImGui.SetWindowFontScale(0.85f);
            var ns = ImGui.CalcTextSize(name);
            var y = p.Y + 5 + line;
            var pill = new Vector2(x, y);
            var pillMax = new Vector2(x + ns.X + 10, y + ns.Y + 2);
            dl.AddRectFilled(pill, pillMax, Theme.U32(pc, 0.18f), (pillMax.Y - pill.Y) * 0.5f);
            dl.AddRect(pill, pillMax, Theme.U32(pc, 0.55f), (pillMax.Y - pill.Y) * 0.5f, ImDrawFlags.None, 1f);
            dl.AddText(new Vector2(x + 5, y + 1), Theme.U32(Theme.Lighten(pc, 0.3f)), name);
            Theme.ClipText(dl, new Vector2(pillMax.X + 6, y + 1), max.X - pillMax.X - 12, plan.Why, Theme.U32(Theme.TextMuted));
            ImGui.SetWindowFontScale(1f);
        }
        ImGui.Dummy(new Vector2(width, h));
    }

    private static void Centered(string text, Vector4 color)
    {
        var cw = ImGui.GetContentRegionAvail().X;
        var tw = ImGui.CalcTextSize(text).X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (cw - tw) * 0.5f));
        ImGui.TextColored(color, text);
    }

    /// <summary>
    /// Our latest decisions and why: the newest over two lines, the ones before under it with how long ago they were. What still holds is lit,
    /// the rest faint. Always as tall, however many there are.
    /// </summary>
    private static void WhyCard(Runner runner)
    {
        var from = ImGui.GetCursorPosY();
        var now = DateTime.UtcNow;
        var all = runner.Explanations.Latest;
        Newest(all.Count > 0 ? all[0] : null, now);
        for (var i = 1; i < Explanations.Kept; i++)
        {
            if (i >= all.Count)
            {
                ImGui.Dummy(new Vector2(W, ImGui.GetTextLineHeight() + 4f));
                continue;
            }
            Theme.LessonRow(all[i].Text, Ago(now - all[i].Last), all[i].Live(now), W);
            if (ImGui.IsItemHovered()) Theme.Tooltip(all[i].Text);
        }
        whyHeight = ImGui.GetCursorPosY() - from;
    }

    private static float whyHeight;

    private static string Ago(TimeSpan age) => age.TotalMinutes < 1 ? $"{age.TotalSeconds:0}s" : age.TotalHours < 1 ? $"{age.TotalMinutes:0}m" : $"{age.TotalHours:0}h";

    private static void Newest(Explanations.Entry? entry, DateTime now)
    {
        var text = entry?.Text ?? "What the plugin decides, and why, shows up here.";
        var live = entry?.Live(now) == true;
        var age = entry is { } e ? now - e.At : TimeSpan.MaxValue;
        var accent = live ? Theme.GoldBright : Theme.TextFaint;

        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var line = ImGui.GetTextLineHeight();
        var h = line * 2f + 10f;
        var max = new Vector2(p.X + W, p.Y + h);
        dl.AddRectFilled(p, max, Theme.U32(Theme.Surface, 0.85f), Theme.Radius);
        // Brighter as it comes, settling within two seconds.
        if (live) dl.AddRectFilled(p, max, Theme.U32(accent, 0.10f + 0.20f * Math.Max(0f, 1f - (float)age.TotalSeconds / 2f)), Theme.Radius);
        dl.AddRectFilled(p, new Vector2(p.X + 3, max.Y), Theme.U32(accent, 0.9f), Theme.Radius, ImDrawFlags.RoundCornersLeft);

        ImGui.PushFont(UiBuilder.IconFont);
        var icon = FontAwesomeIcon.Lightbulb.ToIconString();
        var size = ImGui.CalcTextSize(icon);
        dl.AddText(new Vector2(p.X + 10, p.Y + (h - size.Y) * 0.5f), Theme.U32(accent), icon);
        ImGui.PopFont();

        // Room for the time on the right, lit or not, so the text doesn't break differently once it's over.
        var ago = live || entry is not { } over ? "" : Ago(now - over.Last);
        var right = max.X - 6 - ImGui.CalcTextSize("59m").X;
        if (ago.Length > 0) dl.AddText(new Vector2(max.X - 6 - ImGui.CalcTextSize(ago).X, p.Y + (h - line) * 0.5f), Theme.U32(Theme.TextFaint), ago);

        var x = p.X + 10 + size.X + 8;
        var width = right - x - 6;
        var (first, second) = TwoLines.Split(text, s => ImGui.CalcTextSize(s).X <= width);
        var color = Theme.U32(live ? Theme.Text : Theme.TextMuted);
        var y = second.Length > 0 ? p.Y + 5 : p.Y + (h - line) * 0.5f;
        Theme.ClipText(dl, new Vector2(x, y), width, first, color);
        if (second.Length > 0) Theme.ClipText(dl, new Vector2(x, y + line), width, second, color);
        ImGui.Dummy(new Vector2(W, h));
        if (ImGui.IsItemHovered())
            Theme.Tooltip($"{text}\n\nThe plugin's own rules, said in plain words. Lit: it still holds. Settings > Explain decisions in the overlay turns this off.");
    }

    private static void Learning(Runner runner, Models.Configuration cfg, bool whyBelow)
    {
        var brain = runner.Brain;
        var risk = EchoAI.Available ? runner.Echo.Risk : null;
        var open = Fold("echo", EchoAI.Available ? "ECHOAI LEARNING MODEL" : "LEARNING", cfg, risk is { } r ? $"risk {r:P0}" : "",
            risk >= EchoAI.Serious ? Theme.Bad : Theme.TextMuted);
        // Closed too: it's about what we do, whoever reads the rest.
        if (!whyBelow && runner.Snap.InPalace && cfg.ExplainInOverlay) WhyCard(runner);
        if (!open) return;
        if (runner.Snap.InPalace) Echo(runner);

        // How the current way of playing has gone in this set, the emergency line, and the title so far.
        if (runner.Snap.InPalace && runner.Plan is { } plan)
        {
            var s = brain.Stats(Brain.Context(GameActions.Role, runner.Snap.Bracket), plan.Arm.Id);
            var name = plan.Arm.Label.Split(':')[0];
            var set = $"{runner.Snap.Bracket * 10 + 1}-{runner.Snap.Bracket * 10 + 10}";
            var emergency = brain.EmergencyHp(runner.Snap.Bracket);
            var t = runner.TitleState;
            var tiles = new List<Action<float>>
            {
                w => Theme.Tile(FontAwesomeIcon.Brain, name, s.N < 0.5 ? $"{set} · first try" : $"{set} · {s.N:F0} fl · {s.Deaths:F0} KO",
                    s.Deaths >= 0.5 ? Theme.Bad : Theme.Crystal, w, meter: s.N < 0.5 ? null : (float)s.AvgMinHp,
                    tip: s.N < 0.5 ? $"{name}: not played on {set} yet." : $"{name} on {set}: {s.N:F0} floors, lowest HP {s.AvgMinHp:P0} on average (the bar), {s.Deaths:F0} KO."),
                w => Theme.Tile(FontAwesomeIcon.Heartbeat, $"{emergency:P0}", "emergency HP", Theme.Warn, w, meter: (float)emergency,
                    tip: "Emergency pomanders go up below this HP: learned per set on your runs, blended with what other players learned."),
            };
            var (goalFloor, goalTitle) = runner.Goal;
            if (runner.Run?.Kind == RunKind.Title && t.Active)
                tiles.Add(w => Theme.Tile(FontAwesomeIcon.Trophy, $"{runner.Floor}/{goalFloor}", $"attempt {t.Attempts} · best {t.BestFloor}",
                    runner.Floor >= t.BestFloor ? Theme.GoldBright : Theme.Gold, w, meter: runner.Floor / (float)goalFloor,
                    tip: $"{goalTitle}: floor {runner.Floor} of {goalFloor}, attempt {t.Attempts}, best floor so far {t.BestFloor}."));
            TileRow([.. tiles]);
        }

        // What the brain changed lately, newest first.
        var lessons = brain.Lessons.Take(3).ToList();
        if (lessons.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, 1));
            var now = DateTime.UtcNow;
            foreach (var (text, at) in lessons)
            {
                var age = now - at;
                var ago = age.TotalMinutes < 1 ? "now" : age.TotalHours < 1 ? $"{age.TotalMinutes:0}m" : $"{age.TotalHours:0}h";
                Theme.LessonRow(text, ago, age.TotalSeconds < 30, W);
            }
        }
        else if (!string.IsNullOrEmpty(brain.LastLesson))
            Theme.LessonRow(brain.LastLesson, "", false, W);
    }

    private void Footer(Runner runner, Models.Configuration cfg)
    {
        if (runner.StopPending)
            Theme.Badge(runner.StopAtFloor > 0 ? $"Stops after floor {runner.StopAtFloor}" : "Stops after this set", Theme.Warn, filled: true);
        // The run plan: where it stands, and what comes at its end.
        if (runner.PlanProgress is { } plan)
        {
            if (runner.StopPending) ImGui.SameLine(0, 6);
            var end = cfg.PlanEnd switch
            {
                Models.AfterDeathAction.ShutDownPc => "then PC off",
                Models.AfterDeathAction.CloseGame => "then game closed",
                Models.AfterDeathAction.GoHome => "then home",
                Models.AfterDeathAction.GoToInn => "then the inn",
                Models.AfterDeathAction.GoToFcHouse => "then the FC house",
                _ => "then wait",
            };
            Theme.Badge($"Plan: {plan} · {end}", Theme.Crystal);
            if (ImGui.IsItemHovered())
                Theme.Tooltip("Your run plan (Settings > After a lost title run): each lost run counts one, the next job's gear set "
                              + "goes on when a line is done, and the last step comes after the last run.");
        }
        Theme.HairLine();
        ImGui.Dummy(new Vector2(0, 2));
        if (Theme.DangerButton("Stop")) runner.Stop("you pressed Stop");
        ImGui.SameLine();
        if (runner.StopPending)
        {
            if (Theme.GhostButton("Keep going")) runner.CancelStopAfterSet();
        }
        else if (Theme.GhostButton("After this set")) runner.StopAfterSet();
        ImGui.SameLine();
        if (Theme.GhostButton("Settings")) plugin.MainWindow.IsOpen = true;
        // Bottom right: each job's three best runs (plugin only, not on the site) and the bug form, one under the other
        // when the overlay is too narrow for both.
        const string lb = "Leaderboards", bug = "Report a bug";
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X >= Wide(lb) + Wide(bug) + ImGui.GetStyle().ItemSpacing.X)
        {
            ToTheRight(Wide(lb) + Wide(bug) + ImGui.GetStyle().ItemSpacing.X);
            if (Theme.GhostButton(bug, tint: Theme.Warn)) plugin.BugReportWindow.Show();
            ImGui.SameLine();
            if (Theme.GhostButton(lb, tint: Theme.Gold)) plugin.LeaderboardWindow.Show();
        }
        else
        {
            ToTheRight(Wide(lb));
            if (Theme.GhostButton(lb, tint: Theme.Gold)) plugin.LeaderboardWindow.Show();
            ToTheRight(Wide(bug));
            if (Theme.GhostButton(bug, tint: Theme.Warn)) plugin.BugReportWindow.Show();
        }

        static float Wide(string label) => ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2f;

        static void ToTheRight(float width)
        {
            var x = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - width;
            if (x > ImGui.GetCursorPosX()) ImGui.SetCursorPosX(x);
        }
    }
}
