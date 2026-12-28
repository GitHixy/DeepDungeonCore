using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace AutoPalace.Ipc;

/// <summary>
/// VBM draws the walls and pillars of a floor itself the first time we're there, with two calls to vnavmesh that Mapping the
/// Realm doesn't offer: without vnavmesh it would walk into them. In deep dungeons we answer those two, from the ground Mapping
/// the Realm knows. Nothing is offered while vnavmesh is on or once Mapping the Realm answers them itself.
/// </summary>
public sealed class ObstacleMaps : IDisposable
{
    private const float Cell = 0.5f;

    /// <summary>A grid covers at most 512 yalms: four around us hold a whole floor from any corner of it.</summary>
    private const float Radius = 255f;

    /// <summary>The game's word for a boss's arena among a set's layouts, and how wide one can be: more is ground outside it.</summary>
    private const int BossArena = 6;
    private const float LargestArena = 120f;

    /// <summary>What stands in the rooms is still being put there when a floor begins.</summary>
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(8);

    /// <summary>After one that failed, or that doesn't hold where we stand: soon the first time on a floor, then less often.</summary>
    private static readonly TimeSpan Again = TimeSpan.FromSeconds(10), Later = TimeSpan.FromSeconds(30);

    /// <summary>The heights the ground is looked at from, against ours.</summary>
    private static readonly float[] Levels = [0f, 8f, -8f];

    private const string OnMeshCall = "vnavmesh.Query.Mesh.IsPointOnMesh";
    private const string BuildCall = "vnavmesh.Nav.BuildBitmapBounded";

    private readonly ICallGateSubscriber<Vector3, float, float, CancellationToken, Task<(Vector2 Origin, int Size, float[] Heights)?>> grid;
    private readonly ICallGateProvider<Vector3, float, bool, bool> onMesh;
    private readonly ICallGateProvider<Vector3, string, float, Vector3, Vector3, (Vector3, Vector3)> build;
    private readonly Func<bool> walkerAnswers;
    private readonly CancellationTokenSource lifetime = new();

    private bool offered;
    private Task<WalkableMap?>? drawing;
    private WalkableMap? map;
    /// <summary>Where the map is for: the place and which of a set's layouts, then the floor.</summary>
    private (uint Zone, int Layout) place;
    private int floor;
    private DateTime askedAt = DateTime.MinValue;
    private DateTime zoneSince;
    private int drawings;
    private string why = "";

    public ObstacleMaps(Func<bool> walkerAnswers)
    {
        this.walkerAnswers = walkerAnswers;
        var pi = Plugin.PluginInterface;
        grid = pi.GetIpcSubscriber<Vector3, float, float, CancellationToken, Task<(Vector2, int, float[])?>>("MappingTheRealm.GetWalkableGrid");
        onMesh = pi.GetIpcProvider<Vector3, float, bool, bool>(OnMeshCall);
        build = pi.GetIpcProvider<Vector3, string, float, Vector3, Vector3, (Vector3, Vector3)>(BuildCall);
        pi.ActivePluginsChanged += PluginsChanged;
    }

    private void PluginsChanged(IActivePluginsChangedEventArgs args) => Plugin.Framework.RunOnFrameworkThread(Refresh);

    /// <summary>Offers the two calls, or takes them back, by which plugins are on.</summary>
    public void Refresh()
    {
        if (lifetime.IsCancellationRequested) return;
        var on = Plugin.PluginInterface.InstalledPlugins.Where(p => p.IsLoaded).Select(p => p.InternalName).ToList();
        // vnavmesh puts its own in place of ours when it loads: there's nothing left to take back then.
        if (on.Contains("vnavmesh", StringComparer.OrdinalIgnoreCase))
        {
            offered = false;
            return;
        }
        var wanted = on.Contains("MappingTheRealm", StringComparer.OrdinalIgnoreCase) && walkerAnswers();
        if (wanted && !offered && !Answered())
        {
            onMesh.RegisterFunc(Ready);
            build.RegisterFunc(Write);
            offered = true;
            Plugin.Log.Debug("Obstacle maps for VBM: drawn from Mapping the Realm's ground");
        }
        else if (!wanted)
        {
            TakeBack();
        }
    }

