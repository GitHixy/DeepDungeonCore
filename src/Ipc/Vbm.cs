using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Dalamud.Plugin.Ipc;

namespace AutoPalace.Ipc;

/// <summary>Which BossMod answers the shared <c>BossMod.*</c> IPC.</summary>
public enum BossModBackend
{
    None,

    /// <summary>BossMod (VBM), from veyn's repository. BossModReborn isn't supported: its 2026-12-13 update removed
    /// its rotations, so nothing attacks (a player's report); it's a blocking conflict now.</summary>
    Vbm,
}

/// <summary>
/// BossMod (VBM): the AI that moves and dodges, the rotations for every job,
/// and the Deep Dungeon module that explores floors, opens coffers and avoids traps.
/// AutoPalace configures it through IPC and lets it fight.
/// </summary>
public sealed class Vbm
{
    /// <summary>Rotation modules added to every job's preset on top of the defaults.</summary>
    private static readonly string[] ExtraModules =
    [
        "BossMod.Autorotation.xan.DeepDungeonAI",
    ];

    /// <summary>
    /// Track settings forced on in the Palace. Dashes to the target fly over traps (a Dragonfire Dive onto a
    /// monster behind a trap sets it off), so the rotations keep the dives that
    /// don't move us and never dash in. Walking there goes through VBM's trap-aware pathing.
    /// </summary>
    private static readonly (string Module, string Track, string Option)[] Overrides =
    [
        ("BossMod.Autorotation.xan.DRG", "Dive", "NoMove"),   // no Dragonfire Dive / Stardiver leaps
        ("BossMod.Autorotation.xan.PLD", "Intervene", "Delay"),
        ("BossMod.Autorotation.xan.RDM", "Dash", "Disabled"), // Corps-a-corps
        // Halfway through a combo it otherwise does nothing at all until the target is back in reach.
        ("BossMod.Autorotation.xan.RDM", "Combo", "Break"),
        // The melee role AI dashes to the target (Winged Glide, Thunderclap, Shukuchi, Gyoten, Hell's
        // Ingress, Slither), and a dash can land in the middle of a pack.
        ("BossMod.Autorotation.xan.MeleeAI", "Dash", "Disabled"),
    ];

    /// <summary>
    /// Where potions only come from the vendor. VBM drinks one whenever a job other than a tank is under 60% HP, however few
    /// are left: about 14 in ten floors, gone before the deep ones. There the runner alone decides.
    /// </summary>
    private static readonly (string Module, string Track, string Option)[] ScarcePotionOverrides =
    [
        ("BossMod.Autorotation.xan.DeepDungeonAI", "Potion", "Disabled"),
    ];

    private static readonly (string Module, string Track, string Option)[] KeepInterruptOverrides =
    [
        ("BossMod.Autorotation.xan.TankAI", "Interject2", "HintOnly"),
    ];

    private readonly ICallGateSubscriber<IReadOnlyList<string>, bool, List<string>> configuration;
    private readonly ICallGateSubscriber<bool> aiIsEnabled;
    private readonly ICallGateSubscriber<string, string?> presetsGet;
    private readonly ICallGateSubscriber<string, bool, bool> presetsCreate;
    private readonly ICallGateSubscriber<string?> presetsGetActive;
    private readonly ICallGateSubscriber<System.Collections.Generic.List<string>>? presetsGetActiveList;
    private readonly ICallGateSubscriber<string, bool> presetsSetActive;
    private readonly ICallGateSubscriber<bool> presetsClearActive;
    private readonly ICallGateSubscriber<string, string, string, string, bool>? addTransientStrategy;
    private readonly ICallGateSubscriber<string, string, string, bool>? clearTransientStrategy;
    private readonly ICallGateSubscriber<uint, bool> hasModuleByDataId;

    /// <summary>What was set the last time, so the same command isn't sent every tick.</summary>
    private readonly Dictionary<string, string> applied = new();

    /// <summary>Fields this backend doesn't have, so they're only reported once.</summary>
    private readonly HashSet<string> unknownFields = new();

