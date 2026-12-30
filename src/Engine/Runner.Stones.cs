using System;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>What the rule for a dungeon's stones needs to know about the moment.</summary>
public readonly record struct StoneMoment(
    int Floor, bool Boss, bool InCombat, int Aggro, float HpRatio, float EmergencyHp, bool RaisingArmed, bool PassageOpen,
    bool SetLate, bool Handled)
{
    /// <summary>
    /// How little HP loses a fight often enough to spend a stone on it, with two or more on us and with one. Dead within 20
    /// seconds of falling under it, off the boss floors: 14% and 13%. With one on us at 40% it was 6%, and in Heaven-on-High
    /// none of 46.
    /// </summary>
    private const float DyingToMany = 0.4f, DyingToOne = 0.2f;

    /// <summary>About to lose the fight, however careful the floor is.</summary>
    public bool Dying => InCombat && Aggro > 0 && HpRatio < Math.Min(EmergencyHp, Aggro >= 2 ? DyingToMany : DyingToOne);

    /// <summary>The run for the title, floor 1 to the last one alone.</summary>
    public bool Title { get; init; }
    /// <summary>One on us is about to blow itself up, for more than we have left.</summary>
    public bool Doomed { get; init; }
    /// <summary>An attack is about to land in the open that holds us still for seconds, whatever else hits us.</summary>
    public bool HeldStill { get; init; }
    /// <summary>Two or more of a boss's adds are alive and about to enrage.</summary>
    public bool AddsEnraging { get; init; }
    /// <summary>Monsters alive within 40 y, those on us included.</summary>
    public int MonstersNear { get; init; }
    /// <summary>How far the way out is from open, 0 to 11.</summary>
    public int PassageProgress { get; init; }
    /// <summary>Floor enchantments worth lifting, or no items.</summary>
    public bool BadEnchantment { get; init; }
    /// <summary>A coffer next to us holds one more, with three held and one of them to spare.</summary>
    public bool RoomWanted { get; init; }
}