    /// <summary>Someone answers already: vnavmesh, Mapping the Realm, or another plugin of ours.</summary>
    private static bool Answered()
        => Plugin.PluginInterface.GetIpcSubscriber<Vector3, float, bool, bool>(OnMeshCall).HasFunction
           || Plugin.PluginInterface.GetIpcSubscriber<Vector3, string, float, Vector3, Vector3, (Vector3, Vector3)>(BuildCall).HasFunction;

    private void TakeBack()
    {
        if (!offered) return;
        offered = false;
        onMesh.UnregisterFunc();
        build.UnregisterFunc();
    }

    private (uint Zone, int Layout) mended;
    private DateTime mendingSince;

    /// <summary>
    /// VBM keeps the map it was given and never asks again: the ones drawn with the door frames as ground are drawn anew over
    /// the old file, once for each of a set's maps. VBM reads it the next time it enters the place.
    /// </summary>
    public unsafe void MendOldMaps()
    {
        if (!offered || !Plugin.Condition[ConditionFlag.InDeepDungeon] || GameActions.Player is not { } player) return;
        var dd = Palace.Director;
        if (dd == null || dd->LayoutInitializationType is not (1 or 2)) return;
        var here = ((uint)Plugin.ClientState.TerritoryType, (int)dd->LayoutInitializationType);
        if (here == mended) return;
        var now = DateTime.UtcNow;
        if (mendingSince == default) mendingSince = now;
        try
        {
            var folder = Path.Combine(Plugin.PluginInterface.ConfigDirectory.Parent!.FullName, "BossMod", "obstacles");
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, $"{here.Item1}.*.auto.*.bmp") : [];
            if (files.Length > 0 && now - mendingSince < TimeSpan.FromMinutes(1))
            {
                if (!Ready(player.Position, 0f, false)) return;
                if (map is { } drawn && DoorsHere() is { } doors)
                    foreach (var file in files.Where(f => drawn.MendsDoorsOf(File.ReadAllBytes(f), doors)))
                    {
                        File.WriteAllBytes(file, drawn.ToBitmap());
                        Plugin.Log.Info("Obstacle map {File} drawn again: it had the door frames as open ground", Path.GetFileName(file));
                    }
                Plugin.Log.Debug("Obstacle maps VBM kept from before: {Count} checked", files.Length);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug("Old obstacle maps not checked: {Message}", ex.Message);
        }
        (mended, mendingSince) = (here, default);
    }

    private static unsafe ((uint Zone, int Layout) Place, int Floor) Here()
    {
        var dd = Palace.Director;
        var zone = (uint)Plugin.ClientState.TerritoryType;
        return dd == null ? ((zone, 0), 0) : ((zone, (int)dd->LayoutInitializationType), (int)dd->Floor);
    }

    /// <summary>VBM asks this each frame while it has no map of where we stand: yes once ours is drawn.</summary>
    private bool Ready(Vector3 spot, float up, bool unreachable)
    {
        if (!Plugin.Condition[ConditionFlag.InDeepDungeon]) return false;
        // VBM asks for a new layout's map while we're still arriving on the floor: drawn then, it failed, and VBM walked
        // into the rocks until the next try.
        var (here, onFloor) = Here();
        if (here != place) map = null;
        if (here != place || onFloor != floor)
            (place, floor, drawing, zoneSince, askedAt, drawings) = (here, onFloor, null, DateTime.UtcNow, DateTime.MinValue, 0);
        if (drawing is { IsCompleted: true } done)
        {
            drawing = null;
            if (done.IsCompletedSuccessfully)
            {
                map = done.Result;
                if (map == null) Plugin.Log.Debug("Obstacle map not drawn: {Why}", why);
            }
            else Plugin.Log.Debug("Obstacle map not drawn: {Message}", done.Exception?.GetBaseException().Message ?? "cancelled");
        }
        if (map?.Holds(spot) == true) return true;
        if (drawing == null && DateTime.UtcNow - askedAt > (drawings > 1 ? Later : Again) && DateTime.UtcNow - zoneSince > Settling && DoorsHere() is { } doors)
        {
            askedAt = DateTime.UtcNow;
            drawings++;
            drawing = Draw(spot, doors, lifetime.Token);
        }
        return false;
    }

