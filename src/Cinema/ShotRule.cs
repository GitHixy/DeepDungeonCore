using System;
using System.Linq;
using System.Numerics;

namespace AutoPalace.Cinema;

public enum Shot
{
    /// <summary>Low, behind the shoulder, following.</summary>
    Follow,
    /// <summary>Standing in the room ahead, turning as we go by.</summary>
    PassBy,
    /// <summary>Alongside, at our pace.</summary>
    Side,
    /// <summary>Ahead of us, walking backwards.</summary>
    Front,
    /// <summary>From up high.</summary>
    High,
    /// <summary>A slow circle.</summary>
    Orbit,
    /// <summary>Standing on the floor, far to the side.</summary>
    Ground,
}

/// <summary>Where the cinematic camera stands and where it looks. Yalms and seconds; no game calls, so it can be tested.</summary>
public static class ShotRule
{
    /// <summary>One that stands still is left behind: past this it's cut short.</summary>
    public const float TooFar = 16f;
    /// <summary>The share of its distance a shot needs free of walls to be worth taking.</summary>
    public const float Room = 0.65f;
    /// <summary>A shot lasts at least this long before a fight beginning, or something in the way, cuts it.</summary>
    public const float Shortest = 3f;
    private const float Chest = 1.2f;
    private const float Circling = 14f * MathF.PI / 180f;

    private static readonly Shot[] Walking = [Shot.Follow, Shot.PassBy, Shot.Side, Shot.Front, Shot.High, Shot.Orbit, Shot.Ground];
    private static readonly Shot[] Fighting = [Shot.Orbit, Shot.High, Shot.Ground, Shot.Side, Shot.Follow];

    public static Vector3 Look(Vector3 feet) => feet + new Vector3(0, Chest, 0);

    /// <summary>One that keeps its spot in the room instead of moving with us.</summary>
    public static bool Stands(Shot shot) => shot is Shot.PassBy or Shot.Ground;

