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
    private bool runningInForm;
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
        if (onUs.Count < 2)
        {
            runningInForm = false;
            return false;
        }

        // The next leg is picked before the end of this one: no stop in between.
        var stalled = runningInForm && DodgeStalled(at, now);
        if (runningInForm && !stalled && Navmesh.Busy && GameActions.FlatDistance(at, dodgeGoal) > 3f) return true;
        if (stalled) RememberBump(at, []);
        else if (now < nextLeg) return runningInForm;
        nextLeg = now + TimeSpan.FromSeconds(0.2);

        var sleepers = Sleepers(at);
        var areas = AreasBeingCast();
        bool Open(System.Numerics.Vector3 s) => StraightLineClear(at, s) && !DodgeSpot.Wakes(at, s, sleepers) && !IntoBump(at, s)
            && areas.All(a => !DodgeSpot.WalksInto(a.Zone, at, s)) && Walls.Clear(at, s) && Navmesh.OnMesh(s);
        if (DodgeSpot.RunFrom(at, onUs, Open) is not { } goal) return runningInForm = runningInForm && Navmesh.Busy;

        if (trapFormNoted != floor)
        {
            trapFormNoted = floor;
            Note($"Floor {floor}: a trap changed us with {onUs.Count} on us, running until it wears off.");
        }
        steppingOut = false;
        runningInForm = true;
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
