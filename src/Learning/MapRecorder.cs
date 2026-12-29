using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;

namespace AutoPalace.Learning;

/// <summary>
/// What a floor looked like, for the community atlas. Floors are put together from a fixed kit: a 5x5 grid of
/// rooms whose shapes are fixed for each layout, with the connections, the Cairns, the coffers and the
/// monsters drawn each time. Recording the grid, where we walked, and where everything stood, floor after
/// floor and player after player, tells which spots hold what and how long each way takes.
/// Short field names and number arrays: it goes to the site with every floor.
/// </summary>
public sealed class FloorMap
{
    /// <summary>Territory (one per set of ten).</summary>
    public uint T { get; set; }
    /// <summary>The director's ActiveLayoutIndex and LayoutInitializationType.</summary>
    public int L { get; set; }
    public int I { get; set; }
    /// <summary>The 25 rooms' flags (connections N/S/W/E, Return, Passage, Home, Revealed), all seen OR'd.</summary>
    public List<int> R { get; set; } = [];
    /// <summary>The rooms we walked through: [room, seconds since the floor began].</summary>
    public List<float[]> P { get; set; } = [];
    /// <summary>Where each room is: [room, minX, minZ, maxX, maxZ] of where we stood in it.</summary>
    public List<float[]> B { get; set; } = [];
    /// <summary>Monsters: [nameId, x, z, wandered (0/1), fought us (0/1), seconds when first seen].</summary>
    public List<float[]> M { get; set; } = [];
    /// <summary>Objects (Cairns, coffers, traps, hoards...): [baseId, x, z].</summary>
    public List<float[]> O { get; set; } = [];
    /// <summary>The director's coffers: [type, room].</summary>
    public List<int[]> C { get; set; } = [];
    /// <summary>
    /// Monsters that came into a fight we were already in, without being our target: [nameId, how far from us it was
    /// just before (y), how far it had wandered before, seconds into the fight, how many were on us already, seconds
    /// since the floor began]. For fights that grow with nothing pulled in (two became eight).
    /// </summary>
    public List<float[]> J { get; set; } = [];
    /// <summary>The 25 rooms' flags 2 s into the floor: what the director knows before we've walked anywhere.</summary>
    public List<int>? G { get; set; }
    /// <summary>What we held when the floor began: how many of each pomander (its id is the index), and the stones' ids.</summary>
    public List<int>? K { get; set; }
    public List<int>? Q { get; set; }
}

public sealed unsafe class MapRecorder
{
    private const int MaxMobs = 80;
    private const int MaxObjects = 60;

    private FloorMap? map;
    private DateTime start;
    private int lastRoom = -1;
    private readonly int[] flags = new int[25];
    private readonly Dictionary<int, float[]> boxes = [];
    private readonly Dictionary<ulong, (uint NameId, float X, float Z, float Sec, float Wander, bool Fought)> mobs = [];
    private readonly Dictionary<ulong, (uint BaseId, float X, float Z)> objects = [];
    /// <summary>Where each monster last stood out of combat, and how far from us.</summary>
    private readonly Dictionary<ulong, float> freeDist = [];
    private DateTime? fightSince;
    /// <summary>The kind that hides until we're near, and whether each can be targeted: for the log.</summary>
    private readonly Dictionary<ulong, bool> shown = [];
    private readonly Queue<string> joinNotes = new();

    /// <summary>A line for the log for each monster that joined a fight on its own since the last call.</summary>
    public string? TakeJoinNote() => joinNotes.Count > 0 ? joinNotes.Dequeue() : null;

    public void Begin(PalaceSnapshot snap)
    {
        map = new FloorMap { T = GameActions.Territory, K = [.. snap.Pomanders], Q = [.. snap.Stones.Select(s => (int)s)] };
        start = DateTime.UtcNow;
        lastRoom = -1;
        Doorway.Reset();
        Array.Clear(flags);
        boxes.Clear();
        mobs.Clear();
        objects.Clear();
        freeDist.Clear();
        shown.Clear();
        fightSince = null;
        joinNotes.Clear();
        graphLogged = false;
        home = null;
    }

    private bool graphLogged;
    private (int Room, Vector2 At)? home;

    /// <summary>The 25 rooms' flags as seen so far.</summary>
    public IReadOnlyList<int> Rooms => flags;

    /// <summary>The coffers the game lists: kind (3 gold, 2 silver, 1 bronze) and room.</summary>
    public List<(int Kind, int Room)> Coffers => map?.C.Select(c => (c[0], c[1])).ToList() ?? [];

    /// <summary>The rooms we've walked into on this floor.</summary>
    public IEnumerable<int> Walked => map?.P.Select(p => (int)p[0]) ?? [];

    /// <summary>The opening between two rooms we crossed last.</summary>
    public Engine.DoorwayRule Doorway { get; } = new();

