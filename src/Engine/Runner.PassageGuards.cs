using System;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace AutoPalace.Engine;

/// <summary>
/// The way out open, with monsters asleep right next to it: stepping on it wakes them all at once, and the passage
/// doesn't work in combat. Pulled one at a time until a single one is left. Without a tank's defences, a fight against two
/// goes under 30% HP about five times as often as a fight against one (1,100 recorded in Eureka Orthos).
/// </summary>
public sealed partial class Runner
{
    /// <summary>How close to the passage we start on its guards: before VBM has walked us in among them.</summary>
    private const float GuardsFrom = 40f;

    private bool pullingGuard;

    /// <summary>Out of combat: true while pulling one of them.</summary>
    private bool PassageGuards(DateTime now, IPlayerCharacter player)
    {
        pullingGuard = false;
        if (!Snap.PassageActive || TankPacks || InKillForm || behindSchedule || GameActions.HasStatus(Ids.Transfigured)) return false;
        if (!Vbm.HasFocusPreset || !(CanPullFromRange(player) || GameActions.HasRangedPull)) return false;
        var passage = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
        if (passage == null || GameActions.FlatDistance(passage.Position, player.Position) > GuardsFrom) return false;
        var guards = SleepersAround(passage.Position, AggroReach);
        if (guards.Count < 2 || guards.Any(NeverWake)) return false;
        var next = guards.Where(n => !lureFailed.Contains(n.GameObjectId))
            .OrderBy(n => n.GameObjectId == lureTarget ? 0f : GameActions.FlatDistance(n.Position, player.Position))
            .FirstOrDefault();
        if (next == null) return false;
        if (lureTarget != next.GameObjectId)
        {
            // Whatever walk was on led to the passage, in among them.
            safeTask = null;
            roundWalls = null;
            Navmesh.Stop();
        }
        if (Lure(now, player, next, $"{guards.Count} asleep by the {Dungeon.Current.PassageName}") == LureState.Busy)
        {
            pullingGuard = true;
            return true;
        }
        lureFailed.Add(next.GameObjectId);
        return false;
    }
}
