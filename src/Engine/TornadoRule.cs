namespace AutoPalace.Engine;

/// <summary>When the invulnerability against a Tornado goes up.</summary>
public static class TornadoRule
{
    /// <param name="sinceScream">Seconds since the Scream landed; negative while it's being cast.</param>
    public static bool Now(double sinceScream) => sinceScream is >= -0.2 and <= 1.3;
}
