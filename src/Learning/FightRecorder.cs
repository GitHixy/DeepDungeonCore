using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AutoPalace.Learning;

/// <summary>Writes the floor's fights down as they happen (<see cref="FightRecording"/>). Only us and the monsters: other players are never looked at.</summary>
public sealed unsafe class FightRecorder : IDisposable
{
    private const float Range = 40f;
    private const int MaxActors = 300;
    private const double MoveEvery = 0.5;
    private const float MoveStep = 0.3f;

    private sealed class Seen
    {
        public int Index;
        public double MovedAt = double.MinValue;
        public Vector3 At;
        public double HpAt = double.MinValue;
        public byte Hp;
        public uint Cast;
        public float CastElapsed;
        public bool OnUs;
        public bool Dead;
        public readonly Dictionary<uint, float> Statuses = [];
    }

    /// <summary>Slows and Heavies: they lock nothing, so the game's sheet doesn't tell them from any other status.</summary>
    private static readonly HashSet<uint> Slowing = [9, 10, 14, 193, 240, 442, 561, 1107, 1141, 1344, 1346, 1509, 1595, 1796];

    private readonly Dictionary<ulong, Seen> actors = [];
    private readonly Dictionary<uint, float> statuses = [];
    private FightRecording? recording;
    private Seen us = new();
    private DateTime start;
    private DateTime lastScan;
    private bool inCombat;
    private DecisionState? state;

    private readonly ActionResults results;

    /// <summary>Told each hit on us, the attacker's entity id, the action and the damage, whether the floor is recorded or not.</summary>
    private readonly Action<uint, uint, uint> struck;

    public FightRecorder(Action<uint, uint, uint> struck)
    {
        this.struck = struck;
        results = new ActionResults(HitUs, WeUsed);
        results.On(true);
    }

    public void Dispose()
    {
        Drop();
        results.Dispose();
    }

    private double Seconds => (DateTime.UtcNow - start).TotalSeconds;

    private void HitUs(uint attacker, uint action, uint damage)
    {
        recording?.Hit(Seconds, actors.TryGetValue(attacker, out var seen) ? seen.Index : 0, action, damage);
        struck(attacker, action, damage);
    }

    private void WeUsed(byte kind, uint action) => recording?.Act(Seconds, kind, action);

    /// <summary>A new floor. What was being recorded is thrown away.</summary>
    public void Begin(DateTime now)
    {
        Drop();
        if (GameActions.Player is not { MaxHp: > 0 } player) return;
        recording = new FightRecording(GameActions.Territory, player.MaxHp);
        start = now;
        lastScan = DateTime.MinValue;
        us = new Seen();
        inCombat = false;
        state = null;
        actors.Clear();
        statuses.Clear();
    }

    public void Drop()
    {
        recording?.Dispose();
        recording = null;
    }

    public void Tick(DateTime now)
    {
        if (recording == null || now - lastScan < TimeSpan.FromSeconds(0.1)) return;
        lastScan = now;
        if (GameActions.Player is not { } player) return;
        var sec = (now - start).TotalSeconds;

        if (inCombat != GameActions.InCombat) recording.Combat(sec, inCombat = GameActions.InCombat);
        Follow(sec, us, player);
        Statuses(sec, 0, player, statuses, _ => true);

        foreach (var n in Plugin.ObjectTable.OfType<IBattleNpc>())
        {
            if (Vector3.Distance(n.Position, player.Position) > Range) continue;
            if (!actors.TryGetValue(n.GameObjectId, out var seen))
            {
                if (n.IsDead || actors.Count >= MaxActors) continue;
                actors[n.GameObjectId] = seen = new Seen { Index = actors.Count + 1 };
                recording.Actor(sec, seen.Index, (byte)n.BattleNpcKind, n.NameId, n.BaseId, n.MaxHp, n.HitboxRadius);
            }
            Follow(sec, seen, n);
            Statuses(sec, seen.Index, n, seen.Statuses, HoldsBack);
            var onUs = !n.IsDead && GameActions.IsEnemy(n) && n.TargetObjectId == player.GameObjectId;
            if (onUs != seen.OnUs) recording.OnUs(sec, seen.Index, seen.OnUs = onUs);
        }
    }

    public bool Recording => recording != null;

