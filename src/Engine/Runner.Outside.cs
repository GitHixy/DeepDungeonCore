using AutoPalace.Dungeons;
using System.Linq;
using System;
using AutoPalace.Game;

namespace AutoPalace.Engine;

/// <summary>Quarrymill: getting to the captain and through his menus into the Palace.</summary>
public sealed unsafe partial class Runner
{
    private enum SaveMenuMode
    {
        None,
        Enter,
        Reset,
    }

    private SaveMenuMode saveMode;
    private bool resetDone;
    private int saveEnterTries;
    private bool sawFloorChoice;
    private int captainAttempts;
    private DateTime captainSince = DateTime.MinValue;
    private DateTime saveMenuSince = DateTime.MinValue;
    private DateTime queuedSince = DateTime.MinValue;
    private DateTime lastTeleport = DateTime.MinValue;
    private DateTime lastMove = DateTime.MinValue;

    private void ResetOutsideState()
    {
        entryTries = 0;
        entryTriedAt = DateTime.MinValue;
        saveMode = SaveMenuMode.None;
        resetDone = false;
        saveEnterTries = 0;
        sawFloorChoice = false;
        captainAttempts = 0;
        captainSince = DateTime.MinValue;
        queuedSince = DateTime.MinValue;
        ResetShopState();
        ResetSackState();
        ResetTomestones();
        ResetTravel();
    }

    private void UpdateOutside(DateTime now)
    {
        // The AI has nothing to do out here and would only get in vnavmesh's way.
        if (Vbm.AiEnabled && ActionReady(0.3))
        {
            Vbm.ClearPreset();
            Vbm.EnableAi(false);
        }

        if (Run == null && UpdateAfterDeath(now))
            return;

        if (stopWhenOutside || Config.StopAfterSet && SessionSets > 0 && Run == null)
        {
            Stop("the set is over, as asked");
            return;
        }

        if (Run == null && notOurs && !Config.TitleRun.Active)
        {
            notOurs = false;
            Stop("that run was started by hand, so its save isn't touched. To go on with it, pick its floor and slot under Continue a run you started yourself");
            return;
        }

        if (Run == null)
        {
            Run = Campaign.Next(Config);
            if (Run == null)
            {
                SetStep(Phase.Finished, $"Floor {Dungeon.Current.LastFloor} reached. Enjoy the title!");
                Say($"Campaign complete: floors 1-{Dungeon.Current.LastFloor} cleared solo.");
                Stop("campaign complete", quiet: true);
                Phase = Phase.Finished;
                return;
            }
            ResetOutsideState();
            Note(Run.Reason);

        }

        // The duty pop-up beats everything else.
        if (Addons.TryGetReady(Addons.ContentsFinderConfirm, out var confirm))
        {
            if (ActionReady(1.5))
            {
                Addons.Callback(confirm, true, 8);
                if (saveMode != SaveMenuMode.None && Run.StartFloor == Dungeon.Current.ShortcutFloor && !sawFloorChoice && Config.Floor51Unlocked == null)
                    Config.Floor51Unlocked = false;
                queuedSince = now;
                Note($"Entering: {(Run.Kind == RunKind.Title ? "title run" : "practice")}, slot {Run.Slot + 1}.");
            }
            SetStep(Phase.Queued, $"Entering {Dungeon.Current.Inside}");
            return;
        }

        if (queuedSince != DateTime.MinValue)
        {
            SetStep(Phase.Queued, $"Waiting for {Dungeon.Current.Inside} to load");
            if (now - queuedSince < TimeSpan.FromSeconds(45) || GameActions.BetweenAreas)
                return;
            queuedSince = DateTime.MinValue;
            Note($"{Dungeon.Current.Name} didn't load; talking to {Dungeon.Current.EntryNpcName} again.");
        }

        if (GameActions.BetweenAreas || GameActions.Player == null)
        {
            SetStep(Phase.Travelling, "Loading");
            return;
        }

        // The hall the Palace drops us in after a set: no teleporting from there, walk out the Exit.
        if (GameActions.Territory != Dungeon.Current.EntryTerritory && UpdateLeaveHall(now))
            return;

        // Tomestones near the cap: Knightshopper shops before we go back (it travels to the vendors itself).
        if (queuedSince == DateTime.MinValue && saveMode == SaveMenuMode.None && UpdateTomestones(now))
            return;

        if (GameActions.Territory != Dungeon.Current.EntryTerritory)
        {
            SetStep(Phase.Travelling, $"Teleporting to {Dungeon.Current.EntryPlace}");
            if (Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Casting]) return;
            if (GameActions.InCombat) { Step = "Waiting for combat to end before teleporting"; return; }
            if (now - lastTeleport > TimeSpan.FromSeconds(12) && GameActions.CanTeleport())
            {
                lastTeleport = now;
                if (!GameActions.Teleport(Dungeon.Current.EntryAetheryte))
                    Note($"Teleport to {Dungeon.Current.EntryPlace} refused; retrying.");
            }
            return;
        }

