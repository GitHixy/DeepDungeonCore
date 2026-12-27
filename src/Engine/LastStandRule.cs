using System;
using System.Collections.Generic;
using System.Numerics;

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

    /// <summary>Out of a fight and out of a wide cast's way: whether it lands so soon that we stay there for it.</summary>
    public static bool StayHidden(float castLeft) => castLeft < 5f;

    /// <summary>The walk to cover ends half a second or more before the hit. Asked again on the way, so one held up on it stops counting.</summary>
    public static bool ThereInTime(Vector3 at, IReadOnlyList<Vector3> path, float runSpeed, float castLeft)
        => LeftToWalk(at, path) / runSpeed <= castLeft - 0.5f;

    /// <summary>Along the path from the leg we're on.</summary>
    private static float LeftToWalk(Vector3 at, IReadOnlyList<Vector3> path)
    {
        if (path.Count == 0) return float.MaxValue;
        var (leg, nearest) = (1, float.MaxValue);
        for (var i = 1; i < path.Count; i++)
        {
            var off = DodgeSpot.SegmentDistance(at, path[i - 1], path[i]);
            if (off <= nearest) (leg, nearest) = (i, off);
        }
        if (path.Count == 1) return DodgeSpot.Flat(at, path[0]);
        var left = DodgeSpot.Flat(at, path[leg]);
        for (var i = leg + 1; i < path.Count; i++) left += DodgeSpot.Flat(path[i - 1], path[i]);
        return left;
    }

    /// <param name="ofMaxHp">A hit for a set share of max HP: defensives don't make it any smaller (Charybdis: 90% through Rampart).</param>
    /// <param name="measured">What it has done so far, with the defensives up now taken off.</param>
    public static bool Worth(double ofMaxHp, double measured, double hp, int onUs)
        => Math.Max(ofMaxHp, measured) is > 0 and var share ? share >= hp - Margin(onUs, 0.1) : hp < 0.7;
}
