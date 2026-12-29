using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Tanks carry an invulnerability that VBM's solo rotation doesn't reach for when HP runs out (a long boss
/// fight can wear a tank down with it never used).
/// Below 20% HP in a fight, the job's invulnerability goes up if it's ready.
/// </summary>
public sealed unsafe partial class Runner
{
    private DateTime lastStandAt = DateTime.MinValue;

    private static uint InvulnFor(uint job, int level) => job switch
    {
        19 when level >= 50 => 30,      // Paladin: Hallowed Ground
        21 when level >= 42 => 43,      // Warrior: Holmgang
        32 when level >= 50 => 3638,    // Dark Knight: Living Dead
        37 when level >= 50 => 16152,   // Gunbreaker: Superbolide
        _ => 0,
    };

    // The last enemy cast seen in a fight, to learn what killed us: a one-hit death from above 30% never sets off
    // the low-HP alarm.
    private uint lastEnemyCastId;
    private string lastEnemyCastName = string.Empty;
    private DateTime lastEnemyCastSeen = DateTime.MinValue;
    private float lastEnemyCastLeft;

    /// <summary>
    /// Casts known to end a solo run before we ever die to them. Gudanna (floor 80) casts Ecliptic
    /// Meteor when nearly dead and it wipes us unless he dies first.
    /// </summary>
    private static readonly string[] DeadlyCastNames = ["Ecliptic Meteor", "Massive Burst", "Rotten Stench", "Scalding Scolding"];

    private static bool KnownDeadly(string name)
        => DeadlyCastNames.Any(d => name.Equals(d, StringComparison.OrdinalIgnoreCase));

    private static string ActionName(uint id)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English)
            .GetRowOrDefault(id)?.Name.ExtractText() ?? $"action {id}";

    /// <summary>Remembers the enemy cast that was going off as we died, so next time the invulnerability goes up first.</summary>
    private void LearnDeadlyCast(DateTime now)
    {
        if (lastEnemyCastId == 0 || now - lastEnemyCastSeen > TimeSpan.FromSeconds(4)) return;
        // Still being cast: something else killed us.
        if (lastEnemyCastLeft > 0.6f || Config.DeadlyCasts.ContainsKey(lastEnemyCastId)) return;
        // Nearly dead already (the invulnerability just over): anything would have.
        if (endedCasts.Any(c => c.Action == lastEnemyCastName && c.HpBefore < 0.15f)) return;
        Config.DeadlyCasts[lastEnemyCastId] = lastEnemyCastName;
        plugin.ConfigService.Save();
        Note($"Floor {floor}: we died as {lastEnemyCastName} landed; next time the invulnerability goes up before it.");
    }

    /// <summary>
    /// Only when the hit could actually take what's left (not for a small hit at high HP): its
    /// measured share (here or by other installations) close to the HP left, or, not measured, HP under 70%.
    /// </summary>
    private bool WorthInvuln(IBattleNpc caster, uint castId, string castName, int onUs)
    {
        var hp = GameActions.HpRatio;
        var share = Math.Max(Brain.ExpectedHit(castName), Learning.Bestiary.ExpectedShare(castId));
        if (floor > 100 && castName.Equals("Final Sting", StringComparison.OrdinalIgnoreCase)) share = Math.Max(share, 0.7);
        // One to hide from does nothing behind a wall or out of range, and all of it in the open: the average of the two fits neither.
        if (Learning.Bestiary.Ability(castId) is { HideFrom: true } && GameActions.Player is { } me)
        {
            // Cast at us alone, a wall isn't enough to go by: the Traverse Gnoll's Maul (Pilgrim's Traverse 81-83) hit from behind one.
            if (OutOfItsWay(caster.Position, me.Position, castId) && !AtOneTarget(castId)) return false;
            // On our way out of it and there before it lands.
            if (dodgeHeld && coverCaster == caster.GameObjectId && hideGoal != null && Navmesh.Following && !AtOneTarget(castId)
                && LastStandRule.ThereInTime(me.Position, hidePath, RunSpeed, CastLeft(caster))) return false;
            share = Math.Max(share, floor >= Dungeon.Current.AreasKillFrom || ThroughWalls(castId) ? 1.5 : Brain.WorstHit(castName));
        }
        // Rampart (20%) and the big one (30-40%) already up take their share off first: often a defensive is enough.
        var player = GameActions.Player;
        if (player != null && player.ClassJob.Value.Role == 1)
        {
            var (_, _, bigStatus) = TankKit(player.ClassJob.RowId, player.Level);
            if (GameActions.HasStatus(RampartStatus)) share *= 0.8;
            if (bigStatus != 0 && GameActions.HasStatus(bigStatus)) share *= 0.7;
        }
        return LastStandRule.Worth(Learning.Bestiary.ExpectedShare(castId), share, hp, onUs);
    }

    /// <summary>
    /// On the deep floors: still in the area as it lands, whatever kept us there, and the hit kills. Where areas kill, what
    /// one took before says little: it's capped by the HP we had. Where one monster is already hard on its own (61-70 of
    /// Pilgrim's Traverse and Heaven-on-High) an area takes 40 to 95% of a tank's HP: only with less than that left.
    /// </summary>
    private bool CaughtBy(IBattleNpc n, System.Numerics.Vector3 at)
    {
        if (!LastStandRule.CaughtKills(floor >= Dungeon.Current.DeepFloor, floor >= Dungeon.Current.HardAloneFrom, GameActions.HpRatio) || Snap.IsBossFloor || AreaOf(n, 0f) is not { StayIn: false } area) return false;
        if (floor < Dungeon.Current.AreasKillFrom && Brain.WorstHit(ActionName(n.CastActionId)) < GameActions.HpRatio - 0.05) return false;
        var walking = dodgeHeld && Navmesh.Busy;
        var then = walking ? DodgeSpot.Along(at, dodgeGoal, CastLeft(n) * RunSpeed) : at;
        return LastStandRule.Caught(CastLeft(n), !area.Safe(at), !area.Safe(then), walking);
    }

    private static bool AtOneTarget(uint castId)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(castId) is { CastType: 1 };

    private void LastStand(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead) return;
        var player0 = GameActions.Player;
        if (player0 == null) return;

        IBattleNpc? deadly = null;
        var phase = BossLastPhase;
        var kept = phase != null && KeepInvulnFor(phase);
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player0.GameObjectId);
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsCasting || n.CastActionId == 0) continue;
            if (System.Numerics.Vector3.Distance(n.Position, player0.Position) > Math.Max(40f, HideRadius(n.CastActionId))) continue;
            // Just interrupted or stunned: the cast lingers a moment but won't land, and the invulnerability would go
            // for nothing.
            if (n.GameObjectId == lastControlledId && now - lastControl < TimeSpan.FromSeconds(2.5)) continue;
            lastEnemyCastId = n.CastActionId;
            lastEnemyCastSeen = now;
            lastEnemyCastLeft = CastLeft(n);
            if (lastEnemyCastName.Length == 0 || !lastEnemyCastName.Equals(ActionName(n.CastActionId)))
                lastEnemyCastName = ActionName(n.CastActionId);
            if (phase != null && lastEnemyCastName.Equals(phase.Cast, StringComparison.OrdinalIgnoreCase))
            {
                lastPhaseBegun = true;
                if (LastPhaseRule.Braces(lastEnemyCastLeft, GameActions.HpRatio)) deadly = n;
                continue;
            }
            if (kept) continue;
            // It does next to nothing to someone standing still.
            if (Learning.Bestiary.Ability(n.CastActionId) is { Pyretic: true }) continue;
            if (CaughtBy(n, player0.Position))
            {
                deadly = n;
                continue;
            }
            // One to hide from counts whatever its average says: WorthInvuln asks for its worst.
            if (((Config.DeadlyCasts.ContainsKey(n.CastActionId) && !IsGaze(n.CastActionId) && !Brain.NeverHurt(lastEnemyCastName)) || KnownDeadly(lastEnemyCastName) || LearnedLethal(lastEnemyCastName)
                 || Learning.Bestiary.Ability(n.CastActionId) is { HideFrom: true }
                 || (Learning.Bestiary.ExpectedShare(n.CastActionId) is var book && book >= 0.5 && book >= GameActions.HpRatio - LastStandRule.Margin(onUs, 0.02))) && n.TotalCastTime - n.CurrentCastTime < 2f
                && WorthInvuln(n, n.CastActionId, lastEnemyCastName, onUs))
                deadly = n;
        }

        string? tornadoNote = null;
        if (deadly == null && TornadoComing(now) is { } add)
            tornadoNote = $"Floor {floor}: Scream with {add} still up, its Tornado follows: invulnerability up now.";

        if (deadly == null && tornadoNote == null && GameActions.HpRatio >= 0.2f) return;
        if (!RaiseInvuln(now)) return;
        Note(tornadoNote != null ? tornadoNote
                : deadly != null
                ? $"Floor {floor}: {ActionName(deadly.CastActionId)} is about to land, invulnerability up."
                : $"Floor {floor}: HP {GameActions.HpRatio:P0}, last stand: invulnerability up.");
    }

    /// <summary>The tanks' invulnerability, if it's ready. True when it went up.</summary>
    private bool RaiseInvuln(DateTime now)
    {
        if (now - lastStandAt < TimeSpan.FromSeconds(3)) return false;
        var player = GameActions.Player;
        if (player == null) return false;
        var action = InvulnFor(player.ClassJob.RowId, player.Level);
        if (action == 0) return false;
        var am = ActionManager.Instance();
        if (am == null || am->GetActionStatus(ActionType.Action, action) != 0) return false;
        if (!am->UseAction(ActionType.Action, action, player.GameObjectId)) return false; // mid-animation: again next time
        lastStandAt = now;
        return true;
    }
}
