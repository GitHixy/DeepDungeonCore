using System;
using System.IO;
using System.IO.Compression;

namespace AutoPalace.Learning;

/// <summary>What was decided. The numbers are in the files: only add.</summary>
public enum ChoiceTopic : byte
{
    /// <summary>A tank's pack size: 0 is one at a time.</summary>
    Pull = 1,
    /// <summary>1 when a rest begins, 0 when it ends.</summary>
    Rest,
    /// <summary>A <see cref="Game.Pomander"/> was asked for.</summary>
    Pomander,
    /// <summary>A stone (magicite, incense) was asked for.</summary>
    Stone,
    /// <summary>A sleeping monster was pulled into the fight: its number in the recording.</summary>
    PullIn,
}

[Flags]
public enum StateFlags : byte
{
    None = 0,
    Rampart = 1,
    BigDefensive = 2,
    Invulnerable = 4,
    ItemsBlocked = 8,
    HeadingOut = 16,
    TrapsKnown = 32,
}

/// <summary>What the plugin had to decide with, next to what the recording already shows.</summary>
public readonly record struct DecisionState
{
    public int Level { get; init; }
    public int Weapon { get; init; }
    public int Armor { get; init; }
    public int InstantPotions { get; init; }
    public int RegenPotions { get; init; }
    /// <summary>Seconds until the next instant potion.</summary>
    public int PotionIn { get; init; }
    public int SetSeconds { get; init; }
    public int Passage { get; init; }
    /// <summary>The three defensives when ready, and the floor's circumstances.</summary>
    public StateFlags Flags { get; init; }
    /// <summary>Two bits for each kind held, from <see cref="Pack"/>.</summary>
    public ulong Pomanders { get; init; }
    public (byte First, byte Second, byte Third) Stones { get; init; }

    public static ulong Pack(ReadOnlySpan<int> counts)
    {
        var packed = 0ul;
        for (var i = 0; i < counts.Length; i++) packed |= (ulong)Math.Clamp(counts[i], 0, 3) << (2 * i);
        return packed;
    }

    /// <summary>The same but for the clocks, which run on their own.</summary>
    public bool SameAs(DecisionState other)
        => this with { PotionIn = 0, SetSeconds = 0 } == other with { PotionIn = 0, SetSeconds = 0 };
}

/// <summary>
/// One floor's fights as a small binary file: who was there, where, casting what, at what HP. Monsters are numbered in
/// the order they were seen and we are 0; no name, world or id of ours goes in. AutoPalace/tools/fight_recording.py
/// reads it: a change here needs one there and a new <see cref="Format"/>.
/// The file is "DDF" and the format's number, then a Brotli stream: the territory and our max HP, then the events, each
/// one its kind, the tenths of a second since the one before, and its fields. Whole numbers are 7-bit encoded,
/// positions are tenths of a yalm in 16 bits.
/// </summary>
public sealed class FightRecording : IDisposable
{
    public const byte Format = 4;

    /// <summary>Past this a floor stops being recorded (the end is still written).</summary>
    public const int MaxBytes = 1024 * 1024;

    private enum Event : byte { Actor = 1, Move, CastStart, CastEnd, Hp, StatusOn, StatusOff, Dead, Combat, OnUs, End, Hit, Act, State, Choice }

    private readonly MemoryStream stream = new();
    private readonly BinaryWriter writer;
    private int lastTenths;

    public FightRecording(uint territory, uint ourMaxHp)
    {
        writer = new BinaryWriter(stream);
        writer.Write7BitEncodedInt64(territory);
        writer.Write7BitEncodedInt64(ourMaxHp);
    }

    public void Dispose() => writer.Dispose();

    public void Actor(double sec, int who, byte kind, uint nameId, uint baseId, uint maxHp, float hitbox)
    {
        if (!Begin(Event.Actor, sec, who)) return;
        writer.Write(kind);
        writer.Write7BitEncodedInt64(nameId);
        writer.Write7BitEncodedInt64(baseId);
        writer.Write7BitEncodedInt64(maxHp);
        writer.Write((byte)Math.Clamp(hitbox * 10f, 0f, 255f));
    }

    public void Move(double sec, int who, float x, float z, float rotation)
    {
        if (!Begin(Event.Move, sec, who)) return;
        Spot(x, z);
        writer.Write(Turn(rotation));
    }

    public void CastStart(double sec, int who, uint action, float castTime, float rotation, float x, float z)
    {
        if (!Begin(Event.CastStart, sec, who)) return;
        writer.Write7BitEncodedInt64(action);
        writer.Write7BitEncodedInt((int)Math.Clamp(castTime * 10f, 0f, 6000f));
        writer.Write(Turn(rotation));
        Spot(x, z);
    }

