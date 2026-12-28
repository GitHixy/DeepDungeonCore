using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Ipc;

public enum DependencyState
{
    /// <summary>Not installed, or installed but disabled.</summary>
    Missing,

    /// <summary>Loaded, but not answering AutoPalace yet (still starting, or an incompatible version).</summary>
    NotResponding,

    Ready,
}

/// <summary>One plugin AutoPalace works with, and whether it's there.</summary>
public sealed class Dependency(string name, string[] internalNames, bool required, string why, string? repoUrl, Func<bool>? responds = null, string? install = null)
{
    public string Name { get; } = name;
    public string[] InternalNames { get; } = internalNames;

    /// <summary>The one to look for in the installer, when several will do.</summary>
    public string Install { get; } = install ?? internalNames[0];

    public bool Required { get; } = required;
    public string Why { get; } = why;

    /// <summary>Custom repository it's published in, when it isn't on the official one.</summary>
    public string? RepoUrl { get; } = repoUrl;

    public DependencyState State { get; internal set; }
    public string? LoadedAs { get; internal set; }
    public string? Version { get; internal set; }

    internal Func<bool>? Responds { get; } = responds;

    public bool Loaded => State != DependencyState.Missing;

    /// <summary>Of the plugins that will do, the first in our order that is loaded: with both on, Mapping the Realm leaves the walking to vnavmesh.</summary>
    public static string? FirstOf(string[] wanted, IEnumerable<string> loaded)
    {
        var on = loaded.ToList();
        return wanted.Select(w => on.FirstOrDefault(l => string.Equals(l, w, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(l => l != null);
    }

    public bool Ok => State == DependencyState.Ready;
}

/// <summary>How much a loaded plugin gets in the way.</summary>
public enum ConflictLevel
{
    /// <summary>Fights AutoPalace for the character: Start is refused while it's on (or, with a check, running).</summary>
    Block,

    /// <summary>Can fight it depending on its settings: said once, the run still starts.</summary>
    Warn,

    /// <summary>Usually fine: only listed in the setup guide.</summary>
    Info,
}

/// <summary>A plugin that does some of AutoPalace's job too and could fight it.</summary>
/// <param name="AllTogether">In the way only when all of the names are loaded.</param>
/// <param name="Advice">What to do about it, in a few words; without one, by its level.</param>
/// <param name="Busy">For a blocking plugin that is harmless while idle: true while it's actually doing something.</param>
public sealed record Conflict(string Name, string[] InternalNames, string Why, ConflictLevel Level, bool AllTogether = false, Func<bool>? Busy = null, string? Advice = null)
{
    public bool Loaded { get; internal set; }

    /// <summary>Loaded, and in the way enough to refuse Start.</summary>
    public bool Blocking => Loaded && Level == ConflictLevel.Block && (Busy == null || Busy());
}

/// <summary>Checks which plugins AutoPalace drives are installed, loaded and answering, and which would get in its way.</summary>
public sealed class Dependencies : IDisposable
{
    private const string VeynRepo = "https://puni.sh/api/repository/veyn";
    private const string RealmRepo = "https://love.puni.sh/ment.json";

    /// <summary>Has Mapping the Realm answer the calls made to vnavmesh, which is how we talk to it.</summary>
    private const string RealmAnswers = "/mtr vnavipc on";

    public IReadOnlyList<Dependency> All { get; }

    public IReadOnlyList<Conflict> Conflicts { get; } =
    [
        new("RotationSolver Reborn", ["RotationSolver"], $"Casts its own rotation on top of VBM's: two rotations press buttons at once, and it targets and moves on its own. Disable it while {Dungeon.Current.PluginName} runs.", ConflictLevel.Block),
        new("AutoDuty", ["AutoDuty"], "Fine while idle. While it's running a duty it drives VBM and walks the character too, so the two fight over every step: stop it before starting.", ConflictLevel.Block, Busy: AutoDutyBusy),
        new("BossModReborn", ["BossModReborn"], "Not supported any more: its December 13 update removed its rotations, so nothing attacks, and it takes over VBM's IPC. Disable or uninstall it and use VBM (BossMod, veyn's repository).", ConflictLevel.Block),
        new("Wrath Combo", ["WrathCombo"], $"Its combos are fine. Its Auto-Rotation presses buttons on top of VBM's: turn Auto-Rotation off while {Dungeon.Current.PluginName} runs.", ConflictLevel.Block, Busy: WrathRotationOn),
        new("vnavmesh", ["MappingTheRealm", "vnavmesh"], "Mapping the Realm took its place, and leaves the walking to it while both are on. Turn vnavmesh off: Mapping the Realm answers the other plugins that ask for it.", ConflictLevel.Warn, AllTogether: true, Advice: "turn it off"),
        new("Pandora's Box", ["PandorasBox"], "Usually fine. If coffers or doors start acting strange, turn off its auto-open coffer and auto-interact features.", ConflictLevel.Info),
        new("YesAlready", ["YesAlready"], $"Usually fine: it may answer {Dungeon.Current.EntryNpcName}'s prompts first, which {Dungeon.Current.PluginName} copes with.", ConflictLevel.Info),
    ];

    /// <summary>AutoDuty answers whether it's stopped; when it can't be asked, it's taken as idle.</summary>
    private static bool AutoDutyBusy()
    {
        try
        {
            return !Plugin.PluginInterface.GetIpcSubscriber<bool>("AutoDuty.IsStopped").InvokeFunc();
        }
        catch
        {
            return false;
        }
    }

    private static bool WrathRotationOn()
    {
        try
        {
            return Plugin.PluginInterface.GetIpcSubscriber<bool>("WrathCombo.GetAutoRotationState").InvokeFunc();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Plugins that press buttons, hold the character still, walk it or open coffers. A floor report names the ones loaded, and
    /// no other: the deaths next to them tell which should be off.
    /// </summary>
    private static readonly string[] Watched =
    [
        "RotationSolver", "WrathCombo", "XIVSlothCombo", "BossModReborn", "AEAssist", "AEAssistV3", "ReAction", "ReActionEx", "Redirect", "MOAction",
        "Orbwalker", "NoClippy", "AutoDuty", "Automaton", "SomethingNeedDoing", "Questionable", "PandorasBox", "TextAdvance", "YesAlready",
        "visland", "Henchman", "AutoRetainer", "NecroLens", "PalacePal", "vnavmesh", "MappingTheRealm",
    ];

    /// <summary>The <see cref="Watched"/> plugins loaded at the last check.</summary>
    public IReadOnlyList<string> WatchedLoaded { get; private set; } = [];

    private DateTime lastCheck = DateTime.MinValue;

    /// <summary>Bumped when anything changes, so the UI and chat only react to changes.</summary>
    public int Revision { get; private set; }

    private readonly Vbm vbm;
    private readonly Navmesh navmesh;
    private readonly ObstacleMaps maps;

    public void Dispose() => maps.Dispose();

    public Dependencies(Vbm vbm, Navmesh navmesh, Knightshopper knightshopper)
    {
        this.vbm = vbm;
        this.navmesh = navmesh;
        maps = new ObstacleMaps(() => navmesh.Available);
        All =
        [
            new("BossMod (VBM)", ["BossMod"], true, "Fights, dodges, explores each floor and opens coffers. VBM from veyn's repository (BossModReborn isn't supported).", VeynRepo, () => vbm.Available && vbm.Backend == BossModBackend.Vbm),
            new("Mapping the Realm", ["vnavmesh", "MappingTheRealm"], true, $"Walks to {Dungeon.Current.EntryNpcName} and the vendor in {Dungeon.Current.EntryPlace}, and every route {Dungeon.Current.PluginName} plans on the floors. Version 2.0 or later. If you still have vnavmesh, that works too.", RealmRepo, () => navmesh.Available, install: "MappingTheRealm"),
            new("Palantir", ["Palantir", "PalacePal"], true, "Known trap locations: VBM, the walks round and the stuck helpers all steer around them. Without it only revealed traps are avoided, and that has cost runs.", null),
            new("Knightshopper", ["Knightshopper"], false, "Spends tomestones between runs, before they reach the cap (Settings, Tomestones).", "https://puni.sh/api/repository/knightmore", () => knightshopper.Available),
        ];
    }

    public bool RequiredOk => All.Where(d => d.Required).All(d => d.Ok);

    public IEnumerable<Dependency> Missing => All.Where(d => d.Required && !d.Ok);

    public IEnumerable<Conflict> ActiveConflicts => Conflicts.Where(c => c.Loaded);

    public IEnumerable<Conflict> BlockingConflicts => Conflicts.Where(c => c.Blocking);

    /// <summary>Nothing missing and nothing in the way: Start can go.</summary>
    public bool ReadyToStart => RequiredOk && !BlockingConflicts.Any();

    /// <summary>One line naming what's missing, for chat and errors.</summary>
    public string MissingSummary => string.Join(", ", Missing.Select(d => d.State != DependencyState.NotResponding ? d.Name
        : RealmSilent(d) ? $"{d.Name} ({RealmHelp})"
        : VbmRobbed(d) ? $"{d.Name} ({VbmHelp})"
        : $"{d.Name} (loaded but not answering: disable and re-enable it in /xlplugins)"));

    /// <summary>Mapping the Realm is on and doesn't answer in vnavmesh's place: an old version, or vnavmesh was turned off with the game already running.</summary>
    public static bool RealmSilent(Dependency d) => d.State == DependencyState.NotResponding && d.LoadedAs == "MappingTheRealm";

    /// <summary>VBM is on, but another BossMod took part of its functions away.</summary>
    public bool VbmRobbed(Dependency d) => d.State == DependencyState.NotResponding && d.LoadedAs == "BossMod" && vbm.LostFunctions;

    public const string VbmHelp = "BossModReborn took some of its functions away when it was turned off: uninstall BossModReborn, then turn BossMod off and on again in /xlplugins";

    public static string RealmHelp => $"it isn't answering yet: type {RealmAnswers}, and update it if it's older than 2.0";

    /// <summary>The same as typing the command, from the button beside it.</summary>
    public static void WakeRealm() => Plugin.CommandManager.ProcessCommand(RealmAnswers);

    public void Refresh(bool force = false)
    {
        if (!force && DateTime.UtcNow - lastCheck < TimeSpan.FromSeconds(3)) return;
        lastCheck = DateTime.UtcNow;
        try
        {
            var plugins = Plugin.PluginInterface.InstalledPlugins.Where(p => p.IsLoaded).ToList();
            var before = Signature();
            WatchedLoaded = Watched.Where(w => plugins.Any(p => string.Equals(p.InternalName, w, StringComparison.OrdinalIgnoreCase))).ToList();

            foreach (var d in All)
            {
                var name = Dependency.FirstOf(d.InternalNames, plugins.Select(p => p.InternalName));
                var hit = plugins.FirstOrDefault(p => p.InternalName == name);
                if (hit != null && d.InternalNames.Length > 1 && hit.InternalName != d.LoadedAs)
                    Plugin.Log.Info("{Name}: {Loaded} {Version}", d.Name, hit.InternalName, hit.Version);
                d.LoadedAs = hit?.InternalName;
                if (hit?.InternalName is "vnavmesh" or "MappingTheRealm") navmesh.Name = hit.InternalName == "vnavmesh" ? "vnavmesh" : "Mapping the Realm";
                d.Version = hit?.Version?.ToString();
                if (hit == null)
                    d.State = DependencyState.Missing;
                else
                    d.State = d.Responds == null || d.Responds() ? DependencyState.Ready : DependencyState.NotResponding;
            }

            foreach (var c in Conflicts)
                c.Loaded = c.AllTogether
                    ? c.InternalNames.All(n => plugins.Any(p => string.Equals(p.InternalName, n, StringComparison.OrdinalIgnoreCase)))
                    : plugins.Any(p => c.InternalNames.Contains(p.InternalName, StringComparer.OrdinalIgnoreCase));

            maps.Refresh();
            maps.MendOldMaps();
            if (Signature() != before)
                Revision++;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't list installed plugins");
        }
    }

    private string Signature()
        => string.Join(";", All.Select(d => $"{d.Name}={d.State}")) + "|" + string.Join(";", Conflicts.Where(c => c.Loaded).Select(c => $"{c.Name}{(c.Blocking ? "!" : "")}"));

    /// <summary>Opens Dalamud's plugin installer, searching for the plugin.</summary>
    public static void OpenInstaller(string search)
    {
        try
        {
            Plugin.PluginInterface.OpenPluginInstallerTo(Dalamud.Interface.PluginInstallerOpenKind.AllPlugins, search);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't open the plugin installer");
        }
    }
}
