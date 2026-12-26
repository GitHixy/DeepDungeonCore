using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>How VBM's Deep Dungeon module picks targets. Names match VBM's enum.</summary>
public enum ClearMode
{
    None,
    Passage,
    Leveling,
    All,
}

/// <summary>One way of playing a floor the brain can choose.</summary>
public sealed record Arm(string Id, string Label, ClearMode Clear, int MaxPull, int Risk);

/// <summary>Running statistics of one arm in one context.</summary>
public sealed class ArmStats
{
    // Decayed counts (doubles): the plugin changes fast, old floors played by an older build weigh less.
    public double N { get; set; }
    public double Deaths { get; set; }
    public double SumReward { get; set; }
    public double SumSq { get; set; }
    public double SumSeconds { get; set; }
    public double SumMinHp { get; set; }

    [JsonIgnore] public double Mean => N == 0 ? 0 : SumReward / N;
    [JsonIgnore] public double Variance => N < 2 ? 0.25 : Math.Max(0.0025, (SumSq - SumReward * SumReward / N) / (N - 1));
    [JsonIgnore] public double AvgSeconds => N == 0 ? 0 : SumSeconds / N;
    [JsonIgnore] public double AvgMinHp => N == 0 ? 1 : SumMinHp / N;
    [JsonIgnore] public double DeathRate => N == 0 ? 0 : Deaths / N;

    /// <summary>Each new floor counts fully; everything before it a little less.</summary>
    public const double Decay = 0.99;

    public void Add(double reward, double seconds, double minHp, bool died)
    {
        N *= Decay; Deaths *= Decay; SumReward *= Decay; SumSq *= Decay; SumSeconds *= Decay; SumMinHp *= Decay;
        N++;
        SumReward += reward;
        SumSq += reward * reward;
        SumSeconds += seconds;
        SumMinHp += minHp;
        if (died) Deaths++;
    }
}

/// <summary>What the brain knows about one kind of monster.</summary>
public sealed class MobStats
{
    public string Name { get; set; } = string.Empty;
    public int Encounters { get; set; }
    public int Deaths { get; set; }
    public double SumMinHp { get; set; }
    public int MaxFloor { get; set; }

    [JsonIgnore] public double AvgMinHp => Encounters == 0 ? 1 : SumMinHp / Encounters;

    /// <summary>0 = harmless, 1 = has killed us or keeps taking us to the brink.</summary>
    [JsonIgnore]
    public double Danger => Encounters == 0 ? 0 : Math.Clamp(Deaths * 0.6 / Math.Max(1, Encounters) * 3 + (1 - AvgMinHp) * 0.8, 0, 1);

    [JsonIgnore] public bool IsDangerous => (Deaths > 0) || (Encounters >= 2 && AvgMinHp < 0.4);

    /// <summary>
    /// Bad enough to stop a tank's packs while it's in the fight: one death in fifteen meetings or more often, or under
    /// half HP on average. IsDangerous (any death ever) catches too many (a monster that killed once in 66 meetings),
    /// and the pull would fall to one at a time as soon as nearly any pack was touched.
    /// </summary>
    [JsonIgnore] public bool BreaksPacks => (Deaths > 0 && Encounters <= Deaths * 15) || (Encounters >= 3 && AvgMinHp < 0.5);
}

/// <summary>How hard one enemy cast hit us, as a share of max HP, measured each time it went off.</summary>
public sealed class HitStats
{
    public int Count { get; set; }
    public double Max { get; set; }
    public double Sum { get; set; }

    [JsonIgnore] public double Mean => Count == 0 ? 0 : Sum / Count;

    /// <summary>What to brace for: the worst seen, or a bit over the usual once there's a pattern.</summary>
    [JsonIgnore] public double Expect => Count == 0 ? 0 : Count < 3 ? Max : Math.Min(Max, Mean * 1.3);

    public void Add(double share)
    {
        Count++;
        Sum += share;
        Max = Math.Max(Max, share);
    }
}

/// <summary>Context-wide knobs the brain tunes itself, per set of ten floors.</summary>
public sealed class BracketTuning
{
    /// <summary>HP below which emergency pomanders fire.</summary>
    public double EmergencyHp { get; set; } = 0.35;

    /// <summary>Floors in a row without trouble since the last change.</summary>
    public int CleanStreak { get; set; }
}

