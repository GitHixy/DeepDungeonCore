using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AutoPalace.Learning;

/// <summary>
/// EchoAI's model: decision trees that put a number on how likely HP is to fall under 30% within ten seconds. The model
/// itself (echo-ai.json) isn't part of this repository; a build without it has no <see cref="Current"/>.
/// </summary>
public sealed class EchoModel
{
    /// <summary>What the model looks at, in its own order.</summary>
    public enum Feature
    {
        Hp, Lost3s, Lost8s, OnUs, TheirHp, SecondsInFight, CastsNear, IdleNear, FloorShare, Orthos, Role, MaxHp, Statuses, Boss,
        Hits3s, Hits8s, BiggestHit, LowestHp, Lost20s, TheirSize, Killing, NextCast, Close, Steel, WorstMonster, AllMonsters,
    }

    /// <summary>A leaf has no <paramref name="Feature"/> (-1) and holds a value; a split goes left up to its threshold.</summary>
    private readonly record struct Node(int Feature, double Value, int Left, int Right);

    private static readonly Lazy<EchoModel?> Loaded = new(Load);

    private readonly Node[][] trees;
    private readonly double start;
    private readonly double averageRate;
    private readonly Dictionary<uint, double> rates;

    /// <summary>The model this build carries, null when it has none.</summary>
    public static EchoModel? Current => Loaded.Value;

    /// <summary>The seconds of fight it learned from: each training has its own number.</summary>
    public long Seconds { get; }

    /// <summary>The risk from which it warns.</summary>
    public double Threshold { get; }

    /// <summary>What each feature usually is in a fight.</summary>
    public IReadOnlyList<double> Usual { get; }

    /// <summary>Situations with the risk the training code gave them, to check this reader against it.</summary>
    public IReadOnlyList<(double[] Situation, double Risk)> Checks { get; }

    private EchoModel(JObject data)
    {
        if (data["features"]!.Count() != Enum.GetValues<Feature>().Length) throw new InvalidDataException("another set of features");
        Seconds = (long)data["seconds"]!;
        Threshold = (double)data["threshold"]!;
        start = (double)data["base"]!;
        averageRate = (double)data["average"]!;
        Usual = data["usual"]!.Select(v => (double)v).ToArray();
        rates = data["monsters"]!.Cast<JProperty>().ToDictionary(p => uint.Parse(p.Name), p => (double)p.Value);
        trees = data["trees"]!.Select(t => t.Select(n => n.Count() == 1
            ? new Node(-1, (double)n[0]!, 0, 0)
            : new Node((int)n[0]!, (double)n[1]!, (int)n[2]!, (int)n[3]!)).ToArray()).ToArray();
        Checks = data["checks"]!.Select(c => (c[0]!.Select(v => (double)v).ToArray(), (double)c[1]!)).ToArray();
    }

    public static EchoModel Parse(string json) => new(JObject.Parse(json));

    /// <summary>The chance, 0 to 1, that HP falls under 30% within ten seconds.</summary>
    public double Risk(IReadOnlyList<double> situation)
    {
        var sum = start;
        foreach (var tree in trees)
        {
            var node = tree[0];
            while (node.Feature >= 0) node = tree[situation[node.Feature] <= node.Value ? node.Left : node.Right];
            sum += node.Value;
        }
        return 1 / (1 + Math.Exp(-sum));
    }

    /// <summary>How often this monster was on someone before danger; the average for one it doesn't know.</summary>
    public double Rate(uint nameId) => rates.GetValueOrDefault(nameId, averageRate);

    /// <summary>
    /// Which of the <paramref name="groups"/> of features raise the risk, the strongest first: how much it falls when
    /// they're as usual instead. Those that hardly count are left out.
    /// </summary>
    public IEnumerable<int> Reasons(double[] situation, IReadOnlyList<Feature[]> groups)
    {
        var risk = Risk(situation);
        return Enumerable.Range(0, groups.Count).Select(i =>
        {
            var calmer = (double[])situation.Clone();
            foreach (var f in groups[i]) calmer[(int)f] = Usual[(int)f];
            return (Group: i, Less: risk - Risk(calmer));
        }).Where(g => g.Less > risk * 0.15).OrderByDescending(g => g.Less).Select(g => g.Group).ToList();
    }

    private static EchoModel? Load()
    {
        try
        {
            using var s = typeof(EchoModel).Assembly.GetManifestResourceStream("echo-ai.json");
            if (s == null) return null;
            using var r = new StreamReader(s);
            return Parse(r.ReadToEnd());
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "EchoAI's model can't be read");
            return null;
        }
    }
}
