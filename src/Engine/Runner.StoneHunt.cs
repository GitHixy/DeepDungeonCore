using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// After a Petrification: from one stone monster to the next, a hit each, until it wears off. Resting, waiting for a
/// defensive and pulling with care all wait: nothing on the floor can act.
/// </summary>
public sealed partial class Runner
{
    private const float StoneSearch = 60f;
    private bool huntingStone;
    private DateTime stoneNotedFor = DateTime.MinValue;

    /// <summary>Seconds the floor's monsters stay stone.</summary>
    private double StoneLeft(DateTime now)
        => pomanderLastUsed.TryGetValue(Pomander.Petrification, out var at) && at >= floorStart
            ? Math.Max(0, StoneRule.Lasts - (now - at).TotalSeconds) : 0;

    /// <summary>Between fights: true while going to the next stone monster.</summary>
    private bool HuntStone(DateTime now, IPlayerCharacter player)
    {
        var left = StoneLeft(now);
        var next = left <= 0 || Snap.PassageActive || Snap.IsBossFloor || GameActions.Transformed || !Vbm.HasFocusPreset
                   || !(CanPullFromRange(player) || GameActions.HasRangedPull) ? null : NextStone(player.Position, left);
        if (next == null)
        {
            if (huntingStone) { huntingStone = false; EndLure(); }
            return false;
        }

        ReleaseRecoveryHold();
        EndSeek();
        EndLookout();
        EndDrop(retry: true);
        if (!huntingStone && lureTarget != 0) EndLure();
        huntingStone = true;
        if (GameActions.HpRatio < 0.5f) DrinkInstant(now, "between stone monsters");
        UpdateTrapAvoidance(now);
        if (Lure(now, player, next, $"stone for {left:F0} s more") == LureState.Failed) lureFailed.Add(next.GameObjectId);
        return true;
    }

    /// <summary>The closest one we reach in time, the one we're going to first.</summary>
    private IBattleNpc? NextStone(Vector3 from, double left)
    {
        var there = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsTargetable && n.CurrentHp > 0 && !lureFailed.Contains(n.GameObjectId)
                        && Math.Abs(n.Position.Y - from.Y) < 6f && Vector3.Distance(n.Position, from) < StoneSearch).ToList();
        NoteStoneTime(there, left);
        return there.FirstOrDefault(n => huntingStone && n.GameObjectId == lureTarget)
               ?? there.Where(n => StoneRule.InTime(WalkDistance(n, from), GameActions.RangedPullReach, left))
                   .OrderBy(n => WalkDistance(n, from)).FirstOrDefault();
    }

    /// <summary>Once a Petrification: how long the game itself says they stay stone.</summary>
    private void NoteStoneTime(System.Collections.Generic.List<IBattleNpc> near, double left)
    {
        var used = pomanderLastUsed[Pomander.Petrification];
        if (stoneNotedFor == used || near.Count == 0) return;
        stoneNotedFor = used;
        var stone = near.SelectMany(n => n.StatusList).Where(s => s.GameData.ValueNullable?.Name.ExtractText().Contains("Petrif", StringComparison.OrdinalIgnoreCase) == true)
            .Select(s => s.RemainingTime).DefaultIfEmpty(0f).Max();
        Plugin.Log.Info("Floor {Floor}: {Count} monsters near, stone for {Left:F0} s by our count, {Game:F0} s by the game's", floor, near.Count, left, stone);
    }
}