public sealed class BrainData
{
    public int Version { get; set; } = 1;
    public Dictionary<string, Dictionary<string, ArmStats>> Arms { get; set; } = new();
    public Dictionary<uint, MobStats> Mobs { get; set; } = new();
    public Dictionary<int, BracketTuning> Tuning { get; set; } = new();
    /// <summary>Enemy casts by English name: how much of our HP each took when it landed.</summary>
    public Dictionary<string, HitStats> Hits { get; set; } = new();
    /// <summary>Tank floors played taking whole packs, by set of ten (0 = floors 1-10).</summary>
    public Dictionary<int, ArmStats> TankPacks { get; set; } = new();
    public int Floors { get; set; }
    public int Deaths { get; set; }
}

/// <summary>
/// Learns from every floor played. Each set of ten floors and each role is its own context;
/// in each, a handful of play styles ("arms") compete. Practice runs explore (Thompson
/// sampling), the title run only exploits (best lower confidence bound, never an arm that has
/// killed us there). It also remembers which monsters hurt and tunes its own panic threshold.
/// </summary>
public sealed class Brain
{
    public static readonly Arm[] Arms =
    [
        // Short name before the colon (the overlay's pill), what it does after. The ids stay:
        // the brain and the community data are keyed by them.
        new("careful", $"Direct: only what opens the {Dungeon.Current.PassageName}", ClearMode.Passage, 0, 0),
        new("steady", $"Level: level up, then the {Dungeon.Current.PassageName}", ClearMode.Leveling, 0, 1),
        new("hunter", "Clear: everything nearby", ClearMode.All, 0, 2),
        new("pull2", "Pull 2: two at a time", ClearMode.All, 2, 3),
        new("pull3", "Pull 3: three at a time", ClearMode.All, 3, 4),
    ];

    private readonly string path;
    private readonly Random rng = new();
    private DateTime lastSave = DateTime.MinValue;
    private bool dirty;

    public BrainData Data { get; private set; } = new();

    /// <summary>The latest thing worth telling the user the brain picked up, for the overlay.</summary>
    public string LastLesson { get; private set; } = string.Empty;

    private readonly List<(string Text, DateTime At)> lessons = [];

    /// <summary>The latest lessons, newest first (the overlay lists the last few).</summary>
    public IReadOnlyList<(string Text, DateTime At)> Lessons => lessons;

    private void Lesson(string text)
    {
        LastLesson = text;
        lessons.Insert(0, (text, DateTime.UtcNow));
        if (lessons.Count > 5) lessons.RemoveAt(lessons.Count - 1);
        Plugin.Log.Debug("[Brain] {Lesson}", text);
    }

    public Brain(string directory)
    {
        path = Path.Combine(directory, "brain.json");
        Load();
    }

    public static string Context(string role, int bracket) => $"{role}:{bracket}";

    public static Arm ArmById(string id) => Arms.FirstOrDefault(a => a.Id == id) ?? Arms[1];

    /// <summary>The safe choice when nothing is known yet.</summary>
    public static Arm DefaultArm(int bracket) => bracket switch
    {
        < 10 => ArmById("steady"),
        _ => ArmById("careful"),
    };

    public BracketTuning Tuning(int bracket)
    {
        if (!Data.Tuning.TryGetValue(bracket, out var t))
            Data.Tuning[bracket] = t = new BracketTuning { EmergencyHp = bracket >= 10 ? 0.45 : 0.35 };
        return t;
    }

    /// <summary>Weight of the community's figures: like this many floors of our own (as for the play styles).</summary>
    private const double CommunityWeight = 10;

    /// <summary>Floors of our own played in a set, every role.</summary>
    private double FloorsIn(int bracket)
        => Data.Arms.Where(kv => kv.Key.EndsWith($":{bracket}", StringComparison.Ordinal)).Sum(kv => kv.Value.Values.Sum(s => s.N));

    /// <summary>
    /// The emergency HP to play with in a set: ours and the other installations' blended. Theirs weighs like ten floors, ours like the floors we played there: a new installation
    /// starts from the community, one with a lot of floors keeps to its own. Tuning(b).EmergencyHp stays ours alone (it is
    /// what we send, so the community figure isn't an echo of itself).
    /// </summary>
    public double EmergencyHp(int bracket)
    {
        var own = Tuning(bracket).EmergencyHp;
        if (CommunityKnowledge.EmergencyHp(bracket) is not { } shared) return own;
        var n = FloorsIn(bracket);
        return Math.Clamp((own * n + shared * CommunityWeight) / (n + CommunityWeight), 0.3, 0.65);
    }

    public ArmStats Stats(string context, string arm)
    {
        if (!Data.Arms.TryGetValue(context, out var arms))
            Data.Arms[context] = arms = new();
        if (!arms.TryGetValue(arm, out var s))
            arms[arm] = s = new ArmStats();
        return s;
    }

