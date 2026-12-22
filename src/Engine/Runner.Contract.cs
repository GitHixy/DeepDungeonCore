using System;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// What each plugin adds to the runner for its own dungeon: bosses, monsters only that dungeon has, its
/// transformation, its item rules and what it does outside between runs. Partial methods with a body required: a
/// plugin that misses one doesn't build. The data (places, objects, items, floors) is in its profile.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>Each frame of a boss fight in progress: adds first, then the boss's own mechanics.</summary>
    private partial void FightBoss(DateTime now);

    /// <summary>The fight is over or handed to the player: give VBM back everything the boss tactics held.</summary>
    private partial void EndBossTactics();

    /// <summary>Each floor frame, before the target is chosen: monsters of this dungeon that need handling first.</summary>
    private partial void DungeonMobsFirst(DateTime now);

    /// <summary>Each floor frame, with the defensives: what this dungeon's monsters need braced for.</summary>
    private partial void DungeonMobsLate(DateTime now);

    /// <summary>A monster whose sting repeats on a timer and must die first (the Palace's hornets).</summary>
    private static partial bool IsRepeatingStinger(IBattleNpc n);

    /// <summary>A countdown the dungeon keeps for a monster in its own way, in place of the bestiary's; null for none.</summary>
    private partial SkillTimer? DungeonSkillTimer(IBattleNpc n, double secondsInFight, bool witched);

    /// <summary>What the dungeon's own code is placing the character for (VBM fights but mustn't move), or null.</summary>
    private partial string? DungeonMovementHold();

    /// <summary>The dungeon's own code holds VBM's Focus preset (on an add).</summary>
    private partial bool DungeonHoldsFocus();

    /// <summary>A new floor: forget what the dungeon's own code tracked on the last one.</summary>
    private partial void ResetDungeonFloor();

    /// <summary>The dungeon's item rules: which pomander to use now, and why.</summary>
    private partial (Pomander Pomander, string Why)? DecidePomander(PomanderContext c);

    /// <summary>A new visit outside starts: forget the last one's errands.</summary>
    private partial void ResetOutsideErrands();

    /// <summary>Outside, between runs, before the potions: the dungeon's own errands. True while busy.</summary>
    private partial bool UpdateOutsideErrands(DateTime now);
}
