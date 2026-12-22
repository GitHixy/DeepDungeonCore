using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Game;
using Dalamud.Game.ClientState.Objects.Types;

namespace AutoPalace.Engine;

/// <summary>
/// Dark Knight: Abyssal Drain is its only big AoE heal (a heal per target hit), and it shares its 60s recast with Carve
/// and Spit. VBM's xan DRK only drains with 3+ targets after 10s of combat and spends the recast on Carve and Spit
/// otherwise, whatever our HP. So on its
/// "Carve" track the recast is kept as a heal, and the drain goes out when HP is low with monsters on us.
/// </summary>
public sealed partial class Runner
{
    private const string DrkModule = "BossMod.Autorotation.xan.DRK";
    private const uint AbyssalDrainId = 3641;
    private string? drainMode;
    private DateTime lastDrainTick = DateTime.MinValue;

    private void ManageAbyssalDrain(DateTime now)
    {
        if (now - lastDrainTick < TimeSpan.FromSeconds(0.5)) return;
        lastDrainTick = now;
        var player = GameActions.Player;
        string? want = null;
        var why = string.Empty;
        if (player != null && GameActions.JobAbbreviation == "DRK" && GameActions.InCombat && !GameActions.IsDead
            && GameActions.Unlocked(AbyssalDrainId))
        {
            var onUs = Plugin.ObjectTable.OfType<IBattleNpc>()
                .Count(n => GameActions.IsEnemy(n) && !n.IsDead && n.CurrentHp > 0 && InFight(n)
                            && Vector3.Distance(n.Position, player.Position) < 20f);
            var hp = GameActions.HpRatio;
            // Under about half HP with two or more on us: at high HP most of the heal is lost, so it's kept for when it counts.
            if (onUs >= 2 && hp < 0.55f) (want, why) = ("ForceDrain", $"{onUs} on us at HP {hp:P0}");
            else if (onUs >= 1 && hp < 0.45f) (want, why) = ("ForceDrain", $"HP {hp:P0}");
            else if (!Snap.IsBossFloor) (want, why) = ("Delay", "kept as a heal");
        }
        if (want == drainMode) return;
        var ok = false;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
        {
            if (want == null) Vbm.ClearTransient(preset, DrkModule, "Carve");
            else ok |= Vbm.SetTransient(preset, DrkModule, "Carve", want);
        }
        if (want != null && !ok)
        {
            Plugin.Log.Debug("Floor {Floor}: VBM wouldn't take {Mode} on the DRK Carve track", floor, want);
            return;
        }
        drainMode = want;
        if (want == "ForceDrain") Plugin.Log.Info("Floor {Floor}: Abyssal Drain next ({Why}).", floor, why);
        else Plugin.Log.Debug("Floor {Floor}: Carve track {Mode} {Why}", floor, want ?? "automatic", why);
    }

    private void EndDrainControl()
    {
        if (drainMode == null) return;
        foreach (var preset in new[] { Config.VbmPreset, Ipc.Vbm.FocusName(Config.VbmPreset) })
            Vbm.ClearTransient(preset, DrkModule, "Carve");
        drainMode = null;
    }
}
