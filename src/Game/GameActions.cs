using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using CsGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AutoPalace.Game;

/// <summary>Things AutoPalace does in the world, outside the fight itself.</summary>
public static unsafe class GameActions
{
    public static IPlayerCharacter? Player => Plugin.ObjectTable.LocalPlayer;

    public static uint Territory => Plugin.ClientState.TerritoryType;

    public static bool InCombat => Plugin.Condition[ConditionFlag.InCombat];

    public static bool IsDead => Plugin.Condition[ConditionFlag.Unconscious] || (Player?.IsDead ?? false);

    public static bool BoundByDuty => Plugin.Condition[ConditionFlag.BoundByDuty]
                                      || Plugin.Condition[ConditionFlag.BoundByDuty56]
                                      || Plugin.Condition[ConditionFlag.BoundByDuty95];

    public static bool BetweenAreas => Plugin.Condition[ConditionFlag.BetweenAreas]
                                       || Plugin.Condition[ConditionFlag.BetweenAreas51];

    /// <summary>True when the character can act: loaded, not casting, not in a cutscene or loading screen.</summary>
    public static bool Ready
    {
        get
        {
            var p = Player;
            if (p == null || BetweenAreas) return false;
            if (Plugin.Condition[ConditionFlag.Casting] || Plugin.Condition[ConditionFlag.Jumping]) return false;
            if (Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent]
                || Plugin.Condition[ConditionFlag.WatchingCutscene]
                || Plugin.Condition[ConditionFlag.WatchingCutscene78]) return false;
            return p.IsTargetable;
        }
    }

    /// <summary>Talking to an NPC or in a menu: the character is busy but not stuck.</summary>
    public static bool Occupied => Plugin.Condition[ConditionFlag.OccupiedInQuestEvent]
                                   || Plugin.Condition[ConditionFlag.OccupiedInEvent]
                                   || Plugin.Condition[ConditionFlag.Occupied33]
                                   || Plugin.Condition[ConditionFlag.Occupied39];

    public static float HpRatio
    {
        get
        {
            var p = Player;
            return p == null || p.MaxHp == 0 ? 1f : (float)p.CurrentHp / p.MaxHp;
        }
    }

    /// <summary>Seconds left of a status on us, 0 without it.</summary>
    public static float StatusLeft(uint id) => Player?.StatusList.Where(s => s.StatusId == id).Select(s => s.RemainingTime).DefaultIfEmpty(0f).Max() ?? 0f;

    public static bool HasStatus(uint id) => Player?.StatusList.Any(s => s.StatusId == id) ?? false;

    /// <summary>Turned into something else by a pomander or a votive: other actions, no items, no healing.</summary>
    public static bool Transformed => HasStatus(Ids.Transfigured) || HasStatus(Ids.VotiveForm);

    public static bool HasAnyStatus(uint[] ids) => Player?.StatusList.Any(s => ids.Contains(s.StatusId)) ?? false;

    public static float DistanceTo(Vector3 pos)
    {
        var p = Player;
        return p == null ? float.MaxValue : Vector3.Distance(p.Position, pos);
    }

    public static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    /// <summary>Where an exit stood that never took us (a fake one): not looked at again on this floor.</summary>
    public static readonly List<Vector3> DeadExits = [];

    public static IGameObject? Nearest(uint baseId, bool targetableOnly = true)
    {
        var p = Player;
        if (p == null) return null;
        IGameObject? best = null;
        var bestDist = float.MaxValue;
        foreach (var o in Plugin.ObjectTable)
        {
            if (o.BaseId != baseId) continue;
            if (targetableOnly && !o.IsTargetable) continue;
            if (DeadExits.Count > 0 && DeadExits.Any(e => FlatDistance(e, o.Position) < 1f)) continue;
            var d = Vector3.DistanceSquared(o.Position, p.Position);
            if (d < bestDist)
            {
                best = o;
                bestDist = d;
            }
        }
        return best;
    }

    /// <summary>The nearest targetable event object whose name is exactly <paramref name="name"/>.</summary>
    public static IGameObject? NearestNamed(string name)
    {
        var p = Player;
        if (p == null) return null;
        return Plugin.ObjectTable
            .Where(o => o.IsTargetable && o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj
                        && string.Equals(o.Name.TextValue, name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(o => Vector3.DistanceSquared(o.Position, p.Position))
            .FirstOrDefault();
    }

    /// <summary>A hostile battle NPC (sub-kind 5).</summary>
    public static bool IsEnemy(IBattleNpc npc) => (byte)npc.BattleNpcKind == 5 && !IsAuspice(npc) && !Dungeons.Dungeon.Current.Allies.Contains(npc.NameId);

    /// <summary>One of the kind that is invisible until we're close (Dungeon.Current.HiddenUntilNear).</summary>
    public static bool HidesUntilNear(IBattleNpc npc) => Dungeons.Dungeon.Current.HiddenUntilNear.Contains(npc.NameId);

    /// <summary>Something that can notice us: what can be targeted, and what only can't because it's invisible.</summary>
    public static bool IsAround(IBattleNpc npc) => npc.IsTargetable || HidesUntilNear(npc);

    /// <summary>One of the creatures that give a buff: the same kind as a monster to the game, but nothing to fight.</summary>
    public static bool IsAuspice(IBattleNpc npc) => Dungeons.Dungeon.Current.Auspices.ContainsKey(npc.NameId);

    /// <summary>
    /// Not mid-cast and not in an action's animation lock: a pomander used now isn't silently dropped.
    /// </summary>
    /// <summary>True when the player has a status whose English name contains one of <paramref name="words"/>.</summary>
    /// <summary>
    /// Seconds left on the regen of the dungeon's own potion (30 s). A Lamia Queen of Eureka Orthos gives one of the
    /// same name for half an hour, which potions add to.
    /// </summary>
    public static float PotionRegenLeft(uint id)
    {
        if (Player is not { } p) return 0;
        var english = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
        return p.StatusList.Where(s => s.StatusId != 0 && s.RemainingTime is > 0 and <= 31
                && (s.StatusId == id || string.Equals(english.GetRowOrDefault(s.StatusId)?.Name.ExtractText(), "Rehabilitation", StringComparison.OrdinalIgnoreCase)))
            .Select(s => s.RemainingTime).DefaultIfEmpty(0).Max();
    }

    /// <summary>
    /// Seconds left on a buff, found by id or by its exact English name (0 when not on us). Exact, not "contains":
    /// a Viper's Honed Steel isn't the Pomander of Steel.
    /// </summary>
    public static float BuffLeft(uint id, string exactName)
    {
        var p = Player;
        if (p == null) return 0;
        var english = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
        var left = 0f;
        foreach (var s in p.StatusList)
        {
            if (s.StatusId == 0) continue;
            if (s.StatusId == id || string.Equals(english.GetRowOrDefault(s.StatusId)?.Name.ExtractText(), exactName, StringComparison.OrdinalIgnoreCase))
                left = Math.Max(left, s.RemainingTime > 0 ? s.RemainingTime : 3600);
        }
        return left;
    }

    public static bool HasStatusNamed(params string[] words)
    {
        var p = Player;
        if (p == null) return false;
        var english = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
        foreach (var s in p.StatusList)
        {
            if (s.StatusId == 0) continue;
            var name = english.GetRowOrDefault(s.StatusId)?.Name.ExtractText() ?? string.Empty;
            if (words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    /// <summary>The floor's "Auto-heal Penalty", or Accursed Pox for its 10 minutes: HP doesn't come back by waiting.</summary>
    public static bool NoNaturalRegen => HasPox || HasStatusNamed("Auto-heal Penalty", "Auto-Heal Penalty");

    /// <summary>Accursed Pox. By name too: it has more than one id.</summary>
    public static bool HasPox => HasStatus(Ids.Pox) || HasStatusNamed("Pox");

    /// <summary>Losing HP over time: it goes on after the fight, for up to 30 s.</summary>
    public static bool DamageOverTime => HasStatusNamed("Poison", "Windburn", "Sludge", "Concussion", "Bleeding", "Burns", "Stab Wound", "Flesh Wound", "Frostbite");

    /// <summary>The floor's "Item Penalty": no potions.</summary>
    public static bool ItemsBlocked => HasStatus(Ids.ItemPenalty) || HasStatusNamed("Item Penalty");

    /// <summary>Empty slots in the four main inventory bags.</summary>
    public static int FreeBagSlots()
    {
        var inv = InventoryManager.Instance();
        return inv == null ? 0 : (int)inv->GetEmptySlotsInBag();
    }

    /// <summary>
    /// Asleep, stunned or petrified: no items, no moving (and not stuck: the watchdog would take it for a wall).
    /// </summary>
    public static bool Incapacitated => HasAnyStatus(IncapacitatingStatuses);

    /// <summary>A walker following a path stands still: only VBM waits for the arrow to point its way, and then goes.</summary>
    public static bool Misdirected => HasAnyStatus(Ids.Misdirection);

    /// <summary>
    /// Every status of these names the game's sheet locks both walking and actions for: each attack brings its own.
    /// Abyssal Cry's stun is 149, a Petrification of Pilgrim's Traverse 610.
    /// </summary>
    private static readonly uint[] IncapacitatingStatuses =
    [
        1, 610, 1511, 3007, 4445, 4891, // Petrification
        2, 142, 149, 201, 1343, 1522, 2656, 2953, 3408, 3465, 4163, 4374, 4378, 4433, 5043, 5411, 5803, // Stun
        3, 926, 1348, 1363, 1510, 1596, 2983, 3466, 4894, // Sleep
    ];

    public static bool FreeToUseItem()
    {
        var p = Player;
        if (p == null || p.IsCasting || Incapacitated || HasAnyStatus(Ids.TrapForms)) return false;
        var am = ActionManager.Instance();
        return am != null && am->AnimationLock <= 0.05f;
    }

    /// <summary>In reach and in sight for this action. Facing the wrong way is fine: the game turns us.</summary>
    public static bool Reaches(uint action, IGameObject target)
    {
        const uint outOfSight = 562, outOfRange = 566;
        if (Player is not { } me) return false;
        return ActionManager.GetActionInRangeOrLoS(action, (CsGameObject*)me.Address, (CsGameObject*)target.Address) is not (outOfSight or outOfRange);
    }

    /// <summary>The first ranged attack of the jobs that have neither a ranged pull nor a first shot of their own here.</summary>
    private static readonly Dictionary<string, uint> FirstSpells = new()
    {
        ["THM"] = 142, ["BLM"] = 142, ["ACN"] = 163, ["SMN"] = 163, ["RDM"] = 7503, ["PCT"] = 34650,
        ["CNJ"] = 119, ["WHM"] = 119, ["SCH"] = 17869, ["AST"] = 3596, ["SGE"] = 24283,
    };

    /// <summary>
    /// The game itself says the target is out of sight for the attack we'd pull with. Of 80 pulls where nothing landed our own
    /// rays had seen a wall in 15: what hides a monster is often too small or not solid for them.
    /// </summary>
    public static bool HidesFromPull(IGameObject target)
    {
        const uint outOfSight = 562;
        if (Player is not { } me) return false;
        if (!RangedPulls.TryGetValue(JobAbbreviation, out var id) && !FirstShots.TryGetValue(JobAbbreviation, out id) && !FirstSpells.TryGetValue(JobAbbreviation, out id)) return false;
        return ActionManager.GetActionInRangeOrLoS(id, (CsGameObject*)me.Address, (CsGameObject*)target.Address) == outOfSight;
    }

    /// <summary>Seconds since the last weaponskill or spell, null once the next can go.</summary>
    public static float? GcdElapsed
    {
        get
        {
            const int globalCooldown = 57;
            var am = ActionManager.Instance();
            var detail = am == null ? null : am->GetRecastGroupDetail(globalCooldown);
            return detail != null && detail->IsActive ? detail->Elapsed : null;
        }
    }

    public static bool CanTeleport()
        => ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, 7) == 0;

    public static bool Teleport(uint aetheryte)
    {
        var telepo = Telepo.Instance();
        if (telepo == null || !CanTeleport()) return false;
        Plugin.Log.Info("Teleporting to aetheryte {Aetheryte}", aetheryte);
        return telepo->Teleport(aetheryte, 0);
    }

    /// <summary>Targets an object and interacts with it.</summary>
    public static bool Interact(IGameObject obj)
    {
        var ts = TargetSystem.Instance();
        if (ts == null) return false;
        var go = (CsGameObject*)obj.Address;
        ts->Target = go;
        // The sight check fails for what the camera isn't turned to. We only talk to an NPC standing next to it, so it isn't needed there.
        ts->InteractWithObject(go, obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc);
        Plugin.Log.Debug("Interacting with {Name} ({Id})", obj.Name.TextValue, obj.BaseId);
        return true;
    }

    public static bool CanLeaveDuty() => EventFramework.CanLeaveCurrentContent();

    public static void LeaveDuty()
    {
        Plugin.Log.Info("Leaving the duty");
        EventFramework.LeaveCurrentContent(false);
    }

    public static bool HoldsHq(uint itemId)
    {
        var inv = InventoryManager.Instance();
        return inv != null && inv->GetInventoryItemCount(itemId, true) > 0;
    }

    public static int ItemCount(uint itemId)
    {
        var inv = InventoryManager.Instance();
        if (inv == null) return 0;
        return inv->GetInventoryItemCount(itemId) + inv->GetInventoryItemCount(itemId, true);
    }

    /// <summary>The ranged attack of each tank and melee job (and its base class): how players pull in the Palace.</summary>
    private static readonly Dictionary<string, uint> RangedPulls = new()
    {
        ["GLA"] = 24, ["PLD"] = 24, ["MRD"] = 46, ["WAR"] = 46, ["DRK"] = 3624, ["GNB"] = 16143,
        ["LNC"] = 90, ["DRG"] = 90, ["ROG"] = 2274, ["NIN"] = 2274, ["SAM"] = 7486, ["RPR"] = 24386, ["VPR"] = 34632,
    };

    /// <summary>
    /// Pulls the target with the job's ranged attack (Piercing Talon, Shield Lob...), when the game says it
    /// can land now: in range, in sight, off cooldown. False for jobs without one (Monk) or when it can't.
    /// </summary>
    /// <summary>
    /// The job has a ranged attack and the target is within its reach. The game's status hides "out of range"
    /// behind "Not yet ready" (queued out of range, it never lands), so the range is checked here:
    /// every one of these reaches 20 y to the target's edge (Harpe 25).
    /// </summary>
    /// <summary>The job has a ranged attack this character has unlocked (Monk has none).</summary>
    public static bool HasRangedPull => Player != null && RangedPulls.TryGetValue(JobAbbreviation, out var id) && Unlocked(id);

    public static float RangedPullReach => RangedPulls.TryGetValue(JobAbbreviation, out var id) && id == 24386 ? 25f : 20f;

    public static bool CanRangedPull(IGameObject target)
    {
        var player = Player;
        return player != null && RangedPulls.TryGetValue(JobAbbreviation, out var id) && Unlocked(id)
               && Vector3.Distance(player.Position, target.Position) - target.HitboxRadius <= (id == 24386 ? 25f : 20f);
    }

    private static readonly Dictionary<uint, bool> unlockedActions = new();

    /// <summary>
    /// Piercing Talon, Shield Lob, Tomahawk... come with the level-15 class quest (their UnlockLink): without it
    /// the game turns them down as "Not yet ready" every time.
    /// </summary>
    public static bool Unlocked(uint actionId)
    {
        if (unlockedActions.TryGetValue(actionId, out var known)) return known;
        var row = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(actionId);
        var link = row?.UnlockLink.RowId ?? 0;
        var ok = link == 0 || UIState.Instance()->IsUnlockLinkUnlockedOrQuestCompleted(link);
        unlockedActions[actionId] = ok;
        if (!ok) Plugin.Log.Info("{Action} isn't unlocked on this character (its class quest): no ranged pulls, walking instead.", row?.Name.ExtractText() ?? actionId.ToString());
        return ok;
    }

    private static readonly Dictionary<string, uint[]> actionIdsByName = new();

    /// <summary>
    /// A ground-targeted action by its English name (transformation moves like Heavenly Judge have no fixed id in
    /// our code), at a spot. The first row of that name the game says is ready.
    /// </summary>
    public static bool UseActionAt(string name, Vector3 at, out uint status)
    {
        status = uint.MaxValue;
        if (!actionIdsByName.TryGetValue(name, out var ids))
        {
            // English rows: on a Japanese client the localized names never matched "Heavenly Judge".
            ids = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English)
                .Where(r => r.Name.ExtractText().Equals(name, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.RowId).ToArray();
            actionIdsByName[name] = ids;
            Plugin.Log.Debug("{Name}: action ids {Ids}", name, string.Join(",", ids));
        }
        var am = ActionManager.Instance();
        if (am == null) return false;
        foreach (var id in ids)
        {
            status = am->GetActionStatus(ActionType.Action, id);
            if (status != 0) continue;
            return am->UseActionLocation(ActionType.Action, id, 0xE0000000, &at);
        }
        return false;
    }

    /// <summary>Physical ranged jobs' first shot (the game upgrades it: Heated Split Shot, Burst Shot…).</summary>
    private static readonly Dictionary<string, uint> FirstShots = new()
    {
        ["MCH"] = 2866, ["BRD"] = 97, ["ARC"] = 97, ["DNC"] = 15989,
    };

    public static bool HasFirstShot => FirstShots.ContainsKey(JobAbbreviation);

    /// <summary>
    /// Opens on the target with the job's ranged pull or, for physical ranged jobs, its first shot: for VBM standing
    /// still in front of a monster out of a fight (a pre-pull buff refused, status 581, over and over).
    /// </summary>
    public static bool FirstStrike(IGameObject target, out uint status)
    {
        if (RangedPull(target, out status)) return true;
        var player = Player;
        if (player == null || !FirstShots.TryGetValue(JobAbbreviation, out var id)) return false;
        if (Vector3.Distance(player.Position, target.Position) - target.HitboxRadius > 25f) return false;
        var am = ActionManager.Instance();
        if (am == null) return false;
        id = am->GetAdjustedActionId(id);
        status = am->GetActionStatus(ActionType.Action, id, target.GameObjectId);
        if (status is not (0 or 582 or 572)) return false;
        return am->UseAction(ActionType.Action, id, target.GameObjectId);
    }

    public static bool RangedPull(IGameObject target, out uint status)
    {
        status = uint.MaxValue;
        if (!CanRangedPull(target) || !RangedPulls.TryGetValue(JobAbbreviation, out var id)) return false;
        var am = ActionManager.Instance();
        if (am == null) return false;
        status = am->GetActionStatus(ActionType.Action, id, target.GameObjectId);
        // 582 "Not yet ready." / 572 "Cannot use yet.": the global cooldown is still rolling: the game queues the
        // action for when it ends. Range, sight and the rest: no.
        if (status is not (0 or 582 or 572)) return false;
        return am->UseAction(ActionType.Action, id, target.GameObjectId);
    }

    public static bool Mounted => Plugin.Condition[ConditionFlag.Mounted];

    public static bool Flying => Plugin.Condition[ConditionFlag.InFlight] || Plugin.Condition[ConditionFlag.Diving];

    /// <summary>Mount Roulette (general action 9), when the game would take it now (mounts allowed here, out of combat, one owned).</summary>
    public static bool MountRoulette()
    {
        var am = ActionManager.Instance();
        if (am == null || InCombat || Mounted || am->GetActionStatus(ActionType.GeneralAction, 9) != 0) return false;
        return am->UseAction(ActionType.GeneralAction, 9);
    }

    /// <summary>Jump (general action 2): on a flying mount, where flight is unlocked, it takes off.</summary>
    public static bool Jump()
    {
        var am = ActionManager.Instance();
        if (am == null || am->GetActionStatus(ActionType.GeneralAction, 2) != 0) return false;
        return am->UseAction(ActionType.GeneralAction, 2);
    }

    /// <summary>Dismount (general action 23). In the air the first press lands, the next one gets off.</summary>
    public static bool Dismount()
    {
        var am = ActionManager.Instance();
        if (am == null || !Mounted) return false;
        return am->UseAction(ActionType.GeneralAction, 23);
    }

    /// <summary>Sprint (action 3), out of combat unless a dodge asks for it, when it's off cooldown and not already running.</summary>
    public static bool Sprint(bool inFight = false)
    {
        if ((InCombat && !inFight) || HasStatus(Ids.Sprinting) || !SprintReady) return false;
        return ActionManager.Instance()->UseAction(ActionType.Action, 3);
    }

    private const uint PelotonAction = 7557;

    /// <summary>
    /// Faster between fights: Sprint, or Peloton while Sprint can't be used (Archer, Bard, Machinist, Dancer from
    /// level 20). Peloton is slower than Sprint and an action like any other: never on top of it, nor under a Concealment.
    /// </summary>
    /// <returns>What was used, or null.</returns>
    public static string? Hurry()
    {
        if (Sprint()) return "sprint";
        if (InCombat || Transformed || Player?.ClassJob.RowId is not (5 or 23 or 31 or 38)
            || HasStatus(Ids.Sprinting) || HasStatus(Ids.Peloton) || HasStatus(Ids.PelotonNoFightCheck) || HasStatus(Ids.Vanished)) return null;
        var am = ActionManager.Instance();
        if (am == null || am->GetActionStatus(ActionType.Action, PelotonAction) != 0) return null;
        return am->UseAction(ActionType.Action, PelotonAction) ? "Peloton" : null;
    }

    public static bool SprintReady => ActionManager.Instance() is var am && am != null && am->GetActionStatus(ActionType.Action, 3) == 0;

    /// <summary>
    /// Statuses that leave the character unable to fight properly, by English name (so it works
    /// whatever the client language). Everything else (poison, vulnerability, damage down, slow,
    /// heavy, blind...) is short or mild enough to fight through.
    /// </summary>
    private static readonly string[] Crippling = ["Pacification", "Amnesia", "Toad", "Odder", "Owlet", "Away with the Fae", "Imp", "Frog"];

    /// <summary>
    /// The first crippling status on the player that runs out within <paramref name="maxSeconds"/>
    /// (name, seconds left). Silence only counts for casters and healers.
    /// </summary>
    public static (string Name, float Left, uint Id)? ShortDebuff(float maxSeconds)
    {
        var p = Player;
        if (p == null) return null;
        var english = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
        var spells = Role is "Caster" or "Healer";
        foreach (var s in p.StatusList)
        {
            if (s.StatusId == 0 || s.RemainingTime <= 0 || s.RemainingTime > maxSeconds) continue;
            var name = english.GetRowOrDefault(s.StatusId)?.Name.ExtractText() ?? string.Empty;
            var crippling = Crippling.Any(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase))
                            || (spells && string.Equals(name, "Silence", StringComparison.OrdinalIgnoreCase));
            if (!crippling) continue;
            var shown = s.GameData.ValueNullable?.Name.ExtractText() ?? name;
            return (shown, s.RemainingTime, s.StatusId);
        }
        return null;
    }

    /// <summary>The game's status code for using an item now (0 = usable).</summary>
    public static uint ItemStatus(uint itemId)
    {
        var am = ActionManager.Instance();
        if (am == null) return uint.MaxValue;
        var hq = InventoryManager.Instance()->GetInventoryItemCount(itemId, true) > 0;
        return am->GetActionStatus(ActionType.Item, hq ? itemId + 1_000_000 : itemId);
    }

    /// <summary>Seconds until an item's recast is over (0 when ready).</summary>
    public static float ItemRecastLeft(uint itemId)
    {
        var am = ActionManager.Instance();
        if (am == null) return 0f;
        var hq = InventoryManager.Instance()->GetInventoryItemCount(itemId, true) > 0;
        var id = hq ? itemId + 1_000_000 : itemId;
        // Items keep their recast in a recast group (58, the potions'): the per-action elapsed time read 0 every time
        // ("ready in 15s" while ready), the group's own detail doesn't.
        var group = am->GetRecastGroup((int)ActionType.Item, id);
        var detail = group >= 0 ? am->GetRecastGroupDetail(group) : null;
        if (detail == null || !detail->IsActive) return 0f;
        return Math.Max(0f, detail->Total - detail->Elapsed);
    }

    /// <summary>How far an item's recast has come, 0 to 1 (null when ready).</summary>
    public static float? ItemRecastDone(uint itemId)
    {
        var am = ActionManager.Instance();
        if (am == null) return null;
        var hq = InventoryManager.Instance()->GetInventoryItemCount(itemId, true) > 0;
        var group = am->GetRecastGroup((int)ActionType.Item, hq ? itemId + 1_000_000 : itemId);
        var detail = group >= 0 ? am->GetRecastGroupDetail(group) : null;
        return detail == null || !detail->IsActive || detail->Total <= 0f ? null : Math.Clamp(detail->Elapsed / detail->Total, 0f, 1f);
    }

    /// <summary>
    /// The item's recast started in the last second: the game took it. Used during an animation lock, it's queued, the call
    /// answers false and the status reads 582 right after: without this check, most potions drunk were logged as refused.
    /// </summary>
    public static bool ItemJustUsed(uint itemId)
    {
        var am = ActionManager.Instance();
        if (am == null) return false;
        var hq = InventoryManager.Instance()->GetInventoryItemCount(itemId, true) > 0;
        var id = hq ? itemId + 1_000_000 : itemId;
        var group = am->GetRecastGroup((int)ActionType.Item, id);
        var detail = group >= 0 ? am->GetRecastGroupDetail(group) : null;
        return detail != null && detail->IsActive && detail->Elapsed < 1f;
    }

    /// <summary>The potions' recast group, for the log: "group N, X of Y s".</summary>
    public static string ItemRecastInfo(uint itemId)
    {
        var am = ActionManager.Instance();
        if (am == null) return "no action manager";
        var hq = InventoryManager.Instance()->GetInventoryItemCount(itemId, true) > 0;
        var id = hq ? itemId + 1_000_000 : itemId;
        var group = am->GetRecastGroup((int)ActionType.Item, id);
        var detail = group >= 0 ? am->GetRecastGroupDetail(group) : null;
        return detail == null ? $"group {group}" : $"group {group}, {(detail->IsActive ? $"{detail->Elapsed:F0} of {detail->Total:F0}s" : "idle")}, animation lock {am->AnimationLock:F1}s";
    }

    /// <summary>
    /// Uses an item the way right-click > Use does (sacks, coffers and other "open me" items, which
    /// the action manager turns down even with a clean status).
    /// </summary>
    public static bool UseInventoryItem(uint itemId)
    {
        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentInventoryContext.Instance();
        if (agent == null) return false;
        // Only the HQ one in the bag: asked for by the plain id the game answers "You do not have that item."
        var hq = itemId < 1_000_000 && InventoryManager.Instance()->GetInventoryItemCount(itemId) == 0
                 && InventoryManager.Instance()->GetInventoryItemCount(itemId, true) > 0;
        agent->UseItem(hq ? itemId + 1_000_000 : itemId);
        return true;
    }

    public static bool UseItem(uint itemId)
    {
        var am = ActionManager.Instance();
        if (am == null) return false;
        var hq = InventoryManager.Instance()->GetInventoryItemCount(itemId, true) > 0;
        var id = hq ? itemId + 1_000_000 : itemId;
        if (am->GetActionStatus(ActionType.Item, id) != 0) return false;
        return am->UseAction(ActionType.Item, id, 0xE0000000, 65535);
    }

    /// <summary>
    /// The English abbreviation (WAR, not the German KRG), whatever the client's language: the
    /// job tables and the community reports are keyed by it.
    /// </summary>
    public static string JobAbbreviation
    {
        get
        {
            var p = Player;
            if (p == null) return "?";
            var id = p.ClassJob.RowId;
            if (id != abbreviationJob)
            {
                abbreviation = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>(Dalamud.Game.ClientLanguage.English)
                                   .GetRowOrDefault(id)?.Abbreviation.ExtractText() is { Length: > 0 } en
                               ? en : p.ClassJob.Value.Abbreviation.ExtractText();
                abbreviationJob = id;
            }
            return abbreviation;
        }
    }

    private static uint abbreviationJob = uint.MaxValue;
    private static string abbreviation = "?";

    public static uint JobId => Player?.ClassJob.RowId ?? 0;

    /// <summary>Tank, Healer, Melee, Ranged or Caster, from the ClassJob sheet.</summary>
    public static string Role
    {
        get
        {
            var p = Player;
            if (p == null) return "Unknown";
            var cj = p.ClassJob.Value;
            return cj.Role switch
            {
                1 => "Tank",
                4 => "Healer",
                2 => "Melee",
                3 => cj.ClassJobCategory.RowId == 31 || cj.PrimaryStat == 4 ? "Caster" : "Ranged",
                _ => "Unknown",
            };
        }
    }

    public static bool IsCombatJob
    {
        get
        {
            var p = Player;
            if (p == null) return false;
            var cj = p.ClassJob.Value;
            return cj.Role is 1 or 2 or 3 or 4;
        }
    }

    public static TimeSpan Since(DateTime t) => DateTime.UtcNow - t;
}
