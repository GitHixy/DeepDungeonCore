using AutoPalace.Dungeons;
using System.Collections.Generic;
using System;

namespace AutoPalace.Models;

/// <summary>
/// What the campaign is ultimately after: which of the profile's goals (IDungeonProfile.Goals), shortest first. Saved
/// as its number, so the names only matter to the Palace (Lonely Explorer at 100, The Necromancer at 200).
/// </summary>
public enum CampaignGoal
{
    Floor100,
    Floor200,
}

/// <summary>What to do once the title run is lost (knocked out, or out of time).</summary>
public enum AfterDeathAction
{
    /// <summary>Start a new attempt from floor 1 with the same job.</summary>
    RetrySameJob,
    /// <summary>Change to another job's gear set, then start a new attempt from floor 1.</summary>
    RetryOtherJob,
    /// <summary>Stop outside the Palace and wait.</summary>
    StayOutside,
    /// <summary>Close the game.</summary>
    CloseGame,
    /// <summary>Close the game and shut the PC down.</summary>
    ShutDownPc,
    /// <summary>Follow the run plan: so many runs per job, then the plan's last step.</summary>
    FollowPlan,
    /// <summary>Stop and go home: the private house, or else the apartment.</summary>
    GoHome,
    /// <summary>Stop and go to the inn picked.</summary>
    GoToInn,
    /// <summary>Stop and go to the Free Company's house.</summary>
    GoToFcHouse,
}

/// <summary>One line of the run plan: a job and how many title runs it plays.</summary>
public sealed class PlanStep
{
    public uint JobId { get; set; }
    public int Runs { get; set; } = 1;
}

/// <summary>Progress of the real (title) run, kept between sessions.</summary>
public sealed class TitleRunState
{
    /// <summary>True once a run has been started in the title slot and not lost since.</summary>
    public bool Active { get; set; }

    /// <summary>The player's own run, taken over from outside: the slot and floor are their word until we've been in.</summary>
    public bool Unproven { get; set; }

    /// <summary>First floor of the next set to play (1, 11, 21 ... 191). 201 means finished.</summary>
    public int NextFloor { get; set; } = 1;

    /// <summary>The job the save is locked to (ClassJob row id), 0 = none yet.</summary>
    public uint JobId { get; set; }

    public DateTime StartedAt { get; set; }
    /// <summary>How long this attempt has taken inside.</summary>
    public Engine.RunClock Clock { get; set; } = new();
    public int Attempts { get; set; }
    public int BestFloor { get; set; }
    /// <summary>This attempt's Sustaining Potions: picked up and drunk inside the Palace.</summary>
    public int PotionsFound { get; set; }
    public int PotionsUsed { get; set; }
    /// <summary>Pieces of the Accursed Hoard taken out of their coffers this attempt.</summary>
    public int HoardFound { get; set; }
    /// <summary>The set (1 = floors 1-10) a Raising is armed in, 0 = none: kept across plugin reloads.</summary>
    public int RaisingSet { get; set; }
}

/// <summary>How the news of an update shows up.</summary>
public enum UpdateNotice
{
    Card,
    Window,
    Nothing,
}

public sealed class Configuration
{
    public int Version { get; set; } = 1;
    public string LastSeenVersion { get; set; } = string.Empty;
    public UpdateNotice AfterUpdate { get; set; } = UpdateNotice.Card;

    // ---------------------------------------------------------------- campaign
    public CampaignGoal Goal { get; set; } = CampaignGoal.Floor200;

    /// <summary>Save slot (0 or 1) used for the title run.</summary>
    public int TitleSlot { get; set; }

    /// <summary>The other save slot: holds <see cref="ParkedRun"/>, if there is one.</summary>
    public int FarmSlot { get; set; } = 1;

    /// <summary>Practice sets played so far (only a run picked up inside the other slot is one now).</summary>
    public int PracticeSetsPlayed { get; set; }

    public TitleRunState TitleRun { get; set; } = new();

    /// <summary>Another job's title run, saved in the other slot while <see cref="TitleRun"/> is played.</summary>
    public TitleRunState ParkedRun { get; set; } = new();

    /// <summary>The user has agreed, once, that both save slots belong to AutoPalace and get reset.</summary>
    public bool SlotsConfirmed { get; set; }

    /// <summary>Whether the shortcut floor (51 in the Palace) can be picked as a start floor. Null until the entry NPC's menu tells us.</summary>
    public bool? Floor51Unlocked { get; set; }

