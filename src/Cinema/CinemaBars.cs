using System;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Cinema;

/// <summary>Our HP and the target's at the foot of the picture, while the game's own bars are out of it.</summary>
public sealed class CinemaBars
{
    private const float Width = 300f, Height = 9f, Apart = 40f;

    private float ours = 1f, theirs = 1f, shown;
    private ulong target;
    private string name = "", amount = "";

    public void Draw()
    {
        if (GameActions.Player is not { } player) return;
        var passed = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        var enemy = player.TargetObject is IBattleChara { IsDead: false, MaxHp: > 0 } c && c.GameObjectId != player.GameObjectId ? c : null;
        if (enemy != null)
        {
            var hp = (float)enemy.CurrentHp / enemy.MaxHp;
            theirs = target == enemy.GameObjectId ? Follow(theirs, hp, passed) : hp;
            (target, name, amount) = (enemy.GameObjectId, enemy.Name.TextValue, Share(hp));
        }
        // The last one fades out instead of blinking between two monsters.
        shown = Math.Clamp(shown + (enemy != null ? 5f : -1.5f) * passed, 0f, 1f);
        var own = (float)player.CurrentHp / Math.Max(1u, player.MaxHp);
        ours = Follow(ours, own, passed);

        var view = ImGui.GetMainViewport();
        var draw = ImGui.GetBackgroundDrawList(view);
        var scale = MathF.Max(view.Size.Y / 1080f, 0.7f);
        var middle = new Vector2(view.Pos.X + view.Size.X / 2f, view.Pos.Y + view.Size.Y - 70f * scale);
        var half = Apart / 2f * scale;
        Bar(draw, middle - new Vector2(half + Width * scale, 0f), scale, player.Name.TextValue, $"{player.CurrentHp:N0}  {Share(own)}", ours,
            own > 0.5f ? Theme.Good : Theme.Bad, 0.95f);
        if (shown > 0f) Bar(draw, middle + new Vector2(half, 0f), scale, name, amount, theirs, Theme.Bad, 0.95f * shown);
    }

    private static string Share(float hp) => $"{MathF.Ceiling(hp * 100f):F0}%";

    private static float Follow(float from, float to, float seconds) => to + (from - to) * MathF.Exp(-8f * seconds);

    private static void Bar(ImDrawListPtr draw, Vector2 at, float scale, string who, string much, float hp, Vector4 color, float alpha)
    {
        var size = new Vector2(Width, Height) * scale;
        var line = ImGui.GetTextLineHeight() + 4f * scale;
        var wide = ImGui.CalcTextSize(much).X;
        Text(draw, at - new Vector2(0f, line), size.X - wide - 8f, who, alpha);
        Text(draw, at + new Vector2(size.X - wide, -line), wide + 2f, much, alpha);
        draw.AddRectFilled(at - Vector2.One, at + size + Vector2.One, Theme.U32(new(0f, 0f, 0f, 0.55f * alpha)), size.Y / 2f);
        var filled = size.X * Math.Clamp(hp, 0f, 1f);
        if (filled > 1f) draw.AddRectFilled(at, at + size with { X = filled }, Theme.U32(color with { W = alpha }), MathF.Min(size.Y, filled) / 2f);
    }

    /// <summary>With a shadow: there's a bright room behind as often as a dark one.</summary>
    private static void Text(ImDrawListPtr draw, Vector2 at, float width, string text, float alpha)
    {
        Theme.ClipText(draw, at + Vector2.One, width, text, Theme.U32(new(0f, 0f, 0f, 0.8f * alpha)));
        Theme.ClipText(draw, at, width, text, Theme.U32(Theme.Text with { W = alpha }));
    }
}
