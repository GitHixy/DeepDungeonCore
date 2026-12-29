using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Learning;

/// <summary>
/// With every monster on the floor dead at once, the rooms still worth a look before the way out. The game lists the coffers of
/// the rooms the map shows; what's in the others only shows from next door.
/// </summary>
public static class FloorSweep
{
    /// <summary>Set in a room's flags once the map shows it.</summary>
    private const int Shown = 128;

    private const int Silver = 2, Gold = 3;

    /// <summary>The next room, by the fewest doors: one with a coffer we want, or one the map doesn't show yet. Null with none left.</summary>
    /// <param name="rooms">The 25 rooms' flags, see <see cref="CairnGrid.NextRoom"/>.</param>
    /// <param name="coffers">The coffers the game lists: kind and room.</param>
    /// <param name="done">Rooms looked in already, or with no way there.</param>
    public static int? Next(IReadOnlyList<int> rooms, IReadOnlyCollection<(int Kind, int Room)> coffers, int from, IReadOnlySet<int> done, bool silver)
        => Enumerable.Range(0, rooms.Count)
            .Where(r => r != from && !done.Contains(r) && Worth(rooms, coffers, r, silver))
            .Select(r => (Room: r, Doors: CairnGrid.Way(rooms, from, r).Count))
            .Where(r => r.Doors > 0)
            .OrderBy(r => r.Doors).ThenBy(r => r.Room)
            .Select(r => (int?)r.Room).FirstOrDefault();

    public static bool Worth(IReadOnlyList<int> rooms, IReadOnlyCollection<(int Kind, int Room)> coffers, int room, bool silver)
        => rooms[room] != 0 && ((rooms[room] & Shown) == 0 || coffers.Any(c => c.Room == room && (c.Kind == Gold || (silver && c.Kind == Silver))));
}
