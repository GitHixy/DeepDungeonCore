using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Plugin.Ipc;

namespace AutoPalace.Ipc;

/// <summary>What walks the character: Mapping the Realm, or vnavmesh. Both answer to vnavmesh's calls.</summary>
public sealed class Navmesh
{
    private readonly ICallGateSubscriber<bool> isReady;
    private readonly ICallGateSubscriber<float> buildProgress;
    private readonly ICallGateSubscriber<Vector3, bool, bool> pathfindAndMoveTo;
    private readonly ICallGateSubscriber<bool> pathfindInProgress;
    private readonly ICallGateSubscriber<bool> pathIsRunning;
    private readonly ICallGateSubscriber<object> pathStop;
    private readonly ICallGateSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>> pathfind;
    private readonly ICallGateSubscriber<Vector3, Vector3, bool, Vector3, float, Task<List<Vector3>>> pathfindAvoid;
    private readonly ICallGateSubscriber<List<Vector3>, bool, object> pathMoveTo;

    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> nearestPoint;
    private readonly ICallGateSubscriber<(uint Territory, bool Ground, bool Flight, bool Jumps, bool Building, float Progress)> meshStatus;

    private readonly ICallGateSubscriber<uint, object?, Task> pathToNpc;
    private readonly ICallGateSubscriber<bool> travelling;
    private readonly ICallGateSubscriber<(string Code, string Message, string Report)> travelFailure;

    /// <summary>The one in use, as players know it.</summary>
    public string Name { get; internal set; } = "Mapping the Realm";

    /// <summary>The same for a badge.</summary>
    public string ShortName => Name == "vnavmesh" ? "vnav" : "MTR";

    public Navmesh()
    {
        var pi = Plugin.PluginInterface;
        isReady = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
        buildProgress = pi.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
        pathfindAndMoveTo = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
        pathfindInProgress = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
        pathIsRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        pathStop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
        pathfind = pi.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind");
        pathfindAvoid = pi.GetIpcSubscriber<Vector3, Vector3, bool, Vector3, float, Task<List<Vector3>>>("vnavmesh.Nav.PathfindAvoid");
        pathMoveTo = pi.GetIpcSubscriber<List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
        meshStatus = pi.GetIpcSubscriber<(uint, bool, bool, bool, bool, float)>("MappingTheRealm.GetMeshStatus");
        pathToNpc = pi.GetIpcSubscriber<uint, object?, Task>("MappingTheRealm.PathToEnpc");
        travelFailure = pi.GetIpcSubscriber<(string, string, string)>("MappingTheRealm.GetLastRouteFailure");
        travelling = pi.GetIpcSubscriber<bool>("MappingTheRealm.IsPathing");
        nearestPoint = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
    }

    public bool Available => Try(() => isReady.InvokeFunc(), false, quiet: true) || Try(() => { buildProgress.InvokeFunc(); return true; }, false, quiet: true);

    public bool IsReady => Try(() => isReady.InvokeFunc(), false);

    public float BuildProgress => Try(() => buildProgress.InvokeFunc(), -1f);

    private (bool Ready, float Progress) mesh;
    private DateTime meshAskedAt = DateTime.MinValue;

    /// <summary>The ground of this zone: ready to plan on, or how far it's built (0 to 1, below 0 when nothing is building). Asked twice a second.</summary>
    public (bool Ready, float Progress) Mesh
    {
        get
        {
            if (DateTime.UtcNow - meshAskedAt < TimeSpan.FromSeconds(0.5)) return mesh;
            meshAskedAt = DateTime.UtcNow;
            var ready = Try(() => isReady.InvokeFunc(), false, quiet: true);
            var progress = Name == "vnavmesh"
                ? Try(() => buildProgress.InvokeFunc(), -1f, quiet: true)
                : Try(() => meshStatus.InvokeFunc() is { Building: true } s ? s.Progress : -1f, -1f, quiet: true);
            return mesh = (ready, progress);
        }
    }

    /// <summary>Trips to another zone: only Mapping the Realm makes them.</summary>
    public bool CanTravel => Name != "vnavmesh" && pathToNpc.HasFunction;

    /// <summary>On a trip, teleports and doors included.</summary>
    public bool Travelling => Try(() => travelling.InvokeFunc(), false, quiet: true);

    /// <summary>Why the last trip failed, in the walker's words. Empty when it didn't say.</summary>
    public string TravelFailure => Try(() => travelFailure.InvokeFunc() is var f ? $"{f.Code} {f.Message}" : "", "", quiet: true) ?? "";

    /// <summary>Travels to an NPC, wherever it is. False when refused at once.</summary>
    public bool TravelToNpc(uint npc) => Try(() =>
    {
        pathToNpc.InvokeFunc(npc, null).ContinueWith(t => Plugin.Log.Warning("The trip failed: {Why}", t.Exception?.GetBaseException().Message ?? ""),
            TaskContinuationOptions.OnlyOnFaulted);
        return true;
    }, false);

    /// <summary>Travels to a house of the player's and goes in: "private", "apartment" or "fc".</summary>
    public void TravelToHouse(string which) => Plugin.CommandManager.ProcessCommand($"/mtr {which}");

    public void StopTravel() => Plugin.CommandManager.ProcessCommand("/mtr stop");

    /// <summary>True while a path is being computed or followed.</summary>
    public bool Busy => Try(() => pathfindInProgress.InvokeFunc() || pathIsRunning.InvokeFunc(), false);

    /// <summary>True while a path is being followed (computed and under way).</summary>
    public bool Following => Try(() => pathIsRunning.InvokeFunc(), false);