    /// <summary>Last aetherpool levels read in the Palace (they're per character, not per save).</summary>
    public int AetherpoolArm { get; set; }
    public int AetherpoolArmor { get; set; }

    // ---------------------------------------------------------------- safety
    /// <summary>Stop after the set in progress instead of starting another.</summary>
    public bool StopAfterSet { get; set; }

    /// <summary>What happens after a lost title run.</summary>
    public AfterDeathAction AfterDeath { get; set; } = AfterDeathAction.RetrySameJob;

    /// <summary>The job for <see cref="AfterDeathAction.RetryOtherJob"/> (ClassJob id).</summary>
    public uint AfterDeathJobId { get; set; }

    /// <summary>The inn for <see cref="AfterDeathAction.GoToInn"/>, by its place in the list.</summary>
    public int TripInn { get; set; }

    /// <summary>
    /// The run plan (say 5 runs with 3 different jobs, then close the client or shut down the PC): played in order,
    /// each lost title run counts one for the current line.
    /// </summary>
    public List<PlanStep> RunPlan { get; set; } = [];

    /// <summary>What happens once every run of the plan is played: wait outside, close the game or shut down the PC.</summary>
    public AfterDeathAction PlanEnd { get; set; } = AfterDeathAction.StayOutside;

    /// <summary>The plan line in progress and the runs it has played (lost) so far.</summary>
    public int PlanStepIndex { get; set; }
    public int PlanRunsDone { get; set; }

    /// <summary>Warn when fewer Sustaining Potions than this are in the bags.</summary>
    public int MinSustainingPotions { get; set; } = Dungeon.Current.PotionDefaults.WarnBelow;

    /// <summary>Refuse to start a title set with fewer Sustaining Potions than this.</summary>
    public int RequiredSustainingPotions { get; set; } = Dungeon.Current.PotionDefaults.Required;

    /// <summary>Trade Gelmorran Potsherds for Sustaining Potions in Quarrymill when they run low.</summary>
    public bool AutoBuyPotions { get; set; } = true;

    /// <summary>Buy up to this many potions (as far as the potsherds go).</summary>
    public int PotionTarget { get; set; } = Dungeon.Current.PotionDefaults.BuyUpTo;

    /// <summary>Seconds without moving (out of combat) before the watchdog steps in.</summary>
    public int StuckSeconds { get; set; } = 20;

    /// <summary>After a Pomander of Intuition shows the Accursed Hoard, go dig it up before the Cairn.</summary>
    public bool DigHoard { get; set; } = true;

    /// <summary>Have the Accursed Hoard's sacks appraised between runs, next to the entry NPC.</summary>
    public bool OpenSacks { get; set; } = true;

    /// <summary>Between runs, have Knightshopper buy a saved tomestone list when a tomestone reaches its line.</summary>
    public bool SpendTomestones { get; set; }

    /// <summary>The Knightshopper tomestone list to buy; empty for the one selected in Knightshopper.</summary>
    public string TomestoneListId { get; set; } = string.Empty;

    /// <summary>Shop when this many are held (0: this tomestone is never a reason to shop). The cap is 2,000.</summary>
    public int PoeticsSpendAt { get; set; } = 1500;
    public int MathematicsSpendAt { get; set; } = 1500;
    public int MnemonicsSpendAt { get; set; } = 1500;

    /// <summary>The setup guide was walked through once: Start no longer opens it while nothing is wrong.</summary>
    public bool SetupDone { get; set; }

    /// <summary>Set when the plugin unloads mid-run (an update): the new copy starts itself again.</summary>
    public bool ResumeAfterReload { get; set; }

    /// <summary>Enemy casts that were landing as we died, by action id (learned): the tank's invulnerability goes up before them.</summary>
    public Dictionary<uint, string> DeadlyCasts { get; set; } = new();

    // ---------------------------------------------------------------- pomanders
    public bool AutoPomanders { get; set; } = true;
    public bool PomanderRaisingOnBoss { get; set; } = true;
    public bool PomanderBuffsOnBoss { get; set; } = true;
    public bool PomanderSerenity { get; set; } = true;
    public bool PomanderPurity { get; set; } = true;
    public bool PomanderEmergency { get; set; } = true;