    private DateTime backendCheckedAt = DateTime.MinValue;
    private BossModBackend backend;

    public string? LastError { get; private set; }

    public Vbm()
    {
        var pi = Plugin.PluginInterface;
        configuration = pi.GetIpcSubscriber<IReadOnlyList<string>, bool, List<string>>("BossMod.Configuration");
        aiIsEnabled = pi.GetIpcSubscriber<bool>("BossMod.AI.IsEnabled");
        presetsGet = pi.GetIpcSubscriber<string, string?>("BossMod.Presets.Get");
        presetsCreate = pi.GetIpcSubscriber<string, bool, bool>("BossMod.Presets.Create");
        presetsGetActive = pi.GetIpcSubscriber<string?>("BossMod.Presets.GetActive");
        presetsGetActiveList = pi.GetIpcSubscriber<System.Collections.Generic.List<string>>("BossMod.Presets.GetActiveList");
        presetsSetActive = pi.GetIpcSubscriber<string, bool>("BossMod.Presets.SetActive");
        presetsClearActive = pi.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
        addTransientStrategy = pi.GetIpcSubscriber<string, string, string, string, bool>("BossMod.Presets.AddTransientStrategy");
        clearTransientStrategy = pi.GetIpcSubscriber<string, string, string, bool>("BossMod.Presets.ClearTransientStrategy");
        hasModuleByDataId = pi.GetIpcSubscriber<uint, bool>("BossMod.HasModuleByDataId");
    }

    /// <summary>
    /// VBM when it's loaded and BossModReborn isn't (BossModReborn takes over the shared IPC and has no rotations now).
    /// </summary>
    public BossModBackend Backend
    {
        get
        {
            if (DateTime.UtcNow - backendCheckedAt < TimeSpan.FromSeconds(3)) return backend;
            backendCheckedAt = DateTime.UtcNow;
            var before = backend;
            try
            {
                var loaded = Plugin.PluginInterface.InstalledPlugins.Where(p => p.IsLoaded).Select(p => p.InternalName).ToList();
                backend = !loaded.Contains("BossModReborn", StringComparer.OrdinalIgnoreCase)
                          && loaded.Contains("BossMod", StringComparer.OrdinalIgnoreCase)
                    ? BossModBackend.Vbm
                    : BossModBackend.None;
            }
            catch
            {
                backend = BossModBackend.None;
            }
            if (backend != before)
            {
                Plugin.Log.Info("BossMod backend: {Backend}", backend);
                InvalidateCache();
            }
            return backend;
        }
    }

    public string BackendName => Backend switch
    {
        BossModBackend.Vbm => "VBM",
        _ => "BossMod",
    };

    /// <summary>Both register Presets.GetActive, so it tells whether the IPC answers at all.</summary>
    public bool Available => Try(() => { presetsGetActive.InvokeFunc(); return true; }, false, quiet: true);

    public bool AiEnabled => Try(() => aiIsEnabled.InvokeFunc(), false);

    /// <summary>
    /// VBM answers in part: BossModReborn before its December 26 update used the same names, and took them with it when
    /// it was turned off. VBM puts them back when it starts again.
    /// </summary>
    public bool LostFunctions => !Available && Try(() => { aiIsEnabled.InvokeFunc(); return true; }, false, quiet: true);

    public string? ActivePreset => Try(() => presetsGetActive.InvokeFunc(), null, quiet: true);

    /// <summary>
    /// VBM adds its built-in "VBM Multibox" preset next to ours whenever its AI is on, and that preset's AutoTarget
    /// retargets "Always" to the best (closest) enemy: with two monsters the target jumped between them however we
    /// held it. A transient override puts it on "only if there's no target" (until VBM restarts); ours decides.
    /// </summary>
    public void TameMultibox()
    {
        if (multiboxTamed) return;
        multiboxTamed = Try(() => addTransientStrategy?.InvokeFunc("VBM Multibox", "BossMod.Autorotation.MiscAI.AutoTarget", "Retarget", "NoTarget") ?? false, false);
        Plugin.Log.Info("VBM Multibox's AutoTarget set to retarget only with no target: {Ok}", multiboxTamed);
    }

