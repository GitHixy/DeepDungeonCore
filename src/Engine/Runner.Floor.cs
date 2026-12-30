using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>Inside the Palace: floors, bosses, pomanders, the way out, and learning from it all.</summary>
public sealed unsafe partial class Runner
{
    // ---------------------------------------------------------------- floor state
    private int floor;
    private DateTime floorStart;
    private DateTime setStart;
    private FloorRecord? record;
    private readonly Dictionary<uint, (string Name, float MinHp)> engaged = new();
    private readonly HashSet<ulong> engagedIds = [];
    private readonly HashSet<Pomander> usedThisFloor = [];
    private readonly HashSet<Pomander> usedLastFloor = [];
    private bool floorStartDone;
    private bool bossBuffsDone;
    private DateTime bossBuffSince = DateTime.MinValue;
    private bool dangerBuffsDone;
    private bool bossEngaged;
    private bool bossDefeated;
    private bool setCleared;
    private bool caution;
    private bool behindSchedule;

    /// <summary>From here on, 25 minutes or less of the set's hour are left.</summary>
    private static readonly TimeSpan LastStretch = TimeSpan.FromMinutes(35);
    /// <summary>3:00 on this floor: straight for the Cairn, no coffers.</summary>
    private bool floorOverdue;
    /// <summary>What the set has left over at the other players' pace; without one, how far we are ahead of the budget.</summary>
    private TimeSpan setToSpare;
    private static readonly TimeSpan FloorLimit = TimeSpan.FromSeconds(180);
    private DateTime outOfCombatSince = DateTime.MinValue;

    /// <summary>A Raising the game took and no KO has used yet. Lasts across floors.</summary>
    private bool raisingArmed;

    private void ArmRaising(bool on)
    {
        raisingArmed = on;
        var set = on ? (floor - 1) / 10 + 1 : 0;
        if (Config.TitleRun.RaisingSet == set) return;
        Config.TitleRun.RaisingSet = set;
        plugin.ConfigService.Save();
    }
    private DateTime lastPomander = DateTime.MinValue;
    private DateTime lastScan = DateTime.MinValue;
    private DateTime lastAiCheck = DateTime.MinValue;

    // ---------------------------------------------------------------- death
    private DateTime deadSince = DateTime.MinValue;
    private bool deathRecorded;

    // ---------------------------------------------------------------- watchdog
    private Vector3 watchPos;
    private DateTime watchSince = DateTime.MinValue;
    private int stuckCount;
    private DateTime passageWaitSince = DateTime.MinValue;
    private DateTime onCairnAt = DateTime.MinValue;
    private int cairnWalks;
    private DateTime cairnWalkedAt;
    private float cairnWalkBest = float.MaxValue;

    // ---------------------------------------------------------------- exits
    private DateTime exitSince = DateTime.MinValue;

    /// <summary>The floor we just came off kept nothing: neither a set cleared nor a run lost.</summary>
    private bool nothingKept;

    public int Floor => floor;
    public bool Caution => caution;
    public TimeSpan FloorTime => floor == 0 ? TimeSpan.Zero : DateTime.UtcNow - floorStart;
    /// <summary>
    /// Time spent in this set: the game's own duty timer when it can be read (60 minutes minus what's
    /// left), our own clock otherwise. Our clock restarted at every plugin reload (13 Dec: the overlay
    /// said 59 minutes left with 49 on the game's timer, and "behind schedule" would have come too late).
    /// </summary>
    public unsafe TimeSpan SetTime
    {
        get
        {
            if (floor == 0) return TimeSpan.Zero;
            var d = Palace.Director;
            if (d != null && d->ContentTimeLeft > 0 && d->ContentTimeLeft <= 3600)
                return TimeSpan.FromSeconds(3600 - d->ContentTimeLeft);
            return DateTime.UtcNow - setStart;
        }
    }

    private void UpdatePalace(DateTime now)
    {
        if (Run == null)
            Run = InferRun();

        if (Snap.Floor != floor && Snap.Floor > 0)
            OnNewFloor(Snap.Floor, now);

        UpdateRunClock();
        KeepVbmArmed(now);
        CountPotions();
        WatchHoardCoffer();
        // Any action or step while it lasts is the end: nothing below may run.
        if (StandStillForPyretic(now))
        {
            // Behind a wall it does nothing to us, so the actions that matter most go on to the end.
            if (heatHeld)
            {
                ControlCasts(now);
                LastStand(now);
            }
            if (heatFights)
            {
                TankMitigation(now);
                InstantPotion(now);
            }
            // What landed meanwhile is measured too: a death was put down to the cast before it.
            MeasureHits(now);
            WatchDecisions(now);
            fightRecorder.Tick(now);
            return;
        }
        // The ranged pull quiets VBM for half a second; whatever path we took since, never longer than 2s.
        if (rangedHoldSince != DateTime.MinValue && now - rangedHoldSince > TimeSpan.FromSeconds(2)) EndRangedHold();
        UpdateBackOff(now);
        UpdateSafeNav(now);
        TellVbmTraps(now);
        // Boss floors: VBM's boss module knows its gazes; we only take the ones it leaves (Cold Feet).
        UpdateGaze(now, Snap.IsBossFloor);
        // Stopping the cast first: an interrupt or stun spares the invulnerability.
        ControlCasts(now);
        DodgeDirectional(now);
        // Casting on, we'd stand in what we're running from.
        Vbm.WalkOverCasts((dodgeHeld || steppingOff) && Navmesh.Busy);
        StayInReachOfBoss();
        BurstForAdds();
        ThrowUnderBurst();
        WarriorLeap();
        DungeonMobsFirst(now);
        KillBlowUpsInTime(now);
        FocusOneTarget(now);
        CloseInOnSlow();
        ShootWhileStandingOff();
        WatchWitchedFight(now);
        HealWithAoE(now);
        TransformForKills();
        UpdateSkillTimers(now);
        TrackPassage();
        CloseNativeStatus(now);
        WatchTankPacks();
        TankGather(now);
        StatPotion(now);
        ManageAbyssalDrain(now);
        UseLandmine(now);
        KnockbackGuard(now);
        GuardAgainstStreaks(now);
        StepOffTwister(now);
        BeforeBossPush(now);
        HoldOffIceSpikes(now);
        DungeonMobsLate(now);
        TankMitigation(now);
        HoldOnPassage(now);
        DragFromPack(now);
        LimitPullsInCrowds(now);
        LastStand(now);
        UseBloodbath(now);
        UseOwnShield(now);
        UseSpareSkills(now);
        UseClemency(now);
        UseRangedKit(now);
        SoftenHits(now);
        OpeningPotion(now);
        UseOvercapPomander(now);
        LeaveUselessForm(now);
        MeasureHits(now);
        WatchDecisions(now);
        fightRecorder.Tick(now);
        Echo.Tick(now, floor);
        SneakPastSoundAggro(now);
        if (GameActions.InCombat && !Snap.IsBossFloor) BraceForLearnedHits(now);
        InstantPotion(now);
        EmergencyPotion(now);
        LastDitchPotion(now);
        KeepFed(now);
        CloseLeftoverWindows(now);
        Track(now);

        // Floor 100 of the Palace ends the duty with the result screen once the boss is down, a dungeon's last floor once
        // its exit is used: that's the set cleared, not the clock running out. After a reload the kill isn't remembered,
        // so no enemy left standing counts as a clear too: the clock running out leaves the boss alive.
        if (!GameActions.IsDead && SetEnd.Banks(floor) && (bossDefeated || NearestEnemy() == null) && !deathRecorded
            && (floor != Dungeon.Current.LastFloor || SetTime < TimeSpan.FromMinutes(59.5))
            && Addons.TryGetReady(Addons.DeepDungeonResult, out var done))
        {
            if (!setCleared) OnSetCleared(floor);
            SetStep(Phase.Exiting, $"Floor {floor}: set cleared, closing the results");
            if (ActionReady(2)) Addons.Callback(done, true, -1);
            return;
        }

        if (GameActions.IsDead || Addons.IsReady(Addons.DeepDungeonResult))
        {
            UpdateDead(now);
            return;
        }
        if (deadSince != DateTime.MinValue)
        {
            Note($"Back on our feet ({Palace.Name(Pomander.Raising)}).");
            ArmRaising(false);
            raisedAt = now;
            deadSince = DateTime.MinValue;
        }

        // A fight, a boss, or nothing asking for it any more: VBM needs its targets.
        if (!WaitForCredit(now) && (GameActions.InCombat || Snap.IsBossFloor || now - headingOutAt > TimeSpan.FromSeconds(2))) Vbm.PickTargets();

        if (floor == Dungeon.Current.LastFloor) UpdateLastFloor(now);
        else if (Snap.IsBossFloor) UpdateBoss(now);
        else if ((steppingOut || coverHeld) && dodgeHeld && !GameActions.InCombat)
        {
            // Resting, coffers, the exit and pomanders all wait for it to land.
            SetStep(Phase.Exploring, $"Floor {floor}: out of an attack from afar");
            watchSince = DateTime.MinValue;
            return;
        }
        else UpdateExplore(now);

        // The player's fight: no pomander from us once it's handed over.
        if (manualBossHanded) return;
        // Any action would show us.
        if (!GameActions.InCombat && Unseen(now)) return;
        // Each pomander takes our actions away for up to two seconds: this low, the stone that ends the fight goes first.
        if (GameActions.InCombat && !Snap.IsBossFloor && GameActions.HpRatio < 0.25f && stoneTries == 0
            && Snap.Stones.Any(Dungeon.Current.StoneClears) && UseStones(now)) return;
        UsePomanders(now);
        // A boss not pulled yet waits for it in UpdateBoss.
        if (!Snap.IsBossFloor || GameActions.InCombat) UseStones(now);
    }

    /// <summary>A run started by hand and not taken over (<see cref="TakeOver"/>): a new attempt of ours after it could reset its slot.</summary>
    private bool notOurs;

    /// <summary>The player's own run becomes the title run, saved in that slot.</summary>
    public void TakeOver(int atFloor, int slot)
    {
        if (Running || !Campaign.TakeOver(Config, GameActions.JobId, atFloor, slot, DateTime.UtcNow, Snap.InPalace)) return;
        plugin.ConfigService.Save();
        Say($"{GameActions.JobAbbreviation}'s run in slot {Config.TitleSlot + 1} is the title run now, from floor {Config.TitleRun.NextFloor}. Press Start to go on.");
    }

    /// <summary>Started while already inside: work out which run this is.</summary>
    private PlannedRun InferRun()
    {
        var t = Config.TitleRun;
        var isTitle = t.Active && Snap.Floor >= t.NextFloor - 1 && Snap.Floor <= t.NextFloor + 9;
        notOurs = !isTitle && !t.Active;
        var slot = isTitle ? Config.TitleSlot : Config.FarmSlot;
        Note($"Already in {Dungeon.Current.Inside} on floor {Snap.Floor}: treating it as {(isTitle ? "the title run" : "practice")}.");
        return new PlannedRun(isTitle ? RunKind.Title : RunKind.Practice, slot, Snap.Floor, false, "Picked up inside");
    }

    // ------------------------------------------------------------------ floors

