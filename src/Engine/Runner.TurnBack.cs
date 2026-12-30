using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Ranged jobs and healers back away from what they fight, and VBM's kiting knows nothing of sleeping monsters: near
/// one's reach we stop it, turn round and carry on where there's nobody.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>How far from a sleeper's reach we turn round, and how far from it the new spot is.</summary>
    private const float TurnBackAt = 5f, TurnBackTo = 8f;

    /// <summary>The shortest walks worth it: a long one first, VBM backs up again as soon as we stand still.</summary>
    private const float TurnBackFar = 13f, TurnBackNear = 8f;

    private StepSearch? turnBack;
    /// <summary>The same search for a nearer spot, for when there's no far one.</summary>
    private Func<StepSearch>? turnBackNearer;
    private bool turnedBack;
    private DateTime turnBackSince;
    private DateTime nextTurnBack;
    /// <summary>How long VBM has the movement back before the next one.</summary>
    private TimeSpan turnBackPause;

    /// <summary>The monsters a dodge from here could wake. Only those that must not notice us for a tank taking packs, or in a form that kills at a touch.</summary>
    private DodgeSpot.Sleeper[] Sleepers(Vector3 at)
        => Snap.IsBossFloor ? []
            : [.. SleepersAround(at, 24f + AggroReach).Where(n => NeverWake(n) || !(TankPacks || InKillForm)).Select(n => new DodgeSpot.Sleeper(n.Position, n.HitboxRadius + AggroReach))];

    /// <summary>Starts looking for a quiet spot when the fight has backed us up to a sleeper.</summary>
    private bool TurnBack(DateTime now, IPlayerCharacter player)
    {
        var at = player.Position;
        if (now < nextTurnBack || InKillForm || GameActions.Role is not ("Ranged" or "Caster" or "Healer")) return false;
        if (player.TargetObject is not IBattleNpc target || target.IsDead || !InFight(target) || GameActions.FlatDistance(at, target.Position) > 25f) return false;
        // One that must not notice us kills in a hit, and patrols: round well before its reach.
        var beasts = NeverWakes(at, KeepClearRule.GoalClear).Where(n => !Walls.SightBlocked(at, n.Position)).Select(n => n.Position).ToList();
        if (beasts.Count == 0 && SleepersAround(at, AggroReach + TurnBackAt).Count == 0) return false;

        var sleepers = Sleepers(at);
        var areas = AreasBeingCast().ConvertAll(a => a.Zone);
        var fight = target.Position;
        var patrols = FreeWalkers();
        var step = StepsFrom(at, 26f);
        // With the way out open, not back to where we came from.
        var exit = HeadingOut ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false)?.Position : null;
        turnBack = Search(TurnBackFar);
        turnBackNearer = () => Search(TurnBackNear);
        turnedBack = false;
        turnBackSince = now;
        turnBackPause = TimeSpan.FromSeconds(beasts.Count > 0 ? 1 : 3);
        dragHeld = true;
        dragGoal = at;
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        Navmesh.Stop();
        return true;

        StepSearch Search(float least)
            => new(at, 26f, (a, b) => DodgeSpot.Wakes(a, b, sleepers) || areas.Any(z => !z.Safe(b)) ? null : step(a, b), spot => Quiet(spot, least));

        // Far enough to be worth the walk, and the target still in range and in sight.
        bool Quiet(Vector3 spot, float least)
            => GameActions.FlatDistance(at, spot) >= least && GameActions.FlatDistance(fight, spot) <= 20f
               && sleepers.All(s => GameActions.FlatDistance(s.At, spot) >= s.Reach + TurnBackTo)
               && beasts.All(b => KeepClearRule.FightOn(at, spot, b))
               // Among the sleepers a patrol counts where it is now, not where it's going.
               && !patrols.Any(w => w.Passes(spot, AggroReach + 2f, GameActions.FlatDistance(at, spot) / RunSpeed))
               && (exit is not { } e || GameActions.FlatDistance(e, spot) <= GameActions.FlatDistance(e, at) + 3f)
               && !Walls.SightBlocked(fight, spot);
    }

    /// <summary>Each tick of it: the search, then the walk. True while the movement is ours for it.</summary>
    private bool TurningBack(DateTime now, IPlayerCharacter player)
    {
        if (!dragHeld || (turnBack == null && !turnedBack)) return false;
        if (turnBack is { } search)
        {
            var started = Stopwatch.GetTimestamp();
            if (!search.Run(() => Stopwatch.GetElapsedTime(started).TotalMilliseconds > 4)) return true;
            turnBack = null;
            if (search.Path is not { } path)
            {
                if (turnBackNearer is { } nearer)
                {
                    turnBack = nearer();
                    turnBackNearer = null;
                    return true;
                }
                Plugin.Log.Debug("Floor {Floor}: backed up to a sleeping monster, no quiet spot in reach ({Cells} cells)", floor, search.Looked);
                nextTurnBack = now + turnBackPause * 2;
                EndDrag();
                return true;
            }
            turnedBack = true;
            turnBackSince = now;
            dragGoal = path[^1];
            Explain("Moving the fight: another monster sleeps just behind us.");
            Note($"Floor {floor}: backing up to a sleeping monster, turning round to a quiet spot {GameActions.FlatDistance(player.Position, dragGoal):F0} y away.");
            Navmesh.Follow(path);
            return true;
        }
        // Stopped on the way: holding on only keeps us from moving at all.
        var stopped = now - dragMovedAt > TimeSpan.FromSeconds(1) && now - turnBackSince > TimeSpan.FromSeconds(1) && !player.IsCasting;
        if (stopped) Plugin.Log.Debug("Floor {Floor}: stopped on the way to a quiet spot, leaving it", floor);
        else if (GameActions.FlatDistance(player.Position, dragGoal) >= 2f && Navmesh.Busy && now - turnBackSince < TimeSpan.FromSeconds(7)) return true;
        nextTurnBack = now + turnBackPause;
        EndDrag();
        return true;
    }
}
