using System.Collections.Generic;
using System.Numerics;

namespace AutoPalace.Engine;

/// <summary>When to walk out of an area ourselves, with VBM standing in it.</summary>
public static class StepOutRule
{
    /// <summary>Seconds of standing still before it counts as VBM not moving.</summary>
    public const float Still = 0.6f;

    /// <summary>Seconds to spare on top of the walk: the path takes a moment, and so does turning round.</summary>
    public const float Spare = 1f;

    /// <summary>
    /// In a fight a tank is left where VBM puts it: most areas are a scratch. Not where they kill: VBM stopped a quarter of a
    /// yalm inside Orogenic Storm (Pilgrim's Traverse 78), which took all of a paladin's HP, and all 31 areas that
    /// landed on a tank on 71-80 there took over half.
    /// </summary>
    public static bool Ours(bool tank, bool fighting, int floor, int areasKillFrom) => !tank || !fighting || floor >= areasKillFrom;

    /// <summary>VBM keeps hitting while there's time and leaves late on purpose: ours only once the walk is due.</summary>
    /// <remarks>In two areas at once VBM can shuffle about between them: moving isn't leaving there.</remarks>
    /// <param name="stood">How long we've stood still in it.</param>
    /// <param name="left">Until it lands.</param>
    /// <param name="walk">What the walk out takes.</param>
    /// <param name="areas">How many we're standing in.</param>
    /// <param name="unmarked">One with no marker on the ground, over in a second and a half: no time to see what VBM does.</param>
    public static bool Due(float stood, float left, float walk, int areas, bool unmarked = false)
        => (stood >= Still || areas >= 2 || unmarked) && left <= walk + Spare;

    /// <summary>
    /// Another area lies across the way to cover, and we stand clear of it: we let it land first when the walk still fits after it.
    /// Forward Barrage took 88% of a paladin's HP (Pilgrim's Traverse 76) on the way back through it, six seconds before
    /// the blast to hide from.
    /// </summary>
    /// <param name="area">Until the area lands.</param>
    /// <param name="walk">What the walk to cover takes.</param>
    /// <param name="blast">Until the cast to hide from lands.</param>
    public static bool LetItLand(float area, float walk, float blast) => area + walk + Spare <= blast;

    /// <summary>
    /// The nearest way out wakes a sleeping monster and ours doesn't. VBM knows nothing of them and takes the nearest, so
    /// ours goes first, while there's time to spare for it.
    /// </summary>
    /// <param name="nearest">The nearest spot out of it, whoever sleeps next to it.</param>
    public static bool Quieter(Vector3 from, Vector3 exit, Vector3? nearest, IReadOnlyCollection<DodgeSpot.Sleeper> sleepers, float left, float walk)
        => walk + Spare <= left && nearest is { } near && DodgeSpot.Wakes(from, near, sleepers) && !DodgeSpot.Wakes(from, exit, sleepers);
}
