# DeepDungeonCore

The shared core of GitHixy's deep dungeon plugins: AutoPalace (Palace of the Dead), and next AutoOrthos (Eureka
Orthos), AutoHeaven (Heaven-on-High) and AutoPilgrim (Pilgrim's Traverse).

It holds what works the same in every deep dungeon: VBM, Mapping the Realm (or vnavmesh) and Palantir, walking and getting unstuck,
fights and defensives, potions, learning, maps, the overlay and community reporting. Each plugin adds its
dungeon's profile (places, objects, items, floors, bosses) and its own content.

It's shared source, not a library: a plugin imports `DeepCore.props` and the files in `src/` are compiled into it.
Plugins take it as a git submodule in `core/`; on a machine with this repo next to the plugin's, the plugin builds
against the sibling folder instead, so one edit reaches every plugin.

EchoAI, the model that watches fights for danger, runs on the player's PC. `src/Learning/EchoAI.cs` and its neighbours only
read it; the trained model and the code that trains it are in [their own repository](https://github.com/GitHixy/EchoAI). A build without it just has no EchoAI.

`data/closed-corridors.json` (where a room's closed sides are walled off) comes from
[ffxiv_bossmod](https://github.com/awgil/ffxiv_bossmod), BSD 3-Clause: see `data/LICENSE-ffxiv_bossmod.txt`.

## Behaviour

[BEHAVIOUR.md](BEHAVIOUR.md) lists in short everything the core does. A commit that changes a behaviour changes that
file too, and the workflow edits the messages that show it on Discord.
