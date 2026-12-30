using System.Collections.Generic;
using System.Numerics;

namespace AutoPalace.Dungeons;

/// <summary>
/// What sets one deep dungeon apart from another: where it's entered, its objects and potion, its floors and
/// bosses. Everything else works the same in all of them. Each plugin ships one profile.
/// </summary>
public interface IDungeonProfile
{
    /// <summary>The plugin's name: chat prefix, windows, the custom repo's InternalName.</summary>
    string PluginName { get; }

    /// <summary>The short chat command ("/apal"); the long one is the plugin's name ("/autopalace").</summary>
    string ShortCommand { get; }

    /// <summary>One line under the plugin's name.</summary>
    string Tagline { get; }

    /// <summary>The plugin's folder under the site's api/ (reports, knowledge, atlas, leaderboard).</summary>
    string SiteApi { get; }

    /// <summary>The plugin's GitHub repository.</summary>
    string RepoUrl { get; }

    /// <summary>The dungeon's name, as the game writes it.</summary>
    string Name { get; }

    /// <summary>The dungeon in a sentence: "outside the Palace", "back to the Palace".</summary>
    string Inside { get; }

    /// <summary>Row of the DeepDungeon sheet.</summary>
    uint DeepDungeonId { get; }

    /// <summary>The deepest floor.</summary>
    int LastFloor { get; }

    /// <summary>The second floor the entry NPC can start from once unlocked (the first is always 1).</summary>
    int ShortcutFloor { get; }

    /// <summary>The shortcut floor as the start-floor menu writes it ("fifty-one").</summary>
    string ShortcutWords { get; }

    /// <summary>The solo titles the campaign can aim for, shortest first: last floor and title.</summary>
    (int Floor, string Title)[] Goals { get; }

    /// <summary>The dungeon's key in the OfDungeonsDeep data ("PalaceOfTheDead").</summary>
    string DataKey { get; }

    /// <summary>The first floor of the deep half, where monsters hit hard enough to play it with more care (101 in the Palace).</summary>
    int DeepFloor { get; }

    /// <summary>The last floor where the monsters asleep next to a gold coffer are pulled away with the way out open.</summary>
    int GuardedGoldUpTo => 0;

    /// <summary>From this floor two monsters at once are too much for anyone but a tank: pairs are pulled apart too.</summary>
    int PairsApartFrom => DeepFloor;

    /// <summary>From this floor nearly every area a monster marks on the ground kills in one hit (31 in Eureka Orthos).</summary>
    int AreasKillFrom => int.MaxValue;

    /// <summary>
    /// The boss cast after which its adds, those still alive, hit and stun again and again with no cast of their own. The
    /// big defensives are kept for that. 0 when the floor's boss has none.
    /// </summary>
    uint AddsEnrageAfter(int floor) => 0;

    /// <summary>The boss's last phase, when it has one a tank's invulnerability and burst should be kept for.</summary>
    Engine.LastPhase? LastPhaseOf(int floor) => null;

    /// <summary>Monsters (BNpcName) a tank fights with nothing else around: never pulled as an extra, nothing pulled in while one is on us.</summary>
    uint[] FoughtAlone => [];

    /// <summary>Monsters (BNpcName) three of which on us kill from full HP: worth a pomander at once, for a tank too.</summary>
    uint[] DeadlyInThrees => [];

    /// <summary>Monsters (BNpcName) that are invisible, and can't be targeted, until we're close. They notice us from every side.</summary>
    uint[] HiddenUntilNear => [];

    /// <summary>A monster (BNpcName) and the cast of its after which it throws us several times: Arm's Length waits for it.</summary>
    (uint Monster, uint Cast) KnockbackStreak => default;

    /// <summary>The level the dungeon syncs to at most.</summary>
    int LevelCap { get; }

    /// <summary>The level worth having on a floor before going on: a few levels above the monsters, up to the cap.</summary>
    int WantedLevel(int floor);

    /// <summary>
    /// Floors played as an arena: the bosses' (every tenth, or 99), and the last floor, which is only the way out.
    /// </summary>
    bool IsBossFloor(int floor);

    /// <summary>Which set of ten floors a floor is in, from 0.</summary>
    int Bracket(int floor);

    // ------------------------------------------------------------ outside
    /// <summary>Where the entry NPC stands, as players call it ("Quarrymill").</summary>
    string EntryPlace { get; }

    /// <summary>The zone the entry NPC stands in, and its aetheryte.</summary>
    ushort EntryTerritory { get; }
    uint EntryAetheryte { get; }

    /// <summary>The NPC that takes us in, how a sentence names it ("the captain"), and where it stands.</summary>
    uint EntryNpc { get; }
    string EntryNpcName { get; }
    Vector3 EntryNpcPosition { get; }

