using AutoPalace.Dungeons;
using AutoPalace.Game;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Engine;

/// <summary>
/// How far the Cairn of Passage is from opening. The director's progress isn't a share but a stage: 0, then 3, 5, 6,
/// 7... one step per kill, and 11 (open) on the kill that reaches the floor's hidden quota. The quota is drawn at random:
/// of 20 floors measured, one opened at 3 kills, four at 4, twelve at 5 and three at 6, with no link to how many
/// monsters the floor had nor to Flight. So the gauge counts kills against the most a
/// Cairn has needed, with the stretch from the third kill marked as where it can open. Each opening is logged.
/// </summary>
public sealed partial class Runner
{
    private int passageSeen = -1;
    private int passageFloor;
    private int passageKills;
    // What the floor looked like early on, to learn what the quota depends on: the most enemies in sight in the first
    // 15 s (nearly all of a floor's monsters are in the object table within seconds), and the effects on the floor.
    private int passageEnemiesAtStart;
    private string passageEffects = string.Empty;

    /// <summary>The most kills a Cairn can need: 8. The stage climbs a notch a kill (3, 5, 6, 7... or 2, 4, 6, 7...) and the
    /// 8th kill reaches 11 either way; a random quota opens it earlier (3-7 seen).</summary>
    public int CairnQuota { get; private set; } = 8;

    /// <summary>The fewest kills a Cairn has been seen to open at.</summary>
    public const int CairnQuotaMin = 2;

    /// <summary>Kills counted toward this floor's Cairn, from the director's stage (0, 3, 5, 6, 7...).</summary>
    public int CairnKills => passageKills;

    private static int KillsAtStage(int stage) => stage <= 0 ? 0 : stage <= 3 ? 1 : stage - 3;

    private const int PassageOpen = 11;

    // The monsters killed since the Cairn last moved. Floors 51-59 (DRK) settled it: every kind moves it the same,
    // kill 1 -> 3, 2 -> 5, 3 -> 6, then +1 a kill (41-50 went 2, 4, 6, 7), whatever died. Kept in the log anyway.
    private readonly List<(string Name, uint BaseId, DateTime At)> killsSinceStep = [];

    private void NoteKill(Dalamud.Game.ClientState.Objects.Types.IBattleNpc npc, DateTime now)
        => killsSinceStep.Add((npc.En(), npc.BaseId, now));

    private void TrackPassage()
    {
        if (!Snap.InPalace || Snap.IsBossFloor || floor == 0) return;
        if (passageFloor != floor) { passageFloor = floor; passageSeen = -1; passageKills = 0; passageEnemiesAtStart = 0; passageEffects = string.Empty; killsSinceStep.Clear(); }
        if (FloorTime < TimeSpan.FromSeconds(15))
        {
            var seen = Plugin.ObjectTable.OfType<Dalamud.Game.ClientState.Objects.Types.IBattleNpc>()
                .Count(n => Game.GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0);
            passageEnemiesAtStart = Math.Max(passageEnemiesAtStart, seen);
            passageEffects = string.Join(", ", FloorEffects());
        }
        var p = Snap.PassageProgress;
        if (p == passageSeen) return;
        // Opening: the kill that did it was one more than the last stage counted.
        if (p >= PassageOpen && passageSeen >= 0 && passageSeen < PassageOpen)
        {
            var needed = Math.Clamp(passageKills + Math.Max(1, killsSinceStep.Count), 1, 12);
            CairnQuota = Math.Max(CairnQuota, needed);
            passageKills = needed;
            Plugin.Log.Info("Floor {Floor}: Cairn opened at kill {Quota} (recorded kills {Kills}, enemies at start {Enemies}, "
                            + "{Seconds:F0}s in, effects: {Effects})", floor, needed, record?.Kills ?? 0, passageEnemiesAtStart,
                            FloorTime.TotalSeconds, passageEffects.Length > 0 ? passageEffects : "none");
            Explain($"The {Dungeon.Current.PassageName} is open: enough kills on this floor.");
        }
        // One step a kill, two kills in one tick jump the stage further: whichever says more.
        else if (p < PassageOpen) passageKills = Math.Max(passageSeen >= 0 ? passageKills + 1 : 0, KillsAtStage(p));
        if (passageSeen >= 0 && p > passageSeen)
        {
            var who = killsSinceStep.Count > 0 ? string.Join(" + ", killsSinceStep.Select(k => $"{k.Name} ({k.BaseId})")) : "no kill seen";
            Plugin.Log.Info("Floor {Floor}: Cairn +{Step} ({From} -> {To}) from {Who}", floor, p - passageSeen, passageSeen, p, who);
        }
        killsSinceStep.Clear();
        passageSeen = p;
        // The Cairn's count is the game's own: never fewer kills on the record than it says.
        if (record != null) record.Kills = Math.Max(record.Kills, passageKills);
        Plugin.Log.Info("Floor {Floor}: Cairn progress {Progress}/{Open} after {Kills} kills", floor, p, PassageOpen, record?.Kills ?? 0);
    }

    /// <summary>For the overlay: the Cairn's state on this floor.</summary>
    public string? PassageLine
    {
        get
        {
            if (!Snap.InPalace || Snap.IsBossFloor || floor == 0) return null;
            return Snap.PassageActive ? $"{Dungeon.Current.PassageName} open" : $"{Dungeon.Current.PassageName} {passageKills} kills";
        }
    }
}
