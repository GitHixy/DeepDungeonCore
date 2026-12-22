using System;
using System.Numerics;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>
/// Getting to an NPC in town: on foot when it's close, mounted when it's far (Eureka Orthos's Khatun is 800 y from
/// the aetheryte), flying where the zone allows it. Off the mount before talking.
/// </summary>
public sealed unsafe partial class Runner
{
    private const float RideFrom = 40f;
    private const float WalkWithin = 15f;

    private DateTime mountTriedAt = DateTime.MinValue;
    private int mountTries;
    private DateTime flightAskedAt = DateTime.MinValue;
    /// <summary>The zone wouldn't let us take off (flying not unlocked here): ride on the ground for the rest of the trip.</summary>
    private bool flightRefused;
    private float travelBest = float.MaxValue;
    private DateTime travelProgressAt = DateTime.MinValue;

    /// <summary>Clears the trip's attempts (a new trip to town).</summary>
    private void ResetTravel()
    {
        mountTries = 0;
        flightRefused = false;
        flightAskedAt = DateTime.MinValue;
        travelBest = float.MaxValue;
    }

    /// <summary>One step towards <paramref name="target"/>, <paramref name="dist"/> away.</summary>
    private void TravelTo(Vector3 target, float dist, DateTime now)
    {
        // The menus' clock starts at the NPC: a long trip that keeps getting closer doesn't count against it,
        // one that stopped getting closer for 20 s does.
        if (dist < travelBest - 2)
        {
            travelBest = dist;
            travelProgressAt = now;
        }
        if (now - travelProgressAt < TimeSpan.FromSeconds(20)) captainSince = now;

        if (!Navmesh.IsReady)
        {
            Step = $"Waiting for vnavmesh ({Math.Max(0, Navmesh.BuildProgress):P0})";
            return;
        }

        // Far: on the mount first (it has a cast, so standing still). Two tries, then on foot.
        if (dist > RideFrom && !GameActions.Mounted && mountTries < 2 && !GameActions.InCombat)
        {
            if (Navmesh.Busy) Navmesh.Stop();
            if (now - mountTriedAt > TimeSpan.FromSeconds(4) && GameActions.Ready)
            {
                mountTriedAt = now;
                mountTries++;
                if (!GameActions.MountRoulette()) mountTries = 2;
                else Plugin.Log.Info("Mounting for {Dist:F0} y", dist);
            }
            if (now - mountTriedAt < TimeSpan.FromSeconds(4)) return;
        }

        // Flying asked for but still on the ground after a while: this zone's flight isn't unlocked.
        var fly = GameActions.Mounted && !flightRefused && dist > WalkWithin;
        if (fly && flightAskedAt != DateTime.MinValue && !GameActions.Flying && now - flightAskedAt > TimeSpan.FromSeconds(8))
        {
            flightRefused = true;
            fly = false;
            Navmesh.Stop();
            Plugin.Log.Info("No flying here: riding on the ground");
        }

        if (!Navmesh.Busy && now - lastMove > TimeSpan.FromSeconds(3))
        {
            lastMove = now;
            if (fly && flightAskedAt == DateTime.MinValue) flightAskedAt = now;
            Navmesh.MoveTo(target, fly);
        }
    }

    /// <summary>At the NPC: off the mount (in the air the first press lands). True once on foot.</summary>
    private bool OnFoot(DateTime now)
    {
        if (!GameActions.Mounted) return true;
        if (Navmesh.Busy) Navmesh.Stop();
        if (ActionReady(1.0)) GameActions.Dismount();
        return false;
    }
}