    private bool multiboxTamed;

    /// <summary>Gives VBM Multibox its own retargeting back when we stop (the player's VBM as it was).</summary>
    public void UntameMultibox()
    {
        if (!multiboxTamed) return;
        multiboxTamed = false;
        Try(() => clearTransientStrategy?.InvokeFunc("VBM Multibox", "BossMod.Autorotation.MiscAI.AutoTarget", "Retarget") ?? false, false);
    }

    /// <summary>A strategy held on a preset's module until cleared (not saved in the player's presets).</summary>
    public bool SetTransient(string preset, string module, string track, string value)
        => Try(() => addTransientStrategy?.InvokeFunc(preset, module, track, value) ?? false, false);

    public void ClearTransient(string preset, string module, string track)
    {
        Try(() => clearTransientStrategy?.InvokeFunc(preset, module, track) ?? false, false);
    }

    private string? spreadModule;

    /// <summary>On a boss floor nobody sleeps: the job's skills go where they hit the most. Null gives them back to our target.</summary>
    public void SpreadSkills(string preset, string? job)
    {
        var module = job == null ? null : TargetingTrack.Module(job);
        if (module == spreadModule) return;
        if (spreadModule != null) ClearTransient(preset, spreadModule, "Targeting");
        spreadModule = module;
        if (module != null)
            Plugin.Log.Debug("VBM picks where {Job}'s skills hit the most: {Ok}", job, SetTransient(preset, module, "Targeting", "Auto"));
    }

    private string? stillPreset;

    /// <summary>
    /// Pauses the walking of our preset and its Focus copy. "Disable movement" (ForbidMovement) only stops VBM's own Multibox:
    /// our preset has a NormalMovement module too, and that one goes on walking.
    /// </summary>
    public void HoldStill(string preset)
    {
        if (stillPreset != null) return;
        stillPreset = preset;
        var ok = false;
        foreach (var name in new[] { preset, FocusName(preset) })
            ok |= SetTransient(name, WalkingModule, "Destination", "None");
        // Refused or not, asked once a hold.
        Plugin.Log.Debug("VBM's walking paused: {Ok}", ok);
    }

    /// <summary>Our preset walks again.</summary>
    public void LetWalk()
    {
        if (stillPreset is not { } preset) return;
        stillPreset = null;
        foreach (var name in new[] { preset, FocusName(preset) })
            ClearTransient(name, WalkingModule, "Destination");
        Plugin.Log.Debug("VBM's walking back on");
    }

    /// <summary>VBM keeps in reach of the target as long as it can still get out of an area in time, or goes at once (its default).</summary>
    public bool LeaveLate(string preset, bool on)
    {
        var ok = true;
        foreach (var name in new[] { preset, FocusName(preset) })
            if (on) ok &= SetTransient(name, WalkingModule, "Range", "GreedAutomatic");
            else ClearTransient(name, WalkingModule, "Range");
        return ok;
    }

    /// <summary>The Warrior's Inner Release waits (true) or goes out (false), its gauge apart; null gives both back to VBM.</summary>
    public bool HoldWarriorBurst(string preset, bool? hold, bool spendGauge)
    {
        var ok = true;
        foreach (var name in new[] { preset, FocusName(preset) })
        {
            if (hold is { } wait)
            {
                ok &= SetTransient(name, WarriorModule, "IR", wait ? "Delay" : "Automatic");
                ok &= SetTransient(name, WarriorModule, "Burst", spendGauge ? "Spend" : "Conserve");
                continue;
            }
            ClearTransient(name, WarriorModule, "IR");
            ClearTransient(name, WarriorModule, "Burst");
        }
        return ok;
    }

    private uint burstJob;

    /// <summary>This job's burst waits (BurstTracks). 0: VBM's own choice again.</summary>
    public bool HoldBurst(string preset, uint job)
    {
        if (job == burstJob) return true;
        var ok = true;
        foreach (var name in new[] { preset, FocusName(preset) })
        {
            if (Engine.BurstTracks.Module(burstJob) is { } old)
                foreach (var (track, _) in Engine.BurstTracks.For(burstJob)) ClearTransient(name, old, track);
            if (Engine.BurstTracks.Module(job) is { } module)
                foreach (var (track, option) in Engine.BurstTracks.For(job)) ok &= SetTransient(name, module, track, option);
        }
        burstJob = job;
        return ok;
    }

