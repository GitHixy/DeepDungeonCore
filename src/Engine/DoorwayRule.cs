using System;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>
/// Standing still in the opening between two rooms: VBM goes back and forth across it without getting anywhere. The room
/// it was coming into is the way on.
/// </summary>
public sealed class DoorwayRule
{
    /// <summary>Crossings this close together, this soon after each other, are the same doorway.</summary>
    private const float Same = 9f;
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(60);

    /// <summary>How far into the room to walk, in yalms.</summary>
    public const float Inside = 14f;

    /// <summary>Whether that room lies toward the open way out. With the way out closed, or nobody knowing where it is, any room does.</summary>
    public static bool TowardExit(Vector2 here, Vector2 middle, Vector2? exit)
        => exit is not { } spot || Vector2.Distance(middle, spot) < Vector2.Distance(here, spot);

    private Vector2 at;
    private DateTime last = DateTime.MinValue;
    private int into = -1;
    private bool walked;

    public void Reset() => (into, walked, last) = (-1, false, DateTime.MinValue);

    /// <summary>We just crossed into a room. The first crossing of a back and forth says where VBM was going.</summary>
    public void Crossed(int room, Vector2 where, DateTime now)
    {
        var again = into >= 0 && now - last < Soon && Vector2.Distance(where, at) < Same;
        last = now;
        if (again) return;
        (into, at, walked) = (room, where, false);
    }

    /// <summary>The room to walk into from here, once per doorway. Null away from one.</summary>
    public int? Onward(Vector2 where)
    {
        if (into < 0 || walked || Vector2.Distance(where, at) > Same) return null;
        walked = true;
        return into;
    }
}