        // The Accursed Hoard's sacks: the appraiser opens them, while there's room for what comes out.
        if (queuedSince == DateTime.MinValue && saveMode == SaveMenuMode.None && UpdateSacks(now))
            return;

        // Potions first, while we're standing next to the vendor anyway.
        if (queuedSince == DateTime.MinValue && saveMode == SaveMenuMode.None && UpdateShopping(now))
            return;

        // Not enough potions for a run where every death is final (the shopping above already spent the potsherds):
        // stop and say so (no practice sets are played to earn them).
        if (Run.Kind == RunKind.Title && saveMode == SaveMenuMode.None)
        {
            var potions = GameActions.ItemCount(Dungeon.Current.PotionItem);
            if (potions < Config.RequiredSustainingPotions)
            {
                Stop($"only {potions} {Dungeon.Current.PotionName}s, {Config.RequiredSustainingPotions} needed to start a title set");
                return;
            }
        }

        UpdateCaptain(now);
    }

    private void UpdateCaptain(DateTime now)
    {
        if (captainSince == DateTime.MinValue) captainSince = now;

        // Menus sometimes get stuck (lag, a window we didn't expect): close everything and start over.
        if (now - captainSince > TimeSpan.FromSeconds(90))
        {
            captainAttempts++;
            if (captainAttempts >= 4)
            {
                Fail("The captain's menus didn't go as expected four times in a row. Check the Diagnostics log.");
                return;
            }
            Note($"The captain's menus took too long; starting over (attempt {captainAttempts + 1}).");
            CloseCaptainWindows();
            saveMode = SaveMenuMode.None;
            captainSince = now;
            return;
        }

        if (Addons.TryGetReady(Addons.SelectYesno, out var yesno))
        {
            SetStep(Phase.Captain, "Confirming");
            if (ActionReady(0.8))
            {
                Note($"Yes to \"{Addons.YesnoText(yesno)}\"");
                Addons.ClickYes(yesno);
                if (saveMode == SaveMenuMode.Reset)
                {
                    resetDone = true;
                    saveMode = SaveMenuMode.None;
                    Note($"Save slot {Run!.Slot + 1} reset.");
                }
            }
            return;
        }

        if (Addons.TryGetReady(Addons.SelectString, out var select))
        {
            SetStep(Phase.Captain, "Choosing");
            if (ActionReady(0.8))
            {
                // The start-floor menu lists floor 1 first and the shortcut floor second. Any other menu
                // on the way in (new save, solo) wants its first option.
                var options = Addons.Strings(select);
                // The potion vendor's menu, left open behind its exchange (Eureka Orthos: the Synthesis Node, whose
                // menu asks "What will you do?" like Khatun's): not ours to answer.
                var shopLine = PotionShop.Offer?.ShopName ?? Dungeon.Current.PotionMenuEntry;
                if (shopLine.Length > 0 && Addons.FindOption(options, o => o.Contains(shopLine.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    Note($"Menu [{string.Join(" | ", options)}] is the potion vendor's: closing it");
                    Addons.Close(select);
                    return;
                }
                // The menu writes the floor in words ("Floor fifty-one."), other clients may use the number.
                var shortcut = Dungeon.Current.ShortcutFloor.ToString();
                var isFloorChoice = Addons.FindOption(options, o => o.Contains(shortcut)
                    || o.Contains(Dungeon.Current.ShortcutWords, StringComparison.OrdinalIgnoreCase)) >= 0;
                var pick = 0;
                // The trial of the last boss, not the dungeon: the last line goes back.
                if (Dungeon.Current.Trials.Length > 0 && options.Any(o => o.Contains("Final Verse", StringComparison.OrdinalIgnoreCase)))
                {
                    pick = Addons.MenuEntries(select, false).Count - 1;
                    resetDone = true;
                    saveMode = SaveMenuMode.None;
                }
                else if (isFloorChoice)
                {
                    sawFloorChoice = true;
                    Config.Floor51Unlocked = true;
                    pick = Run!.StartFloor == Dungeon.Current.ShortcutFloor ? 1 : 0;
                }
                Note($"Menu [{string.Join(" | ", options)}]: option {pick + 1}");
                Addons.SelectOption(select, pick);
            }
            return;
        }

        if (Addons.TryGetReady(Addons.Talk, out var talk))
        {
            SetStep(Phase.Captain, $"Listening to {Dungeon.Current.EntryNpcName}");
            if (ActionReady(0.4))
                Addons.AdvanceTalk(talk);
            return;
        }

        if (Addons.TryGetReady(Addons.DeepDungeonSaveData, out var save))
        {
            SetStep(Phase.Captain, $"Save slot {Run!.Slot + 1}");
            if (saveMenuSince == DateTime.MinValue) saveMenuSince = now;
            if (!ActionReady(1.2)) return;

            // The slot was changed in the settings after Start: the run starts over with the new one.
            if (Run.Kind == RunKind.Title && Run.Slot != Config.TitleSlot)
            {
                Note($"The title run's slot is now {Config.TitleSlot + 1}: back to the menu.");
                Addons.Callback(save, true, -1);
                Run = Campaign.Next(Config);
                saveMode = SaveMenuMode.None;
                resetDone = false;
                saveEnterTries = 0;
                return;
            }

            if (saveMode == SaveMenuMode.Reset && !resetDone)
            {
                Addons.Callback(save, false, Run.Slot, 2);
                // If the slot was already empty there's nothing to confirm: count it as reset.
                resetDone = true;
                return;
            }

            if (saveMode != SaveMenuMode.Enter)
            {
                // Opened for resetting (or we don't know why): close it and come back through Enter.
                Addons.Callback(save, true, -1);
                saveMode = SaveMenuMode.None;
                return;
            }

            if (++saveEnterTries > MaxSaveEnterTries)
            {
                Addons.Callback(save, true, -1);
                var slot = Run.Slot + 1;
                if (Campaign.NotThere(Config))
                {
                    plugin.ConfigService.Save();
                    Stop($"the game won't open save slot {slot}, so your run isn't in it. If it's in slot {3 - slot}, pick that one under \"Continue a run you started yourself\"");
                }
                else Stop($"the game won't enter save slot {slot} (a finished or failed save has to be reset first)");
                return;
            }
            Addons.Callback(save, false, Run.Slot);
            return;
        }
        saveMenuSince = DateTime.MinValue;

        if (Addons.TryGetReady(Addons.DeepDungeonMenu, out var menu))
        {
            SetStep(Phase.Captain, "Captain's menu");
            if (!ActionReady(1.2)) return;
            var delete = Run!.ResetFirst && !resetDone ? DeleteSaveLine(menu) : -1;
            if (delete >= 0)
            {
                saveMode = SaveMenuMode.Reset;
                Addons.Callback(menu, false, delete);
            }
            else
            {
                saveMode = SaveMenuMode.Enter;
                Addons.Callback(menu, false, 0);
            }
            return;
        }

        WalkToCaptain(now);
    }

    /// <summary>The save window stays open when the game refuses the slot: this many clicks, then we stop.</summary>
    private const int MaxSaveEnterTries = 4;

    /// <summary>The entry menu's line that deletes a save, -1 when it can't be told: then the save is entered as it is.</summary>
    private unsafe int DeleteSaveLine(FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase* menu)
    {
        if (Dungeon.Current.DeleteSaveLine is { } known) return known;
        var lines = Addons.Strings(menu);
        var at = EntryMenu.ResetLine(lines);
        Note($"Entry menu ({string.Join(" | ", lines)}): {(at < 0 ? "no line that deletes a save, going in as it is" : $"line {at + 1} deletes a save")}");
        if (at < 0) resetDone = true;
        return at;
    }

    private void WalkToCaptain(DateTime now)
    {
        var captain = GameActions.Nearest(Dungeon.Current.EntryNpc, targetableOnly: false);
        var target = captain?.Position ?? Dungeon.Current.EntryNpcPosition;
        var dist = GameActions.DistanceTo(target);

        if (captain == null && dist > WarpFrom && Dungeon.Current.EntryWarpNpc != 0)
        {
            TakeEntryWarp(now);
            return;
        }

        if (dist > 4.5f || captain == null)
        {
            SetStep(Phase.Travelling, $"{(GameActions.Mounted ? "Riding" : "Walking")} to {Dungeon.Current.EntryNpcName} ({dist:F0} y)");
            TravelTo(target, dist, now);
            return;
        }

        if (Navmesh.Busy) Navmesh.Stop();
        if (!OnFoot(now)) return;
        SetStep(Phase.Captain, $"Talking to {Dungeon.Current.EntryNpcName}");
        if (GameActions.Occupied || !GameActions.Ready || GameActions.InCombat) return;
        if (ActionReady(2.5))
            GameActions.Interact(captain);
    }

    /// <summary>Entry NPC out of sight and farther than this: its area's warp NPC, when there is one, takes us there.</summary>
    private const float WarpFrom = 120f;

    /// <summary>To the warp NPC and a word with it; its text and "Travel to ...?" are answered like the entry NPC's menus.</summary>
    private void TakeEntryWarp(DateTime now)
    {
        var npc = GameActions.Nearest(Dungeon.Current.EntryWarpNpc, targetableOnly: false);
        var target = npc?.Position ?? Dungeon.Current.EntryWarpNpcPosition;
        var dist = GameActions.DistanceTo(target);
        if (dist > 4.5f || npc == null)
        {
            SetStep(Phase.Travelling, $"Walking to {Dungeon.Current.EntryWarpNpcName} ({dist:F0} y)");
            TravelTo(target, dist, now);
            return;
        }

        if (Navmesh.Busy) Navmesh.Stop();
        if (!OnFoot(now)) return;
        SetStep(Phase.Travelling, $"Talking to {Dungeon.Current.EntryWarpNpcName}");
        if (GameActions.Occupied || !GameActions.Ready || GameActions.InCombat) return;
        if (ActionReady(2.5))
            GameActions.Interact(npc);
    }

    private DateTime hallLoggedAt = DateTime.MinValue;

    private DateTime entryTriedAt = DateTime.MinValue;
    private int entryTries;

    private bool UpdateLeaveHall(DateTime now)
    {
        var exit = GameActions.Nearest(Dungeon.Current.LobbyExitObject) ?? GameActions.NearestNamed("Exit");

        // Carrying on with the title run: the hall's Entry Point goes straight to the next set,
        // no trip to the captain. Two failed tries and it's the Exit after all.
        var restock = RestockNeeded();
        if (restock && !restockNoted)
        {
            restockNoted = true;
            Note($"{GameActions.ItemCount(Dungeon.Current.PotionItem)} {Dungeon.Current.PotionName}s left: out to buy more, then back in from the save.");
        }
        var continuing = Run is { Kind: RunKind.Title } && Config.TitleRun.Active && !stopWhenOutside
                         && !(Config.StopAfterSet && SessionSets > 0) && entryTries < 4 && !restock;
        // The "Deep Dungeon" window already open on a title run: proceed, whatever the tries say. After a reload
        // it can stay open while we walk for the Exit, frozen by the window.
        if (Run is { Kind: RunKind.Title } && Config.TitleRun.Active && !stopWhenOutside && !restock
            && Addons.TryGetReady(Addons.DeepDungeonMenu, out var openMenu))
        {
            Navmesh.Stop();
            if (ActionReady(1.2))
            {
                Note("Entry Point window open: proceed to the next floor");
                Addons.Callback(openMenu, false, 0);
            }
            return true;
        }

        var entry = continuing ? GameActions.NearestNamed("Entry Point") : null;
        if (entry != null && UpdateEntryPoint(now, entry))
            return true;

        if (exit == null)
        {
            // Just asked for a teleport: it's being cast, not refused.
            if (!GameActions.CanTeleport() && now - hallLoggedAt > TimeSpan.FromSeconds(15) && now - lastTeleport > TimeSpan.FromSeconds(15))
            {
                hallLoggedAt = now;
                var around = string.Join(", ", Plugin.ObjectTable
                    .Where(o => o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj && o.IsTargetable)
                    .Take(12).Select(o => $"{o.En()}#{o.BaseId}"));
                Plugin.Log.Warning("Can't teleport in territory {Territory} and no Exit found. Objects: {Objects}", GameActions.Territory, around);
            }
            return false;
        }

        if (Addons.TryGetReady(Addons.SelectYesno, out var yesno) && ActionReady(1))
        {
            Note($"Yes to \"{Addons.YesnoText(yesno)}\"");
            Addons.ClickYes(yesno);
            return true;
        }

        var d = GameActions.DistanceTo(exit.Position);
        SetStep(Phase.Travelling, $"Walking out of the hall ({d:F0} y)");
        if (d > 3)
        {
            if (!Navmesh.Busy && ActionReady(2)) Navmesh.MoveTo(exit.Position);
        }
        else if (GameActions.Ready && !GameActions.Occupied && ActionReady(3))
        {
            Navmesh.Stop();
            Plugin.Log.Info("Leaving the hall through {Name} ({Id}) in territory {Territory}", exit.En(), exit.BaseId, GameActions.Territory);
            GameActions.Interact(exit);
        }
        return true;
    }

    private bool UpdateEntryPoint(DateTime now, Dalamud.Game.ClientState.Objects.Types.IGameObject entry)
    {
        if (Addons.TryGetReady(Addons.SelectYesno, out var yesno) && ActionReady(1))
        {
            Note($"Yes to \"{Addons.YesnoText(yesno)}\"");
            Addons.ClickYes(yesno);
            return true;
        }
        if (Addons.TryGetReady(Addons.SelectString, out var menu) && ActionReady(1))
        {
            var options = Addons.MenuEntries(menu, false);
            var pick = options.FindIndex(o => o.Contains("Enter", StringComparison.OrdinalIgnoreCase)
                                              || o.Contains("Proceed", StringComparison.OrdinalIgnoreCase)
                                              || o.Contains("Continue", StringComparison.OrdinalIgnoreCase));
            if (pick < 0) pick = 0;
            Note($"Entry Point menu [{string.Join(" | ", options)}]: option {pick + 1}");
            Addons.SelectOption(menu, pick);
            return true;
        }
        if (Addons.TryGetReady(Addons.DeepDungeonSaveData, out var save) && ActionReady(1.2))
        {
            Addons.Callback(save, false, Run!.Slot);
            return true;
        }
        // The Entry Point opens the "Deep Dungeon" window (name, aetherpool, commands):
        // the first command is "Proceed to the next floor".
        if (Addons.TryGetReady(Addons.DeepDungeonMenu, out var ddMenu) && ActionReady(1.2))
        {
            Note("Entry Point: proceed to the next floor");
            Addons.Callback(ddMenu, false, 0);
            return true;
        }

        var d = GameActions.DistanceTo(entry.Position);
        SetStep(Phase.Travelling, $"To the Entry Point for the next set ({d:F0} y)");
        if (d > 3)
        {
            if (!Navmesh.Busy && ActionReady(2)) Navmesh.MoveTo(entry.Position);
        }
        else if (GameActions.Ready && !GameActions.Occupied && now - entryTriedAt > TimeSpan.FromSeconds(12))
        {
            Navmesh.Stop();
            entryTriedAt = now;
            entryTries++;
            Plugin.Log.Info("Next set through the Entry Point ({Id}), try {Try}", entry.BaseId, entryTries);
            GameActions.Interact(entry);
        }
        return true;
    }

    private void CloseCaptainWindows()
    {
        foreach (var name in new[] { Addons.SelectYesno, Addons.SelectString, Addons.DeepDungeonSaveData, Addons.DeepDungeonMenu })
            if (Addons.TryGetReady(name, out var a))
                Addons.Close(a);
    }
}
