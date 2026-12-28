using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
using Newtonsoft.Json;
using static AutoPalace.Learning.EchoModel;

namespace AutoPalace.Learning;

/// <summary>
/// Watches our fights and says how likely HP is to fall under 30% soon, ten times a second, on this PC alone. Where
/// it warns, a tank's short defensive and an instant potion go in sooner. It also follows the monsters that walk about
/// (<see cref="Patrols"/>), and fights move out of their way. What the model sees has to be what the model was trained on, which comes from
/// <see cref="FightRecorder"/>'s recordings.
/// </summary>
public sealed class EchoAI
{
    private const float SeenWithin = 40f;
    private const float Near = 20f;
    private const float CloseBy = 8f;

    private static readonly Feature[][] Groups =
    [
        [Feature.Hp],
        [Feature.Lost3s, Feature.Lost8s, Feature.Lost20s, Feature.LowestHp],
        [Feature.Hits3s, Feature.Hits8s, Feature.BiggestHit],
        [Feature.OnUs, Feature.TheirHp, Feature.TheirSize, Feature.Close],
        [Feature.CastsNear, Feature.NextCast],
        [Feature.IdleNear],
        [Feature.WorstMonster, Feature.AllMonsters],
        [Feature.FloorShare, Feature.MaxHp],
    ];

    /// <summary>The score as kept on disk. Another model starts from nothing.</summary>
    private sealed record Kept(long Model, int Warnings, int Right, int Missed);

    private readonly string file;
    private readonly Action<string> note;
    /// <summary>Our HP over the last twenty seconds, the latest last.</summary>
    private readonly EchoHistory<double> hpBefore = new(TimeSpan.FromSeconds(21));
    /// <summary>The hits of the last eight seconds, as shares of our max HP.</summary>
    private readonly Queue<(DateTime At, double Share)> hits = [];
    /// <summary>The HP of what was on us over the last eight seconds of this fight, as shares of our max HP.</summary>
    private readonly EchoHistory<Dictionary<ulong, double>> theirsBefore = new(TimeSpan.FromSeconds(9));
    private double biggestHit;
    private double lowestHp;
    private DateTime lastLook;
    /// <summary>The last look that counted: warnings and the score go by the second, as in the training.</summary>
    private DateTime lastCount;
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(0.1);
    private DateTime? fightSince;
    private uint maxHp;