    /// <summary>Primal Rend, the Warrior's leap at a target up to 20 y away, and the Primal Ruination it opens: VBM's option for them, or null for the preset's.</summary>
    public bool WarriorLeap(string preset, string? option)
    {
        var ok = true;
        foreach (var name in new[] { preset, FocusName(preset) })
            if (option != null) ok &= SetTransient(name, WarriorModule, "PR", option);
            else ClearTransient(name, WarriorModule, "PR");
        return ok;
    }

    /// <summary>A tank's Arm's Length left for us to press, or back to VBM.</summary>
    public bool KeepArmsLength(string preset, bool on)
    {
        var ok = true;
        foreach (var name in new[] { preset, FocusName(preset) })
            if (on) ok &= SetTransient(name, "BossMod.Autorotation.xan.TankAI", "Arms' Length", "Disabled");
            else ClearTransient(name, "BossMod.Autorotation.xan.TankAI", "Arms' Length");
        return ok;
    }

    /// <summary>The Warrior's Tomahawk whenever its target is out of melee reach, ahead of the gauge; or back to VBM.</summary>
    public bool ThrowOutOfReach(string preset, bool on)
    {
        var ok = true;
        foreach (var name in new[] { preset, FocusName(preset) })
            if (on) ok &= SetTransient(name, WarriorModule, "Tomahawk", "Ranged");
            else ClearTransient(name, WarriorModule, "Tomahawk");
        return ok;
    }

    private const string WarriorModule = "BossMod.Autorotation.VeynWAR";

    /// <summary>
    /// VBM can hold the character still until its cast is over (a setting of its own). For a walk that can't wait it's
    /// off, so that moving breaks the cast; then back to what the user had. Never saved to VBM's file.
    /// </summary>
    public void WalkOverCasts(bool on)
    {
        if (on == walkingOverCasts) return;
        walkingOverCasts = on;
        if (on)
        {
            var had = string.Join("", Try(() => configuration.InvokeFunc([CastTweaks, HoldForCast], false), null) ?? []);
            castHoldWasOn = had.Contains("true", StringComparison.OrdinalIgnoreCase);
            Plugin.Log.Debug("VBM holding still for casts: {Had}", had);
        }
        if (castHoldWasOn) Set(CastTweaks, HoldForCast, on ? "false" : "true", force: true, optional: true);
    }

    private bool walkingOverCasts, castHoldWasOn;
    private const string CastTweaks = "ActionTweaksConfig", HoldForCast = "PreventMovingWhileCasting";

    private const string WalkingModule = "BossMod.Autorotation.MiscAI.NormalMovement";

    private string? noPicksPreset;

    /// <summary>
    /// VBM picks no target by itself, in our preset and in its own Multibox next to it (the Focus copy never does).
    /// Clearing the target isn't enough: it takes the next one on the following frame.
    /// </summary>
    public void PickNoTargets(string preset)
    {
        if (noPicksPreset != null) return;
        noPicksPreset = preset;
        var ok = true;
        foreach (var name in new[] { preset, Multibox })
            ok &= SetTransient(name, TargetingModule, "General", "Passive");
        Plugin.Log.Debug("VBM's target picking paused: {Ok}", ok);
    }

    /// <summary>VBM picks targets again.</summary>
    public void PickTargets()
    {
        if (noPicksPreset is not { } preset) return;
        noPicksPreset = null;
        foreach (var name in new[] { preset, Multibox })
            ClearTransient(name, TargetingModule, "General");
        Plugin.Log.Debug("VBM's target picking back on");
    }

    private const string TargetingModule = "BossMod.Autorotation.MiscAI.AutoTarget";
    private const string Multibox = "VBM Multibox";