    private void OnNewFloor(int newFloor, DateTime now)
    {
        CommunityKnowledge.SetFloor(newFloor);
        var previous = floor;
        if (previous > 0)
            FinishFloor(died: false);

        // Coming off a boss floor alive means the set before it is banked.
        if (SetEnd.Banks(previous) && newFloor == previous + 1)
            OnSetCleared(previous);

        floor = newFloor;
        floorStart = now;
        if (Run?.Kind == RunKind.Title && Campaign.Seen(Config.TitleRun, newFloor)) plugin.ConfigService.Save();
        // A path started on the previous floor (e.g. to its Cairn) leads into a wall here.
        if (Navmesh.Busy) Navmesh.Stop();
        passageWaitSince = DateTime.MinValue;
        onCairnAt = DateTime.MinValue;
        cairnCommitted = false;
        ResetCairnCoffers();
        // Nothing the last floor's exploring paused VBM for carries over: a coffer walk from floor 79 once kept
        // VBM paused through the boss fight on 80 (that code doesn't run on boss floors to end it).
        EndDrop();
        EndSeek();
        EndBackOff();
        ResetCombatStuck();
        EndRangedHold();
        ReleaseExploringHalts("new floor");
        trapHintsOffUntil = DateTime.MinValue;
        trapUnblocks = 0;
        boxedInAt = null;
        ResetSafeNav();
        EndLookAway();
        EndPyretic();
        EndBehindWall();
        ResetHoard();
        ResetCombatStuck();
        entryTries = 0;
        EndBackOff();
        backOffsInARow = 0;
        PinOnCairn(false);
        CheckTrapData();
        Vbm.ForgetAiState();
        lastAiCheck = DateTime.MinValue;
        pullingGuard = false;
        if (newFloor % 10 == 1 || setStart == DateTime.MinValue || previous == 0)
            setStart = now;
        // Each set of ten is its own instance: a Raising from the last set is gone.
        // A plugin reload (previous 0) inside the same set keeps it: the game still has it on us, and forgetting
        // it would spend another one.
        var setOfNew = (newFloor - 1) / 10 + 1;
        if (previous == 0 && newFloor % 10 != 1 && Config.TitleRun.RaisingSet == setOfNew)
        {
            raisingArmed = true;
            Plugin.Log.Info("Floor {Floor}: a Raising is still armed from before the reload", newFloor);
        }
        else if (newFloor % 10 == 1 || previous == 0 || newFloor != previous + 1)
            ArmRaising(false);

        // Affluence and Flight act on the floor after the one they were used on (the overlay says so).
        usedLastFloor.Clear();
        if (newFloor == previous + 1) usedLastFloor.UnionWith(usedThisFloor);
        usedThisFloor.Clear();
        engaged.Clear();
        engagedIds.Clear();
        openedWithPotion.Clear();
        witchedIds.Clear();
        ResetDungeonFloor();
        ResetStones();
        floorStartDone = bossBuffsDone = dangerBuffsDone = false;
        bossBuffSince = DateTime.MinValue;
        bossEngaged = bossDefeated = lastPhaseBegun = false;
        Halt("manual boss", false); // never carry the player's fight into the next floor
        manualBossHanded = false;
        bossActorId = 0;
        EndBossTactics();
        bossBaseId = 0;
        noBossSince = DateTime.MinValue;
        caution = behindSchedule = floorOverdue = false;
        ForgetDeadPassages();
        deathRecorded = false;
        stuckCount = 0;
        watchSince = DateTime.MinValue;
        passageWaitSince = DateTime.MinValue;
        cairnWalks = 0;
        cairnWalkBest = float.MaxValue;
        recoveryUseless = false;
        exitSince = DateTime.MinValue;
        outOfCombatSince = DateTime.MinValue;

        // Farm sets (aetherpool, potsherds) try styles; the title run tries a faster one only carefully (always on now).
        var explore = Run!.Kind == RunKind.Practice;
        // Title run: nothing proven for this bracket yet means "Steady" forever, and Steady data only.
        // After a clean floor, at full health, off the boss floors, carefully try something faster.
        // From floor 51 the title run never plays "Pull two/three at a time": past 50 those styles were the
        // only ones that cost title runs (three on us with nothing left in the bag).
        var deep = Run.Kind == RunKind.Title && newFloor > 50;
        var guarded = !explore && Run.Kind == RunKind.Title && !lastFloorRough
                      && !Snap.IsBossFloor && GameActions.HpRatio >= 0.8f;
        var arm = guarded
            ? Brain.ChooseGuarded(GameActions.Role, Snap.Bracket)
            : Brain.Choose(GameActions.Role, Snap.Bracket, explore);
        if (deep && arm.Risk >= 3) arm = Brain.DefaultArm(Snap.Bracket);
        Plan = MakePlan(arm, caution: false,
            why: explore ? "farm set" : guarded ? "trial" : "proven");
        ApplyPlan();

        Deps.Refresh();
        record = new FloorRecord
        {
            Kind = Run.Kind == RunKind.Title ? "title" : "practice",
            Job = GameActions.JobAbbreviation,
            Role = GameActions.Role,
            Floor = newFloor,
            Arm = arm.Id,
            Aetherpool = Campaign.Aetherpool(Config),
            AetherpoolArm = Config.AetherpoolArm,
            AetherpoolArmor = Config.AetherpoolArmor,
            TrapsKnown = trapsKnown,
            Rivals = [.. Deps.WatchedLoaded],
            PackPull = TankPackPull,
            EmergencyHp = Math.Round(Brain.Tuning(Snap.Bracket).EmergencyHp, 3),
        };
        mapRecorder.Begin(Snap);
        ForgetBlasts();
        if (SharesFights) fightRecorder.Begin(now);
        else fightRecorder.Drop();
        ForgetDecisions();
        Echo.Begin();
        EndSeek();
        // ApplyPlan above ran before the record existed: mark packed floors here, or they aren't counted and the
        // next set never opens to packs.
        packsPlanned = TankPacks;
        if (TankPacks && Plan.MaxPull > 0) record.Packs = true;

        if (Run.Kind == RunKind.Title)
        {
            var t = Config.TitleRun;
            if (!t.Active)
            {
                t.Active = true;
                ArmRaising(false);
                t.JobId = GameActions.JobId;
                t.StartedAt = DateTime.UtcNow;
                t.Clock = new RunClock();
                t.Attempts++;
                t.PotionsFound = t.PotionsUsed = t.HoardFound = 0;
                t.NextFloor = newFloor;
                Say($"Title run attempt {t.Attempts} begins as {GameActions.JobAbbreviation}.");
            }
            t.BestFloor = Math.Max(t.BestFloor, newFloor);
            plugin.ConfigService.Save();
        }

        var tweak = Plan.Clear != arm.Clear ? $" Clearing: {Plan.Clear} ({Plan.Why.TrimStart(' ', '·')})" : string.Empty;
        // Once per change, not every floor: the same plan with only the level moving says nothing new.
        var planKey = System.Text.RegularExpressions.Regex.Replace($"{Plan.Arm.Label}|{Snap.IsBossFloor}|{tweak}", @"level \d+", "level");
        if (planKey != lastPlanNote)
        {
            lastPlanNote = planKey;
            Note($"Floor {newFloor}: {Plan.Arm.Label}{(Snap.IsBossFloor ? " (boss)" : string.Empty)}.{tweak}");
        }
        else Plugin.Log.Debug("Floor {Floor}: same plan ({Plan})", newFloor, Plan.Arm.Label + tweak);
    }

    private string lastPlanNote = string.Empty;
    private DateTime lastPresetNote = DateTime.MinValue;
    private readonly Learning.MapRecorder mapRecorder = new();

    private FloorPlan MakePlan(Arm arm, bool caution, string why)
    {
        var tune = Brain.Tuning(Snap.Bracket);
        var clear = arm.Clear;
        var pull = arm.MaxPull;
        var level = GameActions.Player?.Level ?? 0;
        var atCap = level >= Dungeon.Current.LevelCap;

        // "Level up, then the exit": already at the level this floor wants, there's nothing to level.
        // Kill only what opens the Cairn.
        if (clear == ClearMode.Leveling && level >= WantedLevel(Snap.Floor))
        {
            clear = ClearMode.Passage;
            // Once (a re-plan passes the old reason back in), and at the cap it's just the cap.
            Tag(ref why, atCap ? "level cap" : $"level {level} ok");
        }

        if (caution)
        {
            pull = 0;
            if (atCap) clear = ClearMode.Passage;
            Tag(ref why, "danger near");
        }
        if (behindSchedule)
        {
            pull = 0;
            clear = atCap ? ClearMode.Passage : ClearMode.Leveling;
            Tag(ref why, "behind time");
        }
        if (floorOverdue)
        {
            pull = 0;
            clear = ClearMode.Passage;
            Tag(ref why, "overdue");
        }

        // Past floor 100 on the title run: nothing left to level, every extra fight is a risk and the set
        // timer counts. Kill what opens the Cairn and go (anything that attacks us still gets fought).
        if (DeepTitleFloor && clear != ClearMode.Passage)
        {
            clear = ClearMode.Passage;
            pull = 0;
            Tag(ref why, $"101+: {Dungeon.Current.PassageName} only");
        }

        // Tanks up to floor 50 take whole packs of 2-3 and AoE them (one at a time is too slow for a tank, and they
        // hold the hits); past 50 the brain opens set after set if the packs went well. Not when it's time to head
        // for the Cairn.
        // A dangerous monster somewhere on the floor (nearly every floor has one) doesn't change it: VBM's tank
        // rotations only go AoE from three targets, so two at a time would still be single target.
        if (TankPacks && !floorOverdue)
        {
            pull = Math.Max(pull, TankPackPull);
            Tag(ref why, "packs");
        }
        else if (TankAlone)
        {
            pull = 0;
            Tag(ref why, "one at a time");
        }

        var shared = Brain.EmergencyHp(Snap.Bracket);
        var emergency = Run?.Kind == RunKind.Title ? shared : Math.Max(0.3, shared - 0.05);
        return new FloorPlan(arm, clear, pull, OpenChests: !floorOverdue, FullClear: false, caution, emergency, why);
    }

    /// <summary>
    /// The plan's reason is short tags joined by " · ": proven / trial / farm set, then
    /// level cap or "level N ok", danger near, behind time, overdue, "101+: Cairn only", packs. Each once.
    /// </summary>
    private static void Tag(ref string why, string tag)
    {
        var t = " · " + tag;
        if (!why.Contains(t, StringComparison.Ordinal)) why += t;
    }

    /// <summary>A tank taking packs here instead of one at a time.</summary>
    private bool TankPacks => TankPackPull > 0;

    /// <summary>How many at once a tank takes here (Brain.TankPackPull: 3 on 1-50, past that what the brain has learned).</summary>
    /// Not under Amnesia: no Rampart, Reprisal or invulnerability to hold a pack with.
    private int TankPackPull => GameActions.Role == "Tank" && !Snap.IsBossFloor && !GameActions.HasStatus(Ids.Amnesia)
        && !TankAlone ? Brain.TankPackPull(Snap.Floor) : 0;

    /// <summary>A tank on a floor too deep for packs.</summary>
    private bool TankAlone => GameActions.Role == "Tank" && PackRule.Alone(Snap.Floor, Dungeon.Current.TankAloneFrom, GameActions.HasStatus(Ids.Anointed));

    private bool packsPlanned;

    /// <summary>Re-plans when packs come or go mid-floor (Amnesia on or cleansed).</summary>
    private void WatchTankPacks()
    {
        if (Plan == null || floor == 0) return;
        var now = TankPacks;
        if (now == packsPlanned) return;
        packsPlanned = now;
        Plan = MakePlan(Plan.Arm, caution, Plan.Why.Replace(" · packs", "", StringComparison.Ordinal));
        ApplyPlan();
        Plugin.Log.Info("Floor {Floor}: tank packs {State}", floor, now ? "on" : GameActions.HasStatus(Ids.Amnesia) ? "off (Amnesia: no abilities)" : "off");
    }

    /// <summary>The level worth having on a floor (the profile's).</summary>
    private static int WantedLevel(int floorNumber) => Dungeon.Current.WantedLevel(floorNumber);

    /// <summary>A title-run floor past 100: straight for the Cairn once it's open, no detours.</summary>
    private bool DeepTitleFloor => Run?.Kind == RunKind.Title && floor >= Dungeon.Current.DeepFloor && !Snap.IsBossFloor;

    /// <summary>The last floor knocked us out or left us under half HP: no experiments on the next one.</summary>
    private bool lastFloorRough;

    private void ApplyPlan()
    {
        if (Plan == null) return;
        Vbm.ApplyDeepDungeon(Plan, Config.VbmMinimap);
        if (record != null) record.Caution |= Plan.Caution;
        if (record != null && TankPacks && Plan.MaxPull > 0) record.Packs = true;
    }

    // ------------------------------------------------------------- recovery

    private bool holdingForRecovery;
    private DateTime recoveryStart = DateTime.MinValue;
    private DateTime recoveryJudgedFrom = DateTime.MinValue;
    private float recoveryStartHp;
    // Under Item Penalty with HP falling, "done waiting" was followed by a new wait in the same tick, over and
    // over. Once waiting has got nothing back, not again this floor.
    private bool recoveryUseless;
    /// <summary>When a Raising last brought us back: the next walk waits for HP first.</summary>
    private DateTime raisedAt = DateTime.MinValue;
    private DateTime selfHealAt = DateTime.MinValue;

