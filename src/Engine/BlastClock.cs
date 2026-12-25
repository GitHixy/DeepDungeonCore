namespace AutoPalace.Engine;

/// <summary>
/// A monster's area around itself that lands with no cast to see, always as long after another of its moves.
/// </summary>
/// <param name="Monster">Its name id.</param>
/// <param name="Marker">The move the time counts from. It comes twice a round: before the blast and again right after it.</param>
/// <param name="From">Seconds from the first marker to when we have to be on our way out.</param>
/// <param name="To">Seconds to when it's over.</param>
/// <param name="Reach">Yalms from its middle that are out of it.</param>
/// <param name="Leaves">The 30 s status it puts on us.</param>
public sealed record TimedBlast(uint Monster, uint Marker, float From, float To, float Reach, uint Leaves);

/// <summary>Where one monster is in its round.</summary>
public sealed class BlastClock(TimedBlast blast)
{
    /// <summary>The second marker comes at the end of the blast, or a little later when it has to catch up with us first.</summary>
    private const double Late = 4;

    private double round = double.NegativeInfinity;

    /// <summary>The marker landed. <paramref name="blasted"/>: what the blast leaves on us is fresh, so this is the second one.</summary>
    public void Marked(double at, bool blasted)
    {
        var since = at - round;
        if (since >= blast.To - 1 && since <= blast.To + Late) return;
        round = blasted ? at - blast.To : at;
    }

    /// <summary>Time to be away from it.</summary>
    public bool Due(double now) => now - round >= blast.From && now - round <= blast.To;
}