    /// <summary>Our preset, ignoring VBM's own Multibox that it always runs next to it with the AI on.</summary>
    public string? OurActivePreset
    {
        get
        {
            if (presetsGetActiveList == null) return ActivePreset;
            var list = Try(() => presetsGetActiveList.InvokeFunc(), null);
            if (list == null) return ActivePreset;
            var ours = list.Where(n => n != "VBM Multibox").ToList();
            return ours.Count == 1 ? ours[0] : null;
        }
    }

    /// <summary>Every preset VBM runs now (it can run several: another plugin may add its own next to ours).</summary>
    public string ActivePresetList => Try(() => presetsGetActiveList == null ? "?" : string.Join(" + ", presetsGetActiveList.InvokeFunc()), "?");

    public bool HasBossModule(uint baseId) => Try(() => hasModuleByDataId.InvokeFunc(baseId), false);

    /// <summary>Runs "cfg &lt;type&gt; &lt;field&gt; &lt;value&gt;". Skipped when the value is already set.</summary>
    public bool Set(string type, string field, string value, bool force = false, bool optional = false, bool save = false)
    {
        var key = $"{type}.{field}";
        if (key == PullKey)
        {
            wantedPull = value;
            if (floorWalkOff) value = NoFloorWalk;
        }
        if (unknownFields.Contains(key))
            return false;
        if (!force && applied.TryGetValue(key, out var old) && old == value)
            return true;

        var output = Try(() => configuration.InvokeFunc([type, field, value], save), null);
        if (output == null)
            return false;

        var text = string.Join(" | ", output);
        if (text.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            unknownFields.Add(key);
            if (optional)
                Plugin.Log.Debug("{Backend} has no {Key}", BackendName, key);
            else
                Plugin.Log.Warning("{Backend} cfg {Type} {Field} {Value} failed: {Output}", BackendName, type, field, value, text);
            return false;
        }

        applied[key] = value;
        Plugin.Log.Debug("{Backend} cfg {Type} {Field} {Value} -> {Output}", BackendName, type, field, value, text);
        return true;
    }

    private const string PullKey = "AutoDDConfig.MaxPull", NoFloorWalk = "-1";
    private string? wantedPull;
    private bool floorWalkOff;

    /// <summary>
    /// VBM's walk from room to room, off while one floor turns into the next: for a frame it looks up the new floor's map before it
    /// has one, and after that error Dalamud never updates VBM again until it's reloaded. Under a pull limit of -1 it skips that walk.
    /// </summary>
    public bool FloorWalkOff
    {
        set
        {
            if (value == floorWalkOff) return;
            floorWalkOff = value;
            if (wantedPull is { } pull) Set("AutoDDConfig", "MaxPull", pull);
        }
    }

    /// <summary>Forget what was applied, so everything is sent again (e.g. after BossMod reloads, or on a new floor).</summary>
    public void InvalidateCache()
    {
        applied.Clear();
        unknownFields.Clear();
    }

    /// <summary>Run once at Start (BossModReborn needed it; VBM doesn't).</summary>
    public void Prepare()
    {
    }

    /// <summary>On a new floor (BossModReborn needed it; VBM keeps its AI switch).</summary>
    public void ForgetAiState()
    {
    }

    public void EnableAi(bool on)
    {
        Set("AIConfig", "Enabled", on ? "true" : "false", force: true);
        if (on)
        {
            Set("AIConfig", "ForbidMovement", "false");
            Set("AIConfig", "ForbidActions", "false");
        }
    }