    public EchoAI(string dir, Action<string> note)
    {
        this.note = note;
        file = Path.Combine(dir, "echo-ai.json");
        try
        {
            if (File.Exists(file) && JsonConvert.DeserializeObject<Kept>(File.ReadAllText(file)) is { } kept && kept.Model == EchoModel.Current?.Seconds)
                Score = new EchoScore(kept.Warnings, kept.Right, kept.Missed);
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "EchoAI's score can't be read, starting again");
        }
    }

    private void Keep(EchoModel model)
    {
        try
        {
            File.WriteAllText(file, JsonConvert.SerializeObject(new Kept(model.Seconds, Score.Warnings, Score.Right, Score.Missed)));
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "EchoAI's score can't be saved");
        }
    }

    /// <summary>This build carries the model.</summary>
    public static bool Available => EchoModel.Current != null;

    /// <summary>The risk now, null when there's no fight to look at.</summary>
    public double? Risk { get; private set; }

    /// <summary>
    /// The risk from which it says so. It acts far sooner (<see cref="EchoModel.Threshold"/>, about 10%), but there three warnings in
    /// four come to nothing: of those past 30%, two in three end under 30% HP.
    /// </summary>
    public const double Serious = 0.3;
    private bool told;

    /// <summary>Danger enough to act on.</summary>
    public bool Warns => Risk is { } risk && EchoModel.Current is { } model && risk >= model.Threshold;

    /// <summary>What went in on its word alone since the plugin started, and the last of it with when (Environment.TickCount64).</summary>
    public (int Times, string What, long At) Help { get; private set; } = (0, "", 0);

    public void Helped(string what) => Help = (Help.Times + 1, what, Environment.TickCount64);

    /// <summary>The highest it has been in this fight, or in the last one between fights.</summary>
    public double Peak { get; private set; }

    /// <summary>How much it has risen in the last three seconds, below zero when it fell.</summary>
    public double Rise { get; private set; }

    /// <summary>Seconds in this fight.</summary>
    public double InFight { get; private set; }

    /// <summary>What raises it, the strongest first. Empty while it's low.</summary>
    public IReadOnlyList<string> Reasons { get; private set; } = [];

    /// <summary>What it looks at in this fight, in a few words.</summary>
    public string Sees { get; private set; } = "";

    /// <summary>In a fight now. The risk can still be null: HP is already low, and there's nothing left to foresee.</summary>
    public bool Fighting => fightSince != null;

    /// <summary>The looks taken in fights on this floor.</summary>
    public int Looks { get; private set; }

    /// <summary>One look: when (Environment.TickCount64), and the risk, null where there was none.</summary>
    public readonly record struct Look(long At, double? Risk);

    /// <summary>The looks of the last minute, the latest last.</summary>
    public IReadOnlyList<Look> Trace => trace;
    private readonly List<Look> trace = [];
    public const int TraceSeconds = 60;

    public EchoScore Score { get; } = new();

    /// <summary>The monsters that walk about on this floor, and where they're going.</summary>
    public PatrolWatch Patrols { get; } = new();

    /// <summary>The walking monster about to come within reach of us in this fight, and in how many seconds.</summary>
    public (string Name, float Seconds)? Arriving { get; set; }

    private void WatchPatrols(DateTime now, Vector3 us)
    {
        if (!Patrols.Due(now)) return;
        var free = new List<PatrolWatch.Seen>();
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsTargetable || n.CurrentHp == 0 || Vector3.Distance(n.Position, us) > SeenWithin) continue;
            if ((n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) != 0) Patrols.Forget(n.GameObjectId);
            else free.Add(new(n.GameObjectId, n.Position, n.HitboxRadius));
        }
        Patrols.Look(now, free, (from, to) => Walls.Clear(from, to));
    }

    /// <summary>A new floor.</summary>
    public void Begin()
    {
        Patrols.Clear();
        Arriving = null;
        hpBefore.Clear();
        hits.Clear();
        fightSince = null;
        Risk = null;
        Reasons = [];
        Sees = "";
        Looks = 0;
        Peak = Rise = InFight = 0;
        told = false;
        trace.Clear();
        maxHp = GameActions.Player?.MaxHp ?? 0;
    }

    /// <summary>Something hit us.</summary>
    public void Struck(DateTime now, uint damage)
    {
        if (maxHp == 0) return;
        // More than twice our HP says no more than that, and the training stops there.
        var share = Math.Min(damage / (double)maxHp, 2);
        hits.Enqueue((now, share));
        biggestHit = Math.Max(biggestHit, share);
    }

    public void Tick(DateTime now, int floor)
    {
        if (EchoModel.Current is not { } model || now - lastLook < Every) return;
        lastLook = now;
        if (GameActions.Player is not { MaxHp: > 0 } player || maxHp == 0) return;

        WatchPatrols(now, player.Position);
        var hp = player.CurrentHp / (double)player.MaxHp;
        hpBefore.Add(now, hp);
        var counts = now - lastCount >= TimeSpan.FromSeconds(1);
        if (counts) lastCount = now;
        // A blow that ends the fight by killing us still belongs to it.
        var fighting = GameActions.InCombat || fightSince != null;
        if (GameActions.InCombat && fightSince == null)
        {
            lowestHp = 1;
            biggestHit = 0;
            Peak = 0;
            theirsBefore.Clear();
        }
        fightSince = GameActions.InCombat ? fightSince ?? now : null;
        while (hits.Count > 0 && now - hits.Peek().At >= TimeSpan.FromSeconds(8)) hits.Dequeue();
        lowestHp = Math.Min(lowestHp, hp);

        Risk = null;
        InFight = fightSince is { } began ? (now - began).TotalSeconds : 0;
        // What raises it is read out: a list that changes ten times a second can't be.
        if (counts || fightSince == null) Reasons = [];
        var said = "";
        if (fightSince is { } since)
        {
            var enemies = Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => !n.IsDead && n.MaxHp > 0 && GameActions.IsEnemy(n) && Vector3.Distance(n.Position, player.Position) <= SeenWithin).ToList();
            var onUs = enemies.Where(n => n.TargetObjectId == player.GameObjectId).ToList();
            if (counts) Looks++;
            var casting = enemies.Count(n => n.IsCasting);
            var lost = HpAgo(8) - hp;
            Sees = $"{onUs.Count} on us" + (casting > 0 ? $", {casting} casting" : "") + (lost > 0.01 ? $", {lost:P0} HP lost in 8 s" : ", HP steady");
            theirsBefore.Add(now, onUs.ToDictionary(n => n.GameObjectId, Size));
            if (hp > EchoScore.Low)
            {
                var situation = Situation(model, player, hp, now, since, enemies, onUs, floor);
                var risk = model.Risk(situation);
                Risk = risk;
                Peak = Math.Max(Peak, risk);
                if (counts && risk >= model.Threshold / 2)
                    Reasons = model.Reasons(situation, Groups).Select(g => Say(model, g, situation, onUs, floor)).ToList();
                said = $"{risk:P0} at {hp:P0} HP, {onUs.Count} on us ({(Reasons.Count > 0 ? string.Join(", ", Reasons) : "nothing stands out")})";
            }
        }

        var ticks = Environment.TickCount64;
        trace.Add(new(ticks, Risk));
        while (ticks - trace[0].At > (TraceSeconds + 2) * 1000) trace.RemoveAt(0);
        var before = trace.FindLast(l => ticks - l.At >= 3000);
        Rise = Risk is { } risen && before.Risk is { } was ? risen - was : 0;
        if (!counts) return;

        var turned = Score.Look(now, hp, fighting, Risk >= model.Threshold);
        if (turned != EchoScore.Event.None) Keep(model);
        switch (turned)
        {
            case EchoScore.Event.Warned: Plugin.Log.Debug("EchoAI warns: {Said}", said); break;
            case EchoScore.Event.Right: note($"EchoAI: it was right, HP {hp:P0}"); break;
            case EchoScore.Event.Wrong when told: note($"EchoAI: the danger didn't come, HP {hp:P0}"); break;
            case EchoScore.Event.Missed: note($"EchoAI: HP {hp:P0} and it hadn't seen it coming"); break;
        }
        if (turned is EchoScore.Event.Right or EchoScore.Event.Wrong) told = false;
        if (told || !(Risk >= Serious)) return;
        told = true;
        note($"EchoAI: danger ahead, {said}");
    }

    private double HpAgo(int seconds) => hpBefore.Ago(lastLook, seconds, out var hp) ? hp : 1;

    /// <summary>A monster's HP left, as a share of our max HP.</summary>
    private double Size(IBattleNpc n) => n.CurrentHp / (double)maxHp;

    /// <summary>How much HP what was on us eight seconds ago has lost since. One that's gone lost all of it.</summary>
    private double Killed(List<IBattleNpc> enemies, DateTime now)
        => !theirsBefore.Ago(now, 8, out var then) ? 0 : then.Sum(b => Math.Max(0, b.Value - (enemies.Find(n => n.GameObjectId == b.Key) is { } n ? Size(n) : 0)));

    private double[] Situation(EchoModel model, IBattleChara player, double hp, DateTime now, DateTime since, List<IBattleNpc> enemies, List<IBattleNpc> onUs, int floor)
    {
        float Away(IBattleNpc n) => Vector2.Distance(new(n.Position.X, n.Position.Z), new(player.Position.X, player.Position.Z));
        var near = enemies.Where(n => Away(n) < Near).ToList();
        var casts = near.Where(n => n.IsCasting).ToList();
        var rates = onUs.Select(n => model.Rate(n.NameId)).ToList();
        // The training counts Orthos' floors out of 100 and everyone else's out of 200.
        var orthos = Dungeon.Current.PluginName == "AutoOrthos";
        var s = new double[Enum.GetValues<Feature>().Length];
        s[(int)Feature.Hp] = hp;
        s[(int)Feature.Lost3s] = HpAgo(3) - hp;
        s[(int)Feature.Lost8s] = HpAgo(8) - hp;
        s[(int)Feature.OnUs] = onUs.Count;
        s[(int)Feature.TheirHp] = onUs.Sum(n => n.CurrentHp / (double)n.MaxHp);
        s[(int)Feature.SecondsInFight] = (now - since).TotalSeconds;
        s[(int)Feature.CastsNear] = casts.Count;
        s[(int)Feature.IdleNear] = near.Count(n => n.TargetObjectId != player.GameObjectId);
        s[(int)Feature.FloorShare] = floor / (orthos ? 100.0 : 200.0);
        s[(int)Feature.Orthos] = orthos ? 1 : 0;
        s[(int)Feature.Role] = GameActions.Role switch { "Tank" => 0, "Melee" => 1, "Ranged" => 2, "Caster" => 3, _ => 4 };
        s[(int)Feature.MaxHp] = maxHp / 1e5;
        s[(int)Feature.Statuses] = player.StatusList.Where(x => x.StatusId != 0).Select(x => x.StatusId).Distinct().Count();
        s[(int)Feature.Boss] = Dungeon.Current.IsBossFloor(floor) ? 1 : 0;
        s[(int)Feature.Hits3s] = hits.Where(h => now - h.At < TimeSpan.FromSeconds(3)).Sum(h => h.Share);
        s[(int)Feature.Hits8s] = hits.Sum(h => h.Share);
        s[(int)Feature.BiggestHit] = biggestHit;
        s[(int)Feature.LowestHp] = lowestHp;
        s[(int)Feature.Lost20s] = HpAgo(20) - hp;
        s[(int)Feature.TheirSize] = onUs.Sum(Size);
        s[(int)Feature.Killing] = Killed(enemies, now);
        s[(int)Feature.NextCast] = casts.Count > 0 ? casts.Min(n => Math.Max(0, n.TotalCastTime - n.CurrentCastTime)) : 10;
        s[(int)Feature.Close] = near.Count(n => Away(n) < CloseBy);
        s[(int)Feature.Steel] = GameActions.HasStatus(Ids.Steel) ? 1 : 0;
        s[(int)Feature.WorstMonster] = rates.Count > 0 ? rates.Max() : model.Rate(0);
        s[(int)Feature.AllMonsters] = rates.Sum();
        return s;
    }

    private static string Say(EchoModel model, int group, double[] s, List<IBattleNpc> onUs, int floor) => Groups[group][0] switch
    {
        Feature.Hp => $"HP at {s[(int)Feature.Hp]:P0}",
        Feature.Lost3s => "how fast HP is moving",
        Feature.Hits3s => "the hits we're taking",
        Feature.OnUs => $"{onUs.Count} on us",
        Feature.CastsNear => $"{s[(int)Feature.CastsNear]:0} casting",
        Feature.IdleNear => $"{s[(int)Feature.IdleNear]:0} more nearby",
        Feature.WorstMonster => onUs.MaxBy(n => model.Rate(n.NameId))?.Name.TextValue ?? "what's near",
        _ => $"floor {floor}",
    };
}