    /// <summary>Picks how to play the next floor.</summary>
    public Arm Choose(string role, int bracket, bool explore)
    {
        var context = Context(role, bracket);
        if (explore)
        {
            // Thompson sampling on a normal approximation: arms we know little about get a fair shot.
            Arm? best = null;
            var bestScore = double.MinValue;
            foreach (var arm in Arms)
            {
                var s = Stats(context, arm.Id);
                var mean = s.N == 0 ? 0.4 : s.Mean;
                var sd = Math.Sqrt((s.N == 0 ? 0.25 : s.Variance) / Math.Max(1, s.N));
                var sample = mean + sd * Gaussian();
                if (sample > bestScore)
                {
                    bestScore = sample;
                    best = arm;
                }
            }
            return best ?? DefaultArm(bracket);
        }

        // The real run: only proven arms, judged by how bad they could plausibly be.
        Arm? safest = null;
        var safestScore = double.MinValue;
        foreach (var arm in Arms)
        {
            var s = SharedStats(role, bracket, arm.Id);
            if (s.N < 3 || s.Deaths >= 0.5) continue;
            var lcb = s.Mean - 1.2 * Math.Sqrt(s.Variance / s.N);
            if (lcb > safestScore)
            {
                safestScore = lcb;
                safest = arm;
            }
        }

        var fallback = DefaultArm(bracket);
        if (safest == null) return fallback;

        // A proven arm still has to beat the default's own record to replace it.
        var def = SharedStats(role, bracket, fallback.Id);
        if (def.N >= 3 && def.Deaths < 0.5)
        {
            var defLcb = def.Mean - 1.2 * Math.Sqrt(def.Variance / def.N);
            if (defLcb >= safestScore) return fallback;
        }
        return safest;
    }

    /// <summary>
    /// The title run's guarded exploration: Thompson sampling, but only among the milder arms
    /// (up to "pull two") that have never knocked us out in this bracket and don't usually leave us
    /// below half HP. The caller only asks after a clean floor, at full health.
    /// </summary>
    public Arm ChooseGuarded(string role, int bracket)
    {
        var context = Context(role, bracket);
        Arm? best = null;
        var bestScore = double.MinValue;
        foreach (var arm in Arms)
        {
            if (arm.Risk > 3) continue;
            var shared = SharedStats(role, bracket, arm.Id);
            if (shared.Deaths >= 0.5 || (shared.N >= 2 && shared.AvgMinHp < 0.5)) continue;
            var s = Stats(context, arm.Id);
            var mean = s.N == 0 ? 0.4 : s.Mean;
            var sd = Math.Sqrt((s.N == 0 ? 0.25 : s.Variance) / Math.Max(1, s.N));
            var sample = mean + sd * Gaussian();
            if (sample > bestScore)
            {
                bestScore = sample;
                best = arm;
            }
        }
        return best ?? Choose(role, bracket, explore: false);
    }

    /// <summary>This role's stats, or every role's when this one hasn't played the bracket enough.</summary>
    private ArmStats SharedStats(string role, int bracket, string arm)
    {
        var own = Stats(Context(role, bracket), arm);
        if (own.N >= 3) return own;
        var pooled = new ArmStats();
        foreach (var (ctx, arms) in Data.Arms)
        {
            if (!ctx.EndsWith($":{bracket}")) continue;
            if (!arms.TryGetValue(arm, out var s)) continue;
            pooled.N += s.N;
            pooled.Deaths += s.Deaths;
            pooled.SumReward += s.SumReward;
            pooled.SumSq += s.SumSq;
            pooled.SumSeconds += s.SumSeconds;
            pooled.SumMinHp += s.SumMinHp;
        }
        // Still little of our own: what the other installations saw with this style here fills the gap.
        if (pooled.N < 3 && CommunityKnowledge.ArmPrior(role, bracket, arm) is { } prior)
        {
            pooled.N += prior.N;
            pooled.Deaths += prior.Deaths;
            pooled.SumReward += prior.SumReward;
            pooled.SumSq += prior.SumSq;
            pooled.SumSeconds += prior.SumSeconds;
            pooled.SumMinHp += prior.SumMinHp;
        }
        return pooled;
    }

    public static double Reward(FloorRecord r)
    {
        if (r.Died) return -1;
        // Out of time: the way we played this floor got stuck, a bad floor but not a deadly one.
        if (r.TimedOut) return -0.4;
        var risk = 1 - Math.Clamp(r.MinHp, 0, 1);
        var slowness = Math.Clamp(r.Seconds / 300.0, 0, 1);
        return 1 - 0.6 * risk - 0.3 * slowness - 0.05 * r.StuckEvents;
    }