    /// <summary>
    /// Creates (or refreshes) the AutoPalace preset: the per-job rotations, the role AI and
    /// the Deep Dungeon AI (potions, transformations, kiting), then makes it the active one.
    /// </summary>
    public bool EnsurePreset(string name)
    {
        try
        {
            // The preset made again starts without the pause: asked for again on the next tick if still wanted.
            PickTargets();
            SpreadSkills(name, null);
            var modules = new JsonObject();

            // Presets.ListAll only exists in VBM: ask for the sources by name instead.
            foreach (var source in new[] { "VBM Default", "VBM AI" })
            {
                string? raw;
                try { raw = presetsGet.InvokeFunc(source); }
                catch { raw = null; }
                var node = string.IsNullOrEmpty(raw) ? DefaultPresetFromDisk(source) : JsonNode.Parse(raw);
                if (node?["Modules"] is JsonObject mods)
                    foreach (var (key, value) in mods)
                        if (!modules.ContainsKey(key))
                            modules[key] = value?.DeepClone();
            }

            foreach (var extra in ExtraModules)
                if (!modules.ContainsKey(extra))
                    modules[extra] = new JsonArray();

            var dungeon = Dungeons.Dungeon.Current;
            (string Module, string Track, string Option)[] overrides =
                [.. Overrides, .. dungeon.PotionsDrop ? [] : ScarcePotionOverrides, .. dungeon.KeepInterrupt ? KeepInterruptOverrides : []];
            foreach (var (module, track, option) in overrides)
            {
                if (modules[module] is not JsonArray tracks) continue;
                for (var i = tracks.Count - 1; i >= 0; i--)
                    if (tracks[i]?["Track"]?.GetValue<string>() == track) tracks.RemoveAt(i);
                tracks.Add(new JsonObject { ["Track"] = track, ["Option"] = option });
            }

            if (modules.Count <= ExtraModules.Length)
            {
                LastError = $"{BackendName} has no 'VBM Default' preset to build from";
                Plugin.Log.Warning(LastError);
                return false;
            }

            // Two or more on us and the Focus copy is on: here a skill sent anywhere but at our target only wakes somebody.
            TargetingTrack.OurTargetOnly(modules, tanks: false);
            var preset = new JsonObject { ["Name"] = name, ["Modules"] = modules };
            var created = presetsCreate.InvokeFunc(preset.ToJsonString(), true);
            CreateFocusPreset(name, modules);
            var activated = ActivatePreset(name);
            Plugin.Log.Info("{Backend} preset {Name}: created={Created} active={Active} ({Count} modules)", BackendName, name, created, activated, modules.Count);
            LastError = activated ? null : $"{BackendName} refused to activate the preset";
            return activated;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Plugin.Log.Warning(ex, "Couldn't set up the BossMod preset");
            return false;
        }
    }

    /// <summary>The same preset with a target that sticks: <see cref="CreateFocusPreset"/>.</summary>
    public static string FocusName(string name) => name + " Focus";

    /// <summary>
    /// VBM's targeting always picks the closest enemy (its current target only breaks ties within 3y). A ranged job
    /// kiting two monsters flips between them as they swap places, and the kiting zone with it: running back and
    /// forth. The Focus copy only picks a target when there's none; the runner keeps it valid.
    /// </summary>
    private void CreateFocusPreset(string name, JsonObject modules)
    {
        try
        {
            var copy = (JsonObject)modules.DeepClone();
            const string auto = "BossMod.Autorotation.MiscAI.AutoTarget";
            if (copy[auto] is not JsonArray tracks) return;
            for (var i = tracks.Count - 1; i >= 0; i--)
                if (tracks[i]?["Track"]?.GetValue<string>() == "Retarget") tracks.RemoveAt(i);
            tracks.Add(new JsonObject { ["Track"] = "Retarget", ["Option"] = "NoTarget" });
            // And no target picking of its own at all: with the target held, two monsters still swapped every 5-6 s.
            // Passive: AutoTarget leaves the target and the priorities to us.
            for (var i = tracks.Count - 1; i >= 0; i--)
                if (tracks[i]?["Track"]?.GetValue<string>() == "General") tracks.RemoveAt(i);
            tracks.Add(new JsonObject { ["Track"] = "General", ["Option"] = "Passive" });
            // The job rotations' own "Targeting" (xan and others: Auto picks the best target for every action):
            // with two monsters on us the shots alternated between them while the player target stayed on one.
            // Manual: every action on our target.
            TargetingTrack.OurTargetOnly(copy, tanks: true);
            var focus = new JsonObject { ["Name"] = FocusName(name), ["Modules"] = copy };
            if (presetsCreate.InvokeFunc(focus.ToJsonString(), true))
            {
                HasFocusPreset = true;
                return;
            }
            // Refused (a track it doesn't know?): the plain copy, one target held by the retarget alone.
            Plugin.Log.Warning("VBM refused the Focus preset with manual targeting, making it without");
            var plain = (JsonObject)modules.DeepClone();
            if (plain[auto] is JsonArray pt)
            {
                for (var i = pt.Count - 1; i >= 0; i--)
                    if (pt[i]?["Track"]?.GetValue<string>() == "Retarget") pt.RemoveAt(i);
                pt.Add(new JsonObject { ["Track"] = "Retarget", ["Option"] = "NoTarget" });
            }
            HasFocusPreset = presetsCreate.InvokeFunc(new JsonObject { ["Name"] = FocusName(name), ["Modules"] = plain }.ToJsonString(), true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "No focus preset");
        }
    }

