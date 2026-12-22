using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Game;
using AutoPalace.Learning;

namespace AutoPalace.Engine;

/// <summary>A move a monster on us uses a set time into the fight (blow-ups, enrages, draw-ins), for the overlay.</summary>
public readonly record struct SkillTimer(string Monster, string Skill, double Left, bool Witched, double Total);

/// <summary>
/// The overlay's countdowns: every
/// monster in the fight with a move the bestiary times from the pull, and how long until it comes.
/// </summary>
public sealed partial class Runner
{
    private DateTime lastTimersAt = DateTime.MinValue;

    public IReadOnlyList<SkillTimer> SkillTimers { get; private set; } = [];

    /// <summary>Seconds from a boss hornet's spawn to its Final Sting cast (measured on floor 120 at 25-29).</summary>
    private const double BossStingAt = 26;

    private void UpdateSkillTimers(DateTime now)
    {
        if (now - lastTimersAt < TimeSpan.FromSeconds(0.25)) return;
        lastTimersAt = now;
        var player = GameActions.Player;
        if (player == null || !GameActions.InCombat || GameActions.IsDead)
        {
            if (SkillTimers.Count > 0) SkillTimers = [];
            return;
        }
        var list = new List<SkillTimer>();
        foreach (var n in TrackFightTimes(now, player))
        {
            var witchedNow = n.StatusList.Any(st => Ids.Disabling.Contains(st.StatusId));
            // Hornets' Final Sting comes every 22 s, not once (Runner.Hornet), and the bestiary times it only for some of
            // them (none for Kirtimukha's): every hornet gets the repeating countdown, from when it joined the fight.
            if (IsRepeatingStinger(n))
            {
                var since = SecondsInFight(n, now);
                // A boss's hornets (Spurge, Kirtimukha) keep another clock: a pair comes every 58 s and Final Sting
                // starts 25-29 s after the pair spawns, once (it dies of it).
                var left = Snap.IsBossFloor ? BossStingAt - since : StingEvery - since % StingEvery;
                if (left > -2) list.Add(new SkillTimer(n.En(), "Final Sting", left, witchedNow, Snap.IsBossFloor ? BossStingAt : StingEvery));
                continue;
            }
            var beast = Bestiary.Get(n.NameId, floor);
            if (beast == null) continue;
            var into = SecondsInFight(n, now);
            var witched = n.StatusList.Any(st => Ids.Disabling.Contains(st.StatusId));
            foreach (var a in beast.Abilities.Where(a => a.AfterPullSeconds > 0))
            {
                var left = a.AfterPullSeconds - into;
                if (left < -2) continue;
                var skill = a.ActionId != 0 ? ActionName(a.ActionId) : "";
                list.Add(new SkillTimer(n.En(), skill.Length > 0 ? skill : "its timed move", left, witched, a.AfterPullSeconds));
            }
        }
        SkillTimers = list.OrderBy(t => t.Left).ToList();
    }
}
