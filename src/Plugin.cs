using AutoPalace.Dungeons;
using System;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using AutoPalace.Engine;
using AutoPalace.Models;
using AutoPalace.Services;
using AutoPalace.UI;
using AutoPalace.Windows;

namespace AutoPalace;

/// <summary>Main plugin class for AutoPalace.</summary>
public sealed class Plugin : IDalamudPlugin
{
    public string Name => Dungeon.Current.PluginName;

    private const string CommandName = "/autopalace";
    private const string ShortCommandName = "/apal";

    public static string RepoUrl => Dungeon.Current.RepoUrl;
    public const string PatreonUrl = "https://www.patreon.com/GitHixy";
    public const string DiscordUrl = "https://discord.gg/9kjUjWDBkJ";
    public const string WebsiteUrl = "https://githixypluginffxiv.vercel.app";

    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static IPluginLog DalamudLog { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] public static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] public static IToastGui ToastGui { get; private set; } = null!;

    /// <summary>Plugin-wide logger: writes to Dalamud's log and keeps a copy for the Diagnostics page.</summary>
    public static DiagnosticsLog Log { get; } = new(() => DalamudLog);

    public ConfigurationService ConfigService { get; }
    public Services.UpdateCheck Updates { get; private set; } = null!;
    public Runner Runner { get; }
    public MainWindow MainWindow { get; }
    public StatusOverlay Overlay { get; }
    public ChangelogWindow ChangelogWindow { get; }
    public LeaderboardWindow LeaderboardWindow { get; }
    public SetupWindow SetupWindow { get; }

    public Configuration Configuration => ConfigService.Configuration;

    public int FrameErrors { get; private set; }
    private int loggedFrameErrors;

    public Plugin()
    {
        try
        {
            Log.Info("AutoPalace plugin initializing...");

            ConfigService = new ConfigurationService();
            Runner = new Runner(this);
            MainWindow = new MainWindow(this);
            Overlay = new StatusOverlay(this);
            ChangelogWindow = new ChangelogWindow(this);
            LeaderboardWindow = new LeaderboardWindow(this);
            SetupWindow = new SetupWindow(this);
            Updates = new Services.UpdateCheck();

            CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
            {
                HelpMessage = "Open AutoPalace\n"
                              + "→ /autopalace start | stop - Start or stop\n"
                              + "→ /autopalace finish - Stop once the current set is over\n"
                              + "→ /autopalace status - Print what it's doing",
            });
            CommandManager.AddHandler(ShortCommandName, new CommandInfo(OnCommand) { ShowInHelp = false });

            Framework.Update += OnFrameworkUpdate;
            PluginInterface.UiBuilder.Draw += Draw;
            PluginInterface.UiBuilder.OpenConfigUi += OpenMainUi;
            PluginInterface.UiBuilder.OpenMainUi += OpenMainUi;

            ShowChangelogIfUpdated();
            Log.Info("AutoPalace plugin initialized successfully!");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize AutoPalace plugin");
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            PluginInterface.UiBuilder.Draw -= Draw;
            PluginInterface.UiBuilder.OpenConfigUi -= OpenMainUi;
            PluginInterface.UiBuilder.OpenMainUi -= OpenMainUi;
            Framework.Update -= OnFrameworkUpdate;

            Runner?.Dispose();
            MainWindow?.Dispose();
            ChangelogWindow?.Dispose();
            LeaderboardWindow?.Dispose();
            SetupWindow?.Dispose();
            Updates?.Dispose();
            ConfigService?.Dispose();

            CommandManager.RemoveHandler(CommandName);
            CommandManager.RemoveHandler(ShortCommandName);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error disposing AutoPalace plugin");
        }
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "start":
            case "on":
                MainWindow.RequestStart();
                break;
            case "stop":
            case "off":
                Runner.Stop("you asked");
                break;
            case "finish":
                Runner.StopAfterSet();
                break;
            case "status":
                ChatGui.Print($"{(Runner.Running ? "Running" : "Stopped")} · {Runner.Phase} · {Runner.Step}", Dungeon.Current.PluginName);
                break;
            default:
                MainWindow.IsOpen = !MainWindow.IsOpen;
                break;
        }
    }

    private void OpenMainUi() => MainWindow.IsOpen = true;

    private void ShowChangelogIfUpdated()
    {
        var current = Changelog.CurrentVersion;
        if (ConfigService.IsNewConfiguration)
        {
            Configuration.LastSeenVersion = current;
            ConfigService.Save();
            MainWindow.IsOpen = true;
            return;
        }

        if (Configuration.LastSeenVersion != current)
            ChangelogWindow.ShowSince(Configuration.LastSeenVersion);
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            Runner.WatchDependencies();
            Runner.ResumeIfReloaded();
            Runner.Update();
            Runner.TickClosing();
            if (Runner.DependenciesNeedAttention)
            {
                Runner.DependenciesNeedAttention = false;
                MainWindow.ShowDependencies();
            }
        }
        catch (Exception ex)
        {
            FrameErrors++;
            if (loggedFrameErrors++ < 10)
                Log.Error(ex, "Error during AutoPalace update");
        }
    }

    private void Draw()
    {
        try
        {
            Overlay.Draw();
            MainWindow.Draw();
            ChangelogWindow.Draw();
            LeaderboardWindow.Draw();
            SetupWindow.Draw();
        }
        catch (Exception ex)
        {
            FrameErrors++;
            if (loggedFrameErrors++ < 10)
                Log.Error(ex, "Error during AutoPalace frame");
        }
    }
}