    /// <summary>The camera's spot for a shot, before any wall is considered.</summary>
    /// <param name="mirrored">On our other side.</param>
    /// <param name="seconds">How long the shot has been going, for the one that circles.</param>
    public static Vector3 Spot(Shot shot, Vector3 feet, float facing, bool mirrored = false, float seconds = 0f)
    {
        if (shot == Shot.Orbit) facing += Circling * seconds * (mirrored ? -1 : 1);
        var ahead = new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing));
        var side = new Vector3(ahead.Z, 0, -ahead.X) * (mirrored ? -1 : 1);
        var (forward, aside, up) = shot switch
        {
            Shot.Follow => (-4.5f, 1.2f, 1f),
            Shot.PassBy => (9f, 3f, 1.7f),
            Shot.Side => (0.8f, 4.5f, 1.3f),
            Shot.Front => (4.8f, 1.4f, 1.2f),
            Shot.High => (-5f, 1f, 8f),
            Shot.Orbit => (0f, 5.5f, 2.4f),
            _ => (3.5f, 5.5f, 0.8f),
        };
        return feet + ahead * forward + side * aside + new Vector3(0, up, 0);
    }

    /// <summary>The next shot: any that fits the moment and has the room for it, never one of the last two. Null when none does.</summary>
    /// <param name="roll">A random number for each candidate.</param>
    /// <param name="fits">Whether nothing is in the way of it.</param>
    public static Shot? Next(bool fighting, Shot last, Shot before, Func<double> roll, Func<Shot, bool> fits)
    {
        foreach (var shot in (fighting ? Fighting : Walking).Where(s => s != last && s != before).OrderBy(_ => roll()).ToList())
            if (fits(shot)) return shot;
        return null;
    }

    public static bool Over(Shot shot, float seconds, float length, float distance)
        => seconds >= length || (Stands(shot) && (distance > TooFar || distance < 0.8f));

    /// <summary>We're lost from view this long, or the camera is squeezed against us: time for another shot.</summary>
    public const float LostFor = 0.5f;
    /// <summary>Closer than this there's only a back in the picture.</summary>
    public const float Squeezed = 1.6f;

    /// <summary>Someone's body stands between the camera and what it films.</summary>
    /// <param name="body">Where that one stands, at the feet.</param>
    /// <param name="radius">Its hitbox: the body is a little narrower, and about twice as tall.</param>
    public static bool Covers(Vector3 body, float radius, Vector3 camera, Vector3 look)
    {
        var way = look - camera;
        var flat = new Vector2(way.X, way.Z);
        var length = flat.LengthSquared();
        if (length < 0.01f) return false;
        var part = Vector2.Dot(new Vector2(body.X - camera.X, body.Z - camera.Z), flat) / length;
        // Right next to us it's behind or beside us as much as in front.
        if (part >= 0.9f) return false;
        var nearest = camera + way * MathF.Max(part, 0f);
        return Vector2.Distance(new(nearest.X, nearest.Z), new(body.X, body.Z)) < radius * 0.8f
               && nearest.Y > body.Y - 0.5f && nearest.Y < body.Y + MathF.Max(1.5f, radius * 2f);
    }

    /// <summary>The look brought back to where the character is never far from the middle of the picture, however near the camera is.</summary>
    public static Vector3 Centred(Vector3 camera, Vector3 character, Vector3 look, float most)
    {
        var (to, wanted) = (character - camera, look - camera);
        var (distance, far) = (to.Length(), wanted.Length());
        if (distance < 0.01f || far < 0.01f) return character;
        to /= distance;
        wanted /= far;
        var cos = Math.Clamp(Vector3.Dot(to, wanted), -1f, 1f);
        if (MathF.Acos(cos) <= most) return look;
        var aside = wanted - to * cos;
        if (aside.LengthSquared() < 1e-6f) return character;
        return camera + (to * MathF.Cos(most) + Vector3.Normalize(aside) * MathF.Sin(most)) * distance;
    }

    public const float OffCentre = 7f * MathF.PI / 180f;
    /// <summary>In a fight there's the enemy to show too.</summary>
    public const float OffCentreFighting = 13f * MathF.PI / 180f;

    /// <summary>In a fight the look leans towards the one we fight, never so far that we leave the picture.</summary>
    public static Vector3 Lean(Vector3 look, Vector3 enemy)
    {
        var way = (enemy - look) * 0.35f;
        var length = way.Length();
        return length > 3f ? look + way / length * 3f : look + way;
    }

    /// <summary>In front of the wall when one is in between.</summary>
    /// <param name="free">How far the way from <paramref name="look"/> to <paramref name="spot"/> is clear.</param>
    public static Vector3 BeforeTheWall(Vector3 look, Vector3 spot, float free)
    {
        var way = spot - look;
        var length = way.Length();
        return length < 0.01f || free >= length ? spot : look + way / length * MathF.Max(free - 0.4f, 0.3f);
    }

    /// <summary>The turn the picture doesn't answer: a character fighting or rounding a corner changes heading all the time.</summary>
    public const float Ignored = 25f * MathF.PI / 180f;
    /// <summary>Radians a second: a faster pan makes people sick.</summary>
    public const float FastestPan = 35f * MathF.PI / 180f;
    private const float PanTime = 1.1f;

    /// <summary>The heading to film from: the old one until the character has really turned.</summary>
    public static float Heading(float filmed, float facing)
        => MathF.Abs(MathF.IEEERemainder(facing - filmed, MathF.Tau)) > Ignored ? facing : filmed;

    /// <summary>
    /// One frame of a pan towards <paramref name="to"/>, the short way round: it starts and ends gently and never overshoots
    /// (a critically damped spring).
    /// </summary>
    public static float Pan(float from, float to, ref float speed, float seconds)
    {
        if (seconds <= 0f) return from;
        const float pull = 2f / PanTime;
        // Limiting how far away the goal looks limits the speed.
        var left = Math.Clamp(MathF.IEEERemainder(from - to, MathF.Tau), -FastestPan * PanTime, FastestPan * PanTime);
        var fade = MathF.Exp(-pull * seconds);
        var push = (speed + pull * left) * seconds;
        speed = (speed - pull * push) * fade;
        return from - left + (left + push) * fade;
    }

    /// <summary>What's looked at trails a little, so steps and stops don't shake the picture.</summary>
    public static Vector3 Trail(Vector3 from, Vector3 to, float seconds)
        => Vector3.Distance(from, to) > 8f ? to : Vector3.Lerp(to, from, MathF.Exp(-10f * seconds));

    /// <summary>The distance kept from the character: in at once when a wall comes between, back out slowly.</summary>
    public static float Reach(float now, float free, float seconds) => free <= now ? free : MathF.Min(free, now + 2f * seconds);
}
