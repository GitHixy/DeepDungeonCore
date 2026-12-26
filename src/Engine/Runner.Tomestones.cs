using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using AutoPalace.Game;
using AutoPalace.Ipc;

namespace AutoPalace.Engine;

/// <summary>
/// Between runs, out of the hall: when Poetics, Mathematics or Mnemonics reach their line, Knightshopper buys the
/// saved tomestone list (it travels to the vendors itself), then the usual teleport to Quarrymill follows.
/// Once per trip outside, whatever the result: a list with nothing left to buy doesn't start again at every tick.
/// </summary>
public sealed unsafe partial class Runner
{
    public Knightshopper Knightshopper { get; } = new();

    private static readonly string[] TomestoneNames =
        ["Allagan Tomestone of Poetics", "Allagan Tomestone of Mathematics", "Allagan Tomestone of Mnemonics"];

    private static Dictionary<string, uint>? tomestoneIds;

    private bool tomesDone;
    private Guid tomesOperation = Guid.Empty;
    private DateTime tomesSince = DateTime.MinValue;

    private static readonly TimeSpan TomesTimeout = TimeSpan.FromMinutes(15);

    private void ResetTomestones()
    {
        tomesDone = false;
        tomesOperation = Guid.Empty;
        tomesSince = DateTime.MinValue;
    }

    /// <summary>Item ids by English name, looked up once: the ids change as tomestones are added in patches.</summary>
    private static uint TomestoneId(string name)
    {
        if (tomestoneIds == null)
        {
            tomestoneIds = [];
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>(Dalamud.Game.ClientLanguage.English);
            for (uint id = 1; id < 200; id++)
            {
                var n = sheet.GetRowOrDefault(id)?.Name.ExtractText();
                if (n != null && Array.IndexOf(TomestoneNames, n) >= 0) tomestoneIds[n] = id;
            }
        }
        return tomestoneIds.TryGetValue(name, out var found) ? found : 0;
    }

    /// <summary>How many of each tomestone we hold, with its line.</summary>
    public IEnumerable<(string Name, int Have, int SpendAt)> Tomestones()
    {
        int[] lines = [Config.PoeticsSpendAt, Config.MathematicsSpendAt, Config.MnemonicsSpendAt];
        for (var i = 0; i < TomestoneNames.Length; i++)
        {
            var id = TomestoneId(TomestoneNames[i]);
            yield return (TomestoneNames[i]["Allagan Tomestone of ".Length..], id == 0 ? 0 : GameActions.ItemCount(id), lines[i]);
        }
    }

    /// <summary>Outside, before the teleport: true while Knightshopper is shopping for us.</summary>
    private bool UpdateTomestones(DateTime now)
    {
        if (tomesDone || !Config.SpendTomestones) return false;

        if (tomesOperation == Guid.Empty)
        {
            if (GameActions.InCombat || Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Casting]) return false;
            var over = TomestonePlan.OverTheLine(Tomestones());
            if (over.Count == 0) { tomesDone = true; return false; }
            if (!Knightshopper.Available)
            {
                tomesDone = true;
                Note($"{string.Join(", ", over)} at the line, but Knightshopper isn't loaded: not shopping.");
                return false;
            }
            Guid? list = Guid.TryParse(Config.TomestoneListId, out var id) ? id : null;
            var (op, error) = Knightshopper.StartTomestones(list);
            if (error != null)
            {
                tomesDone = true;
                Note($"Knightshopper didn't start the tomestone list ({error}). In Knightshopper, under Settings > IPC: both switches on and {Dungeon.Current.PluginName} added.");
                return false;
            }
            tomesOperation = op;
            tomesSince = now;
            Note($"{string.Join(", ", over)} at the line: Knightshopper is buying the tomestone list.");
        }

        var (state, message) = Knightshopper.Status(tomesOperation);
        if (state is Knightshopper.PurchaseState.Running or Knightshopper.PurchaseState.CancellationRequested)
        {
            if (now - tomesSince > TomesTimeout)
            {
                Knightshopper.Cancel(tomesOperation);
                Note($"Knightshopper still shopping after {TomesTimeout.TotalMinutes:0} minutes: stopping it and going back to {Dungeon.Current.Inside}.");
                tomesDone = true;
                return false;
            }
            SetStep(Phase.Travelling, "Knightshopper is spending tomestones");
            return true;
        }

        tomesDone = true;
        Note(state == Knightshopper.PurchaseState.Succeeded
            ? $"Knightshopper bought the tomestone list; back to {Dungeon.Current.Inside}."
            : $"Knightshopper's tomestone shopping ended: {state}{(string.IsNullOrWhiteSpace(message) ? "" : $" ({message})")}. Back to {Dungeon.Current.Inside}.");
        return false;
    }
}
