using System;
using System.Numerics;
using AutoPalace.Learning;
using AutoPalace.UI;
using Dalamud.Bindings.ImGui;

namespace AutoPalace.Windows;

/// <summary>
/// The risk EchoAI saw over the last minute, scrolling with the clock like a heart monitor: now on the right, our HP
/// thin behind it, a mark every ten seconds and a dashed line where it warns.
/// </summary>
internal static class EchoTrace
{
    private const float Height = 66f;
    private const float Caption = 17f;
    private static float shown;

    /// <summary>
    /// How high a risk sits, 0 to 1, twice the threshold at the top. The square root spreads out the small risks, which
    /// are most of them.
    /// </summary>
    internal static float Level(double risk, double threshold) => MathF.Sqrt((float)Math.Clamp(risk / (2 * threshold), 0, 1));

    public static void Draw(EchoAI echo, double threshold, Vector4 color, float width)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var max = p + new Vector2(width, Height);
        var top = p.Y + Caption + 3f;
        var bottom = max.Y - 4f;
        float Y(double risk) => bottom - (bottom - top) * Level(risk, threshold);

        dl.AddRectFilled(p, max, Theme.U32(Theme.Panel, 0.95f), 6f);
        dl.AddRect(p, max, Theme.U32(color, 0.4f), 6f, ImDrawFlags.None, 1f);
        dl.PushClipRect(p + new Vector2(1, 1), max - new Vector2(1, 1), true);

        var warnAt = Y(threshold);
        for (var x = p.X + 4; x < max.X - 4; x += 7)
            dl.AddLine(new Vector2(x, warnAt), new Vector2(x + 3, warnAt), Theme.U32(Theme.Bad, 0.45f), 1f);

        // Every look sits where its age puts it, so the line moves with every frame and not with every look.
        var now = Environment.TickCount64;
        var head = max.X - 12f;
        var perMs = (head - p.X) / (EchoAI.TraceSeconds * 1000f);
        float X(long at) => head - (now - at) * perMs;
        for (var mark = now - now % 10000; now - mark < EchoAI.TraceSeconds * 1000; mark -= 10000)
            dl.AddLine(new Vector2(X(mark), top), new Vector2(X(mark), bottom), Theme.U32(Theme.TextFaint, 0.18f), 1f);

        var trace = echo.Trace;
        double eased = 0;
        for (var i = 0; i < trace.Count; i++)
        {
            // The trees answer in steps: a third of a second rounds them off.
            var risk = trace[i].Risk ?? 0;
            var was = eased;
            eased = i == 0 || trace[i - 1].Risk == null ? risk : eased + (risk - eased) * (1 - Math.Exp((trace[i - 1].At - trace[i].At) / 300.0));
            if (i == 0) continue;
            // The last look reaches up to now, until the next one comes.
            var (from, to) = (X(trace[i - 1].At), i == trace.Count - 1 ? head : X(trace[i].At));
            if (to < p.X) continue;
            dl.AddLine(new Vector2(from, bottom - (bottom - top) * trace[i - 1].Hp), new Vector2(to, bottom - (bottom - top) * trace[i].Hp), Theme.U32(Theme.Text, 0.28f), 1f);
            if (trace[i - 1].Risk == null || trace[i].Risk == null)
            {
                dl.AddLine(new Vector2(from, bottom), new Vector2(to, bottom), Theme.U32(Theme.TextFaint, 0.6f), 1f);
                continue;
            }
            var a = new Vector2(from, Y(was));
            var b = new Vector2(to, Y(eased));
            var worst = Math.Max(was, eased);
            var tone = worst >= threshold ? Theme.Bad : worst >= threshold / 2 ? Theme.Warn : Theme.Good;
            dl.AddQuadFilled(a, b, new Vector2(b.X, bottom), new Vector2(a.X, bottom), Theme.U32(tone, 0.16f));
            dl.AddLine(a, b, Theme.U32(tone, 0.95f), 1.8f);
        }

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
