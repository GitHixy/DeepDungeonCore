using System;
using System.Numerics;
using AutoPalace.Learning;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;

namespace AutoPalace.Windows;

/// <summary>
/// The risk EchoAI saw over the last minute, scrolling with the clock like a heart monitor: now on the right, and a
/// dashed line where it gets serious.
/// </summary>
internal static class EchoTrace
{
    private const float Height = 66f;
    private const float Caption = 17f;
    private static float shown;

    /// <summary>
    /// How high a risk sits, 0 to 1, 60% at the top. The square root spreads out the small risks, which
    /// are most of them.
    /// </summary>
    internal static float Level(double risk) => MathF.Sqrt((float)Math.Clamp(risk / 0.6, 0, 1));

    /// <summary>
    /// The risk from which it's red. EchoAI acts far sooner (<see cref="EchoModel.Threshold"/>, about 10%), but there three warnings in
    /// four come to nothing: of those past 30%, two in three end under 30% HP.
    /// </summary>
    private const double Serious = 0.3;

    /// <summary>Green while EchoAI is calm, amber while it's careful, red when it's likely to go badly.</summary>
    internal static Vector4 Tone(double risk, double careful) => risk >= Serious ? Theme.Bad : risk >= careful ? Theme.Warn : Theme.Good;

    public static void Draw(EchoAI echo, double careful, Vector4 color, float width)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var max = p + new Vector2(width, Height);
        var top = p.Y + Caption + 3f;
        var bottom = max.Y - 4f;
        float Y(double risk) => bottom - (bottom - top) * Level(risk);

        dl.AddRectFilled(p, max, Theme.U32(Theme.Panel, 0.95f), 6f);
        dl.AddRect(p, max, Theme.U32(color, 0.4f), 6f, ImDrawFlags.None, 1f);
        dl.PushClipRect(p + new Vector2(1, 1), max - new Vector2(1, 1), true);

        var warnAt = Y(Serious);
        for (var x = p.X + 4; x < max.X - 4; x += 7)
            dl.AddLine(new Vector2(x, warnAt), new Vector2(x + 3, warnAt), Theme.U32(Theme.Bad, 0.45f), 1f);

        // Every look sits where its age puts it, so the line moves with every frame and not with every look.
        var now = Environment.TickCount64;
        var head = max.X - 12f;
        var perMs = (head - p.X) / (EchoAI.TraceSeconds * 1000f);
        float X(long at) => head - (now - at) * perMs;

        var trace = echo.Trace;
        double eased = 0;
        (Vector2 At, double Risk, bool Known, long Step)? drawn = null;
        // Soft edges on strips this narrow show as vertical lines.
        var soft = dl.Flags;
        dl.Flags &= ~ImDrawListFlags.AntiAliasedFill;
        for (var i = 0; i < trace.Count; i++)
        {
            // The trees answer in steps: a third of a second rounds them off.
            var known = trace[i].Risk != null;
            var risk = trace[i].Risk ?? 0;
            eased = i == 0 || trace[i - 1].Risk == null ? risk : eased + (risk - eased) * (1 - Math.Exp((trace[i - 1].At - trace[i].At) / 300.0));
            // Ten looks a second are closer than a pixel: a point every 400 ms, always the same ones so they don't shimmer, and the last.
            var last = i == trace.Count - 1;
            var step = trace[i].At / 400;
            if (drawn is { } same && same.Step == step && same.Known == known && !last) continue;
            var b = new Vector2(last ? head : X(trace[i].At), known ? Y(eased) : bottom);
            if (drawn is { } from && b.X >= p.X)
            {
                var a = from.At;
                if (!known || !from.Known) dl.AddLine(a with { Y = bottom }, b with { Y = bottom }, Theme.U32(Theme.TextFaint, 0.6f), 1f);
                else
                {
                    var worst = Math.Max(from.Risk, eased);
                    var tone = Tone(worst, careful);
                    dl.AddQuadFilled(a, b, new Vector2(b.X, bottom), new Vector2(a.X, bottom), Theme.U32(tone, 0.16f));
                    dl.AddLine(a, b, Theme.U32(tone, 0.95f), 1.8f);
                }
            }
            drawn = (b, eased, known, step);
        }
        dl.Flags = soft;

        // A light that sweeps across while it waits for a fight.
        if (!echo.Fighting)
        {
            var x = p.X + width * (Theme.Time / 3f % 1f);
            dl.AddRectFilledMultiColor(new Vector2(x - 40, top), new Vector2(x, bottom),
                Theme.U32(Theme.Crystal, 0f), Theme.U32(Theme.Crystal, 0.16f), Theme.U32(Theme.Crystal, 0.16f), Theme.U32(Theme.Crystal, 0f));
        }

        var dot = new Vector2(head, echo.Risk != null ? Y(eased) : bottom);
        var beat = Theme.Time % 1f;
        dl.AddCircle(dot, 3f + 8f * beat, Theme.U32(color, 0.7f * (1f - beat)), 0, 1.5f);
        dl.AddCircleFilled(dot, 3f, Theme.U32(Theme.Lighten(color, 0.4f)));
        dl.PopClipRect();

        // The number runs to the new value instead of jumping.
        shown += ((float)(echo.Risk ?? 0) - shown) * Math.Min(1f, ImGui.GetIO().DeltaTime * 6f);
        var value = echo.Risk != null ? shown < 0.1f ? $"{shown:P1}" : $"{shown:P0}" : echo.Fighting ? "HP is low" : "watching";
        var valueWidth = ImGui.CalcTextSize(value).X;
        Theme.ClipText(dl, p + new Vector2(8, 3), width - valueWidth - 24, "Danger in the next 10 s", Theme.U32(Theme.Text));
        dl.AddText(new Vector2(max.X - valueWidth - 8, p.Y + 3), Theme.U32(color), value);
        ImGui.Dummy(new Vector2(width, Height));
    }
}
