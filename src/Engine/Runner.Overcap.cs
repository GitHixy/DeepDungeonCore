using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Game;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// A gold coffer holding a pomander we already have 3 of: "You return the pomander to the coffer.
/// You cannot carry any more of that item." (log #7222). The coffer stays. Using one of ours and
/// opening it again is a free use: we end up at 3 again. VBM remembers the coffer and leaves it
/// alone while we're at 3, and goes back to it once we're at 2.
/// So the stack is kept full until the wall (no using one early "to make room") and spent only
/// when a coffer actually has another one.
/// </summary>
public sealed partial class Runner
{
    private const uint PomanderOvercapLog = 7222;

    private Pomander overcap = Pomander.None;
    private DateTime overcapAt = DateTime.MinValue;
    private int overcapFloor;
    /// <summary>One of the stack is about to be used: a moment's wait before trying a coffer. Not longer, or every other coffer waits too.</summary>
    private bool OvercapPending => overcap != Pomander.None && DateTime.UtcNow - overcapAt < TimeSpan.FromSeconds(6)
                                   || DateTime.UtcNow - overcapUsedAt < CofferAfterPomander;
    /// <summary>When one of the stack was used for the coffer in front of us.</summary>
    private DateTime overcapUsedAt = DateTime.MinValue;
    /// <summary>While the pomander's animation plays the game drops the opening: none before 2.1 s ever worked.</summary>
    private static readonly TimeSpan CofferAfterPomander = TimeSpan.FromSeconds(2.5);
    /// <summary>When a full stack was left in its coffer (nothing gained by using one): stop going back to it.</summary>
    private DateTime overcapLeftAt = DateTime.MinValue;

    /// <summary>The coffer in question, and since when one of ours is gone for what it holds.</summary>
    private ulong overcapCoffer;
    private ulong owedCoffer;
    private Pomander owedPomander;
    private DateTime owedSince = DateTime.MinValue;
    private int owedFloor;

    /// <summary>
    /// One of three is gone for the pomander in this coffer and it's still in there. VBM goes back for it only while the way out is closed,
    /// and a fight sends us elsewhere.
    /// </summary>
    private bool Owed(IGameObject o)
        => o.GameObjectId == owedCoffer && owedFloor == floor && GameActions.Player is { } me
           && CofferDetour.Owed(Snap.Count(owedPomander), (DateTime.UtcNow - owedSince).TotalSeconds, GameActions.FlatDistance(o.Position, me.Position));

    /// <summary>Right in front of us, or nobody asleep around it nor on the way.</summary>
    private bool FreeToFetch(IGameObject o, System.Numerics.Vector3 from)
        => GameActions.FlatDistance(o.Position, from) < 5f
           || (SleepersAround(o.Position, GuardRadius).Count == 0 && !SleeperOnTheWay(from, o.Position));

    private void GoBackForIt(Pomander p, DateTime now)
    {
        if (overcapCoffer == 0) return;
        owedCoffer = overcapCoffer;
        owedPomander = p;
        owedSince = now;
        owedFloor = floor;
        overcapCoffer = 0;
        dropTried.Remove(owedCoffer);
    }

    private void OnOvercapLogMessage(ILogMessage message)
    {
        // Each plugin of the family hears every dungeon's messages.
        if (message.LogMessageId != PomanderOvercapLog || !Snap.InPalace) return;
        try
        {
            if (!message.TryGetIntParameter(0, out var id) || id <= 0) return;
            // The message names the item by its DeepDungeonItem row.
            var item = Dungeon.Current.ItemOfRow((uint)id);
            if (item == Pomander.None) return;
            overcap = item;
            overcapAt = DateTime.UtcNow;
            overcapFloor = floor;
            overcapCoffer = GameActions.Player is { } me
                ? Plugin.ObjectTable.Where(o => o.BaseId == Dungeon.Current.GoldCoffer && o.IsTargetable && GameActions.FlatDistance(o.Position, me.Position) < 5f)
                    .OrderBy(o => GameActions.FlatDistance(o.Position, me.Position)).FirstOrDefault()?.GameObjectId ?? 0
                : 0;
            Plugin.Log.Info("Floor {Floor}: the coffer holds a {Pomander} and we have 3 already", floor, overcap);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read the pomander overcap message");
        }
    }

    /// <summary>Use one of the full stack, so the coffer can be opened again.</summary>
    private void UseOvercapPomander(DateTime now)
    {
        if (overcap == Pomander.None) return;
        var p = overcap;
        // Stale (VBM went elsewhere, or the floor changed): forget it.
        if (now - overcapAt > TimeSpan.FromSeconds(120) || Snap.Count(p) < 3 || overcapFloor != floor)
        {
            // VBM can be set to use one by itself: the coffer is owed all the same.
            if (overcapFloor == floor && Snap.Count(p) == 2) GoBackForIt(p, now);
            overcap = Pomander.None;
            return;
        }
        if (GameActions.InCombat || GameActions.IsDead || GameActions.Transformed || GameActions.Player is not { } player) return;
        // Opened in a fight, we may be elsewhere by now: none is used for a coffer we wouldn't get back to.
        var coffer = Plugin.ObjectTable.FirstOrDefault(o => o.GameObjectId == overcapCoffer);
        if (coffer is not { IsTargetable: true } || !CofferDetour.Owed(0, 0, GameActions.FlatDistance(coffer.Position, player.Position))
            || !FreeToFetch(coffer, player.Position)) return;
        // Nothing to gain: a transformation, Witching, Petrification or Storms out of combat would just be burnt (Storms' HP loss
        // comes back out of combat), and a second Raising is refused while one is armed. The coffer stays for later.
        // An Alteration only where its mimics are worth meeting, and no Flight after one: it would empty the changed room.
        var alters = Run?.Kind == RunKind.Title && AlterRule.Worth(floor, Snap.Count(p), Dungeon.Current.AlteredFloors, behindSchedule, usedThisFloor);
        if (Array.IndexOf(Dungeon.Current.Transformations, p) >= 0 || p is Pomander.Witching or Pomander.Storms or Pomander.Petrification
            || (p == Pomander.Alteration && !alters) || (p == Pomander.Flight && usedThisFloor.Contains(Pomander.Alteration))
            || (p == Pomander.Raising && (raisingArmed || GameActions.HasStatusNamed("Raising"))))
        {
            Plugin.Log.Debug("Floor {Floor}: {Pomander} at 3, nothing gained by using one: coffer left", floor, p);
            overcapLeftAt = now;
            overcap = Pomander.None;
            return;
        }
        // Item Penalty, or the game turned it down on this floor already: none can be used, so none fits.
        if ((p != Pomander.Serenity && GameActions.ItemsBlocked) || pomanderFailures.GetValueOrDefault(p) >= 2)
        {
            Note($"Floor {floor}: {Palace.Name(p)} can't be used here and we have 3: leaving the coffer.");
            overcapLeftAt = now;
            overcap = Pomander.None;
            if (GameActions.Player is { } me)
                foreach (var c in Plugin.ObjectTable.Where(o => IsCoffer(o) && GameActions.FlatDistance(o.Position, me.Position) < 5f))
                {
                    dropTried.Add(c.GameObjectId);
                    cairnCoffersTried.Add(c.GameObjectId);
                }
            return;
        }
        if (UsePomanderTracked(p, now))
        {
            Note($"Floor {floor}: {Palace.Name(p)} used to take the coffer's one (we had 3).");
            overcap = Pomander.None;
            overcapUsedAt = now;
            GoBackForIt(p, now);
            dropInteracts = 0;
        }
    }
}