    /// <summary>Learns from a finished floor.</summary>
    public void Learn(FloorRecord r, IReadOnlyDictionary<uint, (string Name, float MinHp)> engaged)
    {
        var bracket = Math.Clamp((r.Floor - 1) / 10, 0, 19);
        var reward = Reward(r);
        Stats(Context(r.Role, bracket), r.Arm).Add(reward, r.Seconds, r.MinHp, r.Died);
        if (r.Packs)
        {
            if (!Data.TankPacks.TryGetValue(bracket, out var packs)) Data.TankPacks[bracket] = packs = new ArmStats();
            var nextFloor = (bracket + 1) * 10 + 1;
            var nextBefore = TankPackPull(nextFloor);
            var hereBefore = TankPackPull(r.Floor);
            packs.Add(reward, r.Seconds, r.MinHp, r.Died);
            if (nextBefore == 0 && TankPackPull(nextFloor) > 0)
                Lesson($"Tank packs went well on {bracket * 10 + 1}-{bracket * 10 + 10}: trying them carefully on {nextFloor}-{nextFloor + 9}");
            else if (hereBefore > 0 && TankPackPull(r.Floor) == 0)
                Lesson($"Tank packs on {bracket * 10 + 1}-{bracket * 10 + 10} hurt too much: one at a time there again");
        }

        // A timeout says nothing about the monsters around (one out of reach would be blamed).
        if (!r.TimedOut)
        foreach (var (id, (name, minHp)) in engaged)
        {
            if (!Data.Mobs.TryGetValue(id, out var m))
                Data.Mobs[id] = m = new MobStats();
            if (!string.IsNullOrEmpty(name)) m.Name = name;
            var wasDangerous = m.IsDangerous;
            m.Encounters++;
            m.SumMinHp += minHp;
            if (!wasDangerous && m.IsDangerous) Lesson($"{m.Name} is dangerous now (avg low HP {m.AvgMinHp:P0})");
            m.MaxFloor = Math.Max(m.MaxFloor, r.Floor);
        }
        if (r.Died && r.KilledBy != null)
            foreach (var (id, (name, _)) in engaged)
                if (name == r.KilledBy && Data.Mobs.TryGetValue(id, out var killer))
                    killer.Deaths++;

        // Panic threshold: earlier after a death or a near miss, slowly back down after clean floors.
        var tune = Tuning(bracket);
        var panicBefore = tune.EmergencyHp;
        if (r.Died)
        {
            tune.EmergencyHp = Math.Min(0.65, tune.EmergencyHp + 0.08);
            tune.CleanStreak = 0;
        }
        else if (r.MinHp < 0.2)
        {
            tune.EmergencyHp = Math.Min(0.65, tune.EmergencyHp + 0.03);
            tune.CleanStreak = 0;
        }
        else if (++tune.CleanStreak >= 10)
        {
            tune.EmergencyHp = Math.Max(0.3, tune.EmergencyHp - 0.01);
            tune.CleanStreak = 0;
        }

        if (Math.Abs(tune.EmergencyHp - panicBefore) >= 0.02)
            Lesson($"Floors {bracket * 10 + 1}-{bracket * 10 + 10}: emergency HP {panicBefore:P0} -> {tune.EmergencyHp:P0}");
        else if (string.IsNullOrEmpty(LastLesson) || r.Died || r.TimedOut)
            Lesson($"Floor {r.Floor} ({ArmById(r.Arm).Label.Split(':')[0]}): score {reward:+0.00;-0.00}{(r.TimedOut ? ", out of time" : r.Died ? ", knocked out" : string.Empty)}");

        Data.Floors++;
        if (r.Died) Data.Deaths++;
        dirty = true;
        SaveIfDue(force: r.Died);
    }

