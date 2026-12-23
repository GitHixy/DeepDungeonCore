namespace AutoPalace.Engine;

/// <summary>Whether a coffer seen on the way to the open way out is worth the extra walk.</summary>
public static class CofferDetour
{
    /// <summary>Yalms added to the walk: about four seconds.</summary>
    public const float Most = 25f;

    /// <summary>The same with the floor already taking too long: next to the path only.</summary>
    public const float MostInAHurry = 10f;

    /// <summary>
    /// The walk through the coffer against the straight one. With the way out not in sight yet: there and back.
    /// </summary>
    public static bool Worth(float toCoffer, float? cofferToExit, float? toExit, bool hurry)
    {
        var extra = cofferToExit is { } rest && toExit is { } straight ? toCoffer + rest - straight : toCoffer * 2;
        return extra <= (hurry ? MostInAHurry : Most);
    }
}
