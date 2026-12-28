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

    private static string CommandName => "/" + Dungeon.Current.PluginName.ToLowerInvariant();
    private static string ShortCommandName => Dungeon.Current.ShortCommand;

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
    [PluginService] public static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] public static IKeyState KeyState { get; private set; } = null!;
    [PluginService] public static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] public static IToastGui ToastGui { get; private set; } = null!;

    /// <summary>Plugin-wide logger: writes to Dalamud's log and keeps a copy for the Diagnostics page.</summary>
    public static DiagnosticsLog Log { get; } = new(() => DalamudLog);

    public ConfigurationService ConfigService { get; }
    public Services.UpdateCheck Updates { get; private set; } = null!;
    public Runner Runner { get; }
    public Cinema.Cinema Cinema { get; }
    public MainWindow MainWindow { get; }
    public StatusOverlay Overlay { get; }
    public ChangelogWindow ChangelogWindow { get; }
    public NoticeCard NoticeCard { get; }
    public LeaderboardWindow LeaderboardWindow { get; }
    public SetupWindow SetupWindow { get; }
    public BugReportWindow BugReportWindow { get; }
    public BugAnswersWindow BugAnswersWindow { get; }
    public Learning.BugAnswers BugAnswers { get; }

    public Configuration Configuration => ConfigService.Configuration;

    public int FrameErrors { get; private set; }
    private int loggedFrameErrors;

    public Plugin()
    {
        try
        {
            Log.Info($"{Dungeon.Current.PluginName} plugin initializing...");

            ConfigService = new ConfigurationService();
            Runner = new Runner(this);
            Cinema = new Cinema.Cinema(this);
            MainWindow = new MainWindow(this);
            Overlay = new StatusOverlay(this);
            ChangelogWindow = new ChangelogWindow(this);
            NoticeCard = new NoticeCard(this);
            LeaderboardWindow = new LeaderboardWindow(this);
            SetupWindow = new SetupWindow(this);
            BugReportWindow = new BugReportWindow(this);
            BugAnswersWindow = new BugAnswersWindow(this);
            BugAnswers = new Learning.BugAnswers(Configuration.InstallId, () => Configuration.LastBugReport, () => Configuration.ShareAnonymousStats);
            Updates = new Services.UpdateCheck();

            CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
            {
                HelpMessage = $"Open {Dungeon.Current.PluginName}\n"
                              + $"→ {CommandName} start | stop - Start or stop\n"
                              + $"→ {CommandName} finish - Stop once the current set is over\n"
                              + $"→ {CommandName} status - Print what it's doing",
            });
            CommandManager.AddHandler(ShortCommandName, new CommandInfo(OnCommand) { ShowInHelp = false });

            Framework.Update += OnFrameworkUpdate;
            PluginInterface.UiBuilder.Draw += Draw;
            PluginInterface.UiBuilder.OpenConfigUi += OpenMainUi;
            PluginInterface.UiBuilder.OpenMainUi += OpenMainUi;

            ShowChangelogIfUpdated();
            Log.Info($"{Dungeon.Current.PluginName} plugin initialized successfully!");
        }
        catch (Exception ex)
        {
            Log.Error(ex, $"Failed to initialize {Dungeon.Current.PluginName} plugin");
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

            Cinema?.Dispose();
            Runner?.Dispose();
            MainWindow?.Dispose();
            ChangelogWindow?.Dispose();
            NoticeCard?.Dispose();
            LeaderboardWindow?.Dispose();
            SetupWindow?.Dispose();
            BugReportWindow?.Dispose();
            BugAnswersWindow?.Dispose();
            BugAnswers?.Dispose();
            Updates?.Dispose();
            ConfigService?.Dispose();

            CommandManager.RemoveHandler(CommandName);
            CommandManager.RemoveHandler(ShortCommandName);
        }
        catch (Exception ex)
        {
            Log.Error(ex, $"Error disposing {Dungeon.Current.PluginName} plugin");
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

        if (Configuration.LastSeenVersion == current) return;
        var news = Changelog.Since(Configuration.LastSeenVersion);
        switch (Configuration.AfterUpdate)
        {
            case UpdateNotice.Card: NoticeCard.Updated(news); break;
            case UpdateNotice.Window when news.Count > 0: ChangelogWindow.ShowReleases(news); break;
            default: ChangelogWindow.MarkSeen(); break;
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            Runner.WatchDependencies();
            Runner.ResumeIfReloaded();
            Runner.Update();
            Runner.TickClosing();
            Runner.TickTrip();
            Cinema.Update();
            if (Runner.DependenciesNeedAttention)
            {
                Runner.DependenciesNeedAttention = false;
                NoticeCard.MissingPlugin();
            }
        }
        catch (Exception ex)
        {
            FrameErrors++;
            if (loggedFrameErrors++ < 10)
                Log.Error(ex, $"Error during {Dungeon.Current.PluginName} update");
        }
    }

    private void Draw()
    {
        try
        {
            if (Cinema.On)
            {
                Cinema.Draw();
                return;
            }
            Overlay.Draw();
            MainWindow.Draw();
            ChangelogWindow.Draw();
            NoticeCard.Draw();
            LeaderboardWindow.Draw();
            SetupWindow.Draw();
            BugReportWindow.Draw();
            BugAnswersWindow.Draw();
        }
        catch (Exception ex)
        {
            FrameErrors++;
            if (loggedFrameErrors++ < 10)
                Log.Error(ex, $"Error during {Dungeon.Current.PluginName} frame");
        }
    }
}
