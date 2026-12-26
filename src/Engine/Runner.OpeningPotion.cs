using AutoPalace.Dungeons;
using System;
using System.Collections.Generic;
using System.Linq;
using AutoPalace.Game;
using AutoPalace.Learning;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// The dungeon potion (Sustaining, Orthos...) is a regen: the sooner it goes in, the more it heals, and the Palace drops
/// them by the hundred. So against a dangerous monster (one that hurt us, or one the bestiary
/// flags) the bot drinks at the start of the fight, not when HP is already low; against a boss or
/// three or more monsters at once, a new one each time the last regen wears off.
/// </summary>
public sealed partial class Runner
{
    /// <summary>
    /// Rehabilitation, the dungeon potion's 30 s regen: every deep dungeon's potion gives it, each under its own
    /// status id (the Palace's is 648), so it's recognised by its English name too.
    /// </summary>
    private const uint PotionRegen = 648;

    private static float PotionRegenLeft => GameActions.PotionRegenLeft(PotionRegen);

    private static bool PotionRegenOn => PotionRegenLeft > 0;

    /// <summary>
    /// Potions that only come from the vendor (Eureka Orthos: 20 a fragment, none in coffers): the optional ones,
    /// opening a fight and keeping a regen up, wait until the fight has really hurt. The last ditch and the brace
    /// before a known big hit don't change. On the deep floors, when too few are left to last to the boss.
    /// </summary>
    private bool ScarcePotions => !Dungeon.Current.PotionsDrop
                                  && (floor < Dungeon.Current.PotionsSoonerFrom || !PotionRule.Enough(PotionsLeft, FloorsToBoss));

    private static int PotionsLeft => GameActions.ItemCount(Dungeon.Current.PotionItem);

    /// <summary>Floors of this set before its boss, this one included.</summary>
    private int FloorsToBoss => (10 - floor % 10) % 10;

    /// <summary>The HP line under which an optional potion goes in: the Palace's, the scarce one, or what the ones left allow.</summary>
    private float PotionLine(float palace, float scarce)
        => Dungeon.Current.PotionsDrop ? palace
            : floor < Dungeon.Current.PotionsSoonerFrom ? scarce
            : PotionRule.Line(palace, scarce, PotionsLeft, FloorsToBoss);
    private readonly HashSet<ulong> openedWithPotion = [];
    private DateTime lastOpeningCheck = DateTime.MinValue;

    private void OpeningPotion(DateTime now)
    {
        if (!GameActions.InCombat || GameActions.IsDead) return;
        if (now - lastOpeningCheck < TimeSpan.FromSeconds(0.5)) return;
        lastOpeningCheck = now;
        var player = GameActions.Player;
        if (player == null || GameActions.HasStatus(Ids.Anointed)) return;

        // Boss fights: the regen kept running, a new one when the last wears off (the potion's Rehabilitation, 648),
        // but only once the boss has taken a fifth off us: drunk at 86-97% it kept the potion on its recast the whole
        // fight, with nothing to drink when HP really went.
        if (Snap.IsBossFloor && bossEngaged)
        {
            if (!PotionRegenOn && GameActions.HpRatio < PotionLine(0.8f, 0.55f) && GameActions.ItemStatus(Dungeon.Current.PotionItem) == 0)
                TryPotion(now, "boss fight, regen worn off");
            return;
        }

        var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
            .Where(n => GameActions.IsEnemy(n) && !n.IsDead && n.TargetObjectId == player.GameObjectId
                        && (n.StatusFlags & StatusFlags.InCombat) != 0)
            .ToList();
        if (onUs.Count == 0) return;

        // Three or more on us: like a boss, the regen kept running for as long as the pack lasts.
        // Two: the same once they've taken a tenth off us (floors 40-49: 45 found, 4 drunk; plenty).
        // Scarce: half HP with a pack, 45% with two (at 70% a Warrior's own heals cover it: 17 drunk in an hour,
        // three on floor 2, emptied a 20-stack before floor 30).
        if ((onUs.Count >= 3 && GameActions.HpRatio < PotionLine(1.01f, 0.5f))
            || (onUs.Count == 2 && GameActions.HpRatio < PotionLine(0.9f, 0.45f))
            || (onUs.Count == 1 && floor >= Dungeon.Current.HardAloneFrom && GameActions.HpRatio < PotionLine(0.55f, 0.45f)))
        {
            if (!PotionRegenOn && GameActions.ItemStatus(Dungeon.Current.PotionItem) == 0)
                TryPotion(now, $"{onUs.Count} enemies on us, regen worn off");
            return;
        }

        // Opening on a dangerous one at full HP: only where potions are plentiful; scarce, once it has hurt.
        if (GameActions.HpRatio >= PotionLine(1.01f, 0.5f)) return;
        var dangerous = onUs.FirstOrDefault(n => !openedWithPotion.Contains(n.GameObjectId)
                                                 && (Brain.IsDangerous(n.BaseId) || Bestiary.IsDangerous(n.NameId, floor)));
        if (dangerous == null) return;
        var why = $"{dangerous.En()} is dangerous";

        // Already regenerating from the last one: this fight is covered.
        if (PotionRegenOn) { foreach (var n in onUs) openedWithPotion.Add(n.GameObjectId); return; }
        if (TryPotion(now, $"opening: {why}"))
            foreach (var n in onUs) openedWithPotion.Add(n.GameObjectId);
    }
}
