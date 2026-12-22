using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Gazes (Stone Gaze, Mysterious Light and the like) petrify whoever faces the caster when the
/// cast ends. VBM's AI keeps facing its target to attack, so for the length of the cast it's held
/// and we walk a few yards straight away from the caster: walking turns the character's back to it.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>Gaze actions known by id; anything whose English name says "Gaze" counts too.</summary>
    private static readonly HashSet<uint> GazeIds = [6351, 6356, 6953];

    private static readonly string[] GazeWords = ["Gaze", "Mysterious Light", "Evil Eye", "Petrif"];

    private static readonly Dictionary<uint, bool> gazeCache = [];

    /// <summary>
    /// Boss gazes VBM's boss modules leave to us. Floor 50, Edda Blackbosom's Cold Feet: facing her
    /// when it ends gives Hysteria, which runs us around (doesn't kill, wastes the fight's time).
    /// </summary>
    private static readonly string[] BossGazeNames = ["Cold Feet"];

    private static bool IsBossGazeWeHandle(uint actionId)
    {
        var name = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English)
            .GetRowOrDefault(actionId)?.Name.ExtractText() ?? string.Empty;
        return BossGazeNames.Any(w => name.Equals(w, StringComparison.OrdinalIgnoreCase));
    }

    private static HashSet<string>? bestiaryGazeNames;

    /// <summary>English names of the moves the bestiary tags "gaze".</summary>
    private static HashSet<string> BestiaryGazeNames()
    {
        if (bestiaryGazeNames is { Count: > 0 } known) return known;
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in Learning.Bestiary.AllAbilities().Where(a => a.Gaze))
        {
            var n = sheet.GetRowOrDefault(a.ActionId)?.Name.ExtractText();
            if (!string.IsNullOrEmpty(n)) names.Add(n);
        }
        return bestiaryGazeNames = names;
    }

    private bool lookingAway;
    private DateTime lookAwayUntil = DateTime.MinValue;
    private ulong gazeCaster;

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
                   || (Learning.Bestiary.Ability(actionId)?.Gaze ?? false)
                   // The cast can carry another id than the bestiary's for the same move (the Orthos Mirrorknight's
                   // Knowing Gleam, a 20 s stun): the name settles it.
                   || (name.Length > 0 && BestiaryGazeNames().Contains(name));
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
                        && Vector3.Distance(n.Position, player.Position) < 30f)
            .OrderBy(n => n.TotalCastTime - n.CurrentCastTime)
            .FirstOrDefault();

        if (caster == null)
        {
            // A moment after the cast ends, give the fight back to VBM.
            if (lookingAway && now >= lookAwayUntil) EndLookAway();
            return;
        }

        var left = Math.Max(0, caster.TotalCastTime - caster.CurrentCastTime);
        lookAwayUntil = now + TimeSpan.FromSeconds(left + 0.6);
        if (lookingAway && gazeCaster == caster.GameObjectId) return;

        lookingAway = true;
        gazeCaster = caster.GameObjectId;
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

        // Straight away from the caster, or as close to it as the trap spots allow.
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
                if (StraightLineClear(player.Position, candidate))
                {
                    goal = candidate;
                    break;
                }
            }
            if (goal != null) break;
        }

        if (goal is { } g)
        {
            Navmesh.MoveTo(g);
            Note($"Floor {floor}: {caster.En()} is casting a gaze, turning away ({left:F1}s).");
        }
        else
        {
            // No clean step anywhere: turn on the spot instead, back to the caster.
            ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)player.Address)->SetRotation(baseAngle);
            Note($"Floor {floor}: {caster.En()} is casting a gaze; no trap-free way to step away, turning on the spot.");
        }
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
        if (Navmesh.Busy) Navmesh.Stop();
        Halt("gaze", false);
    }
}
