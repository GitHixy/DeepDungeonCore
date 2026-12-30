namespace AutoPalace.Engine;

/// <summary>
/// Cones the game draws no marker for, so its data doesn't say how wide they are. Without a width the walk behind the monster could
/// lead through a cone that didn't reach us.
/// </summary>
public static class UnmarkedCones
{
    /// <summary>How wide it is, in degrees. Null for any other cast.</summary>
    public static int? Width(uint action) => action switch
    {
        // Bellows (Invoked Humbaba, Pilgrim's Traverse 86-89): hit up to 36 degrees off its middle, nobody at 60 or more.
        44293 => 120,
        // Sickly Sneeze (Orthos Goobbue, Eureka Orthos 45-47): the actions of this name that have a marker are 90 or 120.
        32473 => 120,
        _ => null,
    };
}