/// <summary>
/// The three stones held beside the pomanders: magicite, demiclones or incense, from silver coffers. The dungeon says
/// which to use and when; asking for it, standing still for it and seeing whether it went through are the same for all.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>
    /// How long one may take from asking to leaving the bag. Past the first, it was dropped and is asked again, unless we're
    /// casting: that gets the second.
    /// </summary>
    private static readonly TimeSpan StoneTakes = TimeSpan.FromSeconds(2), StoneCastTakes = TimeSpan.FromSeconds(8);
    private const int StoneTriesAllowed = 4;

    private (byte Stone, int Held, DateTime At)? stoneAsked;
    /// <summary>The one used on this floor, 0 for none: one a floor is enough.</summary>
    private byte stoneUsed;
    /// <summary>Refusals on this floor: some enchantments forbid them, so there's an end to asking.</summary>
    private int stoneTries;
    private DateTime stoneStillSince = DateTime.MinValue;
    private string stonesHeld = "";
    private int stoneKeptFloor;

    /// <summary>Until when what's on us is as good as dead: a magicite's kills land 4 to 5 s after it's used.</summary>
    private DateTime stoneClearsUntil = DateTime.MinValue;

    /// <summary>The stone used on this floor, 0 for none (the overlay).</summary>
    public byte StoneUsed => stoneUsed;

    private static string StoneName(byte stone) => Dungeon.Current.Stone(stone).Name;

    private void ResetStones()
    {
        stoneAsked = null;
        stoneUsed = 0;
        stoneClearsUntil = DateTime.MinValue;
        stoneTries = 0;
        ReleaseForStone();
    }

    /// <summary>Each frame inside: uses one when the dungeon's rule asks for it. True while the pull should wait for it.</summary>
    private bool UseStones(DateTime now)
    {
        NoteStonesHeld();
        NoteFloorEffect();
        if (stoneAsked is { } asked)
        {
            if (Snap.Stones.Count(s => s == asked.Stone) < asked.Held)
            {
                stoneAsked = null;
                stoneUsed = asked.Stone;
                if (StoneRoomWanted)
                {
                    stoneRoomAt = now;
                    Owe(stoneFullCoffer, null, now);
                    dropInteracts = 0;
                    stoneFullAt = DateTime.MinValue;
                }
                // The traps on show are the only ones there are, and a Sight on top of it would be wasted.
                if (Dungeon.Current.StoneShowsTraps(asked.Stone))
                {
                    usedThisFloor.Add(Pomander.Sight);
                    pomanderTookEffect.Add(Pomander.Sight);
                }
                if (Dungeon.Current.StoneClears(asked.Stone) && !Snap.IsBossFloor) stoneClearsUntil = now + TimeSpan.FromSeconds(6);
                Plugin.Log.Info("Floor {Floor}: {Stone} took effect after {Ms:F0} ms.", floor, StoneName(asked.Stone), (now - asked.At).TotalMilliseconds);
            }
            else if (now - asked.At > (GameActions.Player?.IsCasting == true ? StoneCastTakes : StoneTakes))
            {
                stoneAsked = null;
                stoneTries++;
                Plugin.Log.Warning("Floor {Floor}: {Stone} didn't go through (combat {Combat}; game said: {Reason})", floor, StoneName(asked.Stone),
                    GameActions.InCombat, PomanderRefusalReason(asked.At) ?? "nothing");
            }
            else return true;
        }

        if (Snap.IsBossFloor && !bossDefeated && !GameActions.InCombat && Config.AutoPomanders && stoneUsed == 0 && stoneKeptFloor != floor
            && StoneKept(MomentForStones(now)) is { } kept)
        {
            stoneKeptFloor = floor;
            Note($"Floor {floor}: {kept}");
            Explain(kept);
        }

        if (stoneUsed != 0 || stoneTries >= StoneTriesAllowed || GameActions.HasAnyStatus(Ids.StonePenalties) || Plan == null || Run == null || !Config.AutoPomanders || GameActions.IsDead
            || GameActions.Transformed || !GameActions.Ready || GameActions.Occupied
            || DecideStone(MomentForStones(now)) is not { } use)
        {
            ReleaseForStone();
            return false;
        }

        // Out of combat it takes standing still; in a fight there's no time to wait for that.
        if (!GameActions.InCombat)
        {
            if (stoneStillSince == DateTime.MinValue)
            {
                stoneStillSince = now;
                Halt("stone", true);
                Navmesh.Stop();
            }
            if (FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance()->IsPlayerMoving || now - stoneStillSince < TimeSpan.FromSeconds(1)) return true;
        }
        if (!GameActions.FreeToUseItem() || BusyJustNow(now)) return true;

        var stone = Snap.Stones[use.Slot];
        stoneAsked = (stone, Snap.Stones.Count(s => s == stone), now);
        if (Palace.UseStone(Snap, use.Slot))
        {
            rootedUntil = now + ItemRoot;
            NoteChoice(Learning.ChoiceTopic.Stone, stone);
            Note($"Floor {floor}: {StoneName(stone)} ({use.Why}).");
            Explain($"{StoneName(stone)}: {use.Why}.", StoneName(stone));
        }
        return true;
    }

    /// <summary>
    /// Standing still for one between fights, or waiting for it to go through: the next monster waits. Walked off to it, a full
    /// bag's incense was never used and the coffer that held another stayed behind.
    /// </summary>
    private bool StandingForStone(DateTime now)
        => stoneAsked != null || (stoneStillSince != DateTime.MinValue && now - stoneStillSince < StoneCastTakes);

    private void ReleaseForStone()
    {
        if (stoneStillSince == DateTime.MinValue) return;
        stoneStillSince = DateTime.MinValue;
        Halt("stone", false);
    }

    private StoneMoment MomentForStones(DateTime now)
    {
        var me = GameActions.Player;
        var enemies = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0).ToList();
        bool JustUsed(Pomander p) => pomanderLastUsed.TryGetValue(p, out var at) && now - at < TimeSpan.FromSeconds(25);
        var handled = JustUsed(Pomander.Witching) || JustUsed(Pomander.Petrification);
        return new StoneMoment(floor, Snap.IsBossFloor, GameActions.InCombat, enemies.Count(n => me != null && n.TargetObjectId == me.GameObjectId),
            GameActions.HpRatio, (float)(Plan?.EmergencyHp ?? 0), raisingArmed || GameActions.HasStatusNamed("Raising"), Snap.PassageActive, behindSchedule, handled)
        {
            Title = Run?.Kind == RunKind.Title,
            PassageProgress = Snap.PassageProgress,
            RoomWanted = StoneRoomWanted,
            Doomed = blowUpKills,
            HeldStill = heatInTheOpen,
            AddsEnraging = enemies.Count(n => n.IsTargetable) >= 3 && AddsAboutToEnrage(),
            MonstersNear = enemies.Count(n => me != null && n.IsTargetable && GameActions.FlatDistance(n.Position, me.Position) < 40f),
            BadEnchantment = GameActions.HasStatus(Ids.ItemPenalty) || GameActions.HasAnyStatus(Ids.BadEnchantments)
                             || (Dungeon.Current.VotiveEffects.TryGetValue(Snap.CurrentEnchantment, out var lit) && lit.Bad),
        };
    }

    private int effectNoted;

    /// <summary>What a votive lit on the floor before does here, once a floor.</summary>
    private void NoteFloorEffect()
    {
        var id = Snap.CurrentEnchantment;
        if (id == effectNoted) return;
        effectNoted = id;
        if (Dungeon.Current.VotiveEffects.TryGetValue(id, out var e)) Note($"Floor {floor}: {e.Name}, {e.What}.");
        else if (id != 0) Plugin.Log.Debug("Floor {Floor}: floor effect {Id}", floor, id);
    }

    private void NoteStonesHeld()
    {
        var held = string.Join(", ", Snap.Stones.Where(s => s != 0).Select(s => $"{StoneName(s)} ({s})"));
        if (held == stonesHeld) return;
        stonesHeld = held;
        Plugin.Log.Info("Floor {Floor}: holding {Stones}", floor, held.Length == 0 ? "no stones" : held);
    }
}