    /// <summary>The room we're in, -1 when unknown.</summary>
    public int Room => lastRoom;

    /// <summary>The director doesn't say which room we're in: the floor's map is hidden.</summary>
    public bool RoomHidden { get; private set; }

    /// <summary>The middle of a room, or roughly, measured from where the floor began. Null in the first seconds.</summary>
    public Vector2? Middle(int room) => ClosedCorridors.Middle(room) is { } exact ? exact : home is { } h ? CairnGrid.Estimate(h.At, room, h.Room) : null;

    /// <summary>The 5x5 grid as text: each room's doors (NSWE), P = Passage, R = Return, H = Home, * = revealed.</summary>
    public static string Describe(IReadOnlyList<int> rooms)
    {
        var parts = new List<string>();
        for (var i = 0; i < rooms.Count; i++)
        {
            var f = rooms[i];
            if (f == 0) continue;
            var doors = ((f & 1) != 0 ? "N" : "") + ((f & 2) != 0 ? "S" : "") + ((f & 4) != 0 ? "W" : "") + ((f & 8) != 0 ? "E" : "");
            parts.Add($"{i}:{doors}{((f & 32) != 0 ? "P" : "")}{((f & 16) != 0 ? "R" : "")}{((f & 64) != 0 ? "H" : "")}{((f & 128) != 0 ? "*" : "")}");
        }
        return $"{parts.Count} rooms [{string.Join(" ", parts)}]";
    }

    /// <summary>A few times a second while on a floor.</summary>
    public void Tick(IGameObject player)
    {
        if (map == null) return;
        var sec = (float)(DateTime.UtcNow - start).TotalSeconds;
        try
        {
            var dd = Palace.Director;
            if (dd == null) return;
            map.L = dd->ActiveLayoutIndex;
            map.I = dd->LayoutInitializationType;
            var rooms = dd->MapData;
            for (var i = 0; i < rooms.Length && i < flags.Length; i++)
            {
                var f = (int)rooms[i];
                // Atlas check: what the director knows when, the corridors and the Cairn's room above all.
                var fresh = f & ~flags[i] & (32 | 16 | 64);
                if (fresh != 0 && graphLogged)
                    Plugin.Log.Debug("Floor graph: room {Room} now {What} at {Sec:F0}s", i,
                        ((fresh & 32) != 0 ? "Passage " : "") + ((fresh & 16) != 0 ? "Return " : "") + ((fresh & 64) != 0 ? "Home" : ""), sec);
                flags[i] |= f;
            }

            var room = -1;
            foreach (var m in dd->Party)
                if (m.EntityId == player.EntityId) room = m.RoomIndex;
            // Hidden map: the director gives no room for the whole floor, where we stand does.
            RoomHidden = room is < 0 or >= 25 && sec > 3f && flags.Any(f => f != 0);
            if (RoomHidden) room = ClosedCorridors.RoomAt(new Vector2(player.Position.X, player.Position.Z), flags) ?? -1;
            if (!graphLogged && sec > 2f && flags.Any(f => f != 0))
            {
                graphLogged = true;
                if (room is >= 0 and < 25) home = (room, new Vector2(player.Position.X, player.Position.Z));
                map.G = rooms.ToArray().Select(f => (int)f).ToList();
                Plugin.Log.Info("Floor graph at {Sec:F0}s: {Graph}; we're in room {Room} at {X:F0},{Z:F0}", sec, Describe(flags), room, player.Position.X, player.Position.Z);
                if (Engine.FakeExitRule.OneIsFake(flags)) Plugin.Log.Info("Floor graph: two exits on the map, one of them is a fake");
            }
            if (room >= 0 && room < 25)
            {
                if (room != lastRoom)
                {
                    if (lastRoom >= 0) Doorway.Crossed(room, new Vector2(player.Position.X, player.Position.Z), DateTime.UtcNow);
                    if (lastRoom >= 0)
                        Plugin.Log.Debug("Floor graph: into room {Room} at {X:F0},{Z:F0} ({Sec:F0}s)", room, player.Position.X, player.Position.Z, sec);
                    lastRoom = room;
                    if (map.P.Count < 200) map.P.Add([room, MathF.Round(sec, 1)]);
                }
                var x = player.Position.X;
                var z = player.Position.Z;
                if (boxes.TryGetValue(room, out var b))
                {
                    b[0] = MathF.Min(b[0], x); b[1] = MathF.Min(b[1], z);
                    b[2] = MathF.Max(b[2], x); b[3] = MathF.Max(b[3], z);
                }
                else boxes[room] = [x, z, x, z];
            }

            map.C.Clear();
            foreach (var c in dd->Chests)
                if (c.ChestType != 0) map.C.Add([c.ChestType, c.RoomIndex]);
        }
        catch
        {
            // The director moved under us (floor change): the next floor starts a new map.
        }

        try { Objects(player, sec); }
        catch (Exception ex) { Plugin.Log.Debug("Map recorder: {Error}", ex.Message); }
    }