    /// <summary>
    /// Out of combat with a short debuff ticking (poison, slow, pox, a trap's silence...) or low HP:
    /// stand still with the AI off until it's gone, so the next pull isn't fought crippled.
    /// Combat (something found us) ends the wait at once.
    /// </summary>
    private bool HoldForRecovery(DateTime now)
    {
        // Transformed (Rage, Lust, Resolution) the clock is the transformation's: one-shot the next monster instead of
        // standing there while it runs out.
        if (GameActions.InCombat || GameActions.IsDead || GameActions.Transformed)
        {
            ReleaseRecoveryHold();
            return false;
        }

        if (holdingForRecovery && RestInQuiet(now))
        {
            SetStep(Phase.Exploring, $"Floor {floor}: to a quiet spot to rest");
            watchSince = DateTime.MinValue;
            areaSince = DateTime.MinValue;
            combatWatchSince = DateTime.MinValue;
            return true;
        }

        // A job's own heal out of combat beats standing around, and works with Item Penalty or no natural regen.
        // Once started it heals on up to the goal, not just past the threshold.
        var healTo = !CanSelfHeal ? RecoverBelowHp()
            : holdingForRecovery ? RecoverGoalHp(now)
            : Math.Max(RecoverBelowHp(), Math.Min(RecoverBelowHp() + 0.1f, 0.85f));
        var cleanse = GameActions.ShortDebuff(60) is { } cd && SelfCleanse(now, cd.Id);
        if (cleanse || (GameActions.HpRatio < healTo && SelfHeal(now)))
        {
            if (!holdingForRecovery)
            {
                holdingForRecovery = true;
                recoveryStart = now;
                recoveryStartHp = GameActions.HpRatio;
                if (Navmesh.Busy) Navmesh.Stop();
                Halt("recovery", true);
            }
            SetStep(Snap.IsBossFloor ? Phase.Boss : Phase.Exploring, cleanse ? $"Floor {floor}: Esuna" : $"Floor {floor}: healing up (HP {GameActions.HpRatio:P0})");
            watchSince = DateTime.MinValue;
            areaSince = DateTime.MinValue;
            combatWatchSince = DateTime.MinValue;
            return true;
        }

        string? why = null;
        var damageOverTime = GameActions.DamageOverTime;
        if (GameActions.ShortDebuff(60) is { } d)
        {
            why = $"{d.Name} ({d.Left:F0}s)";
            // A trap's Silence: Echo Drops end it at once instead of standing there for it (idea from DeepDive).
            if (d.Left > 5 && IsSilence(d.Id) && GameActions.ItemCount(EchoDrops) > 0 && GameActions.FreeToUseItem()
                && now - lastEchoDrops > TimeSpan.FromSeconds(5) && GameActions.UseItem(EchoDrops))
            {
                lastEchoDrops = now;
                Note($"Floor {floor}: Echo Drops for {d.Name} ({d.Left:F0}s left).");
            }
        }
        else if (GameActions.HpRatio < RecoverGoalHp(now))
        {
            // The dungeon's own potion is at work already: at rest there's time for it.
            var regenAtWork = PotionRegenLeft > PotionRule.TopUpUnder;
            if (!regenAtWork && GameActions.HpRatio < InstantPotionRule.RestLine(InstantPotions.Count, !GameActions.NoNaturalRegen && !recoveryUseless))
                DrinkInstant(now, "recovering");
            if (RecoveryRule.DrinkAgainstDamageOverTime(GameActions.HpRatio, damageOverTime) && !PotionRegenOn)
                TryPotion(now, "still losing HP after the fight");
            if (!GameActions.NoNaturalRegen && !recoveryUseless)
                why = $"HP {GameActions.HpRatio:P0}";
            else if (InstantPotions.Count > 0 && regenAtWork)
                why = "the potion's regen";
            else if (GameActions.HpRatio < InstantPotionRule.RestLine(InstantPotions.Count, false) && !GameActions.ItemsBlocked
                     && InstantPotionRule.WaitAtRest(InstantPotions.Count, GameActions.ItemRecastLeft(InstantPotions.Next.Id)))
                why = $"the next {InstantPotions.Next.Name}";
            // Auto-heal Penalty: waiting gets nothing back. A potion, or carry on (InstantPotionRule.RestOnTheOther).
            else if (InstantPotionRule.RestOnTheOther(ScarcePotions, GameActions.HpRatio)
                     && (TryPotion(now, "no natural regen on this floor") || now - lastPotion < TimeSpan.FromSeconds(4)))
                why = "a potion";
        }
        // Not once the way is open, nor late: the walk out and the clock come first. A fake exit can call monsters.
        // On its own, not after the HP check: where HP doesn't come back by waiting, that one ends with nothing to wait for.
        if (why == null && GameActions.Role == "Tank" && floor >= Dungeon.Current.HardAloneFrom && !Snap.IsBossFloor && (!Snap.PassageActive || UnsureExit) && !behindSchedule
                 && !GameActions.HasStatus(Ids.Anointed) && RecoveryRule.WaitForDefensive(TankMitReadyIn()))
            why = "Rampart and the big defensive on cooldown";
        var weak = GameActions.HasStatus(Ids.Weakness);
        if (why == null && weak && GameActions.Player is { } raised
            && RecoveryRule.WaitOutWeakness(weak, Snap.IsBossFloor, Snap.PassageActive, GuardsOfTheWayOut(raised).Guards.Count > 0, behindSchedule || floorOverdue))
            why = "Weakness from being knocked out";

        // HP not coming back after 15s (a hidden penalty), or going down after 6s (a drain): waiting is pointless
        // on this floor.
        // Poison runs out: whether HP comes back is judged from its end. The same after waiting for anything else: the
        // otter trap halves max HP, and its end reads as half of our HP gone.
        if (damageOverTime || why == null || !why.StartsWith("HP "))
        {
            recoveryJudgedFrom = now;
            recoveryStartHp = GameActions.HpRatio;
        }
        var waited = now - (recoveryJudgedFrom > recoveryStart ? recoveryJudgedFrom : recoveryStart);
        var falling = waited > TimeSpan.FromSeconds(6) && GameActions.HpRatio < recoveryStartHp - 0.02f;
        var notRising = holdingForRecovery && why != null && why.StartsWith("HP ")
                        && (falling || (waited > TimeSpan.FromSeconds(15) && GameActions.HpRatio <= recoveryStartHp + 0.01f));
        if (notRising)
        {
            recoveryUseless = true;
            Note($"Floor {floor}: HP {(falling ? "is going down" : "isn't coming back")} while waiting ({GameActions.HpRatio:P0}), not waiting again on this floor.");
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
            var statuses = string.Join(", ", (GameActions.Player?.StatusList.Where(st => st.StatusId != 0)
                .Select(st => $"{sheet.GetRowOrDefault(st.StatusId)?.Name.ExtractText()}#{st.StatusId}") ?? []));
            Plugin.Log.Info("Floor {Floor}: statuses while HP wasn't coming back: {Statuses}", floor, statuses);
        }
        // Never more than 75s in a row: the floor timer matters too. Weakness takes 100 s from the revival.
        if (why == null || notRising || (holdingForRecovery && now - recoveryStart > TimeSpan.FromSeconds(weak ? 105 : 75)))
        {
            if (holdingForRecovery && why != null && why.StartsWith("HP ") && !notRising) recoveryUseless = true;
            if (holdingForRecovery && why != null)
                Note($"Floor {floor}: done waiting, moving on with {why}.");
            ReleaseRecoveryHold();
            return false;
        }

        if (!holdingForRecovery)
        {
            holdingForRecovery = true;
            recoveryStart = now;
            recoveryStartHp = GameActions.HpRatio;
            Note($"Floor {floor}: waiting out {why} before the next pull.");
            Explain(why.StartsWith("HP ") ? "Resting: the next fight starts once HP is back up." : $"Waiting before the next fight: {why}.");
            if (Navmesh.Busy) Navmesh.Stop();
            Halt("recovery", true);
        }
        SetStep(Snap.IsBossFloor ? Phase.Boss : Phase.Exploring, $"Floor {floor}: recovering ({why})");
        watchSince = DateTime.MinValue;
        // Standing still on purpose isn't being stuck: reset the watchdogs, or the moment the wait ends they walk
        // us off (once into the next room's monsters).
        areaSince = DateTime.MinValue;
        combatWatchSince = DateTime.MinValue;
        return true;
    }

    private bool Deep => floor >= Dungeon.Current.DeepFloor;

    /// <summary>On the way to an exit that may be a fake, with its trap still armed.</summary>
    private bool UnsureExit => Snap.PassageActive && Snap.FakeExits && !pomanderTookEffect.Contains(Pomander.Safety);

    /// <summary>Where waiting for HP starts.</summary>
    private float RecoverBelowHp() => RecoveryRule.StartUnder(GameActions.Role, Deep, Plan is { Caution: true });

    /// <summary>
    /// Waiting starts under <see cref="RecoverBelowHp"/>, but once standing still it goes on to
    /// <see cref="RecoveryRule.RestTo"/>. Right after a Raising, 90%
    /// before the next step: a raised character at low HP dies again to the first thing it meets.
    /// </summary>
    private float RecoverGoalHp(DateTime now)
    {
        if (now - raisedAt < TimeSpan.FromSeconds(90)) return 0.9f;
        if (silverWaits && dropFloor == floor && !GameActions.NoNaturalRegen && !recoveryUseless) return SilverRule.OpenFrom(true) + 0.01f;
        if (UnsureExit && !GameActions.NoNaturalRegen && !recoveryUseless) return RecoveryRule.BeforeUnsureExit(holdingForRecovery);
        // Item Penalty: no potion and no pomander can save the next fight, so it starts from full.
        if (GameActions.ItemsBlocked && RecoveryRule.FullWithoutItems(GameActions.Role, floor)) return holdingForRecovery ? 0.95f : 0.85f;
        return holdingForRecovery ? RecoveryRule.RestTo(GameActions.Role, Deep, Plan is { Caution: true }) : RecoverBelowHp();
    }

    private DateTime lastPotion = DateTime.MinValue;
    private DateTime lastEchoDrops = DateTime.MinValue;
    private const uint EchoDrops = 4566;

    private static bool IsSilence(uint statusId) => string.Equals(
        Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(statusId)?.Name.ExtractText(),
        "Silence", StringComparison.OrdinalIgnoreCase);
    private DateTime lastPotionRefusal = DateTime.MinValue;
    private string lastPotionRefusalReason = string.Empty;
    private DateTime potionBusySince = DateTime.MinValue;
    private DateTime lastPotionBusyLog = DateTime.MinValue;

    /// <summary>
    /// VBM drinks potions in fights, but the floor-80 boss still took us to 10%. Under 30% in a fight,
    /// drink one ourselves (the game's own cooldown keeps it from doubling up with VBM's).
    /// </summary>
    private void LastDitchPotion(DateTime now)
    {
        // Boss fights hit harder and in bursts: from 45% there, not 30%. Past floor 100 one or two hits take
        // 20-40% each: from 50% there.
        var below = floor >= Dungeon.Current.DeepFloor ? 0.5f : Snap.IsBossFloor ? 0.45f : 0.3f;
        if (!GameActions.InCombat || GameActions.IsDead || GameActions.HpRatio >= below) return;
        // The potion is a regen and nothing else: over one still running it heals no more than that one would have.
        if (PotionRegenLeft > PotionRule.TopUpUnder) return;
        // A Hyper-Potion just went in: give it a moment before spending a scarce regen on top of it.
        if (ScarcePotions && now - lastInstantPotion < TimeSpan.FromSeconds(3)) return;
        TryPotion(now, Snap.IsBossFloor ? "boss fight" : "last ditch, in a fight");
    }

    /// <summary>
    /// Drinks a Sustaining Potion when there's one, items aren't blocked and the game will take it.
    /// In fights VBM's Deep Dungeon module drinks them itself; this is for out of combat only.
    /// </summary>
    private DateTime lastInstantPotion = DateTime.MinValue;

    /// <summary>
    /// The dungeon's instant potion (Eureka Orthos's Hyper-Potion, found in coffers): in a fight, under the line
    /// <see cref="InstantPotionRule"/> gives for how many are in the bag.
    /// </summary>
    private void InstantPotion(DateTime now)
    {
        var (item, name) = InstantPotions.Next;
        if (item == 0 || !GameActions.InCombat || GameActions.IsDead || GameActions.HpRatio >= 0.8f) return;
        var bag = InstantPotions.Count;
        if (GameActions.HpRatio < 0.5f && bag > 0 && GameActions.ItemStatus(item) != 0 && now - lastInstantLog > TimeSpan.FromSeconds(15))
        {
            lastInstantLog = now;
            Plugin.Log.Info("Floor {Floor}: no {Potion} at HP {Hp:P0}, {Count} in the bag: status {Status}, {Recast}, blocked {Blocked}", floor,
                name, GameActions.HpRatio, bag, GameActions.ItemStatus(item), GameActions.ItemRecastInfo(item), GameActions.ItemsBlocked);
        }
        var me = GameActions.Player?.GameObjectId ?? 0;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && InFight(n) && n.TargetObjectId == me);
        if (GameActions.HpRatio < InstantPotionRule.Line(bag, onUs, Snap.IsBossFloor)) DrinkInstant(now, $"{onUs} on us");
        else if (GameActions.HpRatio < InstantPotionRule.Line(bag, onUs, Snap.IsBossFloor, Echo.Warns) && DrinkInstant(now, $"EchoAI sees danger, {Echo.Risk:P0}"))
            Echo.Helped(name);
    }

    private DateTime lastInstantLog = DateTime.MinValue;