    /// <summary>What there is to decide with, written when it changed.</summary>
    public void State(DecisionState now)
    {
        if (recording == null || state is { } before && before.SameAs(now)) return;
        state = now;
        recording.State(Seconds, now);
    }

    /// <summary>A decision, with the clocks as they were when it was taken.</summary>
    public void Choice(ChoiceTopic topic, int value, DecisionState now)
    {
        if (recording == null) return;
        if (state != now) recording.State(Seconds, now);
        state = now;
        recording.Choice(Seconds, topic, value);
    }

    /// <summary>A monster's number in the recording, 0 for one not seen yet.</summary>
    public int NumberOf(ulong gameObjectId) => actors.TryGetValue(gameObjectId, out var seen) ? seen.Index : 0;

    /// <summary>The floor is over: the recording, for <see cref="FightRecording.Finish"/> off the game's thread, and its length.</summary>
    public (FightRecording Recording, double Seconds)? Finish()
    {
        if (recording is not { } done) return null;
        recording = null;
        return (done, (DateTime.UtcNow - start).TotalSeconds);
    }

    private void Follow(double sec, Seen seen, IBattleChara c)
    {
        if (sec - seen.MovedAt >= MoveEvery && (seen.MovedAt < 0 || Vector3.Distance(seen.At, c.Position) >= MoveStep))
        {
            seen.MovedAt = sec;
            seen.At = c.Position;
            recording!.Move(sec, seen.Index, c.Position.X, c.Position.Z, c.Rotation);
        }

        // Ours at every change, to tell hits apart; a monster's falls all the time while we fight it.
        var hp = FightRecording.Share(c.CurrentHp, c.MaxHp);
        if (hp != seen.Hp && (seen.Index == 0 || hp == 0 || sec - seen.HpAt >= MoveEvery))
        {
            seen.Hp = hp;
            seen.HpAt = sec;
            recording!.Hp(sec, seen.Index, hp);
        }

        var action = c.IsCasting ? c.CastActionId : 0;
        // The same action again, started over between two looks.
        var again = action != 0 && action == seen.Cast && c.CurrentCastTime < seen.CastElapsed;
        if (action != seen.Cast || again)
        {
            if (seen.Cast != 0) recording!.CastEnd(sec, seen.Index);
            if (action != 0)
            {
                var chara = (BattleChara*)c.Address;
                var cast = chara->GetCastInfo();
                var at = cast != null ? (Vector3)cast->TargetLocation : c.Position;
                // Only a cast aimed at the ground has a place: otherwise it's where its target is.
                if (at == default) at = Plugin.ObjectTable.SearchById(c.CastTargetObjectId)?.Position ?? c.Position;
                recording!.CastStart(sec, seen.Index, action, c.TotalCastTime, chara->CastRotation, at.X, at.Z);
            }
            seen.Cast = action;
        }
        seen.CastElapsed = action != 0 ? c.CurrentCastTime : 0f;

        if (c.IsDead && !seen.Dead) recording!.Dead(sec, seen.Index);
        seen.Dead = c.IsDead;
    }

    /// <summary>Evasion Up, as the Orthos Diplocaulus's Peculiar Light may give the monsters around it: our attacks miss them.</summary>
    private static readonly HashSet<uint> Evading = [31, 1706, 2402];

    /// <summary>Stunned, asleep, bound, slowed, or hard to hit: why a monster stands still, hits less or lasts longer.</summary>
    private static bool HoldsBack(uint status)
        => Slowing.Contains(status) || Evading.Contains(status)
           || Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(status) is { } s && (s.LockMovement || s.LockActions);

    private void Statuses(double sec, int who, IBattleChara chara, Dictionary<uint, float> statuses, Func<uint, bool> counts)
    {
        var now = new Dictionary<uint, float>();
        foreach (var s in chara.StatusList)
            if (s.StatusId != 0 && counts(s.StatusId)) now[s.StatusId] = s.RemainingTime;
        foreach (var (id, left) in now)
            if (!statuses.TryGetValue(id, out var before) || left > before + 1f) recording!.StatusOn(sec, id, left, who);
        foreach (var id in statuses.Keys.Where(k => !now.ContainsKey(k))) recording!.StatusOff(sec, id, who);
        statuses.Clear();
        foreach (var (id, left) in now) statuses[id] = left;
    }
}