    private void Objects(IGameObject player, float sec)
    {
        var now = DateTime.UtcNow;
        if (!GameActions.InCombat) fightSince = null;
        else fightSince ??= now;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead
            && n.TargetObjectId == player.GameObjectId && (n.StatusFlags & StatusFlags.InCombat) != 0);
        var ourTarget = (player as ICharacter)?.TargetObjectId ?? 0;
        foreach (var o in Plugin.ObjectTable)
        {
            if (o is IBattleNpc npc)
            {
                if ((!GameActions.IsEnemy(npc) && !GameActions.IsAuspice(npc)) || npc.IsDead || npc.NameId == 0) continue;
                if (GameActions.HidesUntilNear(npc) && (!shown.TryGetValue(npc.GameObjectId, out var could) || could != npc.IsTargetable))
                {
                    shown[npc.GameObjectId] = npc.IsTargetable;
                    Plugin.Log.Debug("{Name}: {State} at {Dist:F0} y, statuses {Statuses}", npc.Name.TextValue, npc.IsTargetable ? "can be targeted" : "hidden",
                        Vector3.Distance(npc.Position, player.Position), string.Join(", ", npc.StatusList.Where(s => s.StatusId != 0).Select(s => s.StatusId)));
                }
                var fought = npc.TargetObjectId == player.GameObjectId && (npc.StatusFlags & StatusFlags.InCombat) != 0;
                var dx = npc.Position.X - player.Position.X;
                var dz = npc.Position.Z - player.Position.Z;
                if ((npc.StatusFlags & StatusFlags.InCombat) == 0) freeDist[npc.GameObjectId] = MathF.Sqrt(dx * dx + dz * dz);
                else if (fought && freeDist.TryGetValue(npc.GameObjectId, out var was) && fightSince is { } since
                         && now - since > TimeSpan.FromSeconds(2) && npc.GameObjectId != ourTarget && onUs >= 2 && map!.J.Count < 40)
                {
                    // Seen out of combat before, now on us in the middle of a fight we didn't pull it into.
                    freeDist.Remove(npc.GameObjectId);
                    var wandered = mobs.TryGetValue(npc.GameObjectId, out var seenAt) ? seenAt.Wander : 0f;
                    var into = (float)(now - since).TotalSeconds;
                    map.J.Add([npc.NameId, MathF.Round(was, 1), MathF.Round(wandered, 1), MathF.Round(into), onUs - 1, MathF.Round(sec)]);
                    joinNotes.Enqueue($"{npc.Name.TextValue} joined the fight on its own from {was:0}y away "
                                      + $"({(wandered > 4f ? $"it had wandered {wandered:0}y" : "it hadn't moved")}), {into:0}s in, {onUs - 1} already on us.");
                }
                if (mobs.TryGetValue(npc.GameObjectId, out var e))
                {
                    // How far it moved from where we first saw it, before any fight: a patrol, not a sleeper.
                    var wander = (npc.StatusFlags & StatusFlags.InCombat) == 0
                        ? MathF.Max(e.Wander, MathF.Sqrt((npc.Position.X - e.X) * (npc.Position.X - e.X) + (npc.Position.Z - e.Z) * (npc.Position.Z - e.Z)))
                        : e.Wander;
                    mobs[npc.GameObjectId] = e with { Wander = wander, Fought = e.Fought || fought };
                }
                else if (mobs.Count < MaxMobs)
                    mobs[npc.GameObjectId] = (npc.NameId, npc.Position.X, npc.Position.Z, sec, 0f, fought);
            }
            else if (o.ObjectKind is ObjectKind.EventObj or ObjectKind.Treasure && o.BaseId != 0
                     && !objects.ContainsKey(o.GameObjectId) && objects.Count < MaxObjects)
                objects[o.GameObjectId] = (o.BaseId, o.Position.X, o.Position.Z);
        }
    }

    /// <summary>The floor is over: the map to send with its record, or null if nothing was seen.</summary>
    public FloorMap? Finish()
    {
        var m = map;
        map = null;
        if (m == null || flags.All(f => f == 0)) return null;
        static float R(float v) => MathF.Round(v, 1);
        m.R = flags.ToList();
        m.B = boxes.OrderBy(b => b.Key).Select(b => new[] { b.Key, R(b.Value[0]), R(b.Value[1]), R(b.Value[2]), R(b.Value[3]) }).ToList();
        m.M = mobs.Values.Select(e => new[] { e.NameId, R(e.X), R(e.Z), e.Wander > 4f ? 1f : 0f, e.Fought ? 1f : 0f, MathF.Round(e.Sec) }).ToList();
        m.O = objects.Values.Select(e => new[] { e.BaseId, R(e.X), R(e.Z) }).ToList();
        return m;
    }
}
