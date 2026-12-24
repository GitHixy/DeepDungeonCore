using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace AutoPalace.Learning;

/// <summary>Everything worth remembering about one floor that was played.</summary>
public sealed class FloorRecord
{
    public DateTime Time { get; set; } = DateTime.UtcNow;
    public string Kind { get; set; } = "practice";
    public string Job { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public int Floor { get; set; }
    public string Arm { get; set; } = string.Empty;
    public bool Caution { get; set; }
    /// <summary>A tank taking whole packs on this floor (Runner.TankPacks), for the brain to judge.</summary>
    public bool Packs { get; set; }
    /// <summary>The tank pull size the brain planned for this floor (0: one at a time), shared as the community's tankPacks.</summary>
    public int PackPull { get; set; }
    /// <summary>The emergency HP the brain had tuned for this set when the floor began, shared as the community's tuning.</summary>
    public double EmergencyHp { get; set; }
    public double Seconds { get; set; }
    public float MinHp { get; set; } = 1f;
    public bool Died { get; set; }
    public int Kills { get; set; }
    /// <summary>The lower of the two below.</summary>
    public int Aetherpool { get; set; }
    public int AetherpoolArm { get; set; }
    public int AetherpoolArmor { get; set; }
    public int StuckEvents { get; set; }
    /// <summary>Trap spots Palantir gave us for this floor. 0: every trap was walked past blind. Null: played before this was noted.</summary>
    public int? TrapsKnown { get; set; }
    /// <summary>Loaded plugins that could get in the way (Dependencies.WatchedLoaded). Null: played before this was noted.</summary>
    public List<string>? Rivals { get; set; }
    public List<string> Pomanders { get; set; } = [];
    public List<uint> Engaged { get; set; } = [];
    public string? KilledBy { get; set; }

    /// <summary>The set's timer ran out: not a death, nobody to blame, but the floor went nowhere.</summary>
    public bool TimedOut { get; set; }

    /// <summary>Enemy casts measured on this floor: the worst share of max HP each one took (0 = dodged).</summary>
    public List<HitNote> Hits { get; set; } = [];

    /// <summary>The floor's layout, route and what stood where (community atlas).</summary>
    public FloorMap? Map { get; set; }
}

public sealed class HitNote
{
    public string Name { get; set; } = string.Empty;
    public float Share { get; set; }
}

/// <summary>
/// Appends every floor to runs.jsonl in the plugin's config folder. The brain learns from
/// these live; the file is there so the history survives and can be looked at later.
/// </summary>
public sealed class Telemetry
{
    private const long MaxBytes = 4 * 1024 * 1024;
    private readonly string path;
    private readonly List<FloorRecord> recent = [];

    public IReadOnlyList<FloorRecord> Recent => recent;
    public int TotalFloors { get; private set; }

    public Telemetry(string directory)
    {
        path = Path.Combine(directory, "runs.jsonl");
        Load();
    }

    private readonly object writeLock = new();

    public void Add(FloorRecord record)
    {
        TotalFloors++;
        recent.Add(record);
        if (recent.Count > 400)
            recent.RemoveRange(0, recent.Count - 400);

        var line = JsonConvert.SerializeObject(record) + "\n";
        // Off the game thread: reading and rewriting the history file is a hitch (see Brain.SaveIfDue).
        System.Threading.Tasks.Task.Run(() =>
        {
            lock (writeLock)
            {
                try
                {
                    Append(line);
                    Trim();
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "Couldn't write the floor history");
                }
            }
        });
    }

    /// <summary>The community report may be reading the file at that moment, which blocks writing: tried again for 5 s.</summary>
    private void Append(string line)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                File.AppendAllText(path, line);
                return;
            }
            catch (IOException) when (tries < 20)
            {
                System.Threading.Thread.Sleep(250);
            }
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var r = JsonConvert.DeserializeObject<FloorRecord>(line);
                    if (r == null) continue;
                    TotalFloors++;
                    recent.Add(r);
                }
                catch
                {
                    // A broken line is skipped, not fatal.
                }
            }
            if (recent.Count > 400)
                recent.RemoveRange(0, recent.Count - 400);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't read the floor history");
        }
    }

    /// <summary>Keeps the file from growing forever: drops the oldest half when it's too big.</summary>
    private void Trim()
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < MaxBytes) return;
        var lines = File.ReadAllLines(path);
        File.WriteAllLines(path, lines[(lines.Length / 2)..]);
    }
}