    public bool HasFocusPreset { get; private set; }

    public bool ActivatePreset(string name)
    {
        return Try(() => presetsSetActive.InvokeFunc(name), false);
    }

    public void ClearPreset()
    {
        Try(() => presetsClearActive.InvokeFunc(), false);
    }

    /// <summary>The Deep Dungeon module's settings, as the brain wants them for this floor.</summary>
    public void ApplyDeepDungeon(Engine.FloorPlan plan, bool minimap)
    {
        var chests = plan.OpenChests ? "true" : "false";
        // Forced: always sent (the module is never left off).
        Set("AutoDDConfig", "Enable", "true", force: true);
        Set("AutoDDConfig", "EnableMinimap", minimap ? "true" : "false");
        Set("AutoDDConfig", "TrapHints", "true");
        Set("AutoDDConfig", "AutoClear", plan.Clear.ToString());
        Set("AutoDDConfig", "MaxPull", plan.MaxPull.ToString());
        Set("AutoDDConfig", "AutoLOS", "false");
        Set("AutoDDConfig", "ForbidDOTs", "false");
        Set("AutoDDConfig", "FullClear", plan.FullClear ? "true" : "false", optional: true);

        Set("AutoDDConfig", "OpenTreasure", chests, optional: true);
    }

    /// <summary>Coffers on or off without touching the rest (a coffer guarded by a pack is left alone).</summary>
    public void SetChests(bool on)
    {
        var chests = on ? "true" : "false";
        Set("AutoDDConfig", "OpenTreasure", chests, optional: true);
    }

    /// <summary>
    /// The built-in presets, read from the DefaultRotationPresets.json VBM ships with.
    /// </summary>
    private JsonNode? DefaultPresetFromDisk(string name)
    {
        try
        {
            const string internalName = "BossMod";
            var plugin = Plugin.PluginInterface.InstalledPlugins.FirstOrDefault(p => p.IsLoaded && string.Equals(p.InternalName, internalName, StringComparison.OrdinalIgnoreCase));
            if (plugin == null) return null;
            // pluginConfigs/AutoPalace -> XIVLauncher
            var root = Plugin.PluginInterface.ConfigDirectory.Parent?.Parent;
            if (root == null) return null;
            var file = System.IO.Path.Combine(root.FullName, "installedPlugins", plugin.InternalName, plugin.Version.ToString(), "DefaultRotationPresets.json");
            if (!System.IO.File.Exists(file))
            {
                Plugin.Log.Debug("No default presets at {File}", file);
                return null;
            }
            var payload = JsonNode.Parse(System.IO.File.ReadAllText(file))?["payload"] as JsonArray;
            var hit = payload?.FirstOrDefault(p => string.Equals((string?)p?["Name"], name, StringComparison.OrdinalIgnoreCase));
            if (hit != null) Plugin.Log.Debug("Preset {Name} read from {File}", name, file);
            return hit;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read the default presets");
            return null;
        }
    }



    private T Try<T>(Func<T> f, T fallback, bool quiet = false)
    {
        try
        {
            return f();
        }
        catch (Exception ex)
        {
            if (!quiet)
            {
                LastError = ex.Message;
                Plugin.Log.Debug("BossMod IPC failed: {Message}", ex.Message);
            }
            return fallback;
        }
    }
}
