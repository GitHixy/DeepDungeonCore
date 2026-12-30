using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Monsters that blow up once dead: Pilgrim's Traverse's Huldu (71-74) and Dreamer (91-98), two more in Eureka Orthos. The
/// cast starts the moment they die, lasts a few seconds at most and kills at close range. No fight is on any more, and
/// everything else here only looks at the living.
/// </summary>
public sealed unsafe partial class Runner
{
    private ulong deadBlastNoted;

    /// <summary>True while the movement is ours to be away from one.</summary>
    private bool RunFromTheDead(DateTime now, IPlayerCharacter player)
    {
        if (Snap.IsBossFloor || GameActions.Incapacitated) return false;
        var at = player.Position;
        IBattleNpc? dead = null;
        var radius = 0f;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || !n.IsDead || !n.IsCasting || n.CastActionId == 0) continue;
            if (CastRow(n) is not { CastType: 2 or 5, EffectRange: > 0 } a) continue;
            var reaches = DeadBlastRule.Radius(a.CastType, a.EffectRange, n.HitboxRadius);
            if (GameActions.FlatDistance(at, n.Position) > reaches + DeadBlastRule.StandWithin) continue;
            if (dead != null && CastLeft(dead) <= CastLeft(n)) continue;
            (dead, radius) = (n, reaches);
        }
        if (dead == null) return false;

        var gap = GameActions.FlatDistance(at, dead.Position);
        var going = dodgeHeld && dodgeCaster == dead.GameObjectId;
        var living = AreasBeingCast().ConvertAll(a => a.Zone);
        if (gap >= radius && living.All(z => z.Safe(at)))
        {
            // Out of it: VBM would walk to its next monster straight through, and "Disable movement" doesn't stop our preset.
            if (!DeadBlastRule.Stands(going, GameActions.InCombat)) return false;
            HoldFor(dead, at, now, cover: true);
            return true;
        }
        // Not out of it in time, whatever held us up: the emergency invulnerability only looks at the living.
        var kills = DeadBlastRule.KillsWithin(dead.CastActionId, radius);
        var walking = going && Navmesh.Following;
        var then = walking ? DodgeSpot.Along(at, dodgeGoal, CastLeft(dead) * RunSpeed) : at;
        if (LastStandRule.CaughtKills(floor >= Dungeon.Current.DeepFloor, floor >= Dungeon.Current.HardAloneFrom, GameActions.HpRatio)
            && LastStandRule.Caught(CastLeft(dead), gap < kills, GameActions.FlatDistance(then, dead.Position) < kills, walking) && RaiseInvuln(now))
            Note($"Floor {floor}: still next to the {dead.En()} as it blows up, invulnerability up.");
        if (going && Navmesh.Busy && !DodgeStalled(at, now)) return true;

        // All the way out of it, or as far as its worst: past ten yalms the Huldu's does next to nothing.
        var reach = CastLeft(dead) * RunSpeed;
        if ((Out(radius, reach) ?? Out(Math.Min(radius, DeadBlastRule.WorstWithin), float.MaxValue)) is not { } exit) return going;

        safeTask = null;
        safeWaitFor = null;
        roundWalls = null;
        bestPath = null;
        HoldFor(dead, at, now, cover: true);
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        dodgeGoal = exit;
        Navmesh.MoveTo(exit);
        if (deadBlastNoted == dead.GameObjectId) return true;
        deadBlastNoted = dead.GameObjectId;
        Note($"Floor {floor}: the {dead.En()} blows up now that it's dead ({ActionName(dead.CastActionId)}, {CastLeft(dead):F1} s), away from it ({gap:F0} y now, {radius:F0} y wanted).");
        return true;

        Vector3? Out(float far, float within) => DodgeSpot.AmongQuiet(at, [new(dead.Position, far, StayIn: false), .. living], TrapsMatter ? TrapSpots() : [], TrapClearance,
            s => GameActions.FlatDistance(at, s) <= within && !IntoBump(at, s) && Walls.Clear(at, s) && Navmesh.OnMesh(s), Sleepers(at), Math.Min(within, 40f));
    }
}