    public void CastEnd(double sec, int who) => Begin(Event.CastEnd, sec, who);

    public void Hp(double sec, int who, byte share)
    {
        if (Begin(Event.Hp, sec, who)) writer.Write(share);
    }

    public void StatusOn(double sec, uint status, float left, int who = 0)
    {
        if (!Begin(Event.StatusOn, sec, who)) return;
        writer.Write7BitEncodedInt64(status);
        writer.Write7BitEncodedInt((int)Math.Clamp(left * 10f, 0f, 36000f));
    }

    public void StatusOff(double sec, uint status, int who = 0)
    {
        if (Begin(Event.StatusOff, sec, who)) writer.Write7BitEncodedInt64(status);
    }

    public void Dead(double sec, int who) => Begin(Event.Dead, sec, who);

    public void Combat(double sec, bool on)
    {
        if (Begin(Event.Combat, sec, 0)) writer.Write(on);
    }

    /// <summary>A monster is after us, or no longer is.</summary>
    public void OnUs(double sec, int who, bool on)
    {
        if (Begin(Event.OnUs, sec, who)) writer.Write(on);
    }

    /// <summary>Damage to us, from a monster (0: from something else, or from one not seen yet).</summary>
    public void Hit(double sec, int who, uint action, uint damage)
    {
        if (!Begin(Event.Hit, sec, who)) return;
        writer.Write7BitEncodedInt64(action);
        writer.Write7BitEncodedInt64(damage);
    }

    /// <summary>Something we used: the game's kind of action (1 a skill, 2 an item) and its id.</summary>
    public void Act(double sec, byte kind, uint action)
    {
        if (!Begin(Event.Act, sec, 0)) return;
        writer.Write(kind);
        writer.Write7BitEncodedInt64(action);
    }

    public void State(double sec, DecisionState s)
    {
        if (!Begin(Event.State, sec, 0)) return;
        foreach (var n in (ReadOnlySpan<int>)[s.Level, s.Weapon, s.Armor, s.InstantPotions, s.RegenPotions, s.PotionIn, s.SetSeconds, s.Passage])
            writer.Write7BitEncodedInt(Math.Max(0, n));
        writer.Write((byte)s.Flags);
        writer.Write7BitEncodedInt64((long)s.Pomanders);
        writer.Write(s.Stones.First);
        writer.Write(s.Stones.Second);
        writer.Write(s.Stones.Third);
    }

    public void Choice(double sec, ChoiceTopic topic, int value)
    {
        if (!Begin(Event.Choice, sec, 0)) return;
        writer.Write((byte)topic);
        writer.Write7BitEncodedInt(value);
    }

    /// <summary>The finished file. Compressing takes a moment: not on the game's thread.</summary>
    public byte[] Finish(double sec, bool died)
    {
        Header(Event.End, sec, 0);
        writer.Write(died);
        writer.Flush();
        using var file = new MemoryStream();
        file.Write([(byte)'D', (byte)'D', (byte)'F', Format]);
        using (var brotli = new BrotliStream(file, CompressionLevel.SmallestSize, leaveOpen: true))
            brotli.Write(stream.GetBuffer(), 0, (int)stream.Length);
        return file.ToArray();
    }

    /// <summary>HP as a byte. Zero only when there's none left.</summary>
    public static byte Share(uint hp, uint maxHp)
        => hp == 0 || maxHp == 0 ? (byte)0 : (byte)Math.Clamp(hp * 255.0 / maxHp, 1, 255);

    private bool Begin(Event kind, double sec, int who)
    {
        if (stream.Length >= MaxBytes) return false;
        Header(kind, sec, who);
        return true;
    }

    private void Header(Event kind, double sec, int who)
    {
        var tenths = Math.Max(lastTenths, (int)(sec * 10));
        writer.Write((byte)kind);
        writer.Write7BitEncodedInt(tenths - lastTenths);
        writer.Write7BitEncodedInt(who);
        lastTenths = tenths;
    }

    private void Spot(float x, float z)
    {
        writer.Write(Tenths(x));
        writer.Write(Tenths(z));
    }

    private static short Tenths(float v) => (short)Math.Clamp(MathF.Round(v * 10f), short.MinValue, short.MaxValue);

    /// <summary>A facing in radians as 1/256 of a turn.</summary>
    private static byte Turn(float radians) => (byte)((int)MathF.Round(radians / MathF.Tau * 256f) & 255);
}