    // ---------------------------------------------------------------- food
    /// <summary>Keeps Well Fed up inside the Palace (+10% Vitality from HQ food).</summary>
    public bool AutoFood { get; set; } = true;
    /// <summary>The food to eat; 0 = the best Vitality meal in the bag.</summary>
    public uint FoodItemId { get; set; }

    // ---------------------------------------------------------------- community
    /// <summary>Anonymous floor reports to the plugin site (no character name or world). On unless turned off.</summary>
    public bool ShareAnonymousStats { get; set; } = true;
    /// <summary>A recording of each floor's fights with the reports. On unless turned off, and only with the reports on.</summary>
    public bool ShareFights { get; set; } = true;
    /// <summary>Random, made on first run: tells installations apart on the site without saying whose they are.</summary>
    public string InstallId { get; set; } = string.Empty;
    /// <summary>When the last bug report left (UTC): answers are only asked for after one.</summary>
    public DateTime? LastBugReport { get; set; }
    /// <summary>The newest answer already read.</summary>
    public DateTimeOffset BugAnswersSeen { get; set; }

    // ---------------------------------------------------------------- bosses
    /// <summary>Boss floors (10, 20 ... 200) the player fights by hand: the bot buffs up, then hands over. Empty: the bot fights them all.</summary>
    public HashSet<int> ManualBossFloors { get; set; } = new();

    // ---------------------------------------------------------------- integration
    /// <summary>Name of the BossMod autorotation preset AutoPalace creates and activates.</summary>
    public string VbmPreset { get; set; } = Dungeon.Current.PluginName;

    /// <summary>Draw VBM's own Deep Dungeon minimap while running.</summary>
    public bool VbmMinimap { get; set; } = true;

    /// <summary>Close the game's Deep Dungeon character info window (DeepDungeonStatus) when a floor starts.</summary>
    public bool HideNativeStatus { get; set; }

    /// <summary>Turn the VBM AI back off when AutoPalace stops.</summary>
    public bool RestoreVbmOnStop { get; set; } = true;

    // ---------------------------------------------------------------- feedback
    public bool EchoToChat { get; set; } = true;
    public bool ShowOverlay { get; set; } = true;
    public bool OverlayLocked { get; set; }

    /// <summary>The overlay's sections folded away by a click on their title.</summary>
    public System.Collections.Generic.HashSet<string> FoldedSections { get; set; } = [];

    /// <summary>The height the overlay was dragged to, in pixels; 0 follows what it shows.</summary>
    public float OverlayHeight { get; set; }

    /// <summary>The overlay's line on why we do what we do.</summary>
    public bool ExplainInOverlay { get; set; } = true;
    /// <summary>The virtual key that starts and ends the cinematic camera; 0 for none.</summary>
    public int CinemaKey { get; set; }
    public bool HideWindowWhileRunning { get; set; } = true;

    public void Sanitize()
    {
        TitleRun ??= new TitleRunState();
        ParkedRun ??= new TitleRunState();
        TitleSlot = Math.Clamp(TitleSlot, 0, 1);
        FarmSlot = Math.Clamp(FarmSlot, 0, 1);
        if (FarmSlot == TitleSlot)
            FarmSlot = 1 - TitleSlot;

        MinSustainingPotions = Math.Clamp(MinSustainingPotions, 0, 999);
        RequiredSustainingPotions = Math.Clamp(RequiredSustainingPotions, 0, MinSustainingPotions);
        PotionTarget = Math.Clamp(PotionTarget, MinSustainingPotions, 999);
        StuckSeconds = Math.Clamp(StuckSeconds, 8, 120);
        TitleRun.NextFloor = Math.Clamp(TitleRun.NextFloor, 1, Dungeon.Current.LastFloor + 1);
        ParkedRun.NextFloor = Math.Clamp(ParkedRun.NextFloor, 1, Dungeon.Current.LastFloor + 1);
        if (string.IsNullOrWhiteSpace(VbmPreset))
            VbmPreset = Dungeon.Current.PluginName;
    }

    /// <summary>Last floor of the campaign.</summary>
    public int GoalFloor => GoalOf(Goal).Floor;

    /// <summary>The profile's goal a setting stands for; past the last one, the last one.</summary>
    public static (int Floor, string Title) GoalOf(CampaignGoal goal)
    {
        var goals = Dungeon.Current.Goals;
        return goals[Math.Clamp((int)goal, 0, goals.Length - 1)];
    }
}
