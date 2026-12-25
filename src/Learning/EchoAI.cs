using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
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

    private static readonly Feature[][] Groups =
    [
        [Feature.Hp],
        [Feature.Lost3s, Feature.Lost8s],
        [Feature.OnUs, Feature.TheirHp],
        [Feature.CastsNear],
        [Feature.IdleNear],
        [Feature.WorstMonster, Feature.AllMonsters],
        [Feature.FloorShare, Feature.MaxHp],
    ];

    private readonly Action<string> note;
    /// <summary>Our HP at each of the last looks, the latest last.</summary>
    private readonly List<double> hpBefore = [];
    private DateTime lastLook;
    private DateTime? fightSince;
    private uint maxHp;

    public EchoAI(Action<string> note) => this.note = note;

    /// <summary>This build carries the model.</summary>
    public static bool Available => EchoModel.Current != null;

    /// <summary>The risk now, null when there's no fight to look at.</summary>
    public double? Risk { get; private set; }

    /// <summary>What raises it, the strongest first. Empty while it's low.</summary>
    public IReadOnlyList<string> Reasons { get; private set; } = [];

    public EchoScore Score { get; } = new();

    /// <summary>A new floor.</summary>
    public void Begin()
    {
        hpBefore.Clear();
        fightSince = null;
        Risk = null;
        Reasons = [];
        maxHp = GameActions.Player?.MaxHp ?? 0;
    }

    public void Tick(DateTime now, int floor)
    {
        if (EchoModel.Current is not { } model || now - lastLook < TimeSpan.FromSeconds(1)) return;
        lastLook = now;
        if (GameActions.Player is not { MaxHp: > 0 } player || maxHp == 0) return;

        var hp = player.CurrentHp / (double)player.MaxHp;
        hpBefore.Add(hp);
        if (hpBefore.Count > 9) hpBefore.RemoveAt(0);
        // A blow that ends the fight by killing us still belongs to it.
        var fighting = GameActions.InCombat || fightSince != null;
        fightSince = GameActions.InCombat ? fightSince ?? now : null;

        Risk = null;
        Reasons = [];
        var said = "";
        if (fightSince is { } since && hp > EchoScore.Low)
        {
            var enemies = Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => !n.IsDead && n.MaxHp > 0 && GameActions.IsEnemy(n) && Vector3.Distance(n.Position, player.Position) <= SeenWithin).ToList();
            var onUs = enemies.Where(n => n.TargetObjectId == player.GameObjectId).ToList();
            var situation = Situation(model, player, hp, (now - since).TotalSeconds, enemies, onUs, floor);
            var risk = model.Risk(situation);
            Risk = risk;
            if (risk >= model.Threshold / 2)
                Reasons = model.Reasons(situation, Groups).Select(g => Say(model, g, situation, onUs, floor)).ToList();
            said = $"{risk:P0} at {hp:P0} HP, {onUs.Count} on us ({(Reasons.Count > 0 ? string.Join(", ", Reasons) : "nothing stands out")})";
        }

        switch (Score.Look(now, hp, fighting, Risk >= model.Threshold))
        {
            case EchoScore.Event.Warned: note($"EchoAI (only watching): danger ahead, {said}"); break;
            case EchoScore.Event.Right: note($"EchoAI (only watching): it was right, HP {hp:P0}"); break;
            case EchoScore.Event.Wrong: note($"EchoAI (only watching): the danger didn't come, HP {hp:P0}"); break;
            case EchoScore.Event.Missed: note($"EchoAI (only watching): HP {hp:P0} and it hadn't seen it coming"); break;
        }
    }

    private double HpAgo(int looks) => hpBefore.Count > looks ? hpBefore[^(looks + 1)] : 1;

    private double[] Situation(EchoModel model, IBattleChara player, double hp, double seconds, List<IBattleNpc> enemies, List<IBattleNpc> onUs, int floor)
    {
        var near = enemies.Where(n => Vector2.Distance(new(n.Position.X, n.Position.Z), new(player.Position.X, player.Position.Z)) < Near).ToList();
        var rates = onUs.Select(n => model.Rate(n.NameId)).ToList();
        // The training counts Orthos' floors out of 100 and everyone else's out of 200.
        var orthos = Dungeon.Current.PluginName == "AutoOrthos";
        var s = new double[Enum.GetValues<Feature>().Length];
        s[(int)Feature.Hp] = hp;
        s[(int)Feature.Lost3s] = HpAgo(3) - hp;
        s[(int)Feature.Lost8s] = HpAgo(8) - hp;
        s[(int)Feature.OnUs] = onUs.Count;
        s[(int)Feature.TheirHp] = onUs.Sum(n => n.CurrentHp / (double)n.MaxHp);
        s[(int)Feature.SecondsInFight] = seconds;
        s[(int)Feature.CastsNear] = near.Count(n => n.IsCasting);
        s[(int)Feature.IdleNear] = near.Count(n => n.TargetObjectId != player.GameObjectId);
        s[(int)Feature.FloorShare] = floor / (orthos ? 100.0 : 200.0);
        s[(int)Feature.Orthos] = orthos ? 1 : 0;
        s[(int)Feature.Role] = GameActions.Role switch { "Tank" => 0, "Melee" => 1, "Ranged" => 2, "Caster" => 3, _ => 4 };
        s[(int)Feature.MaxHp] = maxHp / 1e5;
        s[(int)Feature.Statuses] = player.StatusList.Where(x => x.StatusId != 0).Select(x => x.StatusId).Distinct().Count();
        s[(int)Feature.Boss] = Dungeon.Current.IsBossFloor(floor) ? 1 : 0;
        s[(int)Feature.WorstMonster] = rates.Count > 0 ? rates.Max() : model.Rate(0);
        s[(int)Feature.AllMonsters] = rates.Sum();
        return s;
    }

    private static string Say(EchoModel model, int group, double[] s, List<IBattleNpc> onUs, int floor) => Groups[group][0] switch
    {
        Feature.Hp => $"HP at {s[(int)Feature.Hp]:P0}",
        Feature.Lost3s => "how fast HP is moving",
        Feature.OnUs => $"{onUs.Count} on us",
        Feature.CastsNear => $"{s[(int)Feature.CastsNear]:0} casting",
        Feature.IdleNear => $"{s[(int)Feature.IdleNear]:0} more nearby",
        Feature.WorstMonster => onUs.MaxBy(n => model.Rate(n.NameId))?.Name.TextValue ?? "what's near",
        _ => $"floor {floor}",
    };
}
