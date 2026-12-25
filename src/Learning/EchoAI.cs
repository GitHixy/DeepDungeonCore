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
/// Watches our fights and says how likely HP is to fall under 30% soon, once a second, on this PC alone. It only
/// watches: nothing in the plugin acts on it. What it sees has to be what the model was trained on, which comes from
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
    /// <summary>Our HP at each of the last looks, the latest last.</summary>
    private readonly List<double> hpBefore = [];
    /// <summary>The hits of the last eight seconds, as shares of our max HP.</summary>
    private readonly Queue<(DateTime At, double Share)> hits = [];
    /// <summary>The HP of what was on us at each look of this fight, as shares of our max HP, the latest last.</summary>
    private readonly List<Dictionary<ulong, double>> theirsBefore = [];
    private double biggestHit;
    private double lowestHp;
    private DateTime lastLook;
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

    /// <summary>What raises it, the strongest first. Empty while it's low.</summary>
    public IReadOnlyList<string> Reasons { get; private set; } = [];

    /// <summary>What it looks at in this fight, in a few words.</summary>
    public string Sees { get; private set; } = "";

    /// <summary>In a fight now. The risk can still be null: HP is already low, and there's nothing left to foresee.</summary>
    public bool Fighting => fightSince != null;

    /// <summary>The looks taken in fights on this floor.</summary>
    public int Looks { get; private set; }

    /// <summary>The risk at each of the last looks, the latest last, null where there was none.</summary>
    public IReadOnlyList<double?> Trace => trace;
    private readonly List<double?> trace = [];
    public const int TraceLooks = 60;

    /// <summary>Seconds since the last look.</summary>
    public float SinceLook => (Environment.TickCount64 - lookedAt) / 1000f;
    private long lookedAt;

    public EchoScore Score { get; } = new();

    /// <summary>A new floor.</summary>
    public void Begin()
    {
        hpBefore.Clear();
        hits.Clear();
        fightSince = null;
        Risk = null;
        Reasons = [];
        Sees = "";
        Looks = 0;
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
        if (EchoModel.Current is not { } model || now - lastLook < TimeSpan.FromSeconds(1)) return;
        lastLook = now;
        if (GameActions.Player is not { MaxHp: > 0 } player || maxHp == 0) return;

        var hp = player.CurrentHp / (double)player.MaxHp;
        hpBefore.Add(hp);
        if (hpBefore.Count > 21) hpBefore.RemoveAt(0);
        // A blow that ends the fight by killing us still belongs to it.
        var fighting = GameActions.InCombat || fightSince != null;
        if (GameActions.InCombat && fightSince == null)
        {
            lowestHp = 1;
            biggestHit = 0;
            theirsBefore.Clear();
        }
        fightSince = GameActions.InCombat ? fightSince ?? now : null;
        while (hits.Count > 0 && now - hits.Peek().At >= TimeSpan.FromSeconds(8)) hits.Dequeue();
        lowestHp = Math.Min(lowestHp, hp);

        Risk = null;
        Reasons = [];
        var said = "";
        if (fightSince is { } since)
        {
            var enemies = Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => !n.IsDead && n.MaxHp > 0 && GameActions.IsEnemy(n) && Vector3.Distance(n.Position, player.Position) <= SeenWithin).ToList();
            var onUs = enemies.Where(n => n.TargetObjectId == player.GameObjectId).ToList();
            Looks++;
            var casting = enemies.Count(n => n.IsCasting);
            var lost = HpAgo(8) - hp;
            Sees = $"{onUs.Count} on us" + (casting > 0 ? $", {casting} casting" : "") + (lost > 0.01 ? $", {lost:P0} HP lost in 8 s" : ", HP steady");
            theirsBefore.Add(onUs.ToDictionary(n => n.GameObjectId, Size));
            if (theirsBefore.Count > 9) theirsBefore.RemoveAt(0);
            if (hp > EchoScore.Low)
            {
                var situation = Situation(model, player, hp, now, since, enemies, onUs, floor);
                var risk = model.Risk(situation);
                Risk = risk;
                if (risk >= model.Threshold / 2)
                    Reasons = model.Reasons(situation, Groups).Select(g => Say(model, g, situation, onUs, floor)).ToList();
                said = $"{risk:P0} at {hp:P0} HP, {onUs.Count} on us ({(Reasons.Count > 0 ? string.Join(", ", Reasons) : "nothing stands out")})";
            }
        }

        trace.Add(Risk);
        if (trace.Count > TraceLooks) trace.RemoveAt(0);
        lookedAt = Environment.TickCount64;

        var turned = Score.Look(now, hp, fighting, Risk >= model.Threshold);
        if (turned != EchoScore.Event.None) Keep(model);
        switch (turned)
        {
            case EchoScore.Event.Warned: note($"EchoAI (only watching): danger ahead, {said}"); break;
            case EchoScore.Event.Right: note($"EchoAI (only watching): it was right, HP {hp:P0}"); break;
            case EchoScore.Event.Wrong: note($"EchoAI (only watching): the danger didn't come, HP {hp:P0}"); break;
            case EchoScore.Event.Missed: note($"EchoAI (only watching): HP {hp:P0} and it hadn't seen it coming"); break;
        }
    }

    private double HpAgo(int looks) => hpBefore.Count > looks ? hpBefore[^(looks + 1)] : 1;

    /// <summary>A monster's HP left, as a share of our max HP.</summary>
    private double Size(IBattleNpc n) => n.CurrentHp / (double)maxHp;

    /// <summary>How much HP what was on us eight looks ago has lost since. One that's gone lost all of it.</summary>
    private double Killed(List<IBattleNpc> enemies)
        => theirsBefore.Count < 9 ? 0 : theirsBefore[0].Sum(b => Math.Max(0, b.Value - (enemies.Find(n => n.GameObjectId == b.Key) is { } n ? Size(n) : 0)));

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
        s[(int)Feature.Killing] = Killed(enemies);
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
