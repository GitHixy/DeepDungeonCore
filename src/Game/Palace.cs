using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using Lumina.Excel.Sheets;

namespace AutoPalace.Game;

/// <summary>A copy of the Deep Dungeon director's state, taken once per tick.</summary>
public sealed class PalaceSnapshot
{
    public bool InPalace;
    public int DungeonId;
    public int Floor;
    public int PassageProgress;
    public int ReturnProgress;
    public int WeaponLevel;
    public int ArmorLevel;
    public int SyncedGearLevel;
    public int HoardCount;
    public int CurrentEnchantment;
    public int RoomsRevealed;
    public int RoomsTotal;
    /// <summary>The map marks more than one exit: all but one are fakes, each with a trap under it.</summary>
    public bool FakeExits;
    public bool LayoutIsBossArena;

    /// <summary>One more than the highest <see cref="Pomander"/> id.</summary>
    public const int ItemKinds = (int)Pomander.Petrification + 1;

    /// <summary>Count held of each pomander, by <see cref="Pomander"/> id.</summary>
    public readonly int[] Pomanders = new int[ItemKinds];

    /// <summary>Slot in the director's item list of each pomander, or -1.</summary>
    public readonly int[] PomanderSlots = new int[ItemKinds];

    /// <summary>The stones held (Heaven-on-High's magicite), by slot: which one, 0 for none.</summary>
    public readonly byte[] Stones = new byte[3];

    public bool PassageActive => PassageProgress >= 11;
    public bool ReturnActive => ReturnProgress >= 11;
    public bool IsBossFloor => AutoPalace.Dungeons.Dungeon.Current.IsBossFloor(Floor);

    /// <summary>0-19: which set of ten floors this is.</summary>
    public int Bracket => AutoPalace.Dungeons.Dungeon.Current.Bracket(Floor);

    public int Count(Pomander p) => Pomanders[(int)p];
}

/// <summary>Reads the Palace of the Dead state straight from the game.</summary>
public static unsafe class Palace
{
    private static uint[]? slotMap;

    /// <summary>DeepDungeon sheet: which pomander each of the 16 slots holds in the Palace.</summary>
    private static uint[] SlotMap
    {
        get
        {
            if (slotMap != null) return slotMap;
            var map = new uint[16];
            try
            {
                var row = Plugin.DataManager.GetExcelSheet<DeepDungeon>().GetRow(Dungeon.Current.DeepDungeonId);
                var i = 0;
                foreach (var slot in row.PomanderSlot)
                {
                    if (i >= map.Length) break;
                    map[i++] = slot.RowId;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Couldn't read the pomander slots, using the default order");
                for (var i = 0; i < map.Length; i++) map[i] = (uint)(i + 1);
            }
            return slotMap = map;
        }
    }

    public static InstanceContentDeepDungeon* Director
    {
        get
        {
            var ef = EventFramework.Instance();
            return ef == null ? null : ef->GetInstanceContentDeepDungeon();
        }
    }

    public static void Read(PalaceSnapshot s)
    {
        Array.Clear(s.Pomanders);
        Array.Fill(s.PomanderSlots, -1);
        Array.Clear(s.Stones);

        var dd = Director;
        if (dd == null)
        {
            s.InPalace = false;
            s.DungeonId = 0;
            s.Floor = 0;
            s.PassageProgress = s.ReturnProgress = 0;
            s.RoomsRevealed = s.RoomsTotal = 0;
            s.LayoutIsBossArena = false;
            return;
        }

        s.DungeonId = dd->DeepDungeonId;
        s.InPalace = s.DungeonId == Dungeon.Current.DeepDungeonId && Array.IndexOf(Dungeon.Current.Trials, GameActions.Territory) < 0;
        s.Floor = dd->Floor;
        s.PassageProgress = dd->PassageProgress;
        s.ReturnProgress = dd->ReturnProgress;
        s.WeaponLevel = dd->WeaponLevel;
        s.ArmorLevel = dd->ArmorLevel;
        s.SyncedGearLevel = dd->SyncedGearLevel;
        s.HoardCount = dd->HoardCount;
        s.CurrentEnchantment = dd->DeepDungeonGimmickEffectIdCurrent;
        s.LayoutIsBossArena = dd->LayoutInitializationType == 6;

        var map = SlotMap;
        var items = dd->Items;
        for (var i = 0; i < items.Length && i < map.Length; i++)
        {
            var id = (int)Dungeon.Current.ItemOfRow(map[i]);
            if (id == 0 || id >= s.Pomanders.Length) continue;
            s.Pomanders[id] = items[i].Count;
            s.PomanderSlots[id] = i;
        }

        var stones = dd->Magicite;
        for (var i = 0; i < stones.Length && i < s.Stones.Length; i++) s.Stones[i] = stones[i];

        var revealed = 0;
        var total = 0;
        foreach (var room in dd->MapData)
        {
            if (room == InstanceContentDeepDungeon.RoomFlags.None) continue;
            total++;
            if (room.HasFlag(InstanceContentDeepDungeon.RoomFlags.Revealed)) revealed++;
        }
        s.RoomsRevealed = revealed;
        s.RoomsTotal = total;

        Span<int> doors = stackalloc int[25];
        for (var i = 0; i < doors.Length && i < dd->MapData.Length; i++) doors[i] = (int)dd->MapData[i];
        s.FakeExits = Engine.FakeExitRule.OneIsFake(doors.ToArray());
        AutoPalace.Learning.ClosedCorridors.Update(s.DungeonId, s.Floor, dd->LayoutInitializationType, doors);
    }

    /// <summary>Uses a pomander. Returns false when it isn't held or the director is gone.</summary>
    public static bool UsePomander(PalaceSnapshot s, Pomander p)
    {
        var slot = s.PomanderSlots[(int)p];
        if (slot < 0 || s.Pomanders[(int)p] <= 0) return false;
        var dd = Director;
        if (dd == null) return false;
        dd->UsePomander((uint)slot);
        return true;
    }

    /// <summary>Uses the stone in a slot. False when it's empty or the director is gone.</summary>
    public static bool UseStone(PalaceSnapshot s, int slot)
    {
        if (slot < 0 || slot >= s.Stones.Length || s.Stones[slot] == 0) return false;
        var dd = Director;
        if (dd == null) return false;
        dd->UseStone((uint)slot);
        return true;
    }

    public static string Name(Pomander p) => Dungeon.Current.ItemName(p);

    public static IEnumerable<Pomander> All() => Dungeon.Current.Items;
}
