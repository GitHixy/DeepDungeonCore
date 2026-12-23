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
        if (Config.DeadlyCasts.ContainsKey(lastEnemyCastId)) return;
        Config.DeadlyCasts[lastEnemyCastId] = lastEnemyCastName;
        plugin.ConfigService.Save();
        Note($"Floor {floor}: we died as {lastEnemyCastName} landed; next time the invulnerability goes up before it.");
    }

    /// <summary>
    /// Only when the hit could actually take what's left (not for a small hit at high HP): its
    /// measured share (here or by other installations) within 10% of the HP left, or, not measured, HP under 70%.
    /// </summary>
    private bool WorthInvuln(IBattleNpc caster, uint castId, string castName)
    {
        var hp = GameActions.HpRatio;
        var share = Math.Max(Brain.ExpectedHit(castName), Learning.Bestiary.ExpectedShare(castId));
        if (floor > 100 && castName.Equals("Final Sting", StringComparison.OrdinalIgnoreCase)) share = Math.Max(share, 0.7);
        // One to hide from does nothing behind a wall or out of range, and all of it in the open: the average of the two fits neither.
        if (Learning.Bestiary.Ability(castId) is { HideFrom: true } && GameActions.Player is { } me)
        {
            if (OutOfItsWay(caster.Position, me.Position, castId)) return false;
            share = Math.Max(share, floor >= Dungeon.Current.AreasKillFrom ? 1.5 : Brain.WorstHit(castName));
        }
        // Rampart (20%) and the big one (30-40%) already up take their share off first: often a defensive is enough.
        var player = GameActions.Player;
        if (player != null && player.ClassJob.Value.Role == 1)
        {
            var (_, _, bigStatus) = TankKit(player.ClassJob.RowId);
            if (GameActions.HasStatus(RampartStatus)) share *= 0.8;
            if (bigStatus != 0 && GameActions.HasStatus(bigStatus)) share *= 0.7;
        }
        return share > 0 ? share >= hp - 0.1 : hp < 0.7f;
    }

    private void LastStand(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead) return;
        var player0 = GameActions.Player;
        if (player0 == null) return;

        IBattleNpc? deadly = null;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsCasting || n.CastActionId == 0) continue;
            if (System.Numerics.Vector3.Distance(n.Position, player0.Position) > Math.Max(40f, HideRadius(n.CastActionId))) continue;
            // Just interrupted or stunned: the cast lingers a moment but won't land, and the invulnerability would go
            // for nothing.
            if (n.GameObjectId == lastControlledId && now - lastControl < TimeSpan.FromSeconds(2.5)) continue;
            lastEnemyCastId = n.CastActionId;
            lastEnemyCastSeen = now;
            if (lastEnemyCastName.Length == 0 || !lastEnemyCastName.Equals(ActionName(n.CastActionId)))
                lastEnemyCastName = ActionName(n.CastActionId);
            // One to hide from counts whatever its average says: WorthInvuln asks for its worst.
            if ((Config.DeadlyCasts.ContainsKey(n.CastActionId) || KnownDeadly(lastEnemyCastName) || LearnedLethal(lastEnemyCastName)
                 || Learning.Bestiary.Ability(n.CastActionId) is { HideFrom: true }
                 || (Learning.Bestiary.ExpectedShare(n.CastActionId) is var book && book >= 0.5 && book >= GameActions.HpRatio - 0.02)) && n.TotalCastTime - n.CurrentCastTime < 2f
                && WorthInvuln(n, n.CastActionId, lastEnemyCastName))
                deadly = n;
        }

        // Scream with an add up: the add's Tornado (72-100% of max HP) follows under Fear, when nothing can be used.
        // The invulnerability goes up in the last two seconds of the Scream cast, unless the defensives already
        // up leave the Tornado short of what we have.
        string? tornadoNote = null;
        if (deadly == null && ScreamWithAddUp(out var screamLeft) is { } tornadoAdd && screamLeft < 2f)
        {
            // Measured at 93% of max HP with Rampart up, so about 115% before it: the defensives alone never hold it.
            var share = 1.15;
            if (player0.ClassJob.Value.Role == 1)
            {
                var (_, _, bigStatus) = TankKit(player0.ClassJob.RowId);
                if (GameActions.HasStatus(RampartStatus)) share *= 0.8;
                if (bigStatus != 0 && GameActions.HasStatus(bigStatus)) share *= 0.7;
            }
            if (share >= GameActions.HpRatio - 0.1)
                tornadoNote = $"Floor {floor}: Scream with {tornadoAdd} still up, its Tornado follows under Fear: invulnerability up now.";
        }

        if (deadly == null && tornadoNote == null && GameActions.HpRatio >= 0.2f) return;
        if (now - lastStandAt < TimeSpan.FromSeconds(3)) return;
        var player = GameActions.Player;
        if (player == null) return;
        var action = InvulnFor(player.ClassJob.RowId, player.Level);
        if (action == 0) return;
        var am = ActionManager.Instance();
        if (am == null || am->GetActionStatus(ActionType.Action, action) != 0) return;
        lastStandAt = now;
        if (am->UseAction(ActionType.Action, action, player.GameObjectId))
            Note(tornadoNote != null ? tornadoNote
                : deadly != null
                ? $"Floor {floor}: {ActionName(deadly.CastActionId)} is about to land, invulnerability up."
                : $"Floor {floor}: HP {GameActions.HpRatio:P0}, last stand: invulnerability up.");
    }
}
