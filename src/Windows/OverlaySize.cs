using System;

namespace AutoPalace.Windows;

/// <summary>How tall the overlay is: as much as it shows, or what the player dragged it to when that is shorter.</summary>
public static class OverlaySize
{
    /// <summary>Dragged to within this of the whole content counts as all of it.</summary>
    private const float Close = 6f;

    /// <param name="chosen">What it was dragged to; 0 for none.</param>
    /// <param name="least">What always stays in sight.</param>
    public static float Height(float chosen, float content, float least)
        => chosen <= 0 ? content : Math.Min(Math.Max(chosen, least), content);

    /// <summary>What to keep of a drag that ended at this height: 0 to follow the content.</summary>
    public static float Dragged(float height, float content) => height >= content - Close ? 0f : height;
}
