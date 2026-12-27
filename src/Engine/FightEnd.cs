namespace AutoPalace.Engine;

/// <summary>A fight that is over before a pomander could help: using one takes a second and a half.</summary>
public static class FightEnd
{
    public const double Soon = 4;

    /// <summary>Under this share of our HP nothing is saved, whatever the monster has left.</summary>
    public const float LowHp = 0.25f;

    /// <summary>Seconds one monster has left at the pace it has lost HP so far; never for one we haven't hurt.</summary>
    public static double Left(float hpShare, double fought)
        => hpShare >= 1f || fought <= 0 ? double.MaxValue : hpShare * fought / (1f - hpShare);

    /// <summary>A Steel for our HP kept back: the only one on us is about to die.</summary>
    public static bool KeepsSteel(int onUs, float hpShare, double fought, float ourHp, bool boss)
        => !boss && onUs == 1 && ourHp >= LowHp && Left(hpShare, fought) <= Soon;
}
