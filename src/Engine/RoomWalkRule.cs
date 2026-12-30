namespace AutoPalace.Engine;

/// <summary>The walk to another room, looking for something to fight there.</summary>
public static class RoomWalkRule
{
    /// <summary>Within reach of a ranged pull with a few steps to spare, and still out of what wakes them.</summary>
    public const float StopAt = 25f;

    /// <summary>
    /// A monster to fight is in sight: the walk has done its job. Walked on, it ends in the middle of the group, where none can be
    /// pulled out on its own any more. One behind a wall doesn't count: that's often the one we were stuck for.
    /// </summary>
    public static bool Found(float distance, bool seen) => seen && distance < StopAt;
}
