using System;
using System.Linq;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using AutoPalace.Models;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace AutoPalace.Engine;

/// <summary>Home, an inn or the Free Company's house once the bot is done. Mapping the Realm makes the trip.</summary>
public sealed partial class Runner
{
    /// <summary>Innkeepers stand behind a counter: the walker stops in front of it.</summary>
    private const float KeeperReach = 12f;

    private const int MaxAsks = 8;

    private AfterDeathAction trip;
    private Inn? tripInn;
    private bool tripUnderWay;
    private int tripAsks;
    private DateTime tripStart, tripBusyAt, tripActionAt;

    /// <summary>Where we're going, for the window. Null when nowhere.</summary>
    public string? TripGoal { get; private set; }

    public static bool IsTrip(AfterDeathAction a) => a is AfterDeathAction.GoHome or AfterDeathAction.GoToInn or AfterDeathAction.GoToFcHouse;

    /// <summary>The inn picked in the settings.</summary>
    public static Inn InnOf(Configuration config) => TripRule.Inns[Math.Clamp(config.TripInn, 0, TripRule.Inns.Count - 1)];

    /// <summary>Called once stopped: the trip goes on with the bot off.</summary>
    private void BeginTrip(AfterDeathAction where)
    {
        if (!IsTrip(where)) return;
        if (!Navmesh.CanTravel)
        {
            Say($"Staying outside {Dungeon.Current.Inside}: the trip needs Mapping the Realm.", error: true);
            return;
        }
        trip = where;
        tripInn = where == AfterDeathAction.GoToInn ? InnOf(Config) : null;
        tripUnderWay = false;
        tripAsks = 0;
        tripStart = tripBusyAt = DateTime.UtcNow;
        TripGoal = where switch
        {
            AfterDeathAction.GoToInn => $"the inn in {tripInn!.City}",
            AfterDeathAction.GoToFcHouse => "the Free Company's house",
            _ => "home",
        };
        Say($"Done here: on the way to {TripGoal}.".Replace("to home", "home"));
    }

    /// <summary>Gives the trip up and stops walking.</summary>
    public void CancelTrip()
    {
        if (TripGoal == null) return;
        TripGoal = null;
        if (tripUnderWay) Navmesh.StopTravel();
        Note("Trip cancelled.");
    }

    /// <summary>Every frame, running or not.</summary>
    public void TickTrip()
    {
        if (TripGoal == null || Running) return;
        var now = DateTime.UtcNow;
        if (now < tripActionAt) return;
        tripActionAt = now.AddMilliseconds(500);
        if (!Plugin.ClientState.IsLoggedIn || GameActions.Player == null || GameActions.BetweenAreas || GameActions.BoundByDuty)
        {
            tripBusyAt = now;
            return;
        }
        if (!tripUnderWay)
        {
            if (now - tripStart > TimeSpan.FromMinutes(2)) EndTrip("Couldn't set off");
            else if (GameActions.Ready && !GameActions.Occupied && !GameActions.InCombat) SetOff(now);
            return;
        }

        if (Navmesh.Travelling) tripBusyAt = now;
        var keeper = tripInn == null ? null : GameActions.Nearest(tripInn.Keeper);
        var atKeeper = keeper != null && GameActions.DistanceTo(keeper.Position) < KeeperReach;
        switch (TripRule.Next(InsideGoal(), atKeeper, now - tripBusyAt, now - tripStart))
        {
            case TripStep.Arrived:
                Say($"Arrived: {TripGoal}.");
                TripGoal = null;
                break;
            case TripStep.EnterRoom:
                AskForRoom(now, keeper!);
                break;
            case TripStep.GiveUp:
                Navmesh.StopTravel();
                Plugin.Log.Warning("The trip stopped in territory {Territory} at {Where} after {Seconds:F0} s; innkeeper {Keeper}. The walker says: {Why}",
                    GameActions.Territory, GameActions.Player.Position, (now - tripStart).TotalSeconds,
                    tripInn == null ? "not needed" : keeper == null ? "not in sight" : $"{GameActions.DistanceTo(keeper.Position):F1} y away", Navmesh.TravelFailure);
                EndTrip("Couldn't get there");
                break;
        }
    }

    private void EndTrip(string why)
    {
        Say($"{why} ({TripGoal}): staying here.", error: true);
        TripGoal = null;
    }

    private void SetOff(DateTime now)
    {
        tripUnderWay = true;
        tripBusyAt = now;
        if (tripInn != null)
        {
            if (!Navmesh.TravelToNpc(tripInn.Keeper)) EndTrip("Mapping the Realm refused the trip");
            return;
        }
        var type = trip == AfterDeathAction.GoToFcHouse ? EstateType.FreeCompanyEstate
            : OwnsHere(EstateType.PersonalEstate) ? EstateType.PersonalEstate : EstateType.ApartmentRoom;
        if (!OwnsHere(type))
        {
            EndTrip("None on this world");
            return;
        }
        Navmesh.TravelToHouse(type switch
        {
            EstateType.FreeCompanyEstate => "fc",
            EstateType.PersonalEstate => "private",
            _ => "apartment",
        });
    }

    private static bool OwnsHere(EstateType type)
    {
        var id = HousingManager.GetOwnedHouseId(type);
        return id.WorldId != 0 && id.WorldId == Plugin.ObjectTable.LocalPlayer?.CurrentWorld.RowId;
    }

    private unsafe bool InsideGoal()
    {
        if (tripInn != null) return GameActions.Territory == tripInn.Room;
        var housing = HousingManager.Instance();
        return housing != null && housing->IsInside();
    }

    private unsafe void AskForRoom(DateTime now, Dalamud.Game.ClientState.Objects.Types.IGameObject keeper)
    {
        tripActionAt = now.AddSeconds(1);
        if (Addons.TryGetReady(Addons.SelectYesno, out var yesno)) Addons.ClickYes(yesno);
        else if (Addons.TryGetReady(Addons.SelectIconString, out var icons))
            Addons.SelectOption(icons, TripRule.RoomLine(Addons.MenuEntries(icons, true), RoomLineOf(tripInn!.Room)));
        else if (Addons.TryGetReady(Addons.SelectString, out var menu))
            Addons.SelectOption(menu, TripRule.RoomLine(Addons.MenuEntries(menu, false), RoomLineOf(tripInn!.Room)));
        else if (Addons.TryGetReady(Addons.Talk, out var talk)) Addons.AdvanceTalk(talk);
        else if (GameActions.Ready && !GameActions.Occupied)
        {
            if (++tripAsks > MaxAsks)
            {
                EndTrip("The innkeeper didn't answer");
                return;
            }
            // Every second try from closer, in case it's out of reach from here.
            if (tripAsks % 2 == 0 && GameActions.DistanceTo(keeper.Position) > 3f) Navmesh.MoveTo(keeper.Position);
            else GameActions.Interact(keeper);
            tripActionAt = now.AddSeconds(3);
        }
    }

    /// <summary>What the game calls the way into this room, in the player's language. Empty for the oldest inns.</summary>
    private static string RoomLineOf(uint room)
        => Plugin.DataManager.GetExcelSheet<Warp>().Where(w => w.TerritoryType.RowId == room)
            .Select(w => w.Name.ExtractText()).FirstOrDefault(n => n.Length > 0) ?? string.Empty;
}
