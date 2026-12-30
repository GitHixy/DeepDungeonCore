using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Plugin.Services;

namespace AutoPalace.Services;

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

public readonly record struct LogEntry(DateTime Time, LogLevel Level, string Message, string? Exception)
{
    public string Format()
    {
        var line = $"{Time:HH:mm:ss.fff} [{Level.ToString().ToUpperInvariant()[..3]}] {Message}";
        return Exception is null ? line : $"{line}\n    {Exception}";
    }
}

/// <summary>
/// Forwards every message to Dalamud's log and keeps the most recent ones in memory, so the
/// Diagnostics page can show them - including Debug lines Dalamud hides by default - and
/// users can copy them straight into a bug report.
/// </summary>
public sealed class DiagnosticsLog
{
    public const int Capacity = 1000;

    private static readonly Regex Placeholder = new(@"\{@?([A-Za-z0-9_]+)(:[^}]*)?\}", RegexOptions.Compiled);

    private readonly Func<IPluginLog> dalamudLog;
    private readonly Queue<LogEntry> entries = new(Capacity);
    private readonly object gate = new();

    /// <summary>Bumped on every write or clear, so the UI can tell when its cached view is stale.</summary>
    public int Revision { get; private set; }

    public DiagnosticsLog(Func<IPluginLog> dalamudLog)
    {
        this.dalamudLog = dalamudLog;
    }

    public void Debug(string template, params object?[] args) => Write(LogLevel.Debug, null, template, args);
    public void Debug(Exception ex, string template, params object?[] args) => Write(LogLevel.Debug, ex, template, args);
    public void Info(string template, params object?[] args) => Write(LogLevel.Info, null, template, args);
    public void Info(Exception ex, string template, params object?[] args) => Write(LogLevel.Info, ex, template, args);
    public void Warning(string template, params object?[] args) => Write(LogLevel.Warning, null, template, args);
    public void Warning(Exception ex, string template, params object?[] args) => Write(LogLevel.Warning, ex, template, args);
    public void Error(string template, params object?[] args) => Write(LogLevel.Error, null, template, args);
    public void Error(Exception ex, string template, params object?[] args) => Write(LogLevel.Error, ex, template, args);

    /// <summary>Lines kept from before the last knock-out: enough for its whole fight.</summary>
    public const int DeathLines = 300;

    private List<LogEntry> death = [];

    /// <summary>Keeps the last lines: a death is often reported hours later, when they're long gone from here.</summary>
    public void KeepDeath()
    {
        var all = Snapshot();
        death = all.GetRange(Math.Max(0, all.Count - DeathLines), Math.Min(DeathLines, all.Count));
    }

    /// <summary>The log for a report: the last death's lines first, when they've already dropped out of it.</summary>
    public List<LogEntry> ForReport()
    {
        var now = Snapshot();
        if (death.Count == 0 || now.Count == 0 || death[^1].Time >= now[0].Time) return now;
        return [.. death, new LogEntry(death[^1].Time, LogLevel.Info, "----- the last death ends here, the current log follows -----", null), .. now];
    }

    public List<LogEntry> Snapshot()
    {
        lock (gate)
        {
            return [.. entries];
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            entries.Clear();
            Revision++;
        }
    }

    private void Write(LogLevel level, Exception? ex, string template, object?[] args)
    {
        // Null outside the game (the unit tests): the entry still goes to the list.
        var log = dalamudLog();
        if (log != null)
        switch (level)
        {
            case LogLevel.Debug: log.Debug(ex, template, args!); break;
            case LogLevel.Info: log.Info(ex, template, args!); break;
            case LogLevel.Warning: log.Warning(ex, template, args!); break;
            case LogLevel.Error: log.Error(ex, template, args!); break;
        }

        var entry = new LogEntry(DateTime.Now, level, Render(template, args), ex is null ? null : Describe(ex));
        Mirror(entry);
        lock (gate)
        {
            if (entries.Count >= Capacity)
                entries.Dequeue();
            entries.Enqueue(entry);
            Revision++;
        }
    }

    private string? mirrorPath;
    private string? debugPath;
    private readonly object mirrorGate = new();

    /// <summary>
    /// Info and up, also in AutoPalace's own autopalace.log: dalamud.log stops at 100 MB until the game
    /// restarts, and everything after would be invisible. Rolls at 20 MB.
    /// </summary>
    private void Mirror(LogEntry e)
    {
        try
        {
            lock (mirrorGate)
            {
                mirrorPath ??= System.IO.Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, $"{Dungeon.Current.PluginName.ToLowerInvariant()}.log");
                debugPath ??= System.IO.Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, $"{Dungeon.Current.PluginName.ToLowerInvariant()}-debug.log");
                var tag = e.Level switch { LogLevel.Debug => "DBG", LogLevel.Warning => "WRN", LogLevel.Error => "ERR", _ => "INF" };
                var line = $"{e.Time:yyyy-MM-dd HH:mm:ss.fff zzz} [{tag}] [{Dungeon.Current.PluginName}] {e.Message}{(e.Exception is null ? string.Empty : " | " + e.Exception)}\n";
                // Everything, debug included, in its own file: dalamud.log fills its 100 MB in a few hours with other
                // plugins' lines (17 MB in 40 minutes), and a night's walks and halts would be gone.
                Append(debugPath, line, 30);
                if (e.Level != LogLevel.Debug) Append(mirrorPath, line, 20);
            }
        }
        catch
        {
            // Never let the log break the bot.
        }
    }

    private static void Append(string path, string line, int megabytes)
    {
        var info = new System.IO.FileInfo(path);
        try
        {
            if (info.Exists && info.Length > megabytes * 1024L * 1024L)
                System.IO.File.Move(path, path + ".old", overwrite: true);
        }
        catch (System.IO.IOException)
        {
            // Open in another program: it goes on growing until it can be moved, rather than losing lines.
        }
        System.IO.File.AppendAllText(path, line);
    }

    /// <summary>Fills Serilog-style {Named} placeholders positionally, the way Serilog does.</summary>
    private static string Render(string template, object?[] args)
    {
        if (args.Length == 0)
            return template;

        var index = 0;
        return Placeholder.Replace(template, m =>
        {
            if (index >= args.Length)
                return m.Value;

            var arg = args[index++];
            var format = m.Groups[2].Success ? m.Groups[2].Value[1..] : null;
            return arg is IFormattable f && format is not null
                ? f.ToString(format, CultureInfo.InvariantCulture)
                : Convert.ToString(arg, CultureInfo.InvariantCulture) ?? "null";
        });
    }

    private static string Describe(Exception ex)
    {
        var sb = new StringBuilder();
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (sb.Length > 0) sb.Append("\n    --> ");
            sb.Append(e.GetType().Name).Append(": ").Append(e.Message);

            // A few frames are enough to locate the fault without flooding the report.
            var frames = e.StackTrace?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];
            for (var i = 0; i < Math.Min(frames.Length, 3); i++)
                sb.Append("\n      ").Append(frames[i].Trim());
        }
        return sb.ToString();
    }
}
