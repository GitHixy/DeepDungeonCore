using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// The community atlas at work (Learning/Atlas.cs) and the floor's real corridors.
/// - Corridors: vnavmesh knows every corridor a floor could have, the floor has only some (a path can lead
///   into a wall where a corridor isn't). Each leg of a planned path is checked against the game's own
///   collision, where a closed corridor is a wall: a path through one is planned again through the open doors.
/// - Walking distance: a monster behind a wall counts as farther away than the straight line says.
/// - Nothing in sight and the Cairn closed: off to the nearest spot where monsters usually stand.
/// - The overlay says whether the floor is known (how many times the community recorded it).
/// </summary>
public sealed partial class Runner
{
    // ------------------------------------------------------------------ corridors

    /// <summary>
    /// True when a leg of <paramref name="path"/> runs into the wall of a closed corridor. Where they aren't known, the
    /// rays tell, and take some door frames for walls: the ray down its middle and one beside it both stop
    /// short. A corner the path hugs stops one ray, a wall across the way stops them all. Stairs are skipped.
    /// </summary>
    private static bool PathHitsWall(Vector3 start, IReadOnlyList<Vector3> path, out Vector3 at)
    {
        at = default;
        var a = start;
        if (ClosedCorridors.Known)
        {
            foreach (var b in path)
            {
                if (ClosedCorridors.Between(a, b, ClosedCorridors.Current))
                {
                    var way = Vector3.Normalize(new Vector3(b.X - a.X, 0, b.Z - a.Z));
                    at = a + way * ClosedCorridors.Room(a, way, Vector3.Distance(a, b), ClosedCorridors.Current);
                    return true;
                }
                a = b;
            }
            return false;
        }
        foreach (var b in path)
        {
            var d = b - a;
            var rise = MathF.Abs(d.Y);
            d.Y = 0;
            var len = d.Length();
            if (len > 2f && rise < 1.5f)
            {
                var dir = d / len;
                var side = new Vector3(-dir.Z, 0, dir.X) * 0.35f;
                var reach = len - 0.8f;
                var mid = Walls.Clearance(a, dir, reach);
                if (mid > 1f && mid < reach - 0.05f)
                {
                    // A wall across the way stops all three rays at about the same distance; the corner of a door
                    // frame the path cuts stops one or two.
                    var l = Walls.Clearance(a + side, dir, reach);
                    var r = Walls.Clearance(a - side, dir, reach);
                    if (MathF.Abs(l - mid) < 1.5f && MathF.Abs(r - mid) < 1.5f)
                    {
                        at = a + dir * mid;
                        Plugin.Log.Debug("Path wall: leg {Len:F1} y from {X:F0},{Z:F0}, stopped at {Mid:F1} (sides {L:F1}, {R:F1})", len, a.X, a.Z, mid, l, r);
                        return true;
                    }
                }
            }
            a = b;
        }
        return false;
    }

