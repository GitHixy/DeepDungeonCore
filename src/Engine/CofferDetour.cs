namespace AutoPalace.Engine;

/// <summary>Whether a coffer seen on the way to the open way out is worth the extra walk.</summary>
public static class CofferDetour
{
    /// <summary>Yalms added to the walk: about four seconds.</summary>
    public const float Most = 25f;

    /// <summary>The same in a hurry: next to the path only.</summary>
    public const float MostInAHurry = 10f;

    /// <summary>
    /// A floor that takes long is no hurry while its set has minutes to spare: a room just cleared is the safest place for
    /// coffers there is. On the deep floors the way out always comes first. <paramref name="late"/>: too long on this
    /// floor, or past the budget of the floors so far, which is short of the time really left.
    /// </summary>
    public static bool Hurry(bool deep, bool late, System.TimeSpan setToSpare)
        => deep || (late && setToSpare < System.TimeSpan.FromMinutes(5));

    /// <summary>
    /// The walk through the coffer against the straight one. With the way out not in sight yet: there and back.
    /// </summary>
    public static bool Worth(float toCoffer, float? cofferToExit, float? toExit, bool hurry)
    {
        var extra = cofferToExit is { } rest && toExit is { } straight ? toCoffer + rest - straight : toCoffer * 2;
        return extra <= (hurry ? MostInAHurry : Most);
    }
}
