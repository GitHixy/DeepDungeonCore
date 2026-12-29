using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>Who is in charge right now, for the overlay's badges: VBM, AutoPalace, vnavmesh.</summary>
public sealed partial class Runner
{
    private bool vbmAiOn;
    private DateTime vbmAiCheckedAt = DateTime.MinValue;

    /// <summary>Why AutoPalace has taken VBM off (recovery, gaze, cairn, combat-walk...), empty when VBM drives.</summary>
    public IReadOnlyCollection<string> HaltReasons => halts;

    /// <summary>VBM's AI is switched on (asked at most twice a second: the overlay draws every frame).</summary>
    public bool VbmAiOn
    {
        get
        {
            if (DateTime.UtcNow - vbmAiCheckedAt > TimeSpan.FromSeconds(0.5))
            {
                vbmAiCheckedAt = DateTime.UtcNow;
                vbmAiOn = Vbm.AiEnabled;
            }
            return vbmAiOn;
        }
    }

    /// <summary>VBM fights but may not move, because AutoPalace is placing the character: what for, or null.</summary>
    public string? MovementHold =>
        dodgeHeld ? "dodging"
        : DungeonMovementHold() is { } held ? held
        : lookingAway ? "gaze"
        : dragHeld ? "pulling away"
        : null;

    public bool RaisingReady => raisingArmed;

    /// <summary>The monster AutoPalace holds VBM on with two or more around (Focus preset), or null.</summary>
    public string? HeldTarget => focusPreset && Plugin.TargetManager.Target is { } t ? t.En() : null;

    /// <summary>What's working for us on this floor: pomander effects and the hoard (log text).</summary>
    public List<string> FloorEffects() => FloorEffectList().Select(e => e.Text).ToList();

    /// <summary>The same, with a short key the overlay draws as a chip (Affluence, Flight, Fortune, Safety, Sight, Map,
    /// Serenity, Hoard, HoardShown, HoardSearch, HoardHere).</summary>
    public List<(string Key, string Text)> FloorEffectList()
    {
        var list = new List<(string, string)>();
        if (!Snap.InPalace || floor == 0) return list;
        if (usedLastFloor.Contains(Pomander.Affluence)) list.Add(("Affluence", "more coffers (Affluence)"));
        if (usedLastFloor.Contains(Pomander.Flight)) list.Add(("Flight", "fewer monsters (Flight)"));
        if (usedLastFloor.Contains(Pomander.Alteration)) list.Add(("Alteration", "a room of mimics or mandragoras (Alteration)"));
        if (usedThisFloor.Contains(Pomander.Fortune)) list.Add(("Fortune", "coffers from kills (Fortune)"));
        if (usedThisFloor.Contains(Pomander.Safety)) list.Add(("Safety", "no traps (Safety)"));
        else if (usedThisFloor.Contains(Pomander.Sight)) list.Add(("Sight", "traps shown (Sight)"));
        // Sight reveals the whole map too; otherwise once every room has been seen.
        if (usedThisFloor.Contains(Pomander.Sight)) list.Add(("Map", "map revealed (Sight)"));
        else if (Snap.RoomsTotal > 0 && Snap.RoomsRevealed >= Snap.RoomsTotal) list.Add(("Map", "map revealed"));
        if (usedThisFloor.Contains(Pomander.Serenity)) list.Add(("Serenity", "enchantments off (Serenity)"));
        if (hoardOpenedAt >= floorStart) list.Add(("Hoard", "Accursed Hoard taken"));
        else if (hoardDugAt >= floorStart) list.Add(("HoardShown", "Accursed Hoard found, its coffer is still closed"));
        else if (usedThisFloor.Contains(Pomander.Intuition))
            list.Add(hoardSensedAt >= floorStart - TimeSpan.FromSeconds(10) ? ("HoardShown", "Accursed Hoard shown") : ("HoardSearch", "looked for a hoard (Intuition)"));
        else if (hoardSensedAt >= floorStart - TimeSpan.FromSeconds(10)) list.Add(("HoardHere", "an Accursed Hoard is here"));
        return list;
    }

    /// <summary>Times stuck on this floor so far.</summary>
    public int StuckThisFloor => stuckCount;

    /// <summary>This title attempt's floors: how many, their average time, how often we got stuck.</summary>
    public (int Floors, double AvgSeconds, int Stuck, double Slowest, int SlowestFloor) RunPace()
    {
        var t = Config.TitleRun;
        if (!t.Active) return default;
        var floors = Telemetry.Recent.Where(r => r.Kind == "title" && r.Time >= t.StartedAt && (r.Job.Length == 0 || r.Job == JobName(t.JobId)) && r.Floor % 10 != 0).ToList();
        if (floors.Count == 0) return default;
        var slow = floors.MaxBy(r => r.Seconds)!;
        return (floors.Count, floors.Average(r => r.Seconds), floors.Sum(r => r.StuckEvents), slow.Seconds, slow.Floor);
    }

    /// <summary>How long this title attempt has taken inside.</summary>
    public TimeSpan RunTime => Config.TitleRun.Clock.Total;

    private void UpdateRunClock()
    {
        var t = Config.TitleRun;
        if (Run?.Kind != RunKind.Title || !t.Active || floor == 0) return;
        // A run begun before the clock was there: its floors so far.
        if (t.Clock.Set == 0 && RunClock.SetOf(floor) > 1)
            t.Clock.Banked = Telemetry.Recent.Where(r => r.Kind == "title" && r.Time >= t.StartedAt && RunClock.SetOf(r.Floor) < RunClock.SetOf(floor)).Sum(r => r.Seconds);
        if (t.Clock.Update(floor, SetTime.TotalSeconds)) plugin.ConfigService.Save();
    }

    public bool Transformed => GameActions.Transformed;

    /// <summary>The transformation we're in (Rage, Lust, Resolution), for the overlay; null when not transformed.</summary>
    public Pomander? Transformation => CurrentTransformation;
}