    /// <summary>
    /// The middle of each room between ours and the goal's, by the open doors; for the room next door, the door. Empty for
    /// our own room and when the rooms aren't known.
    /// </summary>
    private List<Vector3> RoomsOnTheWay(Vector3 goal, float height)
    {
        var rooms = mapRecorder.Rooms;
        if (rooms.Count < 25 || mapRecorder.Room is not (>= 0 and < 25 and var mine)) return [];
        var passage = Snap.PassageActive ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) : null;
        var flat = new Vector2(goal.X, goal.Z);
        var known = Enumerable.Range(0, 25).Where(r => rooms[r] != 0 && mapRecorder.Middle(r) != null).ToList();
        if (known.Count == 0) return [];
        var last = passage != null && GameActions.FlatDistance(passage.Position, goal) < 3f && known.Exists(r => (rooms[r] & 32) != 0)
            ? known.Find(r => (rooms[r] & 32) != 0)
            : known.MinBy(r => Vector2.Distance(mapRecorder.Middle(r)!.Value, flat));
        var way = CairnGrid.Way(rooms, mine, last);
        var middles = way.Count == 1
            ? [(mapRecorder.Middle(mine)!.Value + mapRecorder.Middle(last)!.Value) / 2]
            : way.SkipLast(1).Select(r => mapRecorder.Middle(r)!.Value).ToList();
        var stops = new List<Vector3>();
        foreach (var m in middles)
        {
            if (Navmesh.Near(new Vector3(m.X, height, m.Y), 25f) is not { } stop) return [];
            stops.Add(stop);
        }
        if (stops.Count > 0)
            Plugin.Log.Debug("Floor {Floor}: a closed corridor on the way to {What}, planning through rooms {Rooms}", floor, safeWhat,
                string.Join(" > ", way));
        return stops;
    }

    /// <summary>A path to the walk's goal, by way of the rooms it goes through once those are set, around one circle if given.</summary>
    private Task<List<Vector3>>? PlanWay(Vector3 from, Vector3? avoid = null, float radius = 0)
    {
        if (safeRooms.Count == 0) return Navmesh.Pathfind(from, safeGoal, avoid, radius);
        var legs = new List<Task<List<Vector3>>>();
        foreach (var stop in safeRooms.Append(safeGoal))
        {
            if (Navmesh.Pathfind(from, stop, avoid, radius) is not { } leg) return null;
            legs.Add(leg);
            from = stop;
        }
        return Join(legs);

        // A leg without a path is no path.
        static async Task<List<Vector3>> Join(List<Task<List<Vector3>>> legs)
        {
            var parts = await Task.WhenAll(legs).ConfigureAwait(false);
            return parts.Any(p => p.Count == 0) ? [] : parts.SelectMany(p => p).ToList();
        }
    }

    private int wallPathFloor;
    private readonly HashSet<string> wallPathNoted = [];

    /// <summary>A path SafeMoveTo planned goes through a wall: noted once per goal and floor.</summary>
    private void NoteWallPath(string what, Vector3 at)
    {
        if (wallPathFloor != floor) { wallPathFloor = floor; wallPathNoted.Clear(); }
        if (wallPathNoted.Add(what))
            Note($"Floor {floor}: {Navmesh.Name}'s way to {what} runs into a wall at {at.X:F0},{at.Z:F0} (a corridor this floor doesn't have), not walking it.");
    }

    // ------------------------------------------------------------------ walking distance

    /// <summary>
    /// How far <paramref name="n"/> is on foot, roughly: the straight line, half as far again plus 10 y when a wall
    /// stands across it (the game's collision, one ray). Not vnavmesh's path: every question to vnavmesh counts as
    /// "pathfinding in progress", which kept the walk there from starting (floors 63-64: stood still 25 s, gave up).
    /// </summary>
    private static float WalkDistance(IGameObject n, Vector3 from)
    {
        var straight = Vector3.Distance(n.Position, from);
        if (straight < 3f) return straight;
        var open = Walls.Clearance(from, n.Position - from, straight) >= straight - 2f;
        return open ? straight : straight * 1.5f + 10f;
    }

    // ------------------------------------------------------------------ the overlay

    private DateTime atlasBadgeAt = DateTime.MinValue;
    private (string Label, int Level, string Tip)? atlasBadge;

    /// <summary>
    /// For the overlay: is this floor known? Level 2 known (recorded at least <see cref="Atlas.KnownAfter"/> times with
    /// this layout), 1 seen a few times, 0 new, -1 no atlas yet (downloading or offline).
    /// </summary>
    public unsafe (string Label, int Level, string Tip)? AtlasBadge
    {
        get
        {
            if (!Snap.InPalace || Snap.IsBossFloor) return null;
            var now = DateTime.UtcNow;
            if (now - atlasBadgeAt < TimeSpan.FromSeconds(1)) return atlasBadge;
            atlasBadgeAt = now;
            var t = Atlas.For(GameActions.Territory);
            var dd = Palace.Director;
            if (dd == null) return atlasBadge = null;
            if (t == null)
                return atlasBadge = ("Atlas --", -1, "The community atlas for these floors isn't here yet (downloading, or offline).");
            var same = Atlas.LayoutMaps(t, dd->ActiveLayoutIndex, dd->LayoutInitializationType);
            var level = same >= Atlas.KnownAfter ? 2 : same > 0 ? 1 : 0;
            var label = level switch { 2 => $"Known x{same}", 1 => $"Seen x{same}", _ => "New floor" };
            var tip = $"Community atlas: floors {(int)((Snap.Floor - 1) / 10) * 10 + 1}-{(int)((Snap.Floor - 1) / 10) * 10 + 10} recorded {t.Maps} times, "
                      + $"this floor's layout ({dd->ActiveLayoutIndex}-{dd->LayoutInitializationType}, one of three for these floors) {same} times. "
                      + $"{t.Spots.Count} spots where monsters stand, {t.Cairns.Count} {Dungeon.Current.PassageName} spots. "
                      + $"Downloaded {t.Fetched.ToLocalTime():HH:mm}; every floor played adds to it, refreshed every two hours.";
            return atlasBadge = (label, level, tip);
        }
    }

    // ------------------------------------------------------------------ nothing in sight

    private readonly List<Vector2> lookedAt = [];
    private int lookFloor;
    private DateTime nothingSince = DateTime.MinValue;
    private Vector2? lookGoal;
    private bool lookAsked;
    private int lookRefused;
    private DateTime lookWalkAt = DateTime.MinValue;

    /// <summary>
    /// Out of combat with the Cairn still closed and no monster anywhere in sight for 8 s: walk to the nearest spot
    /// where the atlas says monsters usually stand and we haven't been near yet. True while walking there.
    /// </summary>
    private bool AtlasLookout(DateTime now, Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        if (lookFloor != floor) { lookFloor = floor; lookedAt.Clear(); EndLookout(); lookRefused = 0; nothingSince = DateTime.MinValue; }
        var me = new Vector2(player.Position.X, player.Position.Z);
        // Everything within 20 y of where we've been counts as looked at.
        if (lookedAt.Count == 0 || lookedAt.All(p => Vector2.Distance(p, me) > 8f)) lookedAt.Add(me);

        var anyone = Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable);
        if (anyone || Snap.PassageActive || Snap.IsBossFloor || GameActions.InCombat || Plan == null)
        {
            nothingSince = DateTime.MinValue;
            EndLookout();
            return false;
        }
        if (nothingSince == DateTime.MinValue) nothingSince = now;
        if (now - nothingSince < TimeSpan.FromSeconds(8)) return false;
        // Three spots with no way there: they're all past the same closed corridor. The stuck handling goes by the
        // floor's own map, to a room not seen yet.
        if (lookRefused >= 3) { EndLookout(); return false; }

        var t = Atlas.For(GameActions.Territory);
        if (t == null) return false;
        if (lookGoal is { } g && Vector2.Distance(g, me) < 12f) lookGoal = null;
        if (lookGoal == null)
        {
            var pick = t.Spots
                .Where(s => s.Floors >= 3 && !s.Names.Any(id => Bestiary.IsDangerous(id, floor))
                            && lookedAt.All(p => Vector2.Distance(p, s.Pos) > 20f))
                .Select(s => (s, d: Vector2.Distance(s.Pos, me)))
                .Where(x => x.d < 120f)
                .OrderBy(x => x.d - MathF.Min(x.s.Floors, 30) * 0.5f)
                .Select(x => (Atlas.Spot?)x.s)
                .FirstOrDefault();
            if (pick == null) { Halt("atlas", false); return false; }
            lookGoal = pick.Pos;
            lookAsked = false;
            Note($"Floor {floor}: nothing in sight and the {Dungeon.Current.PassageName} still closed, off to where monsters usually stand ({pick.Floors} floors had one there, {Vector2.Distance(pick.Pos, me):F0} y).");
        }
        SetStep(Phase.Exploring, $"Floor {floor}: looking where monsters usually stand");
        Halt("atlas", true);
        watchSince = DateTime.MinValue;
        if (!Navmesh.Busy && !SafeNavBusy && safeWaitFor == null && now - lookWalkAt > TimeSpan.FromSeconds(2))
        {
            lookWalkAt = now;
            var goal = OffTraps(new Vector3(lookGoal!.Value.X, player.Position.Y, lookGoal.Value.Y));
            // No way there: the answer comes after the walk was asked for.
            if ((lookAsked && safeOptionalFailed) || !SafeMoveTo(goal, "where monsters usually stand", now, optional: true, nothingElse: lookRefused > 0))
            {
                lookedAt.Add(lookGoal.Value);
                lookGoal = null;
                lookRefused++;
            }
            else lookAsked = true;
        }
        return true;
    }

    private void EndLookout()
    {
        // Whether or not there's a goal: the last one refused leaves none, and VBM paused.
        lookGoal = null;
        Halt("atlas", false);
    }

    // ------------------------------------------------------------------ the Cairn, before we see it

    // The guess is a direction more than a spot: the Cairn lands a median 22 y from it one room away, 44 y three away.
    private int cairnGuessFloor;
    private int cairnGuessFrom = -1;
    private Vector3? cairnGuess;
    private bool cairnGuessChecked;
    private DateTime cairnGuessStart;

    /// <summary>
    /// Where the Cairn of Passage should be while it isn't in sight. The director marks its room from the start
    /// (before we've seen it); the grid gives roughly where that room is from
    /// ours, and the atlas's nearest Cairn spot the exact place. Null when the Cairn is in sight or nothing is known.
    /// </summary>
    private unsafe Vector3? PredictedCairn(Vector3 me)
    {
        if (cairnGuessFloor != floor) { cairnGuessFloor = floor; cairnGuessFrom = -1; cairnGuess = null; cairnGuessChecked = false; cairnGuessStart = DateTime.UtcNow; }
        // Not in the first seconds: floor 63 worked it out from where we stood on the floor before (608 y off).
        if (DateTime.UtcNow - cairnGuessStart < TimeSpan.FromSeconds(3)) return null;
        var seen = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
        if (seen != null)
        {
            if (!cairnGuessChecked && cairnGuess is { } g)
            {
                cairnGuessChecked = true;
                var off = Vector2.Distance(new Vector2(g.X, g.Z), new Vector2(seen.Position.X, seen.Position.Z));
                Plugin.Log.Info("Floor {Floor}: Cairn seen at {X:F0},{Z:F0}, predicted {Px:F0},{Pz:F0} (off by {Off:F0} y)",
                    floor, seen.Position.X, seen.Position.Z, g.X, g.Z, off);
            }
            return null;
        }
        var dd = Palace.Director;
        if (dd == null) return cairnGuess;
        int passage = -1, mine = -1;
        var rooms = dd->MapData;
        for (var i = 0; i < rooms.Length && i < 25; i++)
            if (rooms[i].HasFlag(FFXIVClientStructs.FFXIV.Client.Game.InstanceContent.InstanceContentDeepDungeon.RoomFlags.Passage)) passage = i;
        var me32 = GameActions.Player?.EntityId ?? 0;
        foreach (var m in dd->Party)
            if (m.EntityId == me32) mine = m.RoomIndex;
        if (passage < 0 || mine < 0 || mine >= 25) return cairnGuess;
        // Worked out again from each new room: the nearer we are, the better the guess.
        if (mine == cairnGuessFrom) return cairnGuess;
        cairnGuessFrom = mine;
        var est = ClosedCorridors.Middle(passage) ?? CairnGrid.Estimate(new Vector2(me.X, me.Z), passage, mine, floor);
        var atlas = Atlas.For(GameActions.Territory);
        // An atlas Cairn spot only when it's the one: close to the guess and no other one near it.
        var (at, snapped) = CairnGrid.Snap(est, atlas?.Cairns.Select(c => c.Pos) ?? []);
        var first = cairnGuess == null;
        cairnGuess = new Vector3(at.X, me.Y, at.Y);
        if (first)
            Note($"Floor {floor}: the {Dungeon.Current.PassageName} is in room {passage}, {CairnGrid.Describe(passage, mine)} of us: "
                 + (snapped ? $"most likely at {at.X:F0},{at.Y:F0} (a {Dungeon.Current.PassageName} spot from the atlas)." : $"about {at.X:F0},{at.Y:F0}."));
        return cairnGuess;
    }
}
