using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>
/// When to answer a cast slowed by Lethargy, which makes it about three times as long (a 3.2 s one takes 10.2 s).
/// Leaving at its start gives up seconds of hitting, and a short defensive would be over before it lands.
/// </summary>
public static class SlowCastRule
{
    /// <summary>Longer than this it's a slowed one: in both dungeons' recordings the casts we step out of take up to 5.2 s.</summary>
    public const float Usual = 5.5f;

    /// <summary>Seconds left when the answer starts: what an ordinary cast gives us from its start.</summary>
    public const float Lead = 3.5f;

    /// <summary>The same for a wide one, a longer way out.</summary>
    public const float WideLead = 5f;

    /// <summary>Out of an area being cast while the way to the monster leads into it: standing off isn't being stuck.</summary>
    public static bool StandingOff(IEnumerable<DodgeSpot.Zone> areas, Vector3 at, Vector3 nextToIt)
        => areas.Any(a => a.Safe(at) && (!a.Safe(nextToIt) || a.Crosses(at, nextToIt)));

    public static bool Due(float total, float left, bool wide) => total <= Usual || left <= (wide ? WideLead : Lead);
}
