using System.Collections.Generic;
using System.Linq;

namespace AutoPalace.Engine;

/// <summary>
/// The floor map marks the exit's room from the start. With a fake one it marks two, and the fake's mark goes once we've
/// stepped on it. Which of the two is the fake can't be told before. A fake is a trap: a Landmine for 80% of max HP, an
/// ambush, a transformation. A Safety takes it away with the others.
/// </summary>
public static class FakeExitRule
{
    /// <summary>The map's flag for the room with the exit.</summary>
    public const int Exit = 32;

    public static bool OneIsFake(IReadOnlyList<int> rooms) => rooms.Count(r => (r & Exit) != 0) > 1;

    /// <param name="seen">Each room's flags, every one seen so far on this floor.</param>
    /// <param name="now">Each room's flags as they are.</param>
    /// <param name="room">The room we're in, -1 when unknown.</param>
    public static bool IsFake(IReadOnlyList<int> seen, IReadOnlyList<int> now, int room)
        => room >= 0 && room < seen.Count && room < now.Count
           && (seen[room] & Exit) != 0 && (now[room] & Exit) == 0 && now.Any(r => (r & Exit) != 0);
}
