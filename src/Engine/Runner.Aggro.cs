using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Sleeping monsters' aggro zones, so our own walks go round them instead of brushing past and
/// waking them (VBM's pathing knows traps and AoEs, not aggro). From NecroLens: about 10 y past the
/// hitbox; Proximity and Sound all round, Sight only in a 90° cone in front.
/// </summary>
public sealed partial class Runner
{
    private const float AggroReach = 10.5f;
    private const float SightHalfAngle = 0.785f; // 45°

    /// <summary>A sleeping enemy, the centre of its zone and how far it reaches.</summary>
    private readonly record struct AggroZone(IBattleNpc Mob, Vector3 Center, float Radius, bool Cone);

    /// <summary>The way out is open and the plan isn't to clear the floor: only the walk there is left.</summary>
    private bool HeadingOut => Snap.PassageActive && Plan is not { FullClear: true };

    private List<AggroZone> SleepingZones(Vector3 from, Vector3 goal)
    {
        var zones = new List<AggroZone>();
        if (GameActions.HasStatus(Ids.Vanished)) return zones;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !GameActions.IsAround(n) || n.CurrentHp == 0 || IsMandragora(n)) continue;
            if ((n.StatusFlags & StatusFlags.InCombat) != 0) continue;
            if (Vector3.Distance(n.Position, from) > 70f) continue;
            if (NeverWake(n))
            {
                // All round, and wider: they patrol, so they may have turned by the time we get there.
                var reach = slipping ? KeepClearRule.Nearest(from, goal, n.Position) - 0.5f : KeepClearRule.WayClear;
                zones.Add(new AggroZone(n, n.Position, Math.Min(reach, KeepClearRule.Clearance(from, n.Position)), false));
                continue;
            }
            // Under Rage nothing else is worth going round: it dies in a couple of hits.
            if (InKillForm) continue;
            // A tank taking packs wants them awake, or the pack stops to kill one at a time: only the monsters
            // that are dangerous, or Wraiths (one at a time), are still gone round. With the way out open no kill is
            // needed any more, and the passage doesn't work in combat: everyone is gone round.
            if (TankPacks && !HeadingOut && !Brain.IsDangerous(n.BaseId) && !IsWraith(n)) continue;
            var aggro = Bestiary.Get(n.NameId, floor)?.Aggro ?? "Proximity";
            var zone = new AggroZone(n, n.Position, n.HitboxRadius + AggroReach, aggro == "Sight" && !GameActions.HidesUntilNear(n));
            // Where we're going or where we stand is already in it: nothing to go round.
            if (InZone(zone, goal) || InZone(zone, from)) continue;
            zones.Add(zone);
        }
        return zones;
    }

    private static bool InZone(AggroZone z, Vector3 p)
    {
        var d = new Vector2(p.X - z.Center.X, p.Z - z.Center.Z);
        var len = d.Length();
        if (len > z.Radius) return false;
        if (!z.Cone || len < 2f) return true;
        var facing = new Vector2(MathF.Sin(z.Mob.Rotation), MathF.Cos(z.Mob.Rotation));
        return Vector2.Dot(d / len, facing) >= MathF.Cos(SightHalfAngle);
    }

    /// <summary>The sleeping monsters a path would wake, nearest first along the way.</summary>
    private List<AggroZone> AggroOnPath(Vector3 from, IReadOnlyList<Vector3> path, Vector3 goal)
    {
        var zones = SleepingZones(from, goal);
        if (zones.Count == 0) return zones;
        var hit = new List<AggroZone>();
        var prev = from;
        foreach (var wp in path)
        {
            var len = Vector3.Distance(prev, wp);
            var steps = Math.Max(1, (int)(len / 1f));
            for (var i = 1; i <= steps && zones.Count > 0; i++)
            {
                var p = Vector3.Lerp(prev, wp, i / (float)steps);
                for (var z = zones.Count - 1; z >= 0; z--)
                {
                    if (!InZone(zones[z], p)) continue;
                    hit.Add(zones[z]);
                    zones.RemoveAt(z);
                }
            }
            prev = wp;
        }
        return hit;
    }
}
