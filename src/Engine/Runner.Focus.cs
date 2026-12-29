using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Two or more monsters on us: who dies first is ours to decide, not VBM's. Its targeting picks the closest enemy
/// every frame (its own source), which made ranged jobs flip and zigzag, and left a Slime alive until it blew up.
/// Here the Focus preset (VBM only picks a target when there's none) goes on and the target
/// is chosen by what the handbook and the bestiary say makes a monster dangerous:
/// - a timed killer close to its mark (the blow-ups are KillBlowUpsInTime's; enrages, draw-ins, Charybdis);
/// - a healer of other monsters (Wamoura, 181-190: "kill the Wamoura first");
/// - one that keeps Frostbite on us with no cast to stop (Okami, Heaven-on-High 72-75);
/// - what hurt us before;
/// - the one that hits hardest for the HP it has left (<see cref="ThreatRule"/>, measured on the players' recordings).
/// Witched monsters (frogs hit for next to nothing) and an Imp under Ice Spikes come last. A new pick needs a clear
/// lead over the current one, so the target doesn't flip.
/// </summary>
public sealed partial class Runner
{
    /// <summary>A monster in combat (with us or anyone).</summary>
    private static bool InFight(IBattleNpc n)
        => (n.StatusFlags & Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat) != 0;

    private static readonly System.Collections.Generic.Dictionary<uint, bool> berserkIds = [];

    /// <summary>A monster hitting half again or twice as hard: Berserk, Physical Damage Up or Damage Up, by name.</summary>
    private static bool IsBerserkStatus(uint statusId)
    {
        if (berserkIds.TryGetValue(statusId, out var yes)) return yes;
        var name = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(statusId)?.Name.ExtractText() ?? string.Empty;
        yes = name.Contains("Berserk", StringComparison.OrdinalIgnoreCase) || name.Contains("Damage Up", StringComparison.OrdinalIgnoreCase);
        berserkIds[statusId] = yes;
        return yes;
    }

    /// <summary>Until when a boss-fight move of ours is running (UpdateBoss leaves it alone).</summary>
    private DateTime ownBossMoveUntil = DateTime.MinValue;

    /// <summary>
    /// A walk of ours in a fight, not one left from before it. A short one starts at once: cancelled in the same tick, it doesn't even turn us
    /// (Cold Feet, looked at both times).
    /// </summary>
    private bool OwnFightMove(DateTime now) => lookingAway || dragHeld || dodgeHeld || steppingOut || closingIn || now <= ownBossMoveUntil;

