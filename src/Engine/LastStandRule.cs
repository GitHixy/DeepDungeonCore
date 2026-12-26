using System;

namespace AutoPalace.Engine;

/// <summary>Whether a hit on its way is worth the invulnerability.</summary>
public static class LastStandRule
{
    /// <summary>What has to be left after the hit: with several monsters on us, the next few attacks take 15%.</summary>
    public static double Margin(int onUs, double alone) => onUs >= 2 ? 0.15 : alone;

    /// <summary>An area about to land on us kills: always on the deep floors, just above them with some HP missing.</summary>
    public static bool CaughtKills(bool deep, bool hardAlone, float hp) => deep || hardAlone && hp < 0.85f;

    /// <summary>
    /// Inside an area about to land, with no more walking that gets us out. Our own walk out says where we'll be, so it's
    /// known a little sooner; VBM's doesn't.
    /// </summary>
    /// <param name="stillIn">Where we'll be as it lands is inside too.</param>
    public static bool Caught(float castLeft, bool inside, bool stillIn, bool ownWalk) => inside && stillIn && castLeft <= (ownWalk ? 1f : 0.6f);

    /// <param name="ofMaxHp">A hit for a set share of max HP: defensives don't make it any smaller (Charybdis: 90% through Rampart).</param>
    /// <param name="measured">What it has done so far, with the defensives up now taken off.</param>
    public static bool Worth(double ofMaxHp, double measured, double hp, int onUs)
        => Math.Max(ofMaxHp, measured) is > 0 and var share ? share >= hp - Margin(onUs, 0.1) : hp < 0.7;
}
