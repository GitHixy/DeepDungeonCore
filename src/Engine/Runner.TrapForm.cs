using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Turned into an owlet or a toad by a trap in the middle of a pack: 20 to 30 seconds without a single action, but walking
/// works. In the players' recordings two or more monsters take 3% of our HP a second from someone standing there and under
/// 1% from someone running. With one on us running changes nothing.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>On a run from the monsters on us: in a trap's form, or from a blast on its way (Runner.TimedBlast).</summary>
    private bool running;
    private int trapFormNoted;
    private DateTime nextLeg;

    /// <summary>True while the movement is ours for it. Casts to dodge come first (DodgeDirectional).</summary>
    private bool RunInTrapForm(DateTime now, IPlayerCharacter player)
    {
        var at = player.Position;
        var onUs = GameActions.InCombat && !Snap.IsBossFloor && !Halted && !passageHold && !GameActions.Incapacitated
                   && GameActions.HasAnyStatus(Ids.TrapForms)
            ? Plugin.ObjectTable.OfType<IBattleNpc>()
                .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId).Select(n => n.Position).ToList()
            : [];
        if (onUs.Count < 2 || !RunAway(now, at, onUs)) return false;
        if (trapFormNoted == floor) return true;
        trapFormNoted = floor;
        Note($"Floor {floor}: a trap changed us with {onUs.Count} on us, running until it wears off.");
        return true;
    }

    /// <summary>Away from them, one straight walk after another. True while the movement is ours for it.</summary>
    private bool RunAway(DateTime now, System.Numerics.Vector3 at, List<System.Numerics.Vector3> onUs)
    {
        // The next leg is picked before the end of this one: no stop in between.
        var stalled = running && DodgeStalled(at, now);
        if (running && !stalled && Navmesh.Busy && GameActions.FlatDistance(at, dodgeGoal) > 3f) return true;
        if (stalled) RememberBump(at, []);
        else if (now < nextLeg) return running;
        nextLeg = now + TimeSpan.FromSeconds(0.2);

        var sleepers = Sleepers(at);
        var areas = AreasBeingCast();
        bool Open(System.Numerics.Vector3 s) => StraightLineClear(at, s) && !DodgeSpot.Wakes(at, s, sleepers) && !IntoBump(at, s)
            && areas.All(a => !DodgeSpot.WalksInto(a.Zone, at, s)) && Walls.Clear(at, s) && Navmesh.OnMesh(s);
        if (DodgeSpot.RunFrom(at, onUs, Open) is not { } goal) return running = running && Navmesh.Busy;

        steppingOut = false;
        running = true;
        coverHeld = false;
        Vbm.LetWalk();
        Vbm.Set("AIConfig", "ForbidMovement", "true");
        dodgeHeld = true;
        dodgeCaster = 0;
        dodgeGoal = goal;
        dodgeMovedFrom = at;
        dodgeMovedAt = now;
        Navmesh.MoveTo(goal);
        return true;
    }
}
