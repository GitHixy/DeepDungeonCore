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

    /// <summary>One line under the plugin's name.</summary>
    string Tagline { get; }

    /// <summary>The plugin's folder under the site's api/ (reports, knowledge, atlas, leaderboard).</summary>
    string SiteApi { get; }

    /// <summary>The plugin's GitHub repository.</summary>
    string RepoUrl { get; }

    /// <summary>The dungeon's name, as the game writes it.</summary>
    string Name { get; }

    /// <summary>Row of the DeepDungeon sheet.</summary>
    uint DeepDungeonId { get; }

    /// <summary>The deepest floor.</summary>
    int LastFloor { get; }

    /// <summary>The second floor the entry NPC can start from once unlocked (the first is always 1).</summary>
    int ShortcutFloor { get; }

    /// <summary>Boss floors end a set and hold its boss.</summary>
    bool IsBossFloor(int floor);

    /// <summary>Which set of ten floors a floor is in, from 0.</summary>
    int Bracket(int floor);

    // ------------------------------------------------------------ outside
    /// <summary>The zone the entry NPC stands in, and its aetheryte.</summary>
    ushort EntryTerritory { get; }
    uint EntryAetheryte { get; }

    /// <summary>The NPC that takes us in, and where it stands.</summary>
    uint EntryNpc { get; }
    Vector3 EntryNpcPosition { get; }

    // ------------------------------------------------------------ objects
    /// <summary>The object that opens with kills and takes us to the next floor.</summary>
    uint PassageObject { get; }

    /// <summary>The exit that appears once a boss is down.</summary>
    uint BossExitObject { get; }

    /// <summary>The hall's way out after a set.</summary>
    uint LobbyExitObject { get; }

    uint SilverCoffer { get; }
    uint GoldCoffer { get; }

    /// <summary>The buried treasure the item of intuition reveals.</summary>
    uint HoardObject { get; }

    /// <summary>Trap objects once revealed.</summary>
    uint[] TrapObjects { get; }

    // ------------------------------------------------------------ items
    /// <summary>The dungeon's own healing potion.</summary>
    uint PotionItem { get; }

    /// <summary>The items this dungeon has, in the order they're listed.</summary>
    AutoPalace.Game.Pomander[] Items { get; }

    /// <summary>Which item a DeepDungeonItem sheet row is, or None.</summary>
    AutoPalace.Game.Pomander ItemOfRow(uint row);

    /// <summary>An item's name in the game ("Pomander of Sight").</summary>
    string ItemName(AutoPalace.Game.Pomander item);

    /// <summary>Boss floors and their bosses, for the settings.</summary>
    (int Floor, string Name)[] Bosses { get; }
}
