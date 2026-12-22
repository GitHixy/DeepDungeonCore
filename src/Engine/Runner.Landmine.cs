using AutoPalace.Dungeons;
using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Floors 171-179 (Maygi's handbook): "use Sight to reveal the landmines, which you can use to speed up your kills
/// massively". A landmine takes 80% of the current HP of everything around it: with two or more monsters following
/// us in melee, walk onto a revealed one close by and they lose most of their HP at once. Our own 80% of current HP
/// can't KO, but leaves us low with a pack on us, so only from 85% HP up, out of every dodge, and with nothing that
/// can one-shot us in the fight. The walk is short and straight, with no other revealed trap near the line.
/// </summary>
public sealed partial class Runner
{
    // The first of the revealed traps (Dungeon.Current.TrapObjects); its name ("landmine" on English clients) is checked too.
    private const uint LandmineTrap = 2007182;
    private ulong mineTarget;
    private DateTime mineSince = DateTime.MinValue;
    private DateTime mineNextLook = DateTime.MinValue;

    private void UseLandmine(DateTime now)
    {
        if (floor is < 171 or > 179 || Run?.Kind != RunKind.Title)
        {
            EndMine();
            return;
        }
        var player = GameActions.Player;
        if (player == null || !GameActions.InCombat || GameActions.IsDead || dodgeHeld || lookingAway
            || GameActions.HasStatus(Ids.Transfigured))
        {
            EndMine();
            return;
        }

        var mine = mineTarget == 0 ? null : Plugin.ObjectTable.FirstOrDefault(o => o.GameObjectId == mineTarget);
        if (mineTarget != 0)
        {
            // Gone (it went off) or taking too long: VBM back on.
            if (mine == null || now - mineSince > TimeSpan.FromSeconds(10))
            {
                if (mine == null) Note($"Floor {floor}: landmine set off under the pack.");
                EndMine();
                return;
            }
            if (!Navmesh.Busy) Navmesh.MoveTo(mine.Position);
            return;
        }

        if (now < mineNextLook) return;
        mineNextLook = now.AddSeconds(2);
        if (GameActions.HpRatio < 0.85f) return;
        var fight = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && InFight(n))
            .ToList();
        // Two or more, all close (they follow us onto it), none that could finish us at 20% HP, and enough HP left in
        // them for the blast to matter.
        if (fight.Count < 2 || fight.Any(n => Vector3.Distance(n.Position, player.Position) > 6f || Brain.IsDangerous(n.BaseId))
            || fight.Sum(n => n.MaxHp > 0 ? (float)n.CurrentHp / n.MaxHp : 0) < 1.2f) return;
        var traps = Plugin.ObjectTable.Where(o => Dungeon.Current.TrapObjects.Contains(o.BaseId)).ToList();
        var pick = traps
            .Where(o => (o.BaseId == LandmineTrap || o.En().Contains("landmine", StringComparison.OrdinalIgnoreCase))
                        && !o.En().Contains("trap", StringComparison.OrdinalIgnoreCase) && Math.Abs(o.Position.Y - player.Position.Y) < 2f
                        && Vector3.Distance(o.Position, player.Position) < 15f
                        && !traps.Any(t => t.GameObjectId != o.GameObjectId && NearSegment(t.Position, player.Position, o.Position, 3f)))
            .OrderBy(o => Vector3.Distance(o.Position, player.Position))
            .FirstOrDefault();
        if (pick == null) return;
        mineTarget = pick.GameObjectId;
        mineSince = now;
        Note($"Floor {floor}: {fight.Count} on us and a landmine {Vector3.Distance(pick.Position, player.Position):F0} y away: walking onto it.");
        Halt("landmine", true);
        Navmesh.MoveTo(pick.Position);
    }

    private static bool NearSegment(Vector3 p, Vector3 a, Vector3 b, float radius)
    {
        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
        var ap = new Vector2(p.X - a.X, p.Z - a.Z);
        var len = ab.LengthSquared();
        var t = len > 0 ? Math.Clamp(Vector2.Dot(ap, ab) / len, 0f, 1f) : 0f;
        return Vector2.Distance(new Vector2(a.X, a.Z) + ab * t, new Vector2(p.X, p.Z)) < radius;
    }

    private void EndMine()
    {
        if (mineTarget == 0) return;
        mineTarget = 0;
        if (Navmesh.Busy) Navmesh.Stop();
        Halt("landmine", false);
    }
}
