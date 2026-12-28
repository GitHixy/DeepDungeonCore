using System;
using System.Collections.Generic;

namespace AutoPalace.Engine;

/// <summary>An inn: its city, its innkeeper and its room.</summary>
public sealed record Inn(string City, uint Keeper, uint Room);

public enum TripStep { Wait, Arrived, EnterRoom, GiveUp }

/// <summary>The trip home once the bot is done: what to make of where we are.</summary>
public static class TripRule
{
    public static IReadOnlyList<Inn> Inns { get; } =
    [
        new("Limsa Lominsa", 1000974, 177),
        new("Gridania", 1000102, 179),
        new("Ul'dah", 1001976, 178),
        new("Ishgard", 1011193, 429),
        new("Kugane", 1018981, 629),
        new("The Crystarium", 1027231, 843),
        new("Old Sharlayan", 1037293, 990),
        new("Tuliyollal", 1048375, 1205),
    ];

    /// <summary>Between two legs the walker can look idle for a few seconds.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

    /// <param name="inside">In the house, or in the inn's room.</param>
    /// <param name="atKeeper">In front of the innkeeper of the inn we're going to.</param>
    /// <param name="idleFor">How long the walker has had nothing to do.</param>
    /// <param name="since">How long the trip has lasted.</param>
    public static TripStep Next(bool inside, bool atKeeper, TimeSpan idleFor, TimeSpan since)
        => inside ? TripStep.Arrived
            : since > Longest ? TripStep.GiveUp
            : atKeeper && idleFor > TimeSpan.FromSeconds(1) ? idleFor > TimeSpan.FromSeconds(60) ? TripStep.GiveUp : TripStep.EnterRoom
            : idleFor > Idle ? TripStep.GiveUp
            : TripStep.Wait;

    /// <summary>The line of the innkeeper's menu that leads to the room: the one named after it, or else the first.</summary>
    public static int RoomLine(IReadOnlyList<string> lines, string roomLine)
    {
        for (var i = 0; i < lines.Count && roomLine.Length > 0; i++)
            if (lines[i].Contains(roomLine, StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }
}