    private async Task<WalkableMap?> Draw(Vector3 spot, IReadOnlyList<WalkableMap.Door> doors, CancellationToken token)
    {
        why = doors.Count == 0 ? "no arena around us" : "Mapping the Realm gave no ground";
        if (doors.Count == 0)
            return await Grid(spot, spot.Y, token).ConfigureAwait(false) is { } g && WalkableMap.Around(g.Floors, g.Size, g.Origin, Cell, spot) is { } arena
                   && MathF.Max(arena.Width, arena.Height) * Cell <= LargestArena ? arena : null;
        // The grid gives one height a cell, the nearest to the one asked for: rooms stand above and below the ground around the map.
        var asked = Levels.Select(l => Grid(spot, spot.Y + l, token)).ToList();
        var layers = await Task.WhenAll(asked).ConfigureAwait(false);
        if (layers.Any(l => l == null)) return null;
        var drawn = WalkableMap.Rooms(layers.Select(l => l!.Value.Floors).ToList(), layers[0]!.Value.Size, layers[0]!.Value.Origin, Cell, doors, out var missing);
        why = missing;
        return drawn;
    }

    /// <summary>The ground around us, two grids by two sharing a row and a column.</summary>
    private async Task<(float[] Floors, int Size, Vector2 Origin)?> Grid(Vector3 spot, float height, CancellationToken token)
    {
        Task<(Vector2 Origin, int Size, float[] Heights)?> Part(float x, float z)
            => grid.InvokeFunc(new(spot.X + x * Radius, height, spot.Z + z * Radius), Radius, Cell, token);
        var parts = await Task.WhenAll(Part(-1, -1), Part(1, -1), Part(-1, 1), Part(1, 1)).ConfigureAwait(false);
        if (parts.Any(p => p == null)) return null;
        var origin = parts[0]!.Value.Origin;
        var size = (int)MathF.Round((parts[3]!.Value.Origin.X - origin.X) / Cell) + parts[3]!.Value.Size;
        var floors = new float[size * size];
        Array.Fill(floors, float.NaN);
        foreach (var part in parts)
        {
            var (at, side, heights) = part!.Value;
            var (x, z) = ((int)MathF.Round((at.X - origin.X) / Cell), (int)MathF.Round((at.Y - origin.Y) / Cell));
            for (var row = 0; row < side; row++)
                Array.Copy(heights, row * side, floors, (z + row) * size + x, side);
        }
        return (floors, size, origin);
    }

    /// <summary>Which floor this is, from the game itself: a plugin of ours that isn't running answers too. No doors in a boss's arena, null while it can't be told.</summary>
    private static unsafe IReadOnlyList<WalkableMap.Door>? DoorsHere()
    {
        var dd = Palace.Director;
        if (dd == null) return null;
        if (dd->LayoutInitializationType == BossArena) return [];
        var doors = ClosedCorridors.DoorsOf(dd->DeepDungeonId, dd->Floor, dd->LayoutInitializationType);
        return doors.Count > 0 ? doors : null;
    }

    /// <summary>Writes the map where VBM wants it and gives its two corners.</summary>
    private (Vector3, Vector3) Write(Vector3 spot, string file, float cell, Vector3 min, Vector3 max)
    {
        if (map is not { } drawn || cell != Cell || !drawn.Holds(spot)) throw new InvalidOperationException("The map of this floor isn't drawn yet.");
        File.WriteAllBytes(file, drawn.ToBitmap());
        Plugin.Log.Debug("Obstacle map for VBM: {Width}x{Height} cells from {X:F0},{Z:F0}", drawn.Width, drawn.Height, drawn.Min.X, drawn.Min.Z);
        map = null;
        return (drawn.Min, drawn.Max);
    }

    public void Dispose()
    {
        Plugin.PluginInterface.ActivePluginsChanged -= PluginsChanged;
        lifetime.Cancel();
        TakeBack();
    }
}
