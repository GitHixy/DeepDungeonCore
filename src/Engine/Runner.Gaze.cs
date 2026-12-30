using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Gazes (Stone Gaze, Mysterious Light and the like) petrify whoever faces the caster when the
/// cast ends. VBM's AI keeps facing its target to attack, so it fights on for most of the cast, then it's held
/// and we take a step straight away from the caster: walking turns the character's back to it. A gaze known to be a cone
/// is left by its side instead, and ignored from outside it.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>
    /// Gaze actions known by id; anything whose English name says "Gaze" counts too. From 12174 on, Heaven-on-High's:
    /// Blinding Burst, Eyeshine, Nightmarish Light, Shifting Light, Frond Fatale and Hex.
    /// </summary>
    private static readonly HashSet<uint> GazeIds = [6351, 6356, 6953, 12174, 12261, 12322, 12357, 12416, 12442];

    private static readonly string[] GazeWords = ["Gaze", "Mysterious Light", "Evil Eye", "Petrif"];

    private static readonly Dictionary<uint, bool> gazeCache = [];

    /// <summary>
    /// Boss gazes we turn away from ourselves: VBM's modules list them, but its AI goes on facing the boss.
    /// Cold Feet (Edda Blackbosom, Palace 50) gives Hysteria. Neuro Squama (Beccho, Heaven-on-High 20) walks us into the
    /// butterflies by the wall, a third of a tank's HP. Eye of the Fire (Gozu, Heaven-on-High 50) kills a solo player.
    /// </summary>
    private static readonly string[] BossGazeNames = ["Cold Feet", "Neuro Squama", "Eye of the Fire"];

    private static bool IsBossGazeWeHandle(uint actionId)
    {
        var name = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English)
            .GetRowOrDefault(actionId)?.Name.ExtractText() ?? string.Empty;
        return BossGazeNames.Any(w => name.Equals(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Seconds left on the cast when we turn: only the end counts. Room for the path, the step (a quarter of a second)
    /// and a slow connection.
    /// </summary>
    private const double TurnAwayAt = 1.5;

    /// <summary>Kept looking away this long after the cast, for a slow connection; a quarter of a second with an area on us.</summary>
    private const double GazeStays = 0.6;
    private static readonly TimeSpan GazeOver = TimeSpan.FromSeconds(GazeStays - 0.25);

    private bool lookingAway;
    private DateTime lookAwayUntil = DateTime.MinValue;
    private ulong gazeCaster;

    /// <summary>Where we're walking to get out of a gaze that only reaches what's in front of its caster.</summary>
    private Vector3? coneExit;
    private DateTime coneNotedUntil = DateTime.MinValue;

    /// <summary>The cone a gaze reaches. Null when it's all around, or its angle isn't known.</summary>
    private static DodgeSpot.Zone? GazeCone(IBattleNpc n)
    {
        if (ConeNotGaze(n.CastActionId)
            || Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(n.CastActionId) is not { CastType: 3 or 13, EffectRange: > 0 } a) return null;
        var degrees = DodgeSpot.FanDegrees(a.Omen.ValueNullable?.Path.ExtractText())
                      ?? (GazeRule.Fans.TryGetValue(n.CastActionId, out var measured) ? measured : null);
        return degrees is { } d
            ? DodgeSpot.Zone.Cone(n.Position, n.Rotation, a.EffectRange + (a.CastType == 3 ? n.HitboxRadius : 0f), d, 0.5f) : null;
    }

    /// <summary>Clear of a gaze's cone, and nothing more to do about it.</summary>
    private static bool ClearOfGaze(IBattleNpc n, Vector3 at)
        => GazeCone(n)?.Safe(at) == true && !GazeRule.TurnToo(n.CastActionId, GameActions.FlatDistance(n.Position, at), GazeReach(n.CastActionId) + n.HitboxRadius);

    private static float GazeReach(uint actionId)
        => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(actionId)?.EffectRange ?? 0f;

    /// <summary>
    /// The nearest way out of the cone we can walk before the cast ends, clear of walls, traps and the others' areas: still
    /// in melee range if there's one.
    /// </summary>
    private Vector3? OutOfCone(IBattleNpc caster, DodgeSpot.Zone cone, Vector3 at, double left)
    {
        var steps = (float)(left - 0.5) * 6f;
        if (steps < 1f) return null;
        List<DodgeSpot.Zone> zones = [cone, .. OtherAreas(caster).Select(c => c.Zone)];
        var traps = TrapsMatter ? TrapSpots() : [];
        var sleepers = Sleepers(at);
        Vector3? Within(float reach) => DodgeSpot.AmongQuiet(at, zones, traps, TrapClearance,
            spot => GameActions.FlatDistance(at, spot) <= steps && GameActions.FlatDistance(caster.Position, spot) <= reach
                    && StraightLineClear(at, spot) && Walls.Clear(at, spot) && Navmesh.OnMesh(spot), sleepers, steps);
        return Within(caster.HitboxRadius + 2.5f) ?? Within(float.MaxValue);
    }

    private static bool IsGaze(uint actionId)
    {
        if (actionId == 0) return false;
        if (GazeIds.Contains(actionId)) return true;
        if (gazeCache.TryGetValue(actionId, out var known)) return known;
        var name = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English)
            .GetRowOrDefault(actionId)?.Name.ExtractText() ?? string.Empty;
        // Hypnotize (Deepeye, 151-155) and Foregone Gleam (Diplocaulus, 166-169) say nothing of a gaze in
        // their names: the bestiary's "gaze" warning catches them.
        var gaze = GazeWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))
                   || (Learning.Bestiary.Ability(actionId)?.Gaze ?? false);
        gazeCache[actionId] = gaze;
        return gaze;
    }

    /// <summary>Each tick inside the Palace, in or out of combat. On boss floors only the gazes VBM leaves to us.</summary>
    private void UpdateGaze(DateTime now, bool bossFloor = false)
    {
        var player = GameActions.Player;
        if (player == null || GameActions.IsDead)
        {
            EndLookAway();
            return;
        }

        var caster = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting
                        && (bossFloor ? IsBossGazeWeHandle(n.CastActionId) : IsGaze(n.CastActionId) || IsBossGazeWeHandle(n.CastActionId))
                        && Vector3.Distance(n.Position, player.Position) < 30f
                        && !ClearOfGaze(n, player.Position))
            .OrderBy(n => n.TotalCastTime - n.CurrentCastTime)
            .FirstOrDefault();

        if (caster == null)
        {
            // Out of the cone, or a moment after the cast ends: give the fight back to VBM.
            // Sooner with a circle or a line on us: that half second is what it takes to get out of it.
            if (lookingAway && (coneExit != null || now >= lookAwayUntil
                                || (lookAwayUntil - now < GazeOver && Plugin.ObjectTable.OfType<IBattleNpc>().Any(n =>
                                    GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && AreaOf(n) is { } area && !area.Safe(player.Position))))) EndLookAway();
            return;
        }

        var left = Math.Max(0, caster.TotalCastTime - caster.CurrentCastTime);
        // One that only reaches its front: out of there from the start of the cast, then back to the fight facing it.
        var known = lookingAway && gazeCaster == caster.GameObjectId;
        if (coneExit is { } going && known)
        {
            if (left > 0.4 && Navmesh.Busy && OtherAreas(caster).All(c => c.Zone.Safe(going))) return;
            EndLookAway();
            known = false;
        }
        if (!known && CastDue(caster) && GazeCone(caster) is { } cone && !cone.Safe(player.Position) && OutOfCone(caster, cone, player.Position, left) is { } side)
        {
            if (now >= coneNotedUntil)
                Note($"Floor {floor}: {ActionName(caster.CastActionId)} from the {caster.En()} only reaches its front, out of it ({left:F1}s).");
            lookingAway = true;
            gazeCaster = caster.GameObjectId;
            areaExit = null;
            coneExit = side;
            lookAwayUntil = coneNotedUntil = now + TimeSpan.FromSeconds(left + GazeStays);
            Halt("gaze", true);
            Navmesh.MoveTo(side);
            return;
        }
        // Still time to fight. Not for a cone: getting behind the caster is a longer walk.
        if (left > TurnAwayAt && !(ConeNotGaze(caster.CastActionId) && CastDue(caster)))
        {
            if (lookingAway && now >= lookAwayUntil) EndLookAway();
            return;
        }
        lookAwayUntil = now + TimeSpan.FromSeconds(left + GazeStays);
        if (known)
        {
            // The step didn't turn us, whatever stopped it: on the spot, at the last moment.
            if (!LeaveAreas(caster, player.Position) && left <= 0.6 && !ConeNotGaze(caster.CastActionId)
                && DodgeSpot.Faces(player.Position, player.Rotation, caster.Position))
                ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)player.Address)->SetRotation(
                    MathF.Atan2(player.Position.X - caster.Position.X, player.Position.Z - caster.Position.Z));
            return;
        }

        lookingAway = true;
        gazeCaster = caster.GameObjectId;
        areaExit = null;
        Halt("gaze", true);
        if (Navmesh.Busy) Navmesh.Stop();

        // Not a gaze but a cone in front of the caster (the bestiary: "get behind or get away"; the Ahriman's Level 5
        // Petrify, 131-140): turning our back does nothing. Behind it is safe, and still in melee range.
        if (ConeNotGaze(caster.CastActionId))
        {
            var fwd = new Vector3(MathF.Sin(caster.Rotation), 0, MathF.Cos(caster.Rotation));
            var back = MathF.Atan2(-fwd.X, -fwd.Z);
            Vector3? spot = null;
            foreach (var turn in new[] { 0f, 0.6f, -0.6f, 1.1f, -1.1f })
            {
                var a = back + turn;
                var candidate = caster.Position + new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * (caster.HitboxRadius + 1.5f);
                if (StraightLineClear(player.Position, candidate)) { spot = candidate; break; }
            }
            if (spot is { } behind)
            {
                Navmesh.MoveTo(behind);
                Note($"Floor {floor}: {caster.En()} is casting {ActionName(caster.CastActionId)} (a cone in front of it), getting behind it ({left:F1}s).");
                return;
            }
        }

        // Already in another monster's area: out of it, back to the gaze, does both.
        if (LeaveAreas(caster, player.Position)) return;
        var areas = OtherAreas(caster);

        // Straight away from the caster, or as close to it as walls, trap spots and the others' areas allow.
        var away = new Vector2(player.Position.X - caster.Position.X, player.Position.Z - caster.Position.Z);
        if (away.LengthSquared() < 0.01f) away = new Vector2(MathF.Sin(player.Rotation), MathF.Cos(player.Rotation)) * -1f;
        away = Vector2.Normalize(away);
        var baseAngle = MathF.Atan2(away.X, away.Y);
        Vector3? goal = null;
        // Any direction within ~80° of "straight away" still turns our back to it. Walking even 1.5 y turns the
        // character, and that's all a gaze needs: a short step keeps us next to the monster, in melee range for the fight right after.
        foreach (var len in new[] { 1.5f, 1f })
        {
            foreach (var turn in new[] { 0f, 0.5f, -0.5f, 1.0f, -1.0f, 1.4f, -1.4f })
            {
                var a = baseAngle + turn;
                var candidate = player.Position + new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * len;
                if (StraightLineClear(player.Position, candidate) && Walls.Clear(player.Position, candidate) && areas.All(z => z.Zone.Safe(candidate)))
                {
                    goal = candidate;
                    break;
                }
            }
            if (goal != null) break;
        }

        Explain($"Looking away: {caster.En()} is casting a gaze.");
        if (goal is { } g)
        {
            Navmesh.MoveTo(g);
            Note($"Floor {floor}: {caster.En()} is casting a gaze, turning away ({left:F1}s).");
        }
        else
        {
            // No clean step anywhere: turn on the spot instead, back to the caster.
            ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)player.Address)->SetRotation(baseAngle);
            Note($"Floor {floor}: {caster.En()} is casting a gaze; no safe step away, turning on the spot.");
        }
    }

    /// <summary>Where we're walking, back to the gaze, to get out of another monster's area.</summary>
    private Vector3? areaExit;

    /// <summary>What the monsters other than the one gazing are casting on the ground.</summary>
    private List<(IBattleNpc Caster, DodgeSpot.Zone Zone)> OtherAreas(IBattleNpc gazer)
        => AreasBeingCast(gazer.GameObjectId);

    /// <summary>What's being cast, and the second parts still to land.</summary>
    private List<(IBattleNpc Caster, DodgeSpot.Zone Zone)> AreasBeingCast(ulong except = 0, float spare = 0.5f)
        => [.. CastsOnTheGround(except, spare), .. ComingSecondParts(DateTime.UtcNow).Select(c => (c.Caster, c.Part.Zone(spare)))];

    private List<DodgeSpot.Zone> CastAreas(ulong except, float spare) => CastsOnTheGround(except, spare).ConvertAll(c => c.Zone);

    private List<(IBattleNpc Caster, DodgeSpot.Zone Zone)> CastsOnTheGround(ulong except, float spare)
        => Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => n.GameObjectId != except && GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && CastDue(n) && !KnownMild(n))
            .Select(n => (Caster: n, Zone: AreaOf(n, spare))).Where(c => c.Zone != null).Select(c => (c.Caster, c.Zone!.Value)).ToList();

    /// <summary>
    /// A circle, line or cone cast on us while we look away: out of it at once, only in directions that keep our back to
    /// the gaze. Waiting for the gaze to end leaves half a second. True while it walks us out.
    /// </summary>
    private bool LeaveAreas(IBattleNpc gazer, Vector3 at)
    {
        if (ConeNotGaze(gazer.CastActionId)) return false;
        var areas = OtherAreas(gazer);
        if (areas.All(c => c.Zone.Safe(at))) return false;
        if (areaExit is { } going && Navmesh.Busy && areas.All(c => c.Zone.Safe(going))) return true;
        var exit = DodgeSpot.Among(at, areas.ConvertAll(c => c.Zone), TrapsMatter ? TrapSpots() : [], TrapClearance,
            spot => DodgeSpot.BackTo(gazer.Position, at, spot) && Walls.Clear(at, spot) && Navmesh.OnMesh(spot));
        if (exit is not { } goal) return false;
        var first = areaExit == null;
        areaExit = goal;
        Navmesh.MoveTo(goal);
        if (first)
        {
            var worst = areas.First(c => !c.Zone.Safe(at)).Caster;
            Note($"Floor {floor}: {ActionName(worst.CastActionId)} from the {worst.En()} is on us too, out of it with our back to the gaze.");
        }
        return true;
    }

    private static readonly Dictionary<uint, bool> coneCache = [];

    /// <summary>A petrifying cone in front of the caster, not a gaze: the bestiary says get behind or away, not look away.</summary>
    private static bool ConeNotGaze(uint actionId)
    {
        if (coneCache.TryGetValue(actionId, out var known)) return known;
        var name = ActionName(actionId);
        var note = Learning.Bestiary.Ability(actionId)?.Note ?? string.Empty;
        var cone = name.Equals("Level 5 Petrify", StringComparison.OrdinalIgnoreCase)
                   || (note.Contains("get behind", StringComparison.OrdinalIgnoreCase) && !note.Contains("look away", StringComparison.OrdinalIgnoreCase));
        coneCache[actionId] = cone;
        return cone;
    }

    private void EndLookAway()
    {
        if (!lookingAway) return;
        lookingAway = false;
        gazeCaster = 0;
        coneExit = null;
        if (Navmesh.Busy) Navmesh.Stop();
        Halt("gaze", false);
    }
}
