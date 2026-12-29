using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace AutoPalace.Learning;

/// <summary>One of a monster's moves, as the community wrote it down.</summary>
public sealed class BeastAbility
{
    public uint ActionId { get; init; }
    public string Potency { get; init; } = string.Empty;
    /// <summary>"70% of max HP" and the like as a share (0.7); 0 when it's a plain potency.</summary>
    public double MaxHpShare { get; init; }
    public bool Interruptible { get; init; }
    /// <summary>
    /// The interrupt is kept for this one: most of max HP, an enrage, paralysis, or a blast over the whole room (the Orthos
    /// Acheron's Quake, every 30 s like the interrupt itself: one Acheron never lands it, a second one does).
    /// </summary>
    public bool KeepsInterrupt => Interruptible && (MaxHpShare >= 0.5 || HideFrom
                                                    || Note.Contains("enrage", StringComparison.OrdinalIgnoreCase)
                                                    || Note.Contains("paralysis", StringComparison.OrdinalIgnoreCase)
                                                    // Under it our walk stands still, and its caster's next blast lands.
                                                    || Note.Contains("misdirection", StringComparison.OrdinalIgnoreCase));
    /// <summary>"used 37 seconds after pull": an enrage on a timer.</summary>
    public int AfterPullSeconds { get; init; }
    /// <summary>"enrage; used at 15% HP": the share of its HP it comes at, 0 for none.</summary>
    public float EnrageAt { get; init; }
    public string Note { get; init; } = string.Empty;
    /// <summary>An enrage on one target that running doesn't escape (Final Sting in Pilgrim's Traverse): dead or stunned first, or it kills.</summary>
    public bool Inescapable => EnrageAt > 0 && Note.Contains("cannot be outranged", StringComparison.OrdinalIgnoreCase);
    /// <summary>The community's warning tag: directional, gaze, pointblank, donut, explosion, movement, idle...</summary>
    public string Warning { get; init; } = string.Empty;
    /// <summary>"untelegraphed conal AoE - don't stand in front": a move to dodge by getting behind the caster.</summary>
    public bool Directional => Warning.Equals("directional", StringComparison.OrdinalIgnoreCase);
    /// <summary>
    /// A cone out of its back, cast at whoever stands behind (Elbow Drop, 88% of a tank's HP on floor 41): dodged from
    /// the front. Not a front one followed by a back one, which starts from behind like the others.
    /// </summary>
    public bool Backward => Directional && Note.Contains("backward", StringComparison.OrdinalIgnoreCase)
                            && !Note.Contains("frontal", StringComparison.OrdinalIgnoreCase)
                            && !Note.Contains("forward", StringComparison.OrdinalIgnoreCase);
    /// <summary>One half of the room, then the other right after it (Left-sided Shockwave).</summary>
    public bool BothSides => Directional && Note.Contains("both sides", StringComparison.OrdinalIgnoreCase);
    /// <summary>
    /// Which half goes first, where only the note says it: 1 its left, -1 its right, 0 not written. The Invoked Gusion's Smites are
    /// cast straight ahead.
    /// </summary>
    public int FirstSide => !BothSides ? 0 : FirstHalf("left") ? 1 : FirstHalf("right") ? -1 : 0;
    private bool FirstHalf(string side)
        => System.Text.RegularExpressions.Regex.IsMatch(Note, $@"first\s+{side} side", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>A charge that returns down its own line right after, with no marker (One-two March).</summary>
    public bool ComesBack => Note.Contains("back to the original position", StringComparison.OrdinalIgnoreCase);
    /// <summary>A blast around it, then right after, with no cast, everything but that same circle (Growing Circles of Ablution).</summary>
    public bool ThenDonut => GetOut && FollowedBy("donut");
    /// <summary>A donut, then right after, with no cast, a blast over its safe middle (Shrinking Circles of Ablution).</summary>
    public bool ThenBlast => GetIn && FollowedBy("pointblank");
    /// <summary>A circle on the ground, then right after a wider one around the same spot, with no marker (Moatmaker).</summary>
    public bool ThenWider => Note.Contains("followed by", StringComparison.OrdinalIgnoreCase) && Note.Contains("larger circle", StringComparison.OrdinalIgnoreCase);
    /// <summary>A cone in front, then the same one out of its back with no marker (Creeping Combination, Poison Pollen Pair).</summary>
    public bool ThenBehind => Directional && (FollowedBy("behind") || FollowedBy("backward")) && Note.Contains("in front", StringComparison.OrdinalIgnoreCase);
    private bool FollowedBy(string shape)
        => Note.IndexOf("followed by", StringComparison.OrdinalIgnoreCase) is >= 0 and var at && Note.IndexOf(shape, at, StringComparison.OrdinalIgnoreCase) >= 0;
    public bool Gaze => Warning.Equals("gaze", StringComparison.OrdinalIgnoreCase);
    /// <summary>An AoE around the caster to get out of ("get away", "get OUT", Tremblor after the draw-in).</summary>
    public bool GetOut => Warning.Equals("pointblank", StringComparison.OrdinalIgnoreCase)
                          || (Warning.Equals("explosion", StringComparison.OrdinalIgnoreCase) && Note.Contains("pointblank", StringComparison.OrdinalIgnoreCase))
                          // No warning tag, only the note: the Palace Centaur's "telegraphed pointblank AoE" (floors 26-29).
                          || (Warning.Length == 0 && Note.Contains("pointblank", StringComparison.OrdinalIgnoreCase));
    /// <summary>A donut: the safe spot is right next to the caster.</summary>
    public bool GetIn => Warning.Equals("donut", StringComparison.OrdinalIgnoreCase);
    /// <summary>"can be LoSed": hiding behind a wall beats running (the Orthos Behemoth's Ecliptic Meteor covers the room).</summary>
    public bool LineOfSight => (Note.Contains("LoS", StringComparison.OrdinalIgnoreCase) || Note.Contains("line of sight", StringComparison.OrdinalIgnoreCase))
                               && !Note.Contains("cannot be LoS", StringComparison.OrdinalIgnoreCase)
                               && !Note.Contains("can't be LoS", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A wide one around the caster (or an enrage) that a wall blocks, or a charge that kills: hide instead of running.
    /// Cones keep being dodged from behind, gap closers and other charges aren't dodged.
    /// </summary>
    public bool HideFrom => LineOfSight && !Directional
                            && (GetOut || Note.Contains("pointblank", StringComparison.OrdinalIgnoreCase)
                                || Note.Contains("enrage", StringComparison.OrdinalIgnoreCase)
                                || Note.Contains("otherwise kill you", StringComparison.OrdinalIgnoreCase));
    /// <summary>
    /// One of those aimed at us alone, that kills from full HP (the Traverse Gnoll's Maul). The notes say a wall stops it: it hit
    /// from behind one every time. Only an interrupt, a stun, an invulnerability or being out of its reach does.
    /// </summary>
    public bool KillsThroughWalls => HideFrom && Note.Contains("single-target", StringComparison.OrdinalIgnoreCase);
    /// <summary>Cast while nobody fights it, and over as soon as somebody does.</summary>
    public bool EndsWhenPulled => Note.Contains("ends when pulled", StringComparison.OrdinalIgnoreCase);
    /// <summary>Leaves a debuff that kills whoever moves or acts (Passions' Heat).</summary>
    public bool Pyretic => Note.Contains("pyretic", StringComparison.OrdinalIgnoreCase);
    /// <summary>Pulls everyone near to the caster, with an AoE around it right after (Electromagnetism).</summary>
    public bool DrawsIn => Note.Contains("draws players in", StringComparison.OrdinalIgnoreCase);
    /// <summary>
    /// Frostbite without a cast (the Okami of Heaven-on-High 72-75, the Wolf of the Palace 173-176): nothing to dodge or
    /// interrupt, it comes back as long as the monster lives, and the bite heals it.
    /// </summary>
    public bool InstantFrostbite => Note.StartsWith("instant", StringComparison.OrdinalIgnoreCase)
                                    && Note.Contains("absorbs", StringComparison.OrdinalIgnoreCase)
                                    && Note.Contains("frostbite", StringComparison.OrdinalIgnoreCase);
    /// <summary>"huge" or "large" in the note: a wider escape.</summary>
    public bool Huge => Note.Contains("huge", StringComparison.OrdinalIgnoreCase) || Note.Contains("large", StringComparison.OrdinalIgnoreCase);
}

/// <summary>What the community knows about one monster of the Palace, before we ever meet it.</summary>
public sealed class Beast
{
    public uint NameId { get; init; }
    public int StartFloor { get; init; }
    public int EndFloor { get; init; }
    /// <summary>Sight, Sound or Proximity.</summary>
    public string Aggro { get; set; } = string.Empty;
    public bool Patrol { get; set; }
    /// <summary>NecroLens: 0 normal, 1 dangerous, 2 lethal.</summary>
    public int Danger { get; set; }
    public bool Stun { get; init; }
    public bool Sleep { get; init; }
    public bool Bind { get; init; }
    public bool Heavy { get; init; }
    public bool Slow { get; init; }
    public bool WitchingImmune { get; set; }
    public List<BeastAbility> Abilities { get; init; } = [];
    public string Note { get; set; } = string.Empty;

    /// <summary>Worth playing safe around on sight: flagged by NecroLens, a big %-of-HP move, or an enrage.</summary>
    public bool Dangerous => Danger >= 1
                             || Abilities.Any(a => a.MaxHpShare >= 0.5 || a.Note.Contains("enrage", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Community data about every Palace monster, so the bot doesn't have to die to learn what it does:
/// <list type="bullet">
/// <item>NecroLens (MIT, Jukkales), bundled: aggro type, patrols, danger level.</item>
/// <item>OfDungeonsDeep (notnite; data from the Deep Dungeon Compendium and Maygi's handbook),
/// fetched from its repository at start and kept a week: floors, vulnerabilities (stun, sleep...),
/// abilities with potency and notes ("can be interrupted", "used 37 seconds after pull").</item>
/// </list>
/// Keyed by BNpcName (the NameId), like both sources. What the brain learns itself still comes first.
/// </summary>
public static class Bestiary
{
    private const string EnemiesUrl = "https://raw.githubusercontent.com/notnite/OfDungeonsDeep/main/Data/enemies.json";
    private const string NotesUrl = "https://raw.githubusercontent.com/notnite/OfDungeonsDeep/main/OfDungeonsDeep/Strings.resx";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private static readonly object Gate = new();
    private static Dictionary<uint, List<Beast>> beasts = new();
    private static Dictionary<uint, BeastAbility> abilities = new();
    private static Dictionary<uint, (int Danger, bool Patrol, int Aggro)> necro = new();

    public static int Count { get { lock (Gate) return beasts.Count; } }
    public static string Status { get; private set; } = "not loaded";

    public static void Load(string configDirectory)
    {
        LoadNecroLens();
        var dir = Path.Combine(configDirectory, "bestiary");
        Directory.CreateDirectory(dir);
        var enemies = Path.Combine(dir, "enemies.json");
        var notes = Path.Combine(dir, "Strings.resx");
        TryBuild(enemies, notes);
        // A week old or missing: fetch it again in the background, then rebuild.
        var stale = !File.Exists(enemies) || DateTime.UtcNow - File.GetLastWriteTimeUtc(enemies) > TimeSpan.FromDays(7);
        if (stale)
            Task.Run(async () =>
            {
                try
                {
                    var e = await Http.GetStringAsync(EnemiesUrl);
                    var n = await Http.GetStringAsync(NotesUrl);
                    JObject.Parse(e); // only keep it if it parses
                    await File.WriteAllTextAsync(enemies, e);
                    await File.WriteAllTextAsync(notes, n);
                    TryBuild(enemies, notes);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "Bestiary: couldn't fetch the OfDungeonsDeep data, using what's on disk");
                }
            });
    }

    private static void LoadNecroLens()
    {
        try
        {
            using var s = typeof(Bestiary).Assembly.GetManifestResourceStream($"{Dungeon.Current.PluginName}.necrolens-mobs.json");
            if (s == null) return;
            using var r = new StreamReader(s);
            var map = new Dictionary<uint, (int, bool, int)>();
            foreach (var m in JArray.Parse(r.ReadToEnd()))
                map[(uint)m["Id"]!] = ((int?)m["DangerLevel"] ?? 0, (bool?)m["Patrol"] ?? false, (int?)m["AggroType"] ?? 0);
            lock (Gate) necro = map;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Bestiary: couldn't read the NecroLens data");
        }
    }

    private static void TryBuild(string enemiesPath, string notesPath)
    {
        try
        {
            var notes = File.Exists(notesPath) ? ReadNotes(File.ReadAllText(notesPath)) : new Dictionary<string, string>();
            var byName = new Dictionary<uint, List<Beast>>();
            var byAction = new Dictionary<uint, BeastAbility>();
            if (File.Exists(enemiesPath))
            {
                var root = JObject.Parse(File.ReadAllText(enemiesPath));
                if (root[Dungeon.Current.DataKey] is JObject potd)
                {
                    foreach (var (set, list) in potd)
                    {
                        foreach (var m in list!.Children<JObject>())
                        {
                            var id = (uint?)m["Id"] ?? 0;
                            if (id == 0) continue;
                            var v = m["Vulnerabilities"] as JObject;
                            var abl = new List<BeastAbility>();
                            // One entry of Pilgrim's Traverse is null.
                            foreach (var a in (m["Abilities"] as JArray ?? []).OfType<JObject>())
                            {
                                var aid = (uint?)a["Id"] ?? 0;
                                if (aid == 0) continue;
                                var potency = (string?)a["Potency"] ?? string.Empty;
                                var note = notes.GetValueOrDefault($"AbilityNote_{Dungeon.Current.DataKey}_{set}_{id}_{aid}", string.Empty);
                                var warning = notes.GetValueOrDefault($"AbilityWarning_{Dungeon.Current.DataKey}_{set}_{id}_{aid}", string.Empty);
                                var ability = new BeastAbility
                                {
                                    ActionId = aid,
                                    Potency = potency,
                                    MaxHpShare = ShareOfMaxHp(potency),
                                    Interruptible = note.Contains("can be interrupted", StringComparison.OrdinalIgnoreCase),
                                    AfterPullSeconds = MoveTimer.AfterPull(note),
                                    EnrageAt = MoveTimer.EnrageAt(note),
                                    Note = note,
                                    Warning = warning,
                                };
                                abl.Add(ability);
                                // The same move on several monsters: keep the worst reading.
                                if (!byAction.TryGetValue(aid, out var had) || ability.MaxHpShare > had.MaxHpShare || (ability.Interruptible && !had.Interruptible) || (ability.Warning.Length > 0 && had.Warning.Length == 0))
                                    byAction[aid] = ability;
                            }
                            var enemyNote = notes.GetValueOrDefault($"EnemyNote_{Dungeon.Current.DataKey}_{set}_{id}", string.Empty);
                            var beast = new Beast
                            {
                                NameId = id,
                                StartFloor = (int?)m["StartFloor"] ?? 0,
                                EndFloor = (int?)m["EndFloor"] ?? 0,
                                Aggro = (string?)m["Aggro"] ?? string.Empty,
                                Stun = (bool?)v?["Stun"] ?? false,
                                Sleep = (bool?)v?["Sleep"] ?? false,
                                Bind = (bool?)v?["Bind"] ?? false,
                                Heavy = (bool?)v?["Heavy"] ?? false,
                                Slow = (bool?)v?["Slow"] ?? false,
                                WitchingImmune = enemyNote.Contains("Immune to transfiguration", StringComparison.OrdinalIgnoreCase),
                                Abilities = abl,
                                Note = enemyNote,
                            };
                            if (!byName.TryGetValue(id, out var l)) byName[id] = l = [];
                            l.Add(beast);
                        }
                    }
                }
            }
            foreach (var extra in Missing) byAction.TryAdd(extra.ActionId, extra);
            lock (Gate)
            {
                // NecroLens on top: danger, patrols; it also covers monsters OfDungeonsDeep doesn't.
                foreach (var (id, (danger, patrol, aggro)) in necro)
                {
                    if (!byName.TryGetValue(id, out var l))
                    {
                        byName[id] = [new Beast { NameId = id, Danger = danger, Patrol = patrol, Aggro = AggroName(aggro) }];
                        continue;
                    }
                    foreach (var b in l)
                    {
                        b.Danger = danger;
                        b.Patrol = patrol;
                        if (b.Aggro.Length == 0) b.Aggro = AggroName(aggro);
                    }
                }
                beasts = byName;
                abilities = byAction;
                abilityByName = null;
                byCastId.Clear();
            }
            var dangerous = byName.Values.SelectMany(l => l).Count(b => b.Dangerous && b.StartFloor > 0);
            Status = $"{byName.Count} monsters, {byAction.Count} moves ({byAction.Values.Count(a => a.Interruptible)} interruptible), {dangerous} dangerous";
            Plugin.Log.Info("Bestiary: {Status}", Status);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Bestiary: couldn't build it");
        }
    }

    /// <summary>
    /// Moves the community data leaves out. These two are cast by monsters nobody is fighting, 45 y all around, and kill
    /// from full HP: Forgiven Corruption's (Pilgrim's Traverse 76-79) and Invoked Baal's (86-89).
    /// </summary>
    private static readonly BeastAbility[] Missing =
    [
        new() { ActionId = 42523, MaxHpShare = 1, Warning = "pointblank", Note = "Rolling Barrage: out of combat only, can be LoSed, ends when pulled" },
        new() { ActionId = 43133, MaxHpShare = 1, Warning = "pointblank", Note = "Incinerating Lahar: out of combat only, can be LoSed, ends when pulled" },
    ];

    private static string AggroName(int aggro) => aggro switch { 0 => "Sight", 1 => "Sound", 2 => "Proximity", _ => string.Empty };

    private static Dictionary<string, string> ReadNotes(string resx)
    {
        var map = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(resx, $"<data name=\"([^\"]+_{Dungeon.Current.DataKey}_[^\"]+)\"[^>]*>\\s*<value>(.*?)</value>", RegexOptions.Singleline))
            map[m.Groups[1].Value] = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
        return map;
    }

    private static double ShareOfMaxHp(string potency)
    {
        var m = Regex.Match(potency, @"(\d+(?:\.\d+)?)\s*%\s*of\s*(?:max(?:imum)?\s*)?HP", RegexOptions.IgnoreCase);
        return m.Success ? Math.Clamp(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100, 0, 1) : 0;
    }

    /// <summary>The entry for this monster on this floor (the closest set when floors don't match).</summary>
    public static Beast? Get(uint nameId, int floor)
    {
        lock (Gate)
        {
            if (!beasts.TryGetValue(nameId, out var l) || l.Count == 0) return null;
            return l.FirstOrDefault(b => floor >= b.StartFloor && floor <= b.EndFloor)
                   ?? l.OrderBy(b => b.StartFloor == 0 ? int.MaxValue : Math.Abs(b.StartFloor - floor)).First();
        }
    }

    public static bool IsDangerous(uint nameId, int floor) => Get(nameId, floor)?.Dangerous ?? false;

    /// <summary>
    /// The bestiary's entry for a cast. The game can cast a move under another id than the bestiary lists (Eureka
    /// Orthos: the Behemoth's Ecliptic Meteor is 33043 in game, 776 in the bestiary; the Mirrorknight's Knowing
    /// Gleam too), so an unknown id falls back to the move with the same English name.
    /// </summary>
    public static BeastAbility? Ability(uint actionId)
    {
        lock (Gate)
        {
            if (abilities.TryGetValue(actionId, out var known)) return known;
            if (byCastId.TryGetValue(actionId, out var mapped)) return mapped;
            if (abilities.Count == 0) return null;
            if (abilityByName == null)
            {
                abilityByName = new Dictionary<string, BeastAbility>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in abilities.Values)
                {
                    var n = ActionName(a.ActionId);
                    if (n.Length > 0) abilityByName.TryAdd(n, a);
                }
            }
            var name = ActionName(actionId);
            return byCastId[actionId] = name.Length > 0 ? abilityByName.GetValueOrDefault(name) : null;
        }
    }

    /// <summary>
    /// This monster's own entry for a cast. Two monsters can share a move under one id with different notes: Unfinal Sting
    /// poisons on Pilgrim's floors 1-10, the Traverse Queen's (65-68) is only a line to step out of.
    /// </summary>
    public static BeastAbility? Ability(Beast? beast, uint actionId)
    {
        if (beast == null || beast.Abilities.Count == 0) return Ability(actionId);
        var own = beast.Abilities.FirstOrDefault(a => a.ActionId == actionId);
        if (own == null && ActionName(actionId) is { Length: > 0 } name)
            own = beast.Abilities.FirstOrDefault(a => name.Equals(ActionName(a.ActionId), StringComparison.OrdinalIgnoreCase));
        return own ?? Ability(actionId);
    }

    private static Dictionary<string, BeastAbility>? abilityByName;
    private static readonly Dictionary<uint, BeastAbility?> byCastId = [];

    private static string ActionName(uint id)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English)
               .GetRowOrDefault(id)?.Name.ExtractText() ?? string.Empty;

    /// <summary>Share of max HP a move takes by the book ("70% of max HP"), all of it for an inescapable enrage, 0 when unknown.</summary>
    public static double ExpectedShare(uint actionId) => Ability(actionId) is { } a ? a.Inescapable ? 1 : a.MaxHpShare : 0;
}
