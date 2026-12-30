using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Learns how hard each enemy cast hits: when a cast near us ends, our HP right then is compared with
/// our HP a moment later, and the drop (share of max HP) goes to the brain. Next time that cast starts,
/// a potion goes in first if it would leave us too low, and a tank's invulnerability if it would kill.
/// Nothing is hand-written: every cast in the Palace gets measured, bosses and monsters alike.
/// </summary>
public sealed unsafe partial class Runner
{
    private readonly Dictionary<ulong, (uint Action, string Name, string Caster, bool OnUs)> castsSeen = [];
    private readonly List<Learning.EndedCast> endedCasts = [];
    private readonly List<(string Name, float HpBefore, DateTime At, bool OnUs)> pendingHits = [];
    private DateTime lastHitScan = DateTime.MinValue;
    private float lastScanHp = -1f;
    private DateTime lastInTrapForm = DateTime.MinValue;

    /// <summary>Someone standing there is in what the monster is casting. False too when the game's data doesn't say.</summary>
    private bool Reaches(IBattleNpc n, Vector3 spot)
        => Learning.Bestiary.Ability(n.CastActionId) is { HideFrom: true } ? !OutOfItsWay(n.Position, spot, n.CastActionId)
            : AreaOf(n) is { } area && !area.Safe(spot);

    /// <summary>An area about to land where we stand, that can be walked out of and isn't known to be harmless.</summary>
    private bool WouldHit(IBattleNpc n, Vector3 at)
        => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && n.CastActionId != 0 && !CoversTheRoom(n) && Reaches(n, at) && !Brain.NeverHurt(ActionName(n.CastActionId));

