using System;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AutoPalace.Game;

/// <summary>
/// The game's "Request" window: items asked for by an exchange (Eureka Orthos: the Aetherpool Fragment the Synthesis
/// Node trades for potions) are put in its slots, then handed over. Slots are filled through the trade agent, the way
/// the item picker does it (as vsatisfy turns in its deliveries).
/// </summary>
public static unsafe class TurnIn
{
    public const string Request = "Request";

    /// <summary>Puts the requested <paramref name="itemId"/> in its slot. False when there's nothing to fill.</summary>
    public static bool Fill(uint itemId)
    {
        var agent = AgentNpcTrade.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->SelectedTurnInSlot >= 0) return false;
        ref var requests = ref UIState.Instance()->NpcTrade.Requests;
        var index = -1;
        for (var i = 0; i < requests.Count; i++)
            if (requests.Items[i].ItemId == itemId) { index = i; break; }
        if (index < 0) return false;

        var res = new AtkValue();
        var param = stackalloc AtkValue[4];
        param[0].SetInt(2); // start filling
        param[1].SetInt(index);
        param[2].SetInt(0);
        param[3].SetInt(0);
        agent->ReceiveEvent(&res, param, 4, 0);
        if (agent->SelectedTurnInSlot != index || agent->SelectedTurnInSlotItemOptions <= 0) return false;

        param[0].SetInt(0); // take the first item that fits
        param[1].SetInt(0);
        agent->ReceiveEvent(&res, param, 4, 1);
        return agent->SelectedTurnInSlot < 0;
    }

    /// <summary>Presses Hand Over. Null when it went, else why not.</summary>
    public static string? HandOver()
    {
        var addon = (AddonRequest*)RaptureAtkUnitManager.Instance()->GetAddonByName(Request);
        if (addon == null || !addon->AtkUnitBase.IsVisible || !addon->AtkUnitBase.IsReady) return "window not ready";
        var button = addon->HandOverButton;
        if (button == null || button->OwnerNode == null) return "no Hand Over button";
        if (!button->IsEnabled) return "Hand Over disabled";
        var evt = button->OwnerNode->AtkResNode.AtkEventManager.Event;
        if (evt == null) return "Hand Over has no event";
        var data = new AtkEventData();
        addon->AtkUnitBase.ReceiveEvent(evt->State.EventType, (int)evt->Param, evt, &data);
        return null;
    }
}
