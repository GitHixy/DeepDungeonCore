namespace AutoPalace.Dungeons;

/// <summary>What a votive candelabra does to the next floor, by a name short enough for the overlay.</summary>
public readonly record struct VotiveEffect(string Name, string What, bool Bad = false);