    private bool HitComing(Vector3 at) => Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => WouldHit(n, at));

    /// <summary>One of those that takes 30% of our HP or more.</summary>
    private bool HardHitComing(Vector3 at)
        => Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => WouldHit(n, at)
            && Math.Max(Brain.WorstHit(ActionName(n.CastActionId)), Learning.Bestiary.ExpectedShare(n.CastActionId)) >= BigHit);

    private const double BigHit = 0.3;
    private (string Action, double Share, DateTime At, string? Attacker) bigStruck = (string.Empty, 0, DateTime.MinValue, null);

    /// <summary>The game says what hit us: kept for a big one, until it's three seconds old or a bigger one comes.</summary>
    private void NoteStruck(uint attacker, uint action, uint damage)
    {
        var now = DateTime.UtcNow;
        if (GameActions.Player is not { MaxHp: > 0 } player || damage / (double)player.MaxHp is var share && share < BigHit) return;
        if (share >= bigStruck.Share || now - bigStruck.At > TimeSpan.FromSeconds(3))
            bigStruck = (ActionName(action), share, now, Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => n.EntityId == attacker && GameActions.IsEnemy(n))?.En());
    }

    /// <summary>Whose big hit it was around then, a plain or instant attack too. Null when there was none.</summary>
    private string? StruckByWhom(DateTime at) => StruckBy(at) == null ? null : bigStruck.Attacker;

    /// <summary>What the big hit around then was, null when there was none.</summary>
    private string? StruckBy(DateTime at) => (at - bigStruck.At).Duration() < TimeSpan.FromSeconds(2) ? bigStruck.Action : null;

    private void MeasureHits(DateTime now)
    {
        if (now - lastHitScan < TimeSpan.FromSeconds(0.1)) return;
        lastHitScan = now;
        var player = GameActions.Player;
        if (player == null || player.MaxHp == 0) return;
        var hp = GameActions.IsDead ? 0f : GameActions.HpRatio;
        // A hit can land in the same scan that sees its cast gone: the HP before it is the last scan's.
        var hpBefore = Math.Max(hp, lastScanHp);
        // A trap's form shows more HP than we have: as it ends half of it goes (30% for a Toad), and nobody hit us.
        if (GameActions.HasAnyStatus(Ids.TrapForms)) lastInTrapForm = now;
        else if (now - lastInTrapForm < TimeSpan.FromSeconds(0.5) && !GameActions.IsDead)
        {
            pendingHits.Clear();
            lastScanHp = hp;
        }
        NoteSuddenDrop(hp);

        // Hits waiting to be measured: the damage lands within about a second of the cast ending.
        for (var i = pendingHits.Count - 1; i >= 0; i--)
        {
            var (name, before, at, onUs) = pendingHits[i];
            if (now - at < TimeSpan.FromSeconds(1.2)) continue;
            pendingHits.RemoveAt(i);
            var drop = GameActions.IsDead ? before : before - hp;
            if (drop >= BigHit && StruckBy(at) is { } struck && struck != name) continue;
            if (Learning.DeathBlame.SomeoneElses(drop, new(string.Empty, name, before, 0, at, onUs), endedCasts, Brain.WorstHit)) continue;
            // Dodged or harmless counts too (0): otherwise only the hits that landed would be remembered.
            Brain.LearnHit(name, Math.Max(0f, drop));
            // Shared with the other installations (the site sums up everyone's worst).
            if (record != null)
            {
                var note = record.Hits.Find(h => h.Name == name);
                if (note == null && record.Hits.Count < 20) record.Hits.Add(note = new Learning.HitNote { Name = name });
                if (note != null) note.Share = Math.Max(note.Share, Math.Clamp(drop, 0f, 1f));
            }
        }

        if (!GameActions.InCombat && castsSeen.Count == 0) return;
        NoteAnyCasts(now, player.Position);

        var stillCasting = new HashSet<ulong>();
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsCasting || n.CastActionId == 0) continue;
            if (Vector3.Distance(n.Position, player.Position) > 40f) continue;
            stillCasting.Add(n.GameObjectId);
            castsSeen[n.GameObjectId] = (n.CastActionId, ActionName(n.CastActionId), n.En(), Reaches(n, player.Position));
        }

        endedCasts.RemoveAll(c => deadSince == DateTime.MinValue && now - c.At > TimeSpan.FromSeconds(5));
        // Casts that just ended: measure what they do to us.
        foreach (var id in castsSeen.Keys.Where(k => !stillCasting.Contains(k)).ToList())
        {
            var (_, action, caster, onUs) = castsSeen[id];
            pendingHits.Add((action, hpBefore, now, onUs));
            endedCasts.Add(new(caster, action, hpBefore, Brain.ExpectedHit(action), now, onUs));
            castsSeen.Remove(id);
        }
    }

    /// <summary>
    /// Half our HP or more gone between two scans (0.1 s) with no cast to blame: an instant move such as
    /// Final Sting. Logged with who was around, so the next fix knows what to look for.
    /// </summary>
    private void NoteSuddenDrop(float hp)
    {
        var before = lastScanHp;
        lastScanHp = GameActions.IsDead ? 0f : hp;
        if (before < 0 || before - lastScanHp < 0.5f || !GameActions.InCombat) return;
        var player = GameActions.Player!;
        var near = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && Vector3.Distance(n.Position, player.Position) < 30f)
            .Select(n => $"{n.En()}{(n.IsDead ? " (dead)" : string.Empty)} {n.CurrentHp * 100 / Math.Max(1u, n.MaxHp)}%")
            .ToList();
        Note($"Floor {floor}: lost {(before - lastScanHp) * 100:F0}% HP in one go with no cast seen (near: {(near.Count > 0 ? string.Join(", ", near) : "nobody")}).");
        var cutoff = DateTime.UtcNow - TimeSpan.FromSeconds(15);
        Plugin.Log.Info("Floor {Floor}: casts in the last 15 s: {Casts}", floor,
            string.Join("; ", recentCasts.Where(c => c.At >= cutoff).Select(c => c.Text).DefaultIfEmpty("none")));
    }

    private readonly List<(DateTime At, ulong Id, uint Action, string Text)> recentCasts = [];

    /// <summary>
    /// Every cast within 50 y, enemy or not, targetable or not: when a big hit comes with "no cast seen", these say
    /// whether a hidden actor (a helper casting for a monster) or an odd kind of caster did it.
    /// </summary>
    private void NoteAnyCasts(DateTime now, Vector3 at)
    {
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!n.IsCasting || n.CastActionId == 0 || Vector3.Distance(n.Position, at) > 50f) continue;
            if (recentCasts.Any(c => c.Id == n.GameObjectId && c.Action == n.CastActionId && now - c.At < TimeSpan.FromSeconds(10))) continue;
            recentCasts.Add((now, n.GameObjectId, n.CastActionId,
                $"{n.En()} (kind {(byte)n.BattleNpcKind}, {(n.IsTargetable ? "targetable" : "untargetable")}, {(n.IsDead ? "dead, " : "")}{Vector3.Distance(n.Position, at):F0} y) {ActionName(n.CastActionId)} #{n.CastActionId} {n.TotalCastTime:F1}s"));
        }
        recentCasts.RemoveAll(c => now - c.At > TimeSpan.FromSeconds(30));
    }

    /// <summary>Learned hits from any enemy: top up before one that would leave us under 20%, if a potion can change that.</summary>
    private void BraceForLearnedHits(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead) return;
        var hp = GameActions.HpRatio;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || !n.IsCasting || n.CastActionId == 0 || !CastDue(n)) continue;
            if (Vector3.Distance(n.Position, player.Position) > 40f) continue;
            // One we hide from does nothing to us in cover: a potion only when there's none.
            if (Learning.Bestiary.Ability(n.CastActionId) is { HideFrom: true } && !(noCover && coverCaster == n.GameObjectId)) continue;
            var name = ActionName(n.CastActionId);
            // What we measured, or the bestiary's "N% of max HP" the first time we meet it.
            var expect = Math.Max(Brain.ExpectedHit(name), Learning.Bestiary.ExpectedShare(n.CastActionId));
            // One that takes everything (Ecliptic Meteor) is dodged: no potion makes up for it.
            if (expect is < 0.15 or >= 0.95) continue;
            if (hp - expect < 0.2f && !(hp < 0.8f && DrinkInstant(now, $"{name} hits for about {expect:P0}")))
                TryPotion(now, $"{name} hits for about {expect:P0}");
        }
    }

    /// <summary>A cast we know would take at least what we have left.</summary>
    private bool LearnedLethal(string castName)
        => Brain.ExpectedHit(castName) is var e && e >= 0.5 && e >= GameActions.HpRatio - 0.02;

    private DateTime screamLands = DateTime.MinValue;

    /// <summary>
    /// Ixtab (40) and Ah Puch (140): an add still up when the boss's Scream lands uses Tornado, 99,999 damage that no
    /// defensive holds. Scream also freezes us in Terror a second later, until after the Tornado: the invulnerability goes up
    /// between the two. Not before: it lasts 10 s, and the boss's Shadow Flare lands 8 s after the Scream on whoever the
    /// Tornado left at 1 HP. The add's name while it's time, or null.
    /// </summary>
    private string? TornadoComing(DateTime now)
    {
        var player = GameActions.Player;
        if (!Snap.IsBossFloor || player == null) return null;
        string? add = null;
        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (!GameActions.IsEnemy(n) || n.IsDead || n.CurrentHp == 0 || Vector3.Distance(n.Position, player.Position) > 50f) continue;
            if (!n.En().Contains("Ixtab", StringComparison.OrdinalIgnoreCase) && !n.En().Contains("Ah Puch", StringComparison.OrdinalIgnoreCase))
            {
                if (n.GameObjectId != bossActorId) add = n.En();
            }
            else if (n.IsCasting && n.CastActionId != 0 && ActionName(n.CastActionId).Equals("Scream", StringComparison.OrdinalIgnoreCase))
                screamLands = now + TimeSpan.FromSeconds(n.TotalCastTime - n.CurrentCastTime);
        }
        return TornadoRule.Now((now - screamLands).TotalSeconds) ? add : null;
    }
}
