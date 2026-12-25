using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Heaven-on-High's Komainu, Inugami and Senri: about one floor in thirty has one walking around, and coming within 6 y
/// gives a buff for five minutes (more damage, less taken, or a regen), once. Fetched between fights, on a way with no
/// monster asleep next to it and no trap.
/// </summary>
public sealed partial class Runner
{
    private const string AuspiceHalt = "auspice";
    private const float AuspiceReach = 45f;
    /// <summary>The buff reaches 6 y: a little closer, since it walks.</summary>
    private const float AuspiceNear = 3f;

    private readonly HashSet<ulong> auspicesDone = [];
    /// <summary>The reasons already told for not going to one.</summary>
    private readonly HashSet<(ulong, string)> auspicesHeld = [];
    private int auspiceFloor;
    private ulong auspiceGoing;
    private DateTime auspiceSince = DateTime.MinValue;
    private Vector3 auspiceGoal;

    /// <summary>Walks up to one until its buff is on us. True while it does.</summary>
    private bool VisitAuspice(DateTime now)
    {
        if (Dungeon.Current.Auspices.Count == 0) return false;
        if (auspiceFloor != floor)
        {
            auspiceFloor = floor;
            auspicesDone.Clear();
            auspicesHeld.Clear();
            EndAuspice();
        }
        var player = GameActions.Player;
        if (player == null || Snap.IsBossFloor || GameActions.InCombat || GameActions.IsDead || GameActions.Transformed
            || !GameActions.Ready || behindSchedule)
        {
            EndAuspice();
            return false;
        }

        string? Against(IBattleNpc n) => Vector3.Distance(n.Position, player.Position) >= AuspiceReach ? "it's too far"
            : SleepersAround(n.Position, GuardRadius).Count > 0 ? "it's next to a sleeping monster"
            : SleeperOnTheWay(player.Position, n.Position) ? "a monster sleeps on the way"
            : null;
        var seen = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsAuspice(n) && !n.IsDead && !auspicesDone.Contains(n.GameObjectId)).ToList();
        foreach (var n in seen)
        {
            if (n.GameObjectId != auspiceGoing && Against(n) is { } against && auspicesHeld.Add((n.GameObjectId, against)))
                Note($"Floor {floor}: {n.En()} is {Vector3.Distance(n.Position, player.Position):F0} y away, not going for its buff yet: {against}.");
        }
        var one = seen
            .Where(n => n.GameObjectId == auspiceGoing || Against(n) == null)
            .OrderBy(n => n.GameObjectId == auspiceGoing ? 0f : Vector3.Distance(n.Position, player.Position))
            .FirstOrDefault();
        if (one == null)
        {
            EndAuspice();
            return false;
        }

        if (GameActions.HasStatus(Dungeon.Current.Auspices[one.NameId]))
        {
            auspicesDone.Add(one.GameObjectId);
            if (auspiceGoing != 0) Note($"Floor {floor}: {one.En()}'s Favor is on us.");
            EndAuspice();
            return false;
        }

        if (auspiceGoing == 0)
        {
            auspiceGoing = one.GameObjectId;
            auspiceSince = now;
            auspiceGoal = default;
            Note($"Floor {floor}: {one.En()} is {Vector3.Distance(one.Position, player.Position):F0} y away, going to it for its buff.");
            Halt(AuspiceHalt, true);
            Navmesh.Stop();
            safeTask = null;
            roundWalls = null;
        }
        // It walks: a monster asleep where it went, a way past a trap, or too long, and it's left alone.
        var why = safeOptionalFailed && auspiceGoal != default ? "no trap-free way there"
            : SleepersAround(one.Position, GuardRadius).Count > 0 ? "it's next to a sleeping monster now"
            : now - auspiceSince > TimeSpan.FromSeconds(20) ? "no buff after 20 s"
            : null;
        if (why != null)
        {
            Note($"Floor {floor}: leaving {one.En()}: {why}.");
            auspicesDone.Add(one.GameObjectId);
            EndAuspice();
            return false;
        }

        if (GameActions.FlatDistance(one.Position, player.Position) < AuspiceNear)
        {
            Navmesh.Stop();
            return true;
        }
        var moved = GameActions.FlatDistance(one.Position, auspiceGoal) > AuspiceNear;
        if ((!Navmesh.Busy && !SafeNavBusy) || (moved && !SafeNavBusy))
        {
            auspiceGoal = one.Position;
            SafeMoveTo(auspiceGoal, "a buff", now, optional: true);
        }
        return true;
    }

    private void EndAuspice()
    {
        if (auspiceGoing != 0 && !GameActions.InCombat) Navmesh.Stop();
        auspiceGoing = 0;
        Halt(AuspiceHalt, false);
    }
}
