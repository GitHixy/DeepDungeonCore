using System;
using System.Linq;
using Dalamud.Plugin.Ipc;

namespace AutoPalace.Ipc;

/// <summary>
/// Knightshopper (Knightmore, puni.sh): buys a saved shopping list with a currency, travelling to the vendors
/// itself. Used between runs to spend tomestones before they reach the cap. Calls go on the framework thread.
/// Knightshopper only takes purchases from plugins on its allowed list, with both IPC switches on.
/// </summary>
public sealed class Knightshopper
{
    /// <summary>Knightshopper's currency id for every Allagan tomestone (the list's items say which one).</summary>
    public const int TomestoneCurrency = 7;

    public enum PurchaseState { Unknown = 0, Running = 1, CancellationRequested = 2, Succeeded = 3, Failed = 4, Cancelled = 5 }

    private static readonly string[] StartResults =
        ["Started", "Busy", "InvalidCurrency", "EmptyList", "NotReady", "NotLoggedIn", "NotAllowed", "ItemUnavailable", "InvalidQuantity", "ListNotFound", "BelowCurrencyThreshold"];

    private readonly ICallGateSubscriber<int> apiVersion;
    private readonly ICallGateSubscriber<int, (int Result, Guid OperationId, string Message)> start;
    private readonly ICallGateSubscriber<int, Guid, (int Result, Guid OperationId, string Message)> startList;
    private readonly ICallGateSubscriber<int, (Guid Id, string Name)[]> lists;
    private readonly ICallGateSubscriber<Guid, (int State, int CurrentIndex, int TotalItems, uint CurrentItemId, string Message)> status;
    private readonly ICallGateSubscriber<Guid, bool> cancel;

    public Knightshopper()
    {
        var pi = Plugin.PluginInterface;
        apiVersion = pi.GetIpcSubscriber<int>("Knightshopper.ApiVersion");
        start = pi.GetIpcSubscriber<int, (int, Guid, string)>("Knightshopper.Purchase.Start");
        startList = pi.GetIpcSubscriber<int, Guid, (int, Guid, string)>("Knightshopper.Purchase.StartShoppingList");
        lists = pi.GetIpcSubscriber<int, (Guid, string)[]>("Knightshopper.List.GetShoppingLists");
        status = pi.GetIpcSubscriber<Guid, (int, int, int, uint, string)>("Knightshopper.Purchase.GetStatus");
        cancel = pi.GetIpcSubscriber<Guid, bool>("Knightshopper.Purchase.Cancel");
    }

    public int ApiVersion
    {
        get
        {
            try { return apiVersion.InvokeFunc(); }
            catch { return 0; }
        }
    }

    /// <summary>Its window, or its settings when it has no other.</summary>
    public static void Open()
    {
        var it = Plugin.PluginInterface.InstalledPlugins.FirstOrDefault(p => p.IsLoaded && p.InternalName == "Knightshopper");
        if (it == null) return;
        if (it.HasMainUi) it.OpenMainUi();
        else if (it.HasConfigUi) it.OpenConfigUi();
    }

    /// <summary>Loaded and new enough for saved lists by id (API 4).</summary>
    public bool Available => ApiVersion >= 4;

    /// <summary>The saved tomestone lists, in Knightshopper's order; empty when it isn't there.</summary>
    public (Guid Id, string Name)[] TomestoneLists()
    {
        try { return Available ? lists.InvokeFunc(TomestoneCurrency) : []; }
        catch { return []; }
    }

    /// <summary>Starts the saved list (or, with no id, the list selected in Knightshopper). Null error when it started.</summary>
    public (Guid Operation, string? Error) StartTomestones(Guid? listId)
    {
        try
        {
            var (result, op, message) = listId is { } id && id != Guid.Empty
                ? startList.InvokeFunc(TomestoneCurrency, id)
                : start.InvokeFunc(TomestoneCurrency);
            if (result == 0) return (op, null);
            var name = result >= 0 && result < StartResults.Length ? StartResults[result] : $"result {result}";
            return (Guid.Empty, string.IsNullOrWhiteSpace(message) ? name : $"{name}: {message}");
        }
        catch (Exception e)
        {
            return (Guid.Empty, e.Message);
        }
    }

    public (PurchaseState State, string Message) Status(Guid operation)
    {
        try
        {
            var s = status.InvokeFunc(operation);
            return ((PurchaseState)s.State, s.Message);
        }
        catch (Exception e)
        {
            return (PurchaseState.Unknown, e.Message);
        }
    }

    public void Cancel(Guid operation)
    {
        try { cancel.InvokeFunc(operation); }
        catch { /* gone already */ }
    }
}
