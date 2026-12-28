namespace AutoPalace.Engine;

/// <summary>
/// Too many monsters together for a tank's pack: the rest join one after the other, up to nine at once. From recorded tank fights
/// under 30% HP, by the others within 18 yalms as the fight began: Heaven-on-High 51-60, 40 of 1,344 with up to two and 6 of 22
/// with three or more; Eureka Orthos 51-60, 11 of 407 and 2 of 4; Pilgrim's Traverse from 61, 34 of 970 and 5 of 13. Heaven 31-50
/// none of 32, and Palace of the Dead hardly any difference.
/// </summary>
public static class CrowdRule
{
    public const float Around = 18f;
    public const int Others = 3;

    public static bool TooMany(int floor, int from, int others, bool anointed) => floor >= from && others >= Others && !anointed;
}
