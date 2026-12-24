using System;
using System.Numerics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AutoPalace.Game;

/// <summary>
/// Reads what each action did as the game receives it: the damage we take, and what we use. Only looks, never changes
/// anything. If the game's function can't be found after a patch, nothing is read and the rest works on.
/// </summary>
public sealed unsafe class ActionResults : IDisposable
{
    /// <summary>Auto-attack and its ranged version: ours say nothing.</summary>
    private const uint Attack = 7, Shot = 8;

    private readonly Hook<ActionEffectHandler.Delegates.Receive>? hook;
    private readonly Action<uint, uint, uint> hitUs;
    private readonly Action<byte, uint> weUsed;

    /// <param name="hitUs">The attacker's entity id, the action and the damage.</param>
    /// <param name="weUsed">The kind of action (1 a skill, 2 an item) and its id.</param>
    public ActionResults(Action<uint, uint, uint> hitUs, Action<byte, uint> weUsed)
    {
        this.hitUs = hitUs;
        this.weUsed = weUsed;
        try
        {
            hook = Plugin.GameInterop.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
                (nint)ActionEffectHandler.MemberFunctionPointers.Receive, Received);
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Can't read what actions do: fight recordings go without hits");
        }
    }

    public void Dispose() => hook?.Dispose();

    public void On(bool on)
    {
        if (on) hook?.Enable();
        else hook?.Disable();
    }

    private void Received(uint caster, Character* casterPtr, Vector3* at, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        try
        {
            Look(caster, header, effects, targets);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Reading an action's result failed");
        }
        hook!.Original(caster, casterPtr, at, header, effects, targets);
    }

    private void Look(uint caster, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        if (GameActions.Player is not { } player) return;
        var action = header->ActionType == 1 ? header->SpellId : header->ActionId;
        if (caster == player.EntityId)
        {
            if (header->ActionType != 1 || action is not (Attack or Shot)) weUsed(header->ActionType, action);
            return;
        }
        for (var i = 0; i < header->NumTargets; i++)
        {
            if (targets[i] != player.GameObjectId) continue;
            var damage = 0u;
            foreach (ref readonly var e in effects[i].Effects) damage += ActionDamage.Of(e.Type, e.Value, e.Param3, e.Param4);
            if (damage > 0) hitUs(caster, action, damage);
        }
    }
}
