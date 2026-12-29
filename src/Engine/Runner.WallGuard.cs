using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace AutoPalace.Engine;

/// <summary>
/// Running into a wall, caught in a second and a half, not five: the game's collision says a wall is right in front
/// (under a yard) and the character hasn't moved. Sixteen rays find where the room is, and vnavmesh walks a few yards
/// that way (towards the Cairn when it's open, otherwise away from the wall), never across a possible trap; the third time
/// at the same spot it walks to another monster instead. Users saw the
/// character walking into walls for minutes with our own walks (combat-walk, vnavmesh) running.
/// </summary>
public sealed partial class Runner
{
    private Vector3 wallPos;
    private DateTime wallSince = DateTime.MinValue;
    private DateTime lastWallEscape = DateTime.MinValue;
    private int wallEscapes;
    private Vector3 wallEscapeFrom;
    private int wallProbeFloor = -1;
    private DateTime wallRestUntil = DateTime.MinValue;
    private Vector3 wallRestAt;

    private DateTime wallReadAt = DateTime.MinValue;
    private float wallRead = -1f;
    private int wallEscapesFloor = -1;

    /// <summary>Wall escapes on this floor (the overlay's AntiStuck badge).</summary>
    public int WallEscapesThisFloor { get; private set; }

    /// <summary>When the last step away from a wall started.</summary>
    public DateTime LastWallEscape => lastWallEscape;

    /// <summary>
    /// For the overlay: the nearest wall around the character (16 rays, up to 10 y), read again every quarter second.
    /// Negative outside the Palace.
    /// </summary>
    public float NearestWall
    {
        get
        {
            var now = DateTime.UtcNow;
            if (now - wallReadAt < TimeSpan.FromSeconds(0.25)) return wallRead;
            wallReadAt = now;
            var player = GameActions.Player;
            wallRead = player == null || !Snap.InPalace ? -1f : Walls.Around(player.Position, null, 10f).Min(r => r.Room);
            return wallRead;
        }
    }

    /// <summary>True when it started a step away from a wall.</summary>
    private bool WallGuard(DateTime now, IPlayerCharacter player)
    {
        var pos = player.Position;
        // Once a floor, the room around us in the log: proof the collision rays see the walls.
        if (wallProbeFloor != floor)
        {
            wallProbeFloor = floor;
            var rays = Walls.Around(pos, null, 30f);
            var sweeps = rays.Select(r => Walls.SweepClearance(pos, r.Dir, 30f)).ToList();
            Plugin.Log.Info("Floor {Floor}: wall rays from the start, room {Min:F1}-{Max:F1} y over 16 directions (swept sphere {SMin:F1}-{SMax:F1} y)",
                floor, rays.Min(r => r.Room), rays.Max(r => r.Room), sweeps.Min(), sweeps.Max());
        }
        if (backingOff || lookingAway || holdingForRecovery || pinnedOnCairn || dodgeHeld || player.IsCasting
            || (GameActions.InCombat && !Navmesh.Busy))
        {
            wallSince = DateTime.MinValue;
            return false;
        }
        if (wallSince == DateTime.MinValue || Vector3.Distance(pos, wallPos) > 0.3f)
        {
            wallPos = pos;
            wallSince = now;
            return false;
        }
        if (now - wallSince < TimeSpan.FromSeconds(1.5) || now - lastWallEscape < TimeSpan.FromSeconds(3)) return false;

        // Opening a coffer or standing at the Cairn, the exit or the hoard: meant to stand there.
        if (Plugin.ObjectTable.Any(o => o.ObjectKind is ObjectKind.Treasure or ObjectKind.EventObj
                                        && Vector3.Distance(o.Position, pos) < 3f))
            return false;
        var facing = new Vector3(MathF.Sin(player.Rotation), 0, MathF.Cos(player.Rotation));
        // Ray and swept sphere: the sphere also sees the corner the character rubs against beside the ray.
        var ahead = Walls.BodyClearance(pos, facing, 3f);
        if (ahead > 1f) return false;

        if (wallEscapesFloor != floor) { wallEscapesFloor = floor; WallEscapesThisFloor = 0; }
        // The same wall again: VBM walks straight back to it after each step. Stepping back again and again (VBM back
        // in every 5 s) cost floors of up to 48 minutes, and the steps were long enough to keep the stuck watch from
        // ever firing. Two steps at the same spot, then VBM's monster is
        // skipped and we walk to another one (or the Cairn); the wall guard rests at that spot for a minute.
        if (now < wallRestUntil && Vector3.Distance(pos, wallRestAt) < 15f) return false;
        var again = now - lastWallEscape < TimeSpan.FromSeconds(45) && Vector3.Distance(pos, wallEscapeFrom) < 15f;
        wallEscapes = again ? wallEscapes + 1 : 0;
        lastWallEscape = now;
        if (!again) wallEscapeFrom = pos;
        wallSince = now;
        // With the exit there to walk to, or in the form for kills, the second time is enough.
        var exitThere = Snap.PassageActive && !GameActions.InCombat && GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) != null;
        var hurry = exitThere || InKillForm;
        if (TrapRule.SameWall(wallEscapes, hurry))
        {
            wallRestUntil = now + TimeSpan.FromSeconds(60);
            wallRestAt = pos;
            wallEscapes = 0;
            Note($"Floor {floor}: the same wall {(hurry ? "twice" : "three times")}, VBM keeps going back to it: walking somewhere else myself.");
            return WalkToAnotherMonster(now, pos) || (!AnyMonsterNear(pos) && WalkToAnotherRoom(now, pos));
        }

        var cairn = Snap.PassageActive ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) : null;
        var prefer = cairn != null ? cairn.Position - pos : -facing;
        var reach = 5f;
        foreach (var (dir, room) in Walls.Around(pos, prefer, reach + 1f))
        {
            if (room < 2.5f || Vector3.Dot(dir, facing) > 0.7f) continue;
            // The ray said open; the swept sphere (the body's width) has the last word on a pillar's edge.
            var body = Walls.SweepClearance(pos, dir, reach + 1f);
            if (body < 2.5f) continue;
            var goal = pos + dir * Math.Min(reach, Math.Min(room, body) - 0.8f);
            if (!StraightLineClear(pos, goal) || !Navmesh.OnMesh(goal)) continue;
            backingOff = true;
            backOffAt = now;
            backOffFrom = pos;
            Halt("back-off", true);
            // In a fight (our own walk running into the wall) the target stays: VBM picks the fight up again from there.
            if (!GameActions.InCombat) ClearTarget();
            if (Navmesh.Busy) Navmesh.Stop();
            Navmesh.MoveTo(goal);
            WallEscapesThisFloor++;
            Plugin.Log.Info("Floor {Floor}: wall {Ahead:F1} y ahead and not moving, stepping {Step:F1} y to the open side ({Room:F0} y of room, try {Try})",
                floor, ahead, Vector3.Distance(pos, goal), room, wallEscapes + 1);
            return true;
        }
        Plugin.Log.Debug("Floor {Floor}: wall {Ahead:F1} y ahead, no open side without a possible trap", floor, ahead);
        return false;
    }
}
