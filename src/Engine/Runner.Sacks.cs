using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// The Accursed Hoard's sacks: sealed, they can't be used from the bags. Between runs the appraiser next to the entry
/// NPC opens them (the Palace's Expedition Bishop, Valeroine for Eureka Orthos): same menu, list and windows for both.
/// </summary>
public sealed unsafe partial class Runner
{
    private static string Appraiser => Dungeon.Current.AppraiserName;

    /// <summary>The name at the start of a sentence.</summary>
    private static string AppraiserFirst => char.ToUpperInvariant(Appraiser[0]) + Appraiser[1..];

    private static List<(uint Id, string Name)>? sackItems;

    private bool sacksDone;
    private DateTime sacksSince = DateTime.MinValue;
    private DateTime sackBagsFullNoted = DateTime.MinValue;
    private int sacksAtStart = -1;
    private int appraiserTalks;
    private int sacksLastHeld = -1;
    private uint sackAppraising;
    /// <summary>Since when there has been only the appraiser's list, with no sack left for it.</summary>
    private DateTime sackListEmptySince = DateTime.MinValue;
    private readonly HashSet<string> sackMenusSeen = [];

    private void ResetSackState()
    {
        sacksDone = false;
        sacksSince = DateTime.MinValue;
        sacksAtStart = -1;
        appraiserTalks = 0;
        sacksLastHeld = -1;
        sackAppraising = 0;
        sackListEmptySince = DateTime.MinValue;
        sackMenusSeen.Clear();
    }

    private static List<(uint Id, string Name)> SackItems()
    {
        if (sackItems != null) return sackItems;
        try
        {
            sackItems = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>(Dalamud.Game.ClientLanguage.English)
                .Where(i => Dungeon.Current.IsSack(i.Name.ExtractText()))
                .Select(i => (i.RowId, i.Name.ExtractText()))
                .ToList();
            Plugin.Log.Debug("Hoard sacks: {Sacks}", string.Join(", ", sackItems.Select(s => $"{s.Name}#{s.Id}")));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read the sack items");
            sackItems = [];
        }
        return sackItems;
    }

    private static int SacksHeld() => SackItems().Sum(s => GameActions.ItemCount(s.Id));

    private static IGameObject? FindAppraiser()
    {
        var player = GameActions.Player;
        if (player == null) return null;
        return Plugin.ObjectTable
            .Where(o => o.ObjectKind == ObjectKind.EventNpc && o.BaseId == Dungeon.Current.AppraiserNpc)
            .OrderBy(o => Vector3.Distance(o.Position, player.Position))
            .FirstOrDefault();
    }

