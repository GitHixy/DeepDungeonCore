using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>
/// Spots where players set off a trap, from the shared fight recordings (data/trap-spots.json, made by AutoPalace's
/// tools/trap-map.py). For installations whose Palantir has no shared map: far fewer spots, but the ones walked over most.
/// </summary>
public static class TrapMap
{
    private static readonly Lazy<Dictionary<uint, float[][]>> Data = new(Load);

    /// <summary>The spots of a territory.</summary>
    public static IReadOnlyList<Vector2> Of(uint territory)
        => Data.Value.TryGetValue(territory, out var spots) ? [.. spots.Select(s => new Vector2(s[0], s[1]))] : [];

    /// <summary>The spots already known plus the ones that aren't among them.</summary>
    public static List<Vector3> Fill(IReadOnlyList<Vector3> known, IReadOnlyList<Vector2> extra, float height)
        => [.. known, .. extra.Where(e => known.All(k => Vector2.Distance(new(k.X, k.Z), e) >= 1f)).Select(e => new Vector3(e.X, height, e.Y))];

    private static Dictionary<uint, float[][]> Load()
    {
        try
        {
            using var s = typeof(TrapMap).Assembly.GetManifestResourceStream("trap-spots.json");
            if (s == null) return [];
            using var r = new StreamReader(s);
            return JsonConvert.DeserializeObject<Dictionary<uint, float[][]>>(r.ReadToEnd()) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
