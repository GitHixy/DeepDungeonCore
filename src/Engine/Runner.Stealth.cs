using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Monsters that aggro on sound only notice you running nearby, not walking (Maygi's PotD handbook).
/// Near one of them we walk; back to running once it's behind us, or as soon as a fight calls for it.
/// Also: a Sasquatch that ate its Ripe Banana hits for ~7K, never worth a pull.
/// </summary>
public sealed unsafe partial class Runner
{
    /// <summary>Sound-aggro monsters by name and the floors where they are sound-aggro.</summary>
    private static readonly (string Name, int From, int To)[] SoundAggro =
    [
        ("Yarzon", 1, 10), ("Sprite", 1, 10),
        ("Dullahan", 21, 30), ("Skatene", 21, 30),
        ("Hecteyes", 31, 40),
        ("Bhoot", 41, 50), ("Keeper", 41, 50),
        ("Wamouracampa", 81, 90), ("Worm", 81, 90), ("Crawler", 81, 90),
        ("Keeper", 91, 100),
        ("Yarzon", 101, 110), ("Sprite", 101, 110),
        ("Slime", 111, 120), ("Seedling", 111, 120), ("Salamander", 111, 120), ("Nanka", 111, 120),
        ("Dullahan", 121, 130), ("Skatene", 121, 130),
        ("Hecteyes", 131, 140),
        ("Bhoot", 141, 150), ("Keeper", 141, 150),
        ("Wamouracampa", 181, 190), ("Worm", 181, 190), ("Crawler", 181, 190),
        ("Trap", 191, 200), ("Keeper", 191, 200),
    ];

    private bool walkingByUs;
    private DateTime lastSneakCheck = DateTime.MinValue;

    private void SneakPastSoundAggro(DateTime now)
    {
        var player = GameActions.Player;
        var calm = !GameActions.InCombat || (player != null && WalkRule.InAFight(GameActions.HpRatio,
            dodgeHeld || steppingOut || coverHeld || dragHeld || lureTarget != 0, SomeoneCasting(player)));
        // Never late for a dodge: running again doesn't wait for the next look around.
        if (walkingByUs && !calm)
        {
            SetWalking(false);
            return;
        }
        if (now - lastSneakCheck < TimeSpan.FromMilliseconds(300)) return;
        lastSneakCheck = now;
        var want = false;
        if (player != null && calm && floor > 0 && !Snap.IsBossFloor && !InKillForm && !TankPacks)
        {
            // Not the one we're going for: walking slowly to a monster we're about to attack makes no sense.
            var going = Plugin.TargetManager.Target?.GameObjectId ?? 0;
            want = Plugin.ObjectTable.OfType<IBattleNpc>().Any(n =>
                GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && n.TargetObjectId != player.GameObjectId && !InFight(n)
                && n.GameObjectId != going && n.GameObjectId != lureTarget
                && Vector3.Distance(n.Position, player.Position) < 14f + n.HitboxRadius
                && (SoundAggro.Any(s => floor >= s.From && floor <= s.To && n.En().Contains(s.Name, StringComparison.OrdinalIgnoreCase))
                    || Learning.Bestiary.Get(n.NameId, floor)?.Aggro == "Sound"));
        }
        SetWalking(want);
    }

    private static bool SomeoneCasting(IGameObject player)
        => Plugin.ObjectTable.OfType<IBattleNpc>().Any(n => GameActions.IsEnemy(n) && !n.IsDead && n.IsCasting && Vector3.Distance(n.Position, player.Position) < 40f);

    private void SetWalking(bool on)
    {
        var control = FFXIVClientStructs.FFXIV.Client.Game.Control.Control.Instance();
        if (control == null) return;
        if (on && !walkingByUs)
        {
            if (control->IsWalking) return; // the player walks already: not ours to undo
            control->IsWalking = true;
            walkingByUs = true;
            Plugin.Log.Debug("Floor {Floor}: walking past a sound-aggro monster", floor);
        }
        else if (!on && walkingByUs)
        {
            control->IsWalking = false;
            walkingByUs = false;
        }
    }

    private static bool IsBuffedSasquatch(IBattleNpc n)
    {
        if (!n.En().Contains("Sasquatch", StringComparison.OrdinalIgnoreCase)) return false;
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
        return n.StatusList.Any(st => st.StatusId != 0
                                      && (sheet.GetRowOrDefault(st.StatusId)?.Name.ExtractText() ?? "").Contains("Banana", StringComparison.OrdinalIgnoreCase));
    }
}