    /// <summary>A move during a boss fight that UpdateBoss mustn't cancel.</summary>
    private void BossMoveTo(Vector3 goal, float seconds = 4f)
    {
        ownBossMoveUntil = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);
        Navmesh.MoveTo(goal);
    }

    private bool focusPreset;
    private DateTime focusFewSince = DateTime.MinValue;
    private DateTime lastFocusTick = DateTime.MinValue;
    private ulong focusPick;

    /// <summary>The preset VBM should be running now.</summary>
    private string WantedPreset => focusPreset && Vbm.HasFocusPreset ? Ipc.Vbm.FocusName(Config.VbmPreset) : Config.VbmPreset;

    private void FocusOneTarget(DateTime now)
    {
        if (now - lastFocusTick < TimeSpan.FromSeconds(0.25)) return;
        lastFocusTick = now;
        // Pulling one out of a group, or a blow-up to kill: those hold the Focus preset themselves.
        if (lureHeld || focusForced || DungeonHoldsFocus()) return;
        var player = GameActions.Player;
        var on = player != null && !GameActions.IsDead && GameActions.InCombat && !Snap.IsBossFloor
                 && !GameActions.Transformed && Vbm.HasFocusPreset;
        var fight = on
            ? Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable && InFight(n)
                            && n.TargetObjectId == player!.GameObjectId && Vector3.Distance(n.Position, player.Position) < 35f)
                .ToList()
            : [];

        // VBM goes for whoever is closest, asleep or not: with one on us a dodge was enough to shoot at a sleeper. A tank pulls on.
        var from = GameActions.Role == "Tank" ? 2 : 1;
        if (!focusPreset)
        {
            if (fight.Count < from) return;
            SetFocus(true);
            focusFewSince = DateTime.MinValue;
        }
        else if (fight.Count < from)
        {
            // Too few for it: back to VBM's own targeting after a moment, so a third one pulled
            // on the way doesn't flip us straight back.
            if (focusFewSince == DateTime.MinValue) focusFewSince = now;
            if (fight.Count == 0 || now - focusFewSince > TimeSpan.FromSeconds(2)) { SetFocus(false); return; }
        }
        else focusFewSince = DateTime.MinValue;

        if (fight.Count == 0) return;
        var most = fight.Max(ThreatOf);
        var scored = fight.Select(n => (Npc: n, Score: TargetScore(n, player!, now, most))).OrderByDescending(x => x.Score).ToList();
        var best = scored[0];
        // Our pick, not whatever the target is now: something in VBM kept moving the target between two monsters
        // (floors 22 and 33, MCH: every other shot on the other one). The pick holds and is put back.
        var held = scored.FirstOrDefault(x => x.Npc.GameObjectId == focusPick);
        if (held.Npc != null && held.Npc.GameObjectId != best.Npc.GameObjectId)
        {
            // One that blows up or can KO us stays the target until it's dead; anything else needs a clear lead.
            var keep = MustDie(held.Npc) ? !MustDie(best.Npc) || best.Score < held.Score + 15 : best.Score < held.Score + 15;
            if (keep) best = held;
        }
        if (Plugin.TargetManager.Target?.GameObjectId != best.Npc.GameObjectId)
        {
            if (focusPick == best.Npc.GameObjectId && now - lastRetargetNote > TimeSpan.FromSeconds(5))
            {
                lastRetargetNote = now;
                var other = Plugin.TargetManager.Target;
                Plugin.Log.Debug("Floor {Floor}: target moved to {Other} {OtherId:X} ({Dist:F1} y) by someone else, back on {Name} {Id:X} ({BestDist:F1} y); VBM preset {Preset}",
                    floor, other?.En() ?? "nothing", other?.GameObjectId ?? 0,
                    other == null ? 0 : Vector3.Distance(other.Position, player!.Position), best.Npc.En(), best.Npc.GameObjectId,
                    Vector3.Distance(best.Npc.Position, player!.Position), Vbm.ActivePreset ?? "?");
            }
            Plugin.TargetManager.Target = best.Npc;
        }
        if (focusPick != best.Npc.GameObjectId)
        {
            focusPick = best.Npc.GameObjectId;
            Plugin.Log.Debug("Floor {Floor}: {Count} on us, target {Name} ({Score:F0}; {Others})", floor, fight.Count, best.Npc.En(),
                best.Score, string.Join(", ", scored.Where(x => x.Npc.GameObjectId != best.Npc.GameObjectId).Select(x => $"{x.Npc.En()} {x.Score:F0}")));
        }
    }

    private DateTime lastRetargetNote = DateTime.MinValue;

    /// <summary>A monster that must die before anything else: it blows up, heals the others, or can knock us out.</summary>
    private bool MustDie(IBattleNpc n)
    {
        if (n.StatusList.Any(st => Ids.Disabling.Contains(st.StatusId))) return false;
        if (IsRepeatingStinger(n) || Brain.IsDangerous(n.BaseId)) return true;
        var beast = Bestiary.Get(n.NameId, floor);
        return beast != null && (beast.Abilities.Any(a => a.AfterPullSeconds > 0 || a.InstantFrostbite
            || a.Note.Contains("heals another", StringComparison.OrdinalIgnoreCase)));
    }

    private static float ThreatOf(IBattleNpc n) => ThreatRule.Worth(MonsterThreat.Of(n.NameId), n.CurrentHp);

    /// <summary>How urgently this monster should die. <paramref name="mostThreat"/>: the highest <see cref="ThreatOf"/> in the fight.</summary>
    private float TargetScore(IBattleNpc n, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, DateTime now, float mostThreat)
    {
        var s = 0f;
        if (n.StatusList.Any(st => Ids.Disabling.Contains(st.StatusId))) s -= 100;   // witched: next to no damage
        if (HasIceSpikes(n) && PhysicalAttacker(player)) s -= 80;
        if (n.StatusList.Any(st => st.StatusId != 0 && IsBerserkStatus(st.StatusId))) s += 25;
        if (IsRepeatingStinger(n)) s += 90;                                                      // Final Sting

        var beast = Bestiary.Get(n.NameId, floor);
        if (beast != null)
        {
            if (beast.Abilities.Any(a => a.Note.Contains("heals another", StringComparison.OrdinalIgnoreCase))) s += 70;
            if (beast.Abilities.Any(a => a.InstantFrostbite)) s += 45;
            // On a timer: the closer to the mark, the sooner it must die.
            var timed = beast.Abilities.Where(a => a.AfterPullSeconds > 0).Select(a => a.AfterPullSeconds - SecondsInFight(n, now))
                .Where(l => l > -5).DefaultIfEmpty(double.MaxValue).Min();
            if (timed < 25) s += 60 - (float)Math.Max(0, timed);
            if (beast.Abilities.Any(a => a.KeepsInterrupt)) s += 15;
            // Its enrage has begun, again and again until it's dead (the Grudge's Crystalline Stingers, half of a tank's HP).
            if (n.MaxHp > 0 && beast.Abilities.Any(a => !a.HideFrom && InterruptRule.KillFirst((float)n.CurrentHp / n.MaxHp, a.EnrageAt, a.Inescapable))) s += 60;
            s += beast.Danger * 5;
        }
        if (Brain.IsDangerous(n.BaseId)) s += 25;
        if (KeptAtRange(n))
        {
            // Anything else on us first, and of two the one our ranged attack reaches: held on the far one we hit neither.
            s -= 20;
            if (Vector3.Distance(n.Position, player.Position) - n.HitboxRadius > 19f) s -= 40;
        }
        if (MustDie(n)) s += 40;   // blow-ups, healers, KO hitters first

        s += ThreatRule.Score(ThreatOf(n), mostThreat);
        // A little for the one already in reach.
        s -= 0.4f * Math.Max(0, Vector3.Distance(n.Position, player.Position) - n.HitboxRadius - 5f);
        return s;
    }

    private void SetFocus(bool want)
    {
        if (focusPreset == want) return;
        focusPreset = want;
        if (!want) focusPick = 0;
        if (!Halted) Vbm.ActivatePreset(WantedPreset);
        Plugin.Log.Debug("Floor {Floor}: VBM targeting {Mode}", floor, want ? "held on one target" : "back to its own");
    }
}
