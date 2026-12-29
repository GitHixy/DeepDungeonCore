namespace AutoPalace.Engine;

/// <summary>A sleeper on the way out that's being pulled away.</summary>
public static class GuardRule
{
    /// <summary>Still worth pulling, once chosen: picked within <paramref name="from"/>, kept a little past it.</summary>
    public static bool Holds(float distance, float from) => distance <= from + 12f;
}