    private void EmergencyPotion(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead || GameActions.HpRatio >= InstantPotionRule.Emergency) return;
        var potion = InstantPotions.Best(Dungeon.Current.EmergencyPotions);
        if (potion.Id != 0) DrinkInstant(now, "nearly down", potion, GameActions.ItemCount(potion.Id));
    }

    /// <summary>Drinks the instant potion if there is one and the game takes it.</summary>
    private bool DrinkInstant(DateTime now, string why) => DrinkInstant(now, why, InstantPotions.Next, InstantPotions.Count);

    private bool DrinkInstant(DateTime now, string why, (uint Id, string Name) potion, int bag)
    {
        var (item, name) = potion;
        if (item == 0 || now - lastInstantPotion < TimeSpan.FromSeconds(3) || GameActions.ItemsBlocked) return false;
        if (bag <= 0 || GameActions.ItemStatus(item) != 0 || !GameActions.FreeToUseItem()) return false;
        var hp = GameActions.HpRatio;
        // Queued during an animation the call answers false, though the potion goes in (as in TryPotion).
        if (!GameActions.UseItem(item) && !GameActions.ItemJustUsed(item)) return false;
        lastInstantPotion = now;
        Note($"Floor {floor}: {name} at HP {hp:P0} ({why}, {bag} in the bag).");
        Explain($"{name} at HP {hp:P0}: {why}.", "potion");
        return true;
    }

    private bool TryPotion(DateTime now, string why)
    {
        if (now - lastPotion < TimeSpan.FromSeconds(3)) return false;
        // Ready before the call and its recast started right after: queued, so drunk. Without this check, deaths
        // after long stretches under 30% with no potion drunk went unexplained.
        var readyBefore = GameActions.ItemStatus(Dungeon.Current.PotionItem) == 0;
        string? refused = GameActions.ItemCount(Dungeon.Current.PotionItem) <= 0 ? "none left"
            : GameActions.ItemsBlocked ? "items blocked (Item Penalty)"
            : !GameActions.FreeToUseItem() ? null   // busy for a moment: tried again next frame
            : !GameActions.UseItem(Dungeon.Current.PotionItem) && !(readyBefore && GameActions.ItemJustUsed(Dungeon.Current.PotionItem)) ? $"the game refused it (recast status {GameActions.ItemStatus(Dungeon.Current.PotionItem)}, {GameActions.ItemRecastInfo(Dungeon.Current.PotionItem)})"
            : string.Empty;
        if (refused == null)
        {
            // Busy (casting, locked or incapacitated): said once if it lasts, so a death after a refusal shows why.
            if (potionBusySince == DateTime.MinValue) potionBusySince = now;
            else if (now - potionBusySince > TimeSpan.FromSeconds(2) && now - lastPotionBusyLog > TimeSpan.FromSeconds(5))
            {
                lastPotionBusyLog = now;
                Plugin.Log.Debug("Floor {Floor}: no potion at HP {Hp:P0} ({Why}) for {S:0.0}s: casting {C}, incapacitated {I}",
                    floor, GameActions.HpRatio, why, (now - potionBusySince).TotalSeconds, GameActions.Player?.IsCasting, GameActions.Incapacitated);
            }
            return false;
        }
        potionBusySince = DateTime.MinValue;
        if (refused.Length > 0)
        {
            // Every new reason is logged; the same one at most every 10 s.
            // Up to the status code: the rest is a timer that changes every frame.
            var reason = refused.Split(',')[0];
            if (reason != lastPotionRefusalReason || now - lastPotionRefusal > TimeSpan.FromSeconds(10))
            {
                lastPotionRefusal = now;
                lastPotionRefusalReason = reason;
                Plugin.Log.Info("Floor {Floor}: no potion at HP {Hp:P0} ({Why}): {Reason}", floor, GameActions.HpRatio, why, refused);
            }
            return false;
        }
        lastPotion = now;
        Note($"Floor {floor}: {Dungeon.Current.PotionName} at HP {GameActions.HpRatio:P0} ({why}).");
        Explain($"{Dungeon.Current.PotionName} at HP {GameActions.HpRatio:P0}: {why}.", "potion");
        return true;
    }

    /// <summary>
    /// Out of combat, a job's own heal on ourselves instead of standing around: Paladin (Clemency), Dancer
    /// (Curing Waltz), Red Mage (Vercure) and every healer (Cure II / Cure, Physick, Benefic II / Benefic, Diagnosis). Healers
    /// cast Esuna first on a debuff it can take off.
    /// </summary>
    private unsafe bool SelfHeal(DateTime now)
    {
        if (GameActions.InCombat) return false;
        // Between two casts we're still healing: moving on now would only stop again for the next one.
        if (now - selfHealAt < TimeSpan.FromSeconds(3)) return true;
        var player = GameActions.Player;
        if (player == null || player.IsCasting) return player?.IsCasting == true && now - selfHealAt < TimeSpan.FromSeconds(4);
        var am = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance();
        if (am == null) return false;
        foreach (var action in SelfHealActions(player.ClassJob.RowId))
        {
            if (player.CurrentMp < KeepMp(action)) continue;
            if (am->GetActionStatus(FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, player.GameObjectId) != 0) continue;
            if (Navmesh.Busy) Navmesh.Stop();
            if (!am->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, player.GameObjectId)) continue;
            selfHealAt = now;
            Plugin.Log.Debug("Floor {Floor}: self-heal {Action} at HP {Hp:P0}", floor, action, GameActions.HpRatio);
            return true;
        }
        return false;
    }

    /// <summary>The MP a job that isn't a healer keeps for its attacks.</summary>
    private static uint KeepMp(uint action) => action switch { 3541u => 2000, 7514u => 3000, _ => 0 };

    /// <summary>Best first; the game's own check skips what isn't learned yet or lacks MP.</summary>
    private static uint[] SelfHealActions(uint job) => job switch
    {
        19 => [3541u],              // Paladin: Clemency
        38 => [16015u],             // Dancer: Curing Waltz
        35 => [7514u],              // Red Mage: Vercure
        6 or 24 => [135u, 120u],    // Conjurer / White Mage: Cure II, Cure
        26 or 28 => [190u],         // Arcanist / Scholar: Physick
        33 => [3610u, 3594u],       // Astrologian: Benefic II, Benefic
        40 => [24284u],             // Sage: Diagnosis
        _ => [],
    };

    /// <summary>Paladin, Dancer, Red Mage and healers heal themselves out of combat (<see cref="SelfHeal"/>).</summary>
    private static bool CanSelfHeal => GameActions.Player is { } p && SelfHealActions(p.ClassJob.RowId).Length > 0;

    /// <summary>A healer's Esuna on a short debuff it can take off (poison, slow, silence...).</summary>
    private unsafe bool SelfCleanse(DateTime now, uint statusId)
    {
        if (GameActions.InCombat || GameActions.Role != "Healer" || now - selfHealAt < TimeSpan.FromSeconds(3)) return false;
        var player = GameActions.Player;
        if (player == null) return false;
        if (player.IsCasting) return now - selfHealAt < TimeSpan.FromSeconds(4);
        var status = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(statusId);
        if (status is not { CanDispel: true }) return false;
        var am = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance();
        const uint esuna = 7568u;
        if (am == null || am->GetActionStatus(FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, esuna, player.GameObjectId) != 0) return false;
        if (Navmesh.Busy) Navmesh.Stop();
        if (!am->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, esuna, player.GameObjectId)) return false;
        selfHealAt = now;
        Plugin.Log.Debug("Floor {Floor}: Esuna on status {Status}", floor, statusId);
        return true;
    }

    private void ReleaseRecoveryHold()
    {
        if (!holdingForRecovery) return;
        holdingForRecovery = false;
        EndQuietRest();
        focusPreset = false;
        Halt("recovery", false);
    }

    /// <summary>
    /// A DPS kills what it meets until the Cairn opens. VBM's "Passage" fights nothing before it has seen the Cairn's room,
    /// and the monsters left behind join the next fight, when a ranged job backs off into them.
    /// </summary>
    private static bool ClearsAsItGoes => GameActions.Role is not ("Tank" or "Healer");

    /// <summary>
    /// Once the Cairn is open, stop hunting: new spawns would otherwise pull VBM back into fights.
    /// Only while the character is well behind on levels (and healthy) keep clearing.
    /// </summary>
    private void KeepPassageSafe(DateTime now)
    {
        if (Plan == null) return;
        // Walking to the hoard: VBM mustn't drag us off after a mob.
        if (hoardActive)
        {
            Vbm.Set("AutoDDConfig", "AutoClear", nameof(ClearMode.Passage));
            StartNoFight(now);
            return;
        }
        if (!Snap.PassageActive)
        {
            Vbm.PickTargets();
            // Back to the plan after a fight that switched the module to "All".
            Vbm.Set("AutoDDConfig", "AutoClear", (Plan.Clear == ClearMode.Passage && ClearsAsItGoes ? ClearMode.All : Plan.Clear).ToString());
            return;
        }
        // Pulling one of the monsters by the passage: VBM may have it as its target.
        if (pullingGuard)
        {
            Vbm.PickTargets();
            Vbm.Set("AutoDDConfig", "AutoClear", nameof(ClearMode.All));
            return;
        }
        if (Plan.Clear == ClearMode.Passage || Plan.Clear == ClearMode.None)
        {
            Vbm.Set("AutoDDConfig", "AutoClear", Plan.Clear.ToString());
            StartNoFight(now);
            return;
        }
        var level = GameActions.Player?.Level ?? 0;
        var wanted = WantedLevel(floor);
        // The level exception only lasts a short while: once we head for the Cairn, we go.
        var early = passageWaitSince == DateTime.MinValue || now - passageWaitSince < TimeSpan.FromSeconds(12);
        var keepHunting = early && !cairnCommitted && level < wanted && !Plan.Caution && GameActions.HpRatio >= 0.8f;
        Vbm.Set("AutoDDConfig", "AutoClear", keepHunting ? Plan.Clear.ToString() : nameof(ClearMode.Passage));
        if (keepHunting) Vbm.PickTargets();
        else StartNoFight(now);
    }

    private DateTime headingOutAt = DateTime.MinValue;

    /// <summary>On our way somewhere: VBM takes no new target, and the one it still has goes.</summary>
    private void StartNoFight(DateTime now)
    {
        headingOutAt = now;
        Vbm.PickNoTargets(Config.VbmPreset);
        DropIdleTarget();
    }

    /// <summary>
    /// A fight runs with the module on "All", so the moment its last monster dies VBM already targets the next one,
    /// asleep or not, and attacks it even after the switch to "Passage". With nothing left to kill, let it go.
    /// </summary>
    private void DropIdleTarget()
    {
        if (Plugin.TargetManager.Target is not IBattleNpc n || !GameActions.IsEnemy(n)) return;
        if (InFight(n) || n.TargetObjectId == GameActions.Player?.GameObjectId) return;
        Plugin.Log.Debug("Floor {Floor}: not starting on {Name} ({Dist:F0} y), heading out", floor, n.En(), GameActions.DistanceTo(n.Position));
        ClearTarget();
    }

    /// <summary>
    /// In "Passage" mode VBM's module stops treating mobs as targets, even the one hitting us.
    /// Something has aggro on us: fight it (module on "All", attacker targeted). Out of combat
    /// <see cref="KeepPassageSafe"/> puts the module back.
    /// </summary>
    private void FightBack()
    {
        var player = GameActions.Player;
        if (player == null) return;
        var attacker = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId)
            .OrderBy(n => Vector3.DistanceSquared(n.Position, player.Position))
            .FirstOrDefault();
        if (attacker == null) return;

        Vbm.Set("AutoDDConfig", "AutoClear", nameof(ClearMode.All));
        var current = Plugin.TargetManager.Target as IBattleNpc;
        if (current == null || current.IsDead || !GameActions.IsEnemy(current))
        {
            Plugin.TargetManager.Target = attacker;
            Plugin.Log.Debug("Floor {Floor}: fighting back against {Name}", floor, attacker.En());
        }
    }

    // ----------------------------------------------------------------- halt

    private readonly HashSet<string> halts = new();
    private bool Halted => halts.Count > 0;

    /// <summary>
    /// Stops VBM moving us. Turning its AI off isn't enough: the movement comes from the preset's
    /// NormalMovement module, so the preset goes too. Back on when no reason is left.
    /// </summary>
    private void Halt(string reason, bool on)
    {
        var was = Halted;
        if (on) halts.Add(reason); else halts.Remove(reason);
        if (was == Halted) return;

        if (Halted)
        {
            Vbm.ClearPreset();
            Vbm.EnableAi(false);
            Vbm.Set("AIConfig", "ForbidMovement", "true");
        }
        else
        {
            Vbm.Set("AIConfig", "ForbidMovement", "false");
            Vbm.EnableAi(true);
            if (!Vbm.ActivatePreset(WantedPreset))
                Vbm.EnsurePreset(Config.VbmPreset);
            lastAiCheck = DateTime.MinValue;
        }
        Plugin.Log.Debug("VBM {State} ({Reason})", Halted ? "halted" : "released", reason);
    }

    // ---------------------------------------------------------------- traps

    private DateTime trapHintsOffUntil = DateTime.MinValue;
    private int trapUnblocks;
    private Vector3? boxedInAt;

    /// <summary>
    /// VBM steers around every spot Palantir says a trap *can* be. Once a Safety (no traps) or a
    /// Sight (the real ones shown, which VBM always avoids) was used, those circles only get in
    /// the way, so they're switched off for the rest of the floor.
    /// Switched off to get out of a spot, they're back on as soon as a fight starts, and on the deep floors once we're out.
    /// </summary>
    private void UpdateTrapAvoidance(DateTime now)
    {
        var known = pomanderTookEffect.Contains(Pomander.Safety) || pomanderTookEffect.Contains(Pomander.Sight);
        if (boxedInAt is { } spot && GameActions.Player is { } me
            && (GameActions.InCombat || (floor >= Dungeon.Current.DeepFloor && GameActions.FlatDistance(me.Position, spot) > 6f)))
        {
            boxedInAt = null;
            trapHintsOffUntil = DateTime.MinValue;
        }
        var on = !known && now >= trapHintsOffUntil;
        Vbm.Set("AutoDDConfig", "TrapHints", on ? "true" : "false");
    }

    private bool TryUnblockTraps(DateTime now)
    {
        if (trapUnblocks >= 2) return false;
        trapUnblocks++;
        backOffsInARow = 0;
        watchSince = now;
        // Only spend a Safety when the circles really are all around us: floors 72 and 91 burnt the
        // last one while the real problem was VBM chasing a mob it couldn't reach.
        var me = GameActions.Player?.Position ?? Vector3.Zero;
        var aroundUs = TrapSpots().Count(s => Vector2.Distance(new Vector2(s.X, s.Z), new Vector2(me.X, me.Z)) < 6f);
        if (aroundUs >= 3 && !usedThisFloor.Contains(Pomander.Safety) && Snap.Count(Pomander.Safety) > 0 && UsePomanderTracked(Pomander.Safety, now))
        {
            // The trap circles go away once the game confirms it (TrapsCleared), not before.
            Note($"Floor {floor}: boxed in by possible-trap spots, using a {Palace.Name(Pomander.Safety)}.");
        }
        // No Safety: a Sight shows the real traps and the circles are off for the rest of the floor (otherwise
        // short windows of stepping back, boxed in again each time). With none next to us it's something else: of nine Sights
        // spent like that, eight left us standing there.
        else if (aroundUs > 0 && !usedThisFloor.Contains(Pomander.Sight) && Snap.Count(Pomander.Sight) > 0 && UsePomanderTracked(Pomander.Sight, now))
        {
            Note($"Floor {floor}: boxed in by possible-trap spots, using a {Palace.Name(Pomander.Sight)} (the circles go once it lands).");
        }
        else
        {
            trapHintsOffUntil = now + TimeSpan.FromSeconds(12);
            boxedInAt = me;
            Note($"Floor {floor}: {(aroundUs > 0 ? "boxed in by possible-trap spots" : "stuck with no possible trap next to us")}, ignoring them for 12s to get out.");
        }
        UpdateTrapAvoidance(now);
        return true;
    }

    // ------------------------------------------------------------- back-off

    private bool backingOff;
    private DateTime backOffAt = DateTime.MinValue;
    private int backOffsInARow;
    private Vector3 backOffFrom;

    /// <summary>
    /// VBM pushing into a wall leaves the character running on the spot. Hold VBM for a moment,
    /// walk a few yards back (and a bit to the side) with vnavmesh, then let VBM path again.
    /// </summary>
    private bool TryBackOff(DateTime now, IPlayerCharacter player)
    {
        if (backingOff || now - backOffAt < TimeSpan.FromSeconds(5) || backOffsInARow >= 2) return false;

        // Standing still in front of the monster VBM picked, out of a fight: VBM is stuck on its opener (a pre-pull
        // buff the game keeps refusing). Open the fight ourselves.
        if (!GameActions.InCombat && Plugin.TargetManager.Target is IBattleNpc picked && GameActions.IsEnemy(picked)
            && !picked.IsDead && picked.IsTargetable && picked.CurrentHp > 0)
        {
            // Behind something: no shot goes, however often it's tried.
            if (OutOfSight(picked) && WalkToSee(picked, player, now))
            {
                backOffAt = now;
                return true;
            }
            if (GameActions.FirstStrike(picked, out var strikeStatus))
            {
                backOffAt = now;
                Note($"Floor {floor}: standing in front of {picked.En()} without attacking, opening the fight myself.");
                return true;
            }
            Plugin.Log.Debug("Floor {Floor}: couldn't open on {Name} myself (status {Status})", floor, picked.En(), strikeStatus);
        }

        // Stuck again where the last step back started, give or take that step: the possible-trap circles, not a wall. More steps back won't
        // help, unblock now. They can close the way farther on, with none next to us, so above the deep floors and healthy
        // they needn't be around us.
        if (backOffsInARow >= 1 && Vector3.Distance(player.Position, backOffFrom) < 6f && TrapsMatter)
        {
            var p2 = new Vector2(player.Position.X, player.Position.Z);
            var close = TrapSpots().Count(s => Vector2.Distance(new Vector2(s.X, s.Z), p2) < 6f);
            if (close >= 3 || (floor < Dungeon.Current.DeepFloor && GameActions.HpRatio >= 0.8f))
            {
                Plugin.Log.Debug("Floor {Floor}: stuck at the same spot with {Count} possible traps around: boxed in", floor, close);
                backOffsInARow = 3;
                return false;
            }
        }

        // Backwards first, then fanning out to the sides; never across a possible trap.
        var r = player.Rotation + MathF.PI;
        var flip = Random.Shared.Next(2) == 0 ? 1f : -1f;
        Vector3? found = null;
        foreach (var turn in new[] { 0.35f, -0.35f, 0.9f, -0.9f, 1.57f, -1.57f, 2.3f, -2.3f })
        {
            var a = r + turn * flip;
            var way = new Vector3(MathF.Sin(a), 0, MathF.Cos(a));
            // Not into a wall or a pillar: as far as the room allows, up to 4.5 y, and at least 2.
            var room = Walls.BodyClearance(player.Position, way, 5.3f);
            if (room < 2.8f) continue;
            var candidate = player.Position + way * Math.Min(4.5f, room - 0.8f);
            if (StraightLineClear(player.Position, candidate))
            {
                found = candidate;
                break;
            }
        }
        if (found is not { } goal)
        {
            Plugin.Log.Debug("Floor {Floor}: every way back passes a possible trap, not stepping back", floor);
            backOffsInARow = 3;
            return false;
        }

        backingOff = true;
        backOffAt = now;
        backOffFrom = player.Position;
        backOffsInARow++;
        Plugin.Log.Info("Floor {Floor}: not moving for 5s, stepping back from the wall ({Count})", floor, backOffsInARow);
        Halt("back-off", true);
        ClearTarget();
        Navmesh.MoveTo(goal);
        watchPos = player.Position;
        watchSince = now;
        return true;
    }

    private void UpdateBackOff(DateTime now)
    {
        if (backingOff)
        {
            var elapsed = now - backOffAt;
            if ((elapsed > TimeSpan.FromSeconds(1) && !Navmesh.Busy) || elapsed > TimeSpan.FromSeconds(4) || GameActions.InCombat)
                EndBackOff();
        }
        // Moving freely again for a while: the next wall gets a fresh set of tries.
        else if (backOffsInARow > 0 && now - backOffAt > TimeSpan.FromSeconds(30))
        {
            backOffsInARow = 0;
        }
    }

    private void EndBackOff()
    {
        if (!backingOff) return;
        backingOff = false;
        if (Navmesh.Busy && !lookingAway) Navmesh.Stop();
        Halt("back-off", false);
    }

    private bool cairnCommitted;
    private bool pinnedOnCairn;

    /// <summary>
    /// Standing on the Cairn out of combat: VBM mustn't walk us off it to chase a mob.
    /// Combat, leaving the Cairn, a new floor or Stop free it again.
    /// </summary>
    private void PinOnCairn(bool pin)
    {
        if (pin == pinnedOnCairn) return;
        pinnedOnCairn = pin;
        Halt("cairn", pin);
        if (passageHold) Vbm.Set("AIConfig", "ForbidMovement", "true");
        if (pin)
        {
            Vbm.Set("AutoDDConfig", "AutoClear", nameof(ClearMode.Passage));
            ClearTarget();
        }
        Plugin.Log.Debug("Floor {Floor}: {State} on the Cairn", floor, pin ? "holding still" : "free to move");
    }

    private DateTime passageSince = DateTime.MinValue;
    private bool passageHold;
    private bool passageFight;

    /// <summary>
    /// Attacked on the Cairn with the transference well under way: it still takes us if we don't step off, so we fight from
    /// the spot, except out of an area that lands before that. It never starts during a fight: attacked any earlier, longer
    /// than it ever takes, or HP low, it's a fight like any other.
    /// </summary>
    private void HoldOnPassage(DateTime now)
    {
        const double Transference = 7.5, UnderWay = 3;
        var player = GameActions.Player;
        var passage = player != null && Snap.PassageActive && !Snap.IsBossFloor
            ? GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) : null;
        var on = passage != null && GameActions.FlatDistance(passage.Position, player!.Position) < 2.2f;
        if (!on) passageSince = DateTime.MinValue;
        else if (GameActions.InCombat)
        {
            if (!passageFight && (now - passageSince).TotalSeconds < UnderWay) passageSince = DateTime.MinValue;
        }
        else if (passageFight || passageSince == DateTime.MinValue) passageSince = now;
        passageFight = on && GameActions.InCombat;
        var left = Transference - (now - passageSince).TotalSeconds;
        var hold = on && GameActions.InCombat && left > -1.5 && GameActions.HpRatio > 0.4f && !dodgeHeld
                   && !Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting
                                                                       && CastLeft(n) < left && AreaCovers(n, player!.Position));
        if (hold && GameActions.FlatDistance(passage!.Position, player!.Position) > 0.7f && !Navmesh.Busy && ActionReady(1.5))
            Navmesh.MoveTo(passage.Position);
        if (hold == passageHold) return;
        passageHold = hold;
        if (hold) Note($"Floor {floor}: attacked on the {Dungeon.Current.PassageName}, fighting from here until it takes us.");
        if (hold) Vbm.Set("AIConfig", "ForbidMovement", "true");
        else if (!Halted && DungeonMovementHold() == null && !dodgeHeld && !dragHeld) Vbm.Set("AIConfig", "ForbidMovement", "false");
    }

    private uint trapDataCheckedFor;
    private int trapsKnown;
    private bool trapDataWarned;
    /// <summary>
    /// Every set of floors has 179 spots or more on the shared map. A few dozen are only those Palantir saw here itself.
    /// </summary>
    private const int FewTraps = 120;

    /// <summary>
    /// VBM avoids traps at the positions Palantir knows. Palantir that never synced with its
    /// server knows only the traps we stepped on ourselves: say so once per territory.
    /// </summary>
    private void CheckTrapData()
    {
        var territory = GameActions.Territory;
        if (territory == trapDataCheckedFor) return;
        trapDataCheckedFor = territory;
        trapsKnown = 0;
        try
        {
            trapsKnown = Plugin.PluginInterface.GetIpcSubscriber<ushort, List<Vector3>>("Palantir.GetTraps").InvokeFunc((ushort)territory)?.Count ?? 0;
            Plugin.Log.Info("Palantir knows {Count} trap spots here (territory {Territory})", trapsKnown, territory);
        }
        catch (Exception ex)
        {
            Plugin.Log.Info("Palantir trap data unavailable: {Message}", ex.Message);
        }
        // Once, and in the chat whatever the settings say about it: nothing else shows that traps are walked into blind.
        if (trapsKnown >= FewTraps || trapDataWarned) return;
        trapDataWarned = true;
        var warning = $"Palantir knows {(trapsKnown == 0 ? "no" : $"only {trapsKnown}")} trap spots on these floors, so many traps can't be avoided. "
                      + "Check in Palantir's settings that it's online and connected: it then downloads the shared trap map.";
        Note(warning);
        Plugin.ChatGui.PrintError(warning, Dungeon.Current.PluginName);
    }

    /// <summary>What only exploring pauses VBM for: none of it may outlive its floor, nor run on a boss floor.</summary>
    private static readonly string[] ExploringHalts = ["back-off", UnseenHalt, "coffer", "combat-walk", "dropped coffer", "landmine", "lure", "next monster", "ranged pull", "atlas", ClearHalt];

    private static readonly string[] BetweenFights = ["back-off", "coffer", "dropped coffer", UnseenHalt, AuspiceHalt, "lure", "atlas", SweepHalt, ClearHalt];

    private void ReleaseExploringHalts(string why) => ReleaseHalts(ExploringHalts, why);

    private void ReleaseHalts(string[] reasons, string why)
    {
        var stale = reasons.Where(halts.Contains).ToList();
        if (stale.Count == 0) return;
        Plugin.Log.Info("Floor {Floor}: VBM was still paused for {Halts}, letting it go ({Why})", floor, string.Join(", ", stale), why);
        foreach (var h in stale) Halt(h, false);
    }

    /// <summary>On Stop: never leave VBM unable to move.</summary>
    private void ReleaseVbmHolds()
    {
        EndKeepClear(DateTime.UtcNow);
        EndBackOff();
        PinOnCairn(false);
        holdingForRecovery = false;
        focusPreset = false;
        halts.Clear();
        pyreticHeld = false;
        heatHeld = false;
        heatFights = false;
        coverHeld = false;
        Vbm.LetWalk();
        Vbm.WalkOverCasts(false);
        Vbm.PickTargets();
        Vbm.Set("AIConfig", "ForbidMovement", "false", force: true);
    }

    private static void ClearTarget()
    {
        try { Plugin.TargetManager.Target = null; }
        catch (Exception ex) { Plugin.Log.Debug(ex, "Couldn't clear the target"); }
    }

    private DateTime lastSprint = DateTime.MinValue;

    /// <summary>Sprint or Peloton between fights: shorter floors, fewer patrols catching up.</summary>
    private void TrySprint(DateTime now)
    {
        if (now - lastSprint < TimeSpan.FromSeconds(2) || !GameActions.Ready || GameActions.Occupied) return;
        var player = GameActions.Player;
        if (player == null) return;
        // Only when actually going somewhere.
        var moving = Navmesh.Busy || (watchSince != DateTime.MinValue && Vector3.Distance(player.Position, watchPos) > 0.5f);
        if (!moving) return;
        lastSprint = now;
        if (GameActions.Hurry() is { } used)
            Plugin.Log.Debug("Floor {Floor}: {Used}", floor, used);
    }

    private DateTime lastLeftoverCheck = DateTime.MinValue;

    /// <summary>The captain's save-slot window and menu stay open after entering: close them.</summary>
    private void CloseLeftoverWindows(DateTime now)
    {
        if (now - lastLeftoverCheck < TimeSpan.FromSeconds(1.5)) return;
        lastLeftoverCheck = now;
        foreach (var name in new[] { Addons.DeepDungeonSaveData, Addons.DeepDungeonMenu })
            if (Addons.TryGetReady(name, out var a))
            {
                Plugin.Log.Debug("Closing leftover {Name}", name);
                Addons.Close(a);
            }
    }

    private void KeepVbmArmed(DateTime now)
    {
        // Every half second in a fight: another plugin adding its own VBM preset next to ours (VBM runs them all)
        // brings back its auto targeting, and the held target jumped every 5-6 s while this looked every 4.
        if (now >= vbmMeddledUntil && now - lastAiCheck < TimeSpan.FromSeconds(GameActions.InCombat ? 0.5 : 4)) return;
        lastAiCheck = now;
        if (Halted) return;
        if (!Vbm.AiEnabled)
        {
            NoteMeddling(now, "AI", "VbmAiOff");
            Vbm.EnableAi(true);
        }
        Vbm.TameMultibox();
        // VBM's own "VBM Multibox" always runs beside ours with the AI on: not a foreign preset.
        if (Vbm.OurActivePreset != WantedPreset)
        {
            if (now - lastPresetNote > TimeSpan.FromSeconds(30))
            {
                lastPresetNote = now;
                Plugin.Log.Info("VBM presets active: {List} (wanted only {Wanted}), putting ours back alone", Vbm.ActivePresetList, WantedPreset);
            }
            NoteMeddling(now, "preset", "VbmPresetOff");
            if (!Vbm.ActivatePreset(WantedPreset))
                Vbm.EnsurePreset(Config.VbmPreset);
        }
    }

    /// <summary>Who we're fighting, how low we went, and whether we're keeping pace.</summary>
    private void Track(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || record == null) return;

        var hp = GameActions.HpRatio;
        if (!GameActions.IsDead)
            record.MinHp = Math.Min(record.MinHp, hp);

        if (now - lastScan < TimeSpan.FromMilliseconds(250)) return;
        lastScan = now;
        mapRecorder.Tick(player);
        while (mapRecorder.TakeJoinNote() is { } joined) Note($"Floor {floor}: {joined}");

        var seen = new HashSet<ulong>();
        var dangerNear = false;
        string? dangerName = null;
        foreach (var o in Plugin.ObjectTable)
        {
            if (o is not IBattleNpc npc || !GameActions.IsEnemy(npc)) continue;
            if (npc.IsDead || npc.CurrentHp == 0)
            {
                if (engagedIds.Remove(npc.GameObjectId))
                {
                    record.Kills++;
                    NoteKill(npc, now);
                }
                continue;
            }

            // In the fight counts too, not only targeting us: a pack's AoE kills monsters that never turned to us.
            if ((npc.StatusFlags & StatusFlags.InCombat) != 0 && Vector3.Distance(npc.Position, player.Position) < 40)
                engagedIds.Add(npc.GameObjectId);
            if (npc.TargetObjectId == player.GameObjectId && (npc.StatusFlags & StatusFlags.InCombat) != 0)
            {
                seen.Add(npc.GameObjectId);
                engagedIds.Add(npc.GameObjectId);
                var name = npc.En();
                engaged[npc.BaseId] = engaged.TryGetValue(npc.BaseId, out var e)
                    ? (name, Math.Min(e.MinHp, hp))
                    : (name, hp);
            }
            else if (npc.IsTargetable && ((Feared(npc) && !KeptAtRange(npc)) || IsBuffedSasquatch(npc)) && Vector3.Distance(npc.Position, player.Position) < 40)
            {
                dangerNear = true;
                dangerName = npc.En();
            }
        }
        // Gone from the table while engaged: killed out of sight or despawned; count it.
        foreach (var id in engagedIds.Where(id => !seen.Contains(id) && Plugin.ObjectTable.SearchById(id) == null).ToList())
        {
            engagedIds.Remove(id);
            record.Kills++;
        }

        this.dangerNear = dangerNear;
        DangerName = dangerName;
        if (Run?.Kind == RunKind.Title && dangerNear && !caution && !Snap.IsBossFloor)
        {
            caution = true;
            Plan = MakePlan(Plan!.Arm, true, Plan.Why);
            ApplyPlan();
            Note($"Floor {floor}: {DangerName ?? "a dangerous monster"} is here (it hurt us before, or the bestiary says so). Playing it safe.");
        }

        // Each set has 60 minutes; keep a margin.
        if (!Snap.IsBossFloor)
        {
            var index = (floor - 1) % 10;
            // Past 100 the boss takes far longer and needs time left for it: a tighter pace on the floors.
            var bossFloor = SetEnd.BossFloor(floor, Dungeon.Current.IsBossFloor);
            double Boss(int at) => SetClock.BossSeconds(Telemetry.Recent, record?.Job ?? string.Empty, at, Snap.Count(Pomander.Strength) > 0);
            var others = CommunityKnowledge.SetPace((floor - 1) / 10);
            // Never fought and nobody's time to go by: at least as long as the boss before it.
            var boss = Boss(bossFloor) is > 0 and var known ? known : others == null ? Boss(bossFloor - 10) : 0;
            var budget = (index + 1) * SetClock.PerFloor(TimeSpan.FromMinutes(floor >= Dungeon.Current.DeepFloor ? 4.6 : 5.4), boss);
            // The other installations' pace for this set: if the floors left plus the boss, at their usual
            // speed, don't fit in what's left of the hour (2 minutes spare), we're behind whatever the budget says.
            var projectedLate = others is { } pace && SetClock.Late(SetTime, index, pace.Floor, pace.Boss);
            setToSpare = others is { } usual
                ? SetClock.ToSpare(SetTime, 8 - index, usual.Floor, Math.Max(usual.Boss, boss))
                : budget - SetTime;
            if (!behindSchedule && (SetTime > budget || projectedLate))
            {
                behindSchedule = true;
                Plan = MakePlan(Plan!.Arm, caution, Plan.Why);
                ApplyPlan();
                Note($"Floor {floor}: behind schedule ({SetTime:mm\\:ss} into the set), heading for the exit.");
                Explain("The set is behind its hour: most coffers are left and we head for the exit.");
            }
        }

        if (!floorOverdue && !Snap.IsBossFloor && now - floorStart > FloorLimit)
        {
            floorOverdue = true;
            Plan = MakePlan(Plan!.Arm, caution, Plan.Why);
            ApplyPlan();
            Note(Snap.PassageActive
                ? $"Floor {floor}: {FloorLimit:m\\:ss} on this floor and the {Dungeon.Current.PassageName} is open: straight there."
                : $"Floor {floor}: {FloorLimit:m\\:ss} on this floor, the {Dungeon.Current.PassageName} still closed: only what opens it, then straight there.");
            Explain(Snap.PassageActive ? "Long enough on this floor and the exit is open: straight there."
                : "Long enough on this floor: only what opens the exit gets killed, then straight there.");
        }

        if (!GameActions.InCombat)
        {
            if (outOfCombatSince == DateTime.MinValue) outOfCombatSince = now;
        }
        else
        {
            outOfCombatSince = DateTime.MinValue;
        }
    }

    private bool dangerNear;

    /// <summary>A monster the brain fears, within 40 y (for the overlay).</summary>
    public string? DangerName { get; private set; }

    private void FinishFloor(bool died, string? killedBy = null, bool timedOut = false)
    {
        if (record == null) return;
        record.Seconds = (DateTime.UtcNow - floorStart).TotalSeconds;
        record.Died = died && !timedOut;
        record.TimedOut = timedOut;
        record.KilledBy = killedBy;
        record.StuckEvents = stuckCount;
        record.Pomanders = usedThisFloor.Select(p => p.ToString()).ToList();
        record.Engaged = engaged.Keys.ToList();
        record.Map = mapRecorder.Finish();
        Telemetry.Add(record);
        if (fightRecorder.Finish() is { } fights) Fights.Keep(fights.Recording, fights.Seconds, record);
        if (record.Died || record.TimedOut || Dungeon.Current.IsBossFloor(record.Floor)) Community.SendSoon();
        Brain.Learn(record, engaged);
        lastFloorRough = died || record.MinHp < 0.5;
        SessionFloors++;
        record = null;
    }

    private void OnSetCleared(int bossFloor)
    {
        if (setCleared) return;
        setCleared = true;
        SessionSets++;
        Note($"Floors {bossFloor - 9}-{bossFloor} cleared.");

        if (Run?.Kind == RunKind.Title)
        {
            var t = Config.TitleRun;
            t.NextFloor = bossFloor + 1;
            t.BestFloor = Math.Max(t.BestFloor, bossFloor);
            plugin.ConfigService.Save();
            if (bossFloor >= Dungeon.Current.LastFloor)
                Say($"Floor {bossFloor} cleared solo. The title is yours!");
            else if (bossFloor == Config.GoalFloor)
                Say($"Floor {bossFloor} cleared solo. The game gives the title for a score past it, so the run goes on until it ends.");
        }
        else
        {
            Config.PracticeSetsPlayed++;
            plugin.ConfigService.Save();
        }
    }

    /// <summary>After a set: keep going in the title run when it's safe to, otherwise go back out.</summary>
    private bool ShouldLeaveAfterSet()
    {
        if (stopWhenOutside || Config.StopAfterSet) return true;
        if (Run?.Kind != RunKind.Title) return true;
        var t = Config.TitleRun;
        return t.NextFloor > Dungeon.Current.LastFloor;
    }

    // ------------------------------------------------------------------ exploring

    private void UpdateExplore(DateTime now)
    {
        // A new set started right after a boss we wanted to stop at: leave, the save is banked.
        if (setCleared && floor % 10 == 1 && ShouldLeaveAfterSet())
        {
            SetStep(Phase.Exiting, "Set banked, heading out");
            if (GameActions.CanLeaveDuty() && !GameActions.InCombat && ActionReady(5))
                GameActions.LeaveDuty();
            AcceptYesno();
            return;
        }
        if (floor % 10 != 1) setCleared = false;

        var inCombat = GameActions.InCombat;
        if (!Snap.IsBossFloor) NoteCoffersMet(now);
        // Where the Cairn should be, from the first seconds (and how far off that was, once it's in sight).
        if (GameActions.Player is { } guesser && Snap.InPalace && !Snap.IsBossFloor) PredictedCairn(guesser.Position);
        SetStep(Phase.Exploring, inCombat
            ? $"Floor {floor}: fighting"
            : Snap.PassageActive ? $"Floor {floor}: to the {Dungeon.Current.PassageName} of Passage" : $"Floor {floor}: exploring ({Snap.RoomsRevealed}/{Snap.RoomsTotal} rooms)");

        if (inCombat)
        {
            foughtAt = now;
            pullingGuard = false;
            // Only a leftover exploring walk. Not our own moves in the fight (a dodge, the pull-away: Runner.Dodge, going up to a slow one: Runner.CloseIn):
            // stopped here every tick, they would start over each time and stutter on the spot.
            if (Navmesh.Busy && !OwnFightMove(now)
                && !passageHold && combatWalkUntil == DateTime.MinValue) Navmesh.Stop();
            watchSince = DateTime.MinValue;
            ReleaseRecoveryHold();
            PinOnCairn(false);
            EndKeepClear(now);
            // Cut short, not a try: back to it after the fight.
            cairnCoffersTried.Remove(cairnCoffer);
            EndCairnCoffer();
            EndLure();
            EndSeek();
            EndLookout();
            EndSweep();
            // The coffer walk halts VBM: never into a fight, or VBM doesn't attack.
            EndDrop(retry: true);
            // Whatever is still pausing VBM for a walk between fights: paused, it doesn't fight back at all.
            ReleaseHalts(BetweenFights, "in a fight");
            // VBM opens coffers mid-fight too: none while transformed, nor with a silver one near, which can blow up for
            // 70% of max HP (PackedCoffer puts them back after the fight).
            if (GameActions.Transformed
                || (!Snap.IsBossFloor && GameActions.Player is { } fighter && SilverNear(fighter.Position))) BlockChests(true);
            UpdateTrapAvoidance(now);
            FightBack();
            if (!passageHold) UpdateCombatStuck(now);
            return;
        }

        if (GameActions.Player is { } hunter && !GameActions.IsDead && HuntStone(now, hunter)) return;
        if (GameActions.Player is { } ghost && !GameActions.IsDead && WalkOutUnseen(now, ghost)) return;
        if (GameActions.Player is { } walker && !GameActions.IsDead && !NeverWakeHandled && KeepClear(now, walker)) return;
        if (HoldForRecovery(now))
        {
            EndSeek();
            EndLookout();
            EndDrop(retry: true);
            return;
        }
        UpdateTrapAvoidance(now);
        if (StandingForStone(now))
        {
            EndSeek();
            EndLookout();
            EndDrop(retry: true);
            return;
        }
        KeepPassageSafe(now);
        TrySprint(now);
        if (UpdateHoard(now))
        {
            EndSeek();
            EndDrop(retry: true);
            return;
        }
        if (VisitAuspice(now))
        {
            EndSeek();
            EndDrop(retry: true);
            return;
        }
        if (GameActions.Player is { } puller && PassageGuards(now, puller))
        {
            EndDrop(retry: true);
            return;
        }
        if (lureTarget == 0 && (OwedCofferNear || ClearedRoomFirst))
        {
            EndSeek();
            if (OpenDroppedCoffers(now)) return;
            // A silver one that only wants more HP: the rest comes before the next monster too.
            if (silverWaits && HoldForRecovery(now)) return;
        }
        if (PackedCoffer(now))
        {
            EndDrop(retry: true);
            return;
        }
        if (OpenDroppedCoffers(now)) return;
        if (SweepRooms(now)) return;
        if (GameActions.Player is { } looker && AtlasLookout(now, looker)) return;

        if (Snap.PassageActive)
        {
            if (SteppingOffPassage(now)) return;
            var cairn = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false);
            if (cairn != null)
            {
                // Past 100, too long on this floor, or behind the set's clock: no detour for a coffer, but for a Steel.
                var rush = (DeepTitleFloor && !SteelWanted) || floorOverdue || behindSchedule;
                if (!rush && CairnCoffer(now, cairn)) return;
                var d = GameActions.FlatDistance(cairn.Position, GameActions.Player!.Position);
                if (d < 2.2f)
                {
                    if (PassageDoesNothing(now, cairn, d)) return;
                    onCairnAt = now;
                    PinOnCairn(true);
                    // The transference only starts near the middle: the edge of the circle isn't enough.
                    if (d > 0.7f)
                    {
                        if (!Navmesh.Busy && ActionReady(1.5))
                            Navmesh.MoveTo(cairn.Position);
                    }
                    else if (Navmesh.Busy)
                    {
                        Navmesh.Stop();
                    }
                    SetStep(Phase.Exploring, $"Floor {floor}: on the {Dungeon.Current.PassageName}, waiting for transference");
                    watchSince = DateTime.MinValue;
                    return;
                }
                PinOnCairn(false);
                if (passageWaitSince == DateTime.MinValue) passageWaitSince = now;
                // VBM normally walks us there; help if it hasn't after a while.
                // Not right after standing on it: that's the transference starting, not VBM stalling.
                // VBM walks there around the traps; only step in when it has really stalled or is taking far too long.
                // Before the watchdog's back-off at 5s: that starts the clock again, and VBM stands still again after it.
                var vbmStalled = watchSince != DateTime.MinValue && now - watchSince > TimeSpan.FromSeconds(4);
                var tooLong = now - passageWaitSince > TimeSpan.FromSeconds(45);
                // Past 100, or 3:30 on this floor, we don't wait for VBM to wander over: we walk as soon as the Cairn
                // opens. Closed, Passage mode kills what opens it.
                var waited = now - passageWaitSince;
                if ((tooLong || (vbmStalled && waited > TimeSpan.FromSeconds(4)) || (rush && waited > TimeSpan.FromSeconds(2)))
                    && now - onCairnAt > TimeSpan.FromSeconds(10) && now >= selfWalkBlockedUntil
                    && !GameActions.BetweenAreas && !Navmesh.Busy && !SafeNavBusy && ActionReady(3))
                {
                    cairnCommitted = true;
                    Vbm.Set("AutoDDConfig", "AutoClear", nameof(ClearMode.Passage));
                    ClearTarget();
                    // vnavmesh knows every corridor a floor could have, VBM knows the ones this floor has: a walk
                    // can head into a wall where a corridor isn't. Three walks without getting closer: hands off.
                    var cairnDist = GameActions.DistanceTo(cairn.Position);
                    if (cairnWalks == 0 || cairnDist < cairnWalkBest - 3f)
                    {
                        cairnWalkBest = Math.Min(cairnWalkBest, cairnDist);
                        if (cairnWalks > 0) cairnWalks = 0;
                    }
                    // Cut short by a fight: no sign of a wall in the way.
                    else if (outOfCombatSince > cairnWalkedAt) cairnWalks--;
                    if (cairnWalks >= 3)
                    {
                        cairnWalks = 0;
                        cairnWalkBest = float.MaxValue;
                        selfWalkBlockedUntil = now + TimeSpan.FromSeconds(60);
                        Note($"Floor {floor}: walking to the {Dungeon.Current.PassageName} myself isn't getting closer ({cairnDist:F0} y), leaving it to VBM for a minute.");
                    }
                    else if (SafeMoveTo(cairn.Position, PassageWalk, now))
                    {
                        cairnWalks++;
                        cairnWalkedAt = now;
                        Note($"Floor {floor}: VBM isn't getting to the {Dungeon.Current.PassageName}, walking there myself (around the traps).");
                        Explain($"Off to the {Dungeon.Current.PassageName}, around the spots where a trap can be.");
                    }
                }
            }
            else if (GameActions.Player is { } me && PredictedCairn(me.Position) is { } guess) WalkToUnseenPassage(now, guess, me);
        }
        else
        {
            passageWaitSince = DateTime.MinValue;
        }

        // VBM after a mob (or a coffer) it can't path to: the way round first, then the watchdog.
        if (UpdateCombatStuck(now)) return;
        if (ExploreWithoutMap(now)) return;
        if (LastResort(now)) return;
        Watchdog(now);
    }

    private void Watchdog(DateTime now)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.Occupied || !GameActions.Ready) return;
        // Asleep or stunned isn't stuck: start the clock again once we can move.
        if (GameActions.Incapacitated) { watchSince = DateTime.MinValue; return; }

        if (WallGuard(now, player)) return;
        if (AreaStuck(now, player.Position)) return;

        if (watchSince == DateTime.MinValue || Vector3.Distance(player.Position, watchPos) > 1.5f)
        {
            watchPos = player.Position;
            watchSince = now;
            return;
        }
        if (now - watchSince >= TimeSpan.FromSeconds(5) && LeaveEmptyRoom(now, player.Position)) return;
        if (now - watchSince >= TimeSpan.FromSeconds(5) && ThroughDoorway(now, player.Position)) return;
        // Running in place against a wall or a corner: step back first, quickly.
        if (now - watchSince >= TimeSpan.FromSeconds(5) && !GameActions.InCombat && TryBackOff(now, player))
            return;
        // Stepping back didn't help: often the possible-trap circles close the corridor off.
        if (now - watchSince >= TimeSpan.FromSeconds(5) && !GameActions.InCombat && backOffsInARow >= 2 && TrapsMatter && TryUnblockTraps(now))
            return;
        if (now - watchSince < TimeSpan.FromSeconds(Config.StuckSeconds)) return;

        stuckCount++;
        watchSince = now;
        switch (stuckCount)
        {
            case 1:
                Note($"Floor {floor}: standing still for {Config.StuckSeconds}s, nudging {Vbm.BackendName}.");
                Explain("Stood still for too long: trying to get going again.");
                Vbm.InvalidateCache();
                Vbm.EnableAi(true);
                ApplyPlan();
                break;
            case 2:
                Note($"Floor {floor}: still stuck, telling {Vbm.BackendName} to explore everything.");
                Plan = Plan! with { Clear = ClearMode.All, FullClear = true };
                ApplyPlan();
                break;
            default:
                var goal = PickNudgeTarget(player.Position);
                if (goal is { } g)
                {
                    if (now >= selfWalkBlockedUntil && SafeMoveTo(g, "a nearby point", now))
                        Note($"Floor {floor}: stuck ({stuckCount}), walking to a nearby point myself (around the traps).");
                }
                break;
        }
    }

    /// <summary>Somewhere useful to walk to when VBM has stalled: the Cairn, a coffer, or a bit away.</summary>
    private Vector3? PickNudgeTarget(Vector3 from)
    {
        foreach (var id in new[] { Dungeon.Current.PassageObject, Dungeon.Current.GoldCoffer, Dungeon.Current.SilverCoffer })
            if ((id != Dungeon.Current.PassageObject || Snap.PassageActive)
                && GameActions.Nearest(id, targetableOnly: false) is { } o && Vector3.Distance(o.Position, from) > 8)
                return o.Position;
        // Nothing to walk to: the nearest monster still alive. VBM idle with nothing it wants to do (every room
        // "explored", the Cairn still closed) gets something to fight, and kills open the Cairn.
        var mob = Plugin.ObjectTable.OfType<Dalamud.Game.ClientState.Objects.Types.IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsTargetable && n.CurrentHp > 0 && !NeverWake(n) && Vector3.Distance(n.Position, from) > 8)
            .OrderBy(n => Vector3.Distance(n.Position, from)).FirstOrDefault();
        if (mob != null && Vector3.Distance(mob.Position, from) < 80) return mob.Position;
        // Nothing at all: the most open way (a random one walked into walls).
        var (dir, room) = Walls.Openest(from, null, 10f);
        return OffTraps(from + dir * Math.Max(2f, Math.Min(8f, room - 1f)));
    }

    // ------------------------------------------------------------------ boss

    private DateTime bossPullAt = DateTime.MinValue;

    private void UpdateBoss(DateTime now)
    {
        // A boss floor never keeps an exploring pause (a coffer walk, a pack seek...): VBM fights the boss.
        ReleaseExploringHalts("boss floor");
        if (GameActions.InCombat)
        {
            if (!bossEngaged) bossEngagedAt = now;
            bossEngaged = true;
            if (ManualBoss)
            {
                if (!manualBossHanded) HandOverBoss(); // pulled before we got to it
                SetStep(Phase.Boss, $"Floor {floor}: your fight");
                return;
            }
            // Stop the walk up to the boss, not a move the tactics just asked for: stopping every
            // frame cut each of those to a few centimetres (the "micro-steps" on floor 90).
            if (Navmesh.Busy && !OwnFightMove(DateTime.UtcNow)) Navmesh.Stop();
            SetStep(Phase.Boss, $"Floor {floor}: boss fight");
            FightBoss(now);
            return;
        }
        EndBossTactics(); // never leave VBM held once the fight is over

        // Out of combat isn't enough: right after a Pomander of Raising we're out of combat too, with
        // the boss very much alive. The boss itself must be dead or gone.
        if (bossEngaged && !bossDefeated && outOfCombatSince != DateTime.MinValue && now - outOfCombatSince > TimeSpan.FromSeconds(3)
            && (ExitMeansDown() || !BossStillAlive()))
        {
            bossDefeated = true;
            Note($"Floor {floor}: boss down.");
            TakeBackBoss();
            if (SetEnd.Banks(floor)) OnSetCleared(floor);
        }

        if (bossDefeated || ExitMeansDown())
        {
            UpdateBossExit(now);
            return;
        }

        // In the seconds before "boss down" is confirmed the pre-pull steps could run again and spend a Raising
        // on an empty arena. Once the boss was fought, out of combat only means "dead" or "we were raised":
        // never buff up again for it.
        if (bossEngaged && (!BossStillAlive() || now - outOfCombatSince < TimeSpan.FromSeconds(3)))
        {
            SetStep(Phase.Boss, $"Floor {floor}: checking the boss is down");
            return;
        }
        if (bossEngaged) bossBuffsDone = true; // raised mid-fight: straight back to it

        // Only before the pull: once the boss was engaged there's nothing left to rest for.
        if (!bossEngaged && HoldForRecovery(now)) return;

        // Before the pull: buffs first (the policy hands them out), then walk up to the boss.
        if (now - floorStart < TimeSpan.FromSeconds(3) || !GameActions.Ready)
        {
            SetStep(Phase.Boss, $"Floor {floor}: getting ready");
            return;
        }
        if (!bossBuffsDone)
        {
            // The window counts from when buffing starts, not from the floor start: a long recovery used it up and
            // the buffs were skipped altogether.
            if (bossBuffSince == DateTime.MinValue) bossBuffSince = now;
            SetStep(Phase.Boss, $"Floor {floor}: buffing up");
            if (now - bossBuffSince > TimeSpan.FromSeconds(11))
                bossBuffsDone = true;
            return;
        }

        // Title run: a Raising in the bag must be on us before the pull. Bounded, in case the status reads under
        // another name: 20s more at most. The bag's count going down is proof enough that it went on.
        if (Config.PomanderRaisingOnBoss && Run?.Kind == RunKind.Title && Snap.Count(Pomander.Raising) > 0 && !GameActions.HasStatusNamed("Raising")
            && BossStillAlive()
            && !pomanderTookEffect.Contains(Pomander.Raising) && !raisingArmed
            && now - bossBuffSince < TimeSpan.FromSeconds(31))
        {
            if (!usedThisFloor.Contains(Pomander.Raising) && UsePomanderTracked(Pomander.Raising, now))
                Note($"Floor {floor}: {Palace.Name(Pomander.Raising)} before the pull.");
            SetStep(Phase.Boss, $"Floor {floor}: waiting for Raising");
            return;
        }

        if (!ManualBoss && BossStillAlive() && UseStones(now))
        {
            SetStep(Phase.Boss, $"Floor {floor}: calling for help before the pull");
            return;
        }

        var boss = NearestEnemy();
        if (boss == null)
        {
            // Reloaded after the kill and before the exit showed up, nothing tells us the boss is gone: an arena
            // with nobody in it is done.
            if (noBossSince == DateTime.MinValue) noBossSince = now;
            if (now - noBossSince > SetEnd.EmptyArena(floor))
            {
                bossDefeated = true;
                Note($"Floor {floor}: nobody in the arena, the boss must be down already.");
                if (SetEnd.Banks(floor)) OnSetCleared(floor);
                return;
            }
            SetStep(Phase.Boss, $"Floor {floor}: waiting for the boss");
            return;
        }
        noBossSince = DateTime.MinValue;

        if (ManualBoss)
        {
            bossActorId = boss.GameObjectId;
            bossBaseId = boss.BaseId;
            if (!manualBossHanded) HandOverBoss(boss.En());
            SetStep(Phase.Boss, $"Floor {floor}: your turn, {boss.En()} is waiting");
            return;
        }

        SetStep(Phase.Boss, $"Floor {floor}: pulling {boss.En()}");
        Plugin.TargetManager.Target = boss;
        bossActorId = boss.GameObjectId;
        bossBaseId = boss.BaseId;
        var dist = GameActions.DistanceTo(boss.Position);
        // A path from before the pull (a step that ran on arrival) or one that stopped getting closer: a new one to the boss.
        if (dist > 15 && Navmesh.Busy && (bossPullAt < floorStart || (now - bossPullAt > TimeSpan.FromSeconds(8) && dist > bossPullDist - 2f)))
        {
            Navmesh.Stop();
            bossPullAt = DateTime.MinValue;
        }
        if (dist > 15 && !Navmesh.Busy && now - bossPullAt > TimeSpan.FromSeconds(3))
        {
            bossPullAt = now;
            bossPullDist = dist;
            Navmesh.MoveTo(boss.Position);
        }
        else if (dist <= 15 && Navmesh.Busy)
        {
            Navmesh.Stop();
        }
    }

    private ulong bossActorId;
    private uint bossBaseId;
    private float bossPullDist = float.MaxValue;
    private DateTime noBossSince = DateTime.MinValue;

    // ------------------------------------------------------------ manual bosses

    private bool manualBossHanded;

    /// <summary>The player asked to fight this floor's boss themselves (Settings, "Bosses the bot fights").</summary>
    private bool ManualBoss => Config.ManualBossFloors.Contains(floor);

    /// <summary>Buffs are up: stop VBM, tell the player loudly that the boss is theirs.</summary>
    private void HandOverBoss(string? name = null)
    {
        manualBossHanded = true;
        if (Navmesh.Busy) Navmesh.Stop();
        EndBossTactics();
        Halt("manual boss", true);
        var who = string.IsNullOrEmpty(name) ? "The boss" : name;
        var text = $"Floor {floor}: {who} is here. Your turn: {Dungeon.Current.PluginName} takes over again once it's down.";
        Note(text);
        Plugin.ChatGui.Print(text, Dungeon.Current.PluginName);
        Plugin.ToastGui.ShowQuest($"{Dungeon.Current.PluginName}: {who} is yours");
        FFXIVClientStructs.FFXIV.Client.UI.UIGlobals.PlayChatSoundEffect(6);
    }

    private void TakeBackBoss()
    {
        if (!manualBossHanded) return;
        Halt("manual boss", false);
        Note($"Floor {floor}: thanks, taking it from here.");
    }

    /// <summary>The boss we pulled (or any enemy of its kind) is still standing.</summary>
    private bool BossStillAlive()
    {
        if (Plugin.ObjectTable.SearchById(bossActorId) is IBattleNpc { IsDead: false, CurrentHp: > 0 })
            return true;
        if (bossBaseId != 0 && Plugin.ObjectTable.OfType<IBattleNpc>()
                .Any(n => n.BaseId == bossBaseId && !n.IsDead && n.CurrentHp > 0))
            return true;
        // Never pulled through us (fight started some other way): any live enemy in the arena counts.
        return bossActorId == 0 && NearestEnemy() != null;
    }

    /// <summary>
    /// The arena's exit has appeared. Within 100 y: right after the transfer the object list can still hold the
    /// last floor's (Eureka Orthos's Pylon of Return is on every floor), 652 y away, and the bot set off for it.
    /// </summary>
    private static bool BossExitVisible()
        => GameActions.Nearest(Dungeon.Current.BossExitObject) is { } exit && GameActions.DistanceTo(exit.Position) < 100f;

    /// <summary>The exit there and the boss done with. Seen from the start on 99, it once had us walk off without the preparation.</summary>
    private bool ExitMeansDown() => BossExitVisible() && SetEnd.ExitMeansDown(floor, bossEngaged, BossStillAlive());

    private void UpdateBossExit(DateTime now)
    {
        if (exitSince == DateTime.MinValue) exitSince = now;
        AcceptYesno();

        // The set is banked once the boss is down: leave right away when we're not continuing. Not on 99: the floor
        // after it still has to be walked, and leaving would throw the set away.
        var banked = SetEnd.Banks(floor);
        if (bossDefeated && banked && ShouldLeaveAfterSet())
        {
            SetStep(Phase.Exiting, $"Floor {floor}: set banked, leaving");
            if (now - exitSince > TimeSpan.FromSeconds(4) && GameActions.CanLeaveDuty() && ActionReady(8))
                GameActions.LeaveDuty();
            return;
        }

        // After any boss, just leave the duty instead of walking to the exit: leaving puts us in the lobby, and the
        // Entry Point has us on the next floor about 17s later.
        if (bossDefeated && banked && GameActions.CanLeaveDuty())
        {
            if (Navmesh.Busy) Navmesh.Stop();
            SetStep(Phase.Exiting, $"Floor {floor}: set banked, leaving");
            if (now - exitSince > TimeSpan.FromSeconds(4) && !GameActions.InCombat && ActionReady(10))
            {
                Note($"Floor {floor}: set banked, leaving the duty and on through the Entry Point.");
                if (!setCleared) OnSetCleared(floor);
                GameActions.LeaveDuty();
            }
            return;
        }

        var exit = GameActions.Nearest(Dungeon.Current.PassageObject, targetableOnly: false) ?? GameActions.Nearest(Dungeon.Current.BossExitObject);
        // From 99 there's only the way on, and staying loses the set to the clock: whatever stands there to be used.
        if (exit == null && !banked && bossDefeated && now - exitSince > TimeSpan.FromSeconds(20)) exit = AnyWayOn();
        if (exit == null)
        {
            SetStep(Phase.Exiting, $"Floor {floor}: waiting for the exit to appear");
            if (banked && now - exitSince > TimeSpan.FromSeconds(60) && GameActions.CanLeaveDuty() && ActionReady(10))
            {
                Note($"Floor {floor}: no exit after a minute; leaving the duty (the set is banked).");
                if (!setCleared) OnSetCleared(floor);
                GameActions.LeaveDuty();
            }
            return;
        }

        var d = GameActions.FlatDistance(exit.Position, GameActions.Player!.Position);
        SetStep(Phase.Exiting, $"Floor {floor}: to the exit ({d:F0} y)");
        if (d > 2.0f)
        {
            if (!Navmesh.Busy && ActionReady(2))
                Navmesh.MoveTo(exit.Position);
            return;
        }

        if (Navmesh.Busy) Navmesh.Stop();
        if ((exit.BaseId == Dungeon.Current.BossExitObject || !banked) && exit.IsTargetable && GameActions.Ready && !GameActions.Occupied && ActionReady(3))
            GameActions.Interact(exit);
    }

    private static IBattleNpc? NearestEnemy()
    {
        var player = GameActions.Player;
        if (player == null) return null;
        return Plugin.ObjectTable
            .OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && n.IsTargetable && !n.IsDead && n.CurrentHp > 0)
            .OrderBy(n => Vector3.DistanceSquared(n.Position, player.Position))
            .FirstOrDefault();
    }

    // ------------------------------------------------------------------ pomanders

    private DateTime lateBagLogged = DateTime.MinValue;

    private void UsePomanders(DateTime now)
    {
        if (Plan == null || Run == null) return;
        if (now - lastPomander < TimeSpan.FromSeconds(2.5)) return;
        if (!GameActions.Ready || GameActions.Occupied) return;
        if (now - floorStart < TimeSpan.FromSeconds(2)) return;
        if (now < stoneClearsUntil) return;
        // Using one stops us for a second or more: not on the way to cover.
        if (dodgeHeld && hideGoal != null && Navmesh.Busy) return;

        var player = GameActions.Player!;
        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId)
            .ToList();
        var aggro = onUs.Count;
        var freshAggro = onUs.Count(n => !witchedIds.Contains(n.GameObjectId));

        var ctx = new PomanderContext
        {
            Palace = Snap,
            Config = Config,
            Kind = Run.Kind,
            Plan = Plan,
            InCombat = GameActions.InCombat,
            HpRatio = GameActions.HpRatio,
            Aggro = aggro,
            DangerNear = dangerNear,
            DeadlyThree = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => Dungeon.Current.DeadlyInThrees.Contains(n.NameId) && !n.IsDead && n.TargetObjectId == player.GameObjectId) >= 3,
            FloorStartDone = floorStartDone,
            BossBuffsDone = bossBuffsDone || bossDefeated || (Snap.IsBossFloor && !bossEngaged && (ExitMeansDown() || NearestEnemy() == null)), // no boss in sight (reload after the kill): nothing to buff for
            DangerBuffsDone = dangerBuffsDone,
            BossEngaged = bossEngaged,
            RaisingArmed = raisingArmed,
            TankPacks = TankPacks,
            Dps = ClearsAsItGoes,
            FreshAggro = freshAggro,
            Witched = onUs.Count(n => n.StatusList.Any(st => Ids.Disabling.Contains(st.StatusId))),
            AllWitched = witchedFight,
            SinceWitching = pomanderLastUsed.TryGetValue(Pomander.Witching, out var wAt) ? now - wAt : TimeSpan.MaxValue,
            SincePetrification = pomanderLastUsed.TryGetValue(Pomander.Petrification, out var pAt) ? now - pAt : TimeSpan.MaxValue,
            SinceStorms = pomanderLastUsed.TryGetValue(Pomander.Storms, out var sAt) ? now - sAt : TimeSpan.MaxValue,
            UsedThisFloor = usedThisFloor,
            Altered = usedLastFloor.Contains(Pomander.Alteration),
            SetLate = behindSchedule || (floor >= Dungeon.Current.DeepFloor && SetTime > TimeSpan.FromMinutes(((floor - 1) % 10 + 1) * 4.2)),
            // 25 minutes left in the set (Rage for the kills), on any floor, with two or more floors still before the boss.
            HourEnding = SetTime >= LastStretch,
            RageForTime = behindSchedule || (SetTime >= LastStretch && 9 - (floor - 1) % 10 >= 2),
            // Sensed on entering, not as the answer to our own Intuition, and not dug up yet.
            HoardSensed = hoardSensedAt >= floorStart - TimeSpan.FromSeconds(10)
                          && !usedThisFloor.Contains(Pomander.Intuition) && hoardDugAt < floorStart,
            HoardAhead = HoardAhead,
            GuardsAhead = GuardsAhead(player),
            MonstersNear = Plugin.ObjectTable.OfType<IBattleNpc>().Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.IsTargetable && !IsMandragora(n)
                                                                              && GameActions.FlatDistance(n.Position, player.Position) < 40f),
            Transfigured = GameActions.Transformed,
            ItemPenalty = GameActions.HasStatus(Ids.ItemPenalty) || GameActions.ItemsBlocked,
            KnockbackPenalty = GameActions.HasStatus(Ids.KnockbackPenalty),
            Pox = GameActions.HasPox,
            Amnesia = GameActions.HasStatus(Ids.Amnesia),
            Pacified = GameActions.HasStatus(Ids.Pacification) || GameActions.HasStatus(Ids.Silence),
            BadEnchantment = GameActions.HasAnyStatus(Ids.BadEnchantments),
            Gloom = GameActions.HasStatusNamed("Gloom"),
            AutoHealPenalty = GameActions.HasStatus(Ids.AutoHealPenalty),
            SteelLeft = GameActions.BuffLeft(Ids.Steel, "Steel"),
            StrengthLeft = GameActions.BuffLeft(Ids.Strength, "Strength"),
            SetLeft = (float)(TimeSpan.FromHours(1) - SetTime).TotalSeconds,
        };

        var choice = DecidePomander(ctx);
        if (choice is { Pomander: Pomander.Steel } && onUs.Count == 1 && onUs[0] is { MaxHp: > 0 } last
            && FightEnd.KeepsSteel(onUs.Count, (float)last.CurrentHp / last.MaxHp, SecondsInFight(last, now), GameActions.HpRatio, Snap.IsBossFloor)) return;
        if (behindSchedule && ctx.InCombat && aggro >= 2 && !Snap.PassageActive && now - lateBagLogged > TimeSpan.FromSeconds(10))
        {
            lateBagLogged = now;
            var bag = string.Join(", ", Palace.All().Where(p => Snap.Count(p) > 0).Select(p => $"{p} {Snap.Count(p)}"));
            Plugin.Log.Debug($"Floor {floor}: late with {aggro} on us, HP {ctx.HpRatio:P0}: {choice?.Pomander.ToString() ?? "nothing"} wanted "
                             + $"(free {GameActions.FreeToUseItem()}, items blocked {ctx.ItemPenalty}, used here: {string.Join(", ", usedThisFloor)}; bag: {bag})");
        }
        if (choice == null)
        {
            // Nothing left to do for this stage: close it so the next one can start.
            if (!ctx.InCombat)
            {
                if (Snap.IsBossFloor) bossBuffsDone = true;
                else floorStartDone = true;
                if (dangerNear) dangerBuffsDone = true;
            }
            return;
        }

        var (pom, why) = choice.Value;
        if (UsePomanderTracked(pom, now))
            Note($"Floor {floor}: {Palace.Name(pom)} ({why}).");
            Explain($"{Palace.Name(pom)}: {why}.", pom.ToString());
    }

    // ------------------------------------------------------------------ death and leaving

    /// <summary>The monster that must not notice us, when it had us as we fell: its plain hits show no cast to blame.</summary>
    private string? beastOnUs;

    private void UpdateDead(DateTime now)
    {
        var justFell = deadSince == DateTime.MinValue && GameActions.IsDead;
        if (deadSince == DateTime.MinValue)
        {
            deadSince = now;
            // It goes back to its rounds before the result screen shows.
            beastOnUs = GameActions.Player is { } fallen
                ? Plugin.ObjectTable.OfType<IBattleNpc>().FirstOrDefault(n => GameActions.IsEnemy(n) && !n.IsDead && InFight(n) && NeverWake(n)
                    && GameActions.FlatDistance(n.Position, fallen.Position) < n.HitboxRadius + 10f)?.En()
                : null;
            // The set's clock running out isn't a death: nothing to learn about the cast going on.
            if (GameActions.IsDead) LearnDeadlyCast(now);
        }
        SetStep(Phase.Dead, $"Floor {floor}: knocked out");
        if (justFell) Plugin.Log.KeepDeath();

        // Raising brings us back within a few seconds; only call it a death when the game does.
        var confirmed = Addons.IsReady(Addons.DeepDungeonResult) || now - deadSince > TimeSpan.FromSeconds(20);
        if (confirmed && !deathRecorded)
            RecordDeath();

        if (Addons.TryGetReady(Addons.DeepDungeonResult, out var result) && ActionReady(2))
            Addons.Callback(result, true, -1);
        AcceptYesno();

        if (deathRecorded && now - deadSince > TimeSpan.FromSeconds(40) && GameActions.CanLeaveDuty() && ActionReady(10))
            GameActions.LeaveDuty();
    }

    private void RecordDeath()
    {
        deathRecorded = true;
        notOurs = false;
        SessionDeaths++;
        // The result screen without being knocked out: the set's timer ran out.
        var timedOut = !GameActions.IsDead && Addons.IsReady(Addons.DeepDungeonResult);
        var blow = timedOut ? null : Learning.DeathBlame.Blow(endedCasts, deadSince, StruckBy(deadSince));
        if (blow is { } b) Plugin.Log.Info("Floor {Floor}: killed by {Action} from {Caster}, at {Hp:P0} HP when it landed", floor, b.Action, b.Caster, b.HpBefore);
        var killer = timedOut ? "the clock" : StruckByWhom(deadSince) ?? blow?.Caster ?? beastOnUs ?? engaged.OrderBy(e => e.Value.MinHp).Select(e => e.Value.Name).FirstOrDefault();
        FinishFloor(died: true, killedBy: timedOut ? null : killer, timedOut: timedOut);

        if (Run?.Kind == RunKind.Title)
        {
            var t = Config.TitleRun;
            Say($"The title run ended on floor {floor}{(killer != null ? $" ({killer})" : string.Empty)}. Learning from it.", error: true);
            if (SetEnd.EarnedByEnding(floor, Config.GoalFloor, Dungeon.Current.LastFloor))
            {
                titleEarned = true;
                Say($"It got past floor {Config.GoalFloor}: that's what the {CampaignTitle} title asks for.");
            }
            t.Active = false;
            t.NextFloor = 1;
            t.JobId = 0;
            plugin.ConfigService.Save();
            OnTitleLost();
        }
        else
        {
            Note($"Practice: knocked out on floor {floor}{(killer != null ? $" by {killer}" : string.Empty)}. Noted.");
        }
    }

    /// <summary>Back in Quarrymill (or anywhere outside): close the books on what happened inside.</summary>
    private void OnLeftPalace()
    {
        if (record != null)
        {
            // Left a boss floor whose boss we beat: the set is banked even without a floor change.
            if (SetEnd.Banks(floor) && (bossDefeated || (lastExitUsed || atLastExit) && !deathRecorded) && !setCleared)
                OnSetCleared(floor);
            // Left with the boss still up: not a floor done, and kept without a KO it would read as a kill.
            if (Dungeon.Current.IsBossFloor(floor) && !bossDefeated && !setCleared && !deathRecorded) record = null;
            FinishFloor(died: deathRecorded);
        }

        nothingKept = floor > 0 && !setCleared && !deathRecorded;
        lastExitUsed = atLastExit = lastFloorTold = false;
        noExitSince = DateTime.MinValue;
        floor = 0;
        setStart = DateTime.MinValue;
        setCleared = false;
        deadSince = DateTime.MinValue;
        deathRecorded = false;
        exitSince = DateTime.MinValue;
        Run = null;
        Plan = null;
        Navmesh.Stop();
        Halt(LastFloorHalt, false);
        ResetOutsideState();
    }

    /// <summary>In a duty that isn't a Palace floor (the exit hall): find the way out.</summary>
    private void UpdateDutyExit(DateTime now)
    {
        if (exitSince == DateTime.MinValue) exitSince = now;
        AcceptYesno();
        if (Addons.TryGetReady(Addons.DeepDungeonResult, out var result) && ActionReady(2))
            Addons.Callback(result, true, -1);

        var exit = GameActions.Nearest(Dungeon.Current.LobbyExitObject) ?? GameActions.Nearest(Dungeon.Current.BossExitObject);
        if (exit != null)
        {
            var d = GameActions.DistanceTo(exit.Position);
            SetStep(Phase.Exiting, $"Leaving {Dungeon.Current.Inside} ({d:F0} y)");
            if (d > 3)
            {
                if (!Navmesh.Busy && ActionReady(2)) Navmesh.MoveTo(exit.Position);
            }
            else if (GameActions.Ready && !GameActions.Occupied && ActionReady(3))
            {
                Navmesh.Stop();
                GameActions.Interact(exit);
            }
        }
        else
        {
            // Also seen for a moment while a floor loads, before the Palace state is readable.
            SetStep(Phase.Travelling, "Loading");
        }

        // After any boss, leave the duty instead of walking to the exit (on 100 it's far away). The set is banked
        // once the boss is down, so leaving loses nothing: a few seconds for the result window and any question,
        // then out.
        if (now - exitSince > TimeSpan.FromSeconds(SetEnd.LeaveAfter(nothingKept)) && GameActions.Ready && GameActions.CanLeaveDuty()
            && !GameActions.InCombat && ActionReady(10))
        {
            Note("Taking the quick way out.");
            GameActions.LeaveDuty();
        }
    }

    private void AcceptYesno()
    {
        if (Addons.TryGetReady(Addons.SelectYesno, out var yesno) && ActionReady(1))
        {
            Note($"Yes to \"{Addons.YesnoText(yesno)}\"");
            Addons.ClickYes(yesno);
        }
    }
}