    /// <summary>Walks (or, with <paramref name="fly"/>, flies: mounted, where the zone allows it) to a spot.</summary>
    /// <remarks>
    /// vnavmesh refuses a new goal while it still plans the last one: that goal waits here and <see cref="Tick"/> hands
    /// it over when the planning is done. Where <see cref="Direct"/> says so, there is nothing to plan.
    /// </remarks>
    public bool MoveTo(Vector3 destination, bool fly = false)
    {
        waiting = null;
        var busy = Try(() => pathfindInProgress.InvokeFunc(), false);
        // vnavmesh would still walk the route it's planning, over this one.
        if (!fly && !(busy && Name == "vnavmesh") && Direct?.Invoke(destination) == true)
        {
            if (busy) Stop();
            Plugin.Log.Debug("{Walker}: straight to {X:F1}, {Y:F1}, {Z:F1}", Name, destination.X, destination.Y, destination.Z);
            return Follow([destination]);
        }
        if (busy)
        {
            if (destination != planning) waiting = (destination, fly, DateTime.UtcNow);
            return true;
        }
        planning = destination;
        plannedFrom = DateTime.UtcNow;
        Plugin.Log.Debug("{Walker}: {How} to {X:F1}, {Y:F1}, {Z:F1}", Name, fly ? "fly" : "move", destination.X, destination.Y, destination.Z);
        return Try(() => pathfindAndMoveTo.InvokeFunc(destination, fly), false);
    }

    /// <summary>The spot can be walked to in a straight line from where we are.</summary>
    public Func<Vector3, bool>? Direct { get; set; }

    /// <summary>The spot can't wait for its route: set off straight for it.</summary>
    public Func<Vector3, bool>? DontWait { get; set; }

    private Vector3 planning;
    private DateTime plannedFrom = DateTime.MaxValue;
    private (Vector3 Goal, bool Fly, DateTime Asked)? waiting;

    /// <summary>Every frame: sends off the goal that came in while vnavmesh was planning, unless it's stale by now.</summary>
    public void Tick()
    {
        if (plannedFrom != DateTime.MaxValue && DateTime.UtcNow - plannedFrom > TimeSpan.FromSeconds(Engine.DirectWalk.PlanFor)) SetOffIfLate();
        if (waiting is not { } next || Try(() => pathfindInProgress.InvokeFunc(), false)) return;
        waiting = null;
        if (DateTime.UtcNow - next.Asked < TimeSpan.FromSeconds(3)) MoveTo(next.Goal, next.Fly);
    }

    /// <summary>The route is taking long and the spot can't wait. Asked once a route.</summary>
    private void SetOffIfLate()
    {
        plannedFrom = DateTime.MaxValue;
        if (!Try(() => pathfindInProgress.InvokeFunc(), false)) return;
        var goal = waiting?.Goal ?? planning;
        if (DontWait?.Invoke(goal) != true) return;
        // vnavmesh goes on planning, and its route takes over once it's there.
        if (Name != "vnavmesh") Stop();
        Plugin.Log.Debug("{Walker}: the route is taking long, straight to {X:F1}, {Y:F1}, {Z:F1}", Name, goal.X, goal.Y, goal.Z);
        Follow([goal]);
    }

    /// <summary>Computes a path without walking it (optionally around one circle). Null if vnavmesh refused.</summary>
    public Task<List<Vector3>>? Pathfind(Vector3 from, Vector3 to, Vector3? avoid = null, float avoidRadius = 0)
        => Try(() => avoid is { } a
            ? pathfindAvoid.InvokeFunc(from, to, false, a, avoidRadius)
            : pathfind.InvokeFunc(from, to, false), null);

    /// <summary>Walks a list of waypoints as given.</summary>
    public bool Follow(List<Vector3> waypoints)
    {
        waiting = null;
        plannedFrom = DateTime.MaxValue;
        Plugin.Log.Debug("{Walker}: following {Count} waypoints", Name, waypoints.Count);
        return Try(() => { pathMoveTo.InvokeAction(waypoints, false); return true; }, false);
    }

    /// <summary>
    /// The spot is walkable: the navmesh has a point within 1.5y of it (not inside a wall or over a drop).
    /// Unknown (no answer from vnavmesh) counts as walkable, the walk itself will tell.
    /// </summary>
    public bool OnMesh(Vector3 spot) => Ground(spot) != null;

    /// <summary>The walkable point nearest to a rough spot, up to <paramref name="reach"/> yalms from it.</summary>
    public Vector3? Near(Vector3 spot, float reach) => Try(() => nearestPoint.InvokeFunc(spot, reach, 10f), null);

    /// <summary>The spot at the height of the ground there; null off the mesh. As given when vnavmesh can't say.</summary>
    public Vector3? Ground(Vector3 spot)
    {
        try
        {
            var p = nearestPoint.InvokeFunc(spot, 1.5f, 3f);
            if (p is not { } q) return null;
            var d = q - spot;
            d.Y = 0;
            return d.Length() < 1.5f ? spot with { Y = q.Y } : null;
        }
        catch
        {
            return spot;
        }
    }

    public void Stop()
    {
        waiting = null;
        plannedFrom = DateTime.MaxValue;
        Try(() => { pathStop.InvokeAction(); return true; }, false);
    }

    private static T Try<T>(Func<T> f, T fallback, bool quiet = false)
    {
        try
        {
            return f();
        }
        catch (Exception ex)
        {
            if (!quiet)
                Plugin.Log.Debug("vnavmesh IPC failed: {Message}", ex.Message);
            return fallback;
        }
    }
}