    /// <summary>Outside, between runs: true while the appraiser is on our sacks.</summary>
    private bool UpdateSacks(DateTime now)
    {
        if (sacksDone || !Config.OpenSacks || GameActions.InCombat) return false;

        var held = SacksHeld();
        var talkOpen = Addons.IsReady(Addons.Talk) || Addons.IsReady(Addons.SelectString)
                       || Addons.IsReady(Addons.SelectIconString) || Addons.IsReady(Addons.SelectYesno)
                       || Addons.IsReady(Addons.ItemInspectionList) || Addons.IsReady(Addons.ItemInspectionResult);
        // With another plugin answering its windows the list can stay open after the last sack: nothing in it to click any more.
        var onlyTheList = held == 0 && Addons.IsReady(Addons.ItemInspectionList) && !Addons.IsReady(Addons.Talk)
                          && !Addons.IsReady(Addons.SelectYesno) && !Addons.IsReady(Addons.ItemInspectionResult);
        if (!onlyTheList) sackListEmptySince = DateTime.MinValue;
        else if (sackListEmptySince == DateTime.MinValue) sackListEmptySince = now;
        if (SackRule.Finished(held, sacksAtStart, talkOpen, onlyTheList ? now - sackListEmptySince : TimeSpan.Zero))
        {
            foreach (var name in new[] { Addons.ItemInspectionResult, Addons.ItemInspectionList })
                if (Addons.TryGetReady(name, out var w)) Addons.Close(w);
            if (sacksAtStart > 0) Note($"{AppraiserFirst} appraised {sacksAtStart} sack{(sacksAtStart == 1 ? "" : "s")}.");
            sacksDone = true;
            return false;
        }

        // What comes out goes into the bags.
        if (!talkOpen && GameActions.FreeBagSlots() < 2)
        {
            if (now - sackBagsFullNoted > TimeSpan.FromMinutes(10))
            {
                sackBagsFullNoted = now;
                Note($"Bags full ({GameActions.FreeBagSlots()} free): {held} hoard sack{(held == 1 ? "" : "s")} left for {Appraiser}. Free 2+ slots.");
            }
            sacksDone = true;
            return false;
        }

        if (sacksSince == DateTime.MinValue) { sacksSince = now; sacksAtStart = held; }
        // Each sack taken gives another two minutes: a hundred take a while.
        if (sacksLastHeld >= 0 && held < sacksLastHeld) sacksSince = now;
        sacksLastHeld = held;
        if (now - sacksSince > TimeSpan.FromSeconds(120) || appraiserTalks > 8)
        {
            foreach (var name in new[] { Addons.SelectYesno, Addons.SelectString, Addons.SelectIconString,
                                         Addons.ItemInspectionResult, Addons.ItemInspectionList })
                if (Addons.TryGetReady(name, out var a)) Addons.Close(a);
            Note($"Sacks: {Appraiser} didn't take them ({held} left, {sacksAtStart - held} appraised); menus seen: {string.Join(" / ", sackMenusSeen)}.");
            sacksDone = true;
            return false;
        }

        // The appraiser's lines, the results ("You obtain ...") included.
        if (Addons.TryGetReady(Addons.Talk, out var talk))
        {
            SetStep(Phase.Travelling, $"{AppraiserFirst}: appraising ({held} sacks left)");
            if (ActionReady(0.4)) Addons.AdvanceTalk(talk);
            return true;
        }

        // One appraisal's outcome: on to the next sack.
        if (Addons.TryGetReady(Addons.ItemInspectionResult, out var result))
        {
            SetStep(Phase.Travelling, $"{AppraiserFirst}: appraised, {held} sacks left");
            if (ActionReady(0.8))
            {
                sackMenusSeen.Add("result");
                // 0 = Next (another of the same kind), 1 = Close (back to the list): Next with none of
                // that kind left only gets "Unable to complete exchange".
                var more = sackAppraising != 0 && GameActions.ItemCount(sackAppraising) > 0;
                Addons.Callback(result, true, more ? 0 : 1);
            }
            return true;
        }

        // "Have your sacks appraised?" and the like: yes.
        if (Addons.TryGetReady(Addons.SelectYesno, out var yesno))
        {
            SetStep(Phase.Travelling, $"{AppraiserFirst}: confirming the appraisal");
            if (ActionReady(0.8))
            {
                var text = Addons.YesnoText(yesno);
                if (sackMenusSeen.Add($"yes/no: {text}")) Note($"Yes to \"{text}\"");
                Addons.ClickYes(yesno);
            }
            return true;
        }

        // The list of our sealed sacks ("Lockbox"): the first row we hold. It stays open under the
        // yes/no, so that is answered first.
        if (Addons.TryGetReady(Addons.ItemInspectionList, out var list))
        {
            SetStep(Phase.Travelling, $"{AppraiserFirst}: handing over a sack ({held} left)");
            if (held > 0 && ActionReady(0.8))
            {
                if (sackMenusSeen.Add("lockbox list"))
                    Plugin.Log.Info("Appraiser's list: {Strings}", string.Join(" | ", Addons.Strings(list).Take(12)));
                // It lists only the kinds we hold, in the items' order (Bronze first): the first row is
                // the first kind we still have.
                sackAppraising = SackItems().Select(k => k.Id).FirstOrDefault(id => GameActions.ItemCount(id) > 0);
                if (!Addons.ClickInspectionRow(list, 0))
                    Plugin.Log.Debug("Appraiser's list: first row not found");
            }
            return true;
        }

        // The menu: the appraisal entry (or the sack's name), never "Nothing"/"Leave".
        foreach (var menuName in new[] { Addons.SelectIconString, Addons.SelectString })
        {
            if (!Addons.TryGetReady(menuName, out var menu)) continue;
            SetStep(Phase.Travelling, $"{AppraiserFirst}: choosing the appraisal");
            if (!ActionReady(1)) return true;
            var entries = Addons.MenuEntries(menu, menuName == Addons.SelectIconString);
            sackMenusSeen.Add(string.Join(" | ", entries));
            var pick = Addons.FindOption(entries, e => e.Contains("apprais", StringComparison.OrdinalIgnoreCase)
                                                       || e.Contains("Sack", StringComparison.OrdinalIgnoreCase)
                                                       || e.Contains("hoard", StringComparison.OrdinalIgnoreCase));
            if (pick < 0)
            {
                Addons.Close(menu);
                Note($"Sacks: no appraisal in {Appraiser}'s menu [{string.Join(" | ", entries)}].");
                sacksDone = true;
                return true;
            }
            Plugin.Log.Info("Appraiser's menu [{Entries}]: picking \"{Pick}\"", string.Join(" | ", entries), entries[pick]);
            Addons.SelectOption(menu, pick);
            return true;
        }

        // Walk up and talk.
        var appraiser = FindAppraiser();
        var target = appraiser?.Position ?? Dungeon.Current.AppraiserPosition;
        var dist = GameActions.DistanceTo(target);
        // Behind the same gate as the entry NPC. The way there isn't the appraiser taking long.
        if (appraiser == null && dist > WarpFrom && Dungeon.Current.EntryWarpNpc != 0)
        {
            sacksSince = now;
            TakeEntryWarp(now);
            return true;
        }
        if (appraiser == null && dist < 8)
        {
            Note($"Sacks: couldn't find {Appraiser} next to {Dungeon.Current.EntryNpcName}.");
            sacksDone = true;
            return false;
        }
        if (dist > 4f)
        {
            SetStep(Phase.Travelling, $"Walking to {Appraiser} ({dist:F0} y, {held} sacks)");
            if (Navmesh.IsReady && !Navmesh.Busy && now - lastMove > TimeSpan.FromSeconds(3))
            {
                lastMove = now;
                Navmesh.MoveTo(target);
            }
            return true;
        }

        if (Navmesh.Busy) Navmesh.Stop();
        if (!OnFoot(now)) return true;
        SetStep(Phase.Travelling, $"Handing {held} sacks to {Appraiser}");
        if (!GameActions.Occupied && GameActions.Ready && ActionReady(2.5))
        {
            appraiserTalks++;
            GameActions.Interact(appraiser!);
            Plugin.Log.Info("Talking to {Name} ({Held} sacks, try {Try})", Appraiser, held, appraiserTalks);
        }
        return true;
    }
}