    /// <summary>
    /// How many monsters a tank takes at once on this floor: packs are the tank's normal play on every ordinary floor
    /// (one at a time, tanks were 20-40% slower per floor than melee and ranged). Three, because VBM's tank rotations
    /// go AoE from three. What this set did with packs scales it down:
    /// - more than 8% of the floors died on, or the lowest HP under 45% on average, or on the deep floors over 4% of everyone's
    ///   packed floors lost: 2, read by Runner.TankPullNow as "three only with both big
    ///   defensives ready" (two count as single target for VBM's rotations, a pack only works from three);
    /// - more than 10%, two deaths at least: one at a time.
    /// Pull by pull Runner.TankPullNow scales it further (HP, Rampart and the big mitigation on cooldown).
    /// </summary>
    public int TankPackPull(int floor)
    {
        if (floor <= 0 || floor >= Dungeon.Current.LastFloor || Dungeon.Current.IsBossFloor(floor)) return 0;
        var bracket = (floor - 1) / 10;
        var here = Data.TankPacks.GetValueOrDefault(bracket);
        // Our packs here and the other installations' blended: theirs count like ten floors, at their death rate and
        // median low. Neither: the default.
        var othersRate = 0.0;
        double n = here?.N ?? 0, deaths = here?.Deaths ?? 0, sumMinHp = here?.SumMinHp ?? 0;
        if (CommunityKnowledge.PackFigures(bracket) is { } c)
        {
            n += CommunityWeight;
            deaths += c.DeathRate * CommunityWeight;
            sumMinHp += c.MinHp * CommunityWeight;
            if (floor >= Dungeon.Current.DeepFloor) othersRate = c.DeathRate;
        }
        var pull = PackRule.Pull(n, deaths, n > 0 ? sumMinHp / n : 1, othersRate);
        pull = PackRule.WhereOneIsHard(pull, floor >= Dungeon.Current.HardAloneFrom);
        return bracket == 0 ? pull : PackRule.AfterSetBefore(pull, n, TankPackPull(floor - 10));
    }

    /// <summary>One measured hit: an enemy cast that took this share of max HP when it landed.</summary>
    public void LearnHit(string castName, double share)
    {
        if (string.IsNullOrEmpty(castName)) return;
        if (!Data.Hits.TryGetValue(castName, out var h))
            Data.Hits[castName] = h = new HitStats();
        var before = h.Max;
        h.Add(Math.Clamp(share, 0, 1));
        if (share >= 0.15 && share > before + 0.05)
            Lesson($"{castName} hits for {share:P0} of max HP");
        dirty = true;
    }

    /// <summary>Share of max HP a cast is expected to take, 0 when it has never hurt.</summary>
    public double ExpectedHit(string castName)
        => Math.Max(Data.Hits.TryGetValue(castName, out var h) ? h.Expect : 0, CommunityKnowledge.ExpectedHit(castName));

    /// <summary>
    /// The worst a cast has ever done, 0 when it has never hurt. <see cref="ExpectedHit"/> averages in the times it was
    /// dodged, so a deadly cast that's usually dodged looks mild there.
    /// </summary>
    public double WorstHit(string castName)
        => Math.Max(Data.Hits.TryGetValue(castName, out var h) ? h.Max : 0, CommunityKnowledge.ExpectedHit(castName));

    /// <summary>Measured five times or more without ever taking anything. A cast that killed us has our last HP on its record.</summary>
    public bool NeverHurt(string castName)
        => Data.Hits.TryGetValue(castName, out var h) && h.Count >= 5 && WorstHit(castName) <= 0;

    public MobStats? Mob(uint baseId) => Data.Mobs.GetValueOrDefault(baseId);

    /// <summary>A monster that stops a tank's packs while it's in the fight (see MobStats.BreaksPacks).</summary>
    public bool BreaksPacks(uint baseId) => (Data.Mobs.TryGetValue(baseId, out var m) && m.BreaksPacks) || CommunityKnowledge.BreaksPacks(baseId);

    public bool IsDangerous(uint baseId) => (Data.Mobs.TryGetValue(baseId, out var m) && m.IsDangerous) || CommunityKnowledge.IsDangerous(baseId);

    public void Reset()
    {
        Data = new BrainData();
        dirty = true;
        SaveIfDue(force: true);
    }

    private readonly object writeLock = new();

    public void SaveIfDue(bool force = false)
    {
        if (!dirty) return;
        if (!force && DateTime.UtcNow - lastSave < TimeSpan.FromSeconds(30)) return;
        try
        {
            // Serialised here (the data only changes on this thread), written off it: the write of
            // ~100 KB at every floor change was a ~70 ms hitch ([HITCH] in dalamud.log).
            var json = JsonConvert.SerializeObject(Data, Formatting.Indented);
            lastSave = DateTime.UtcNow;
            dirty = false;
            void Write()
            {
                lock (writeLock)
                {
                    try { File.WriteAllText(path, json); }
                    catch (Exception ex) { Plugin.Log.Warning(ex, "Couldn't save what the brain learned"); }
                }
            }
            // A forced save is a stop or an unload: it has to be on disk before we go.
            if (force) Write();
            else System.Threading.Tasks.Task.Run(Write);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't save what the brain learned");
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(path))
                Data = JsonConvert.DeserializeObject<BrainData>(File.ReadAllText(path)) ?? new BrainData();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't read brain.json, starting fresh");
            Data = new BrainData();
        }
    }

    private double Gaussian()
    {
        // Box-Muller
        var u1 = 1.0 - rng.NextDouble();
        var u2 = rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }
}