    /// <summary>
    /// An NPC by the aetheryte that takes us to the entry NPC's area (Eureka Orthos: Burnel to the Eight Sentinels,
    /// behind the Crystal Gate), its name and where it stands. 0: none, the entry NPC is walked to.
    /// </summary>
    uint EntryWarpNpc => 0;
    string EntryWarpNpcName => "";
    Vector3 EntryWarpNpcPosition => default;

    /// <summary>
    /// Who opens the Accursed Hoard's sacks, how a sentence names them, where they stand (next to the entry NPC), and
    /// how the sacks' English names end.
    /// </summary>
    uint AppraiserNpc { get; }
    string AppraiserName { get; }
    Vector3 AppraiserPosition { get; }
    string SackSuffix { get; }

    /// <summary>Whether an item, by its English name, is one of the hoard's sacks.</summary>
    bool IsSack(string name) => name.EndsWith(SackSuffix, System.StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------ objects
    /// <summary>The object that opens with kills and takes us to the next floor.</summary>
    uint PassageObject { get; }

    /// <summary>What players call it: "Cairn" (of Passage).</summary>
    string PassageName { get; }

    /// <summary>Distance between the centres of neighbouring rooms on the floor's 5x5 grid, east-west and north-south.</summary>
    System.Numerics.Vector2 RoomPitch { get; }

    /// <summary>The same on one floor, where the sets are built to different sizes (Pilgrim's Traverse).</summary>
    System.Numerics.Vector2 RoomPitchAt(int floor) => RoomPitch;

    /// <summary>The exit that appears once a boss is down.</summary>
    uint BossExitObject { get; }

    /// <summary>
    /// Where the last floor's one way leads, from the game's layout files (LVD_Event_01): the exit to use is there.
    /// </summary>
    Vector3 LastFloorEnd { get; }

    /// <summary>The hall's way out after a set.</summary>
    uint LobbyExitObject { get; }

    uint SilverCoffer { get; }
    uint GoldCoffer { get; }

    /// <summary>The buried treasure the item of intuition reveals.</summary>
    uint HoardObject { get; }

    /// <summary>The coffer that comes up once it's found, the same object in every dungeon: a sack is inside.</summary>
    uint HoardCoffer => 2007543;

    /// <summary>Trap objects once revealed.</summary>
    uint[] TrapObjects { get; }
    /// <summary>Boss casts that push us from the middle of the arena whatever immunity we have.</summary>
    IReadOnlyDictionary<uint, BossPush> BossPushes { get; }

    /// <summary>The boss that leaves a twister where we stand as its cast ends. Null where there's none.</summary>
    BossTwister? Twister => null;

    // ------------------------------------------------------------ items
    /// <summary>The dungeon's own healing potion, and its name ("Sustaining Potion").</summary>
    uint PotionItem { get; }
    string PotionName { get; }

    /// <summary>A new install's potion settings: warn below, don't start a title set below, buy up to.</summary>
    (int WarnBelow, int Required, int BuyUpTo) PotionDefaults { get; }

    /// <summary>
    /// A potion that heals at once, found in the dungeon's coffers (Eureka Orthos: the Hyper-Potion), drunk freely
    /// under half HP in a fight. 0: none.
    /// </summary>
    uint InstantPotionItem => 0;
    string InstantPotionName => "";

    /// <summary>Every instant potion worth drinking there: they share one recast, and the one that heals most goes first.</summary>
    System.Collections.Generic.IReadOnlyList<(uint Id, string Name)> InstantPotions
        => InstantPotionItem == 0 ? [] : [(InstantPotionItem, InstantPotionName)];

    /// <summary>
    /// Instant potions the dungeon doesn't give, brought along: drunk only when a fight is nearly lost. They
    /// share the main-stat potions' cooldown, which come first otherwise.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<(uint Id, string Name)> EmergencyPotions => [];

    /// <summary>Potions turn up in the dungeon's coffers (the Palace's); false: only bought (Eureka Orthos's).</summary>
    bool PotionsDrop => true;

    /// <summary>
    /// A tank's interrupt goes only where the runner or VBM's floor module wants it. Otherwise VBM also puts it on any
    /// cast at all, and it's on cooldown when a blast it was kept for comes.
    /// </summary>
    bool KeepInterrupt => false;

    /// <summary>
    /// Where potions are only bought: from this floor they're drunk a little sooner, because the monsters'
    /// plain attacks outpace everything else (Heaven-on-High from 61, where 40% of the fights with three or more went under 30% HP).
    /// </summary>
    int PotionsSoonerFrom => int.MaxValue;

    /// <summary>
    /// From this floor one monster alone takes half our HP between two heals. Where potions are only bought, one goes in as
    /// it would with two on us instead of at the last moment; and a tank waits for a defensive before the next fight.
    /// </summary>
    int HardAloneFrom => int.MaxValue;

    /// <summary>From this floor a tank's pack is three at most: far more floors end in a KO with four on it than with three.</summary>
    int TankThreeFrom => int.MaxValue;

    /// <summary>From this floor a tank fights one monster at a time (PackRule.Alone).</summary>
    int TankAloneFrom => int.MaxValue;

    /// <summary>From this floor a tank takes a crowd apart instead of walking into it (CrowdRule).</summary>
    int TankCrowdsFrom => int.MaxValue;

    /// <summary>The floors where a room changed by an Alteration is worth meeting (AlterRule); none by default.</summary>
    (int From, int To) AlteredFloors => (0, 0);

    /// <summary>
    /// Silver coffers also hold the stones that clear a floor (magicite, demiclones, incense), so with the aetherpool
    /// full they're still worth opening. The Palace's hold nothing else.
    /// </summary>
    bool SilverHoldsStones => false;

    /// <summary>One that may be used to make room for another in a silver coffer, with all three held.</summary>
    bool StoneIsSpare(byte stone) => false;

    /// <summary>
    /// Creatures that wander a floor and give whoever comes near a buff for five minutes, once: their BNpcName and the
    /// status they give.
    /// </summary>
    System.Collections.Generic.IReadOnlyDictionary<uint, uint> Auspices => System.Collections.Immutable.ImmutableDictionary<uint, uint>.Empty;

    /// <summary>The BNpcName of whoever a stone calls to our side: monsters to the game, and their casts aren't aimed at us.</summary>
    uint[] Allies => [];

    /// <summary>Duties that only look like the dungeon: a copy of its last boss, with nothing to win. We leave them at once.</summary>
    uint[] Trials => [];

    /// <summary>The entry menu's line that deletes a save: the second one. Null where it isn't there: found by its text.</summary>
    int? DeleteSaveLine => 1;

    /// <summary>The votive candelabra, lit for an effect on the next floor; 0 where there are none.</summary>
    uint VotiveObject => 0;

    /// <summary>What a votive candelabra lit on the floor before does to this one, by the game's effect id.</summary>
    System.Collections.Generic.IReadOnlyDictionary<int, VotiveEffect> VotiveEffects => System.Collections.Immutable.ImmutableDictionary<int, VotiveEffect>.Empty;

    /// <summary>The floors where silver coffers off the way are fetched too, for the aetherpool.</summary>
    (int From, int To) SilverHunt => (0, 0);

    /// <summary>The floors where they're fetched for the stones in them: on the climb, while there's room for one.</summary>
    (int From, int To) StoneHunt => (0, 0);

    /// <summary>From this floor a silver coffer next to us is opened even when late, for the stone it may hold; 0 for nowhere.</summary>
    int LateSilverFrom => 0;

    /// <summary>The floors where gold coffers off the way are fetched while no Steel is held for the boss.</summary>
    (int From, int To) SteelHunt => (0, 0);

    /// <summary>Areas around a monster with no cast to see, known by their time.</summary>
    System.Collections.Generic.IReadOnlyList<Engine.TimedBlast> TimedBlasts => [];

    /// <summary>The vendor's menu line for the potion exchange when the shop has no name in the game data.</summary>
    string PotionMenuEntry { get; }

    /// <summary>The items this dungeon has, in the order they're listed.</summary>
    AutoPalace.Game.Pomander[] Items { get; }

    /// <summary>The items that transform you (Rage, Lust, Resolution; Dread), and the one made for kills, if any.</summary>
    AutoPalace.Game.Pomander[] Transformations { get; }
    AutoPalace.Game.Pomander? KillTransformation { get; }

    /// <summary>Which item a DeepDungeonItem sheet row is, or None.</summary>
    AutoPalace.Game.Pomander ItemOfRow(uint row);

    /// <summary>An item's name in the game ("Pomander of Sight").</summary>
    string ItemName(AutoPalace.Game.Pomander item);

    /// <summary>What the three slots beside the items hold, as players call it ("demiclone"); empty in a dungeon without them.</summary>
    string StoneWord => "";

    /// <summary>What the director's number for a slot stands for (0 is an empty slot): its name and what it does.</summary>
    (string Name, string What) Stone(byte stone) => ("", "");

    /// <summary>One that kills every monster on the floor a few seconds after it's used, with nothing able to hurt us meanwhile.</summary>
    bool StoneClears(byte stone) => false;

    /// <summary>One that shows the floor's traps, as a Sight does.</summary>
    bool StoneShowsTraps(byte stone) => false;

    /// <summary>Boss floors and their bosses, for the settings.</summary>
    (int Floor, string Name)[] Bosses { get; }
}
