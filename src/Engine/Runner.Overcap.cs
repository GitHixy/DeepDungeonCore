using AutoPalace.Dungeons;
using System;
using AutoPalace.Game;
using Dalamud.Game.Chat;

namespace AutoPalace.Engine;

/// <summary>
/// A gold coffer holding a pomander we already have 3 of: "You return the pomander to the coffer.
/// You cannot carry any more of that item." (log #7222). The coffer stays. Using one of ours and
/// opening it again is a free use: we end up at 3 again. VBM remembers the coffer and leaves it
/// alone while we're at 3, and goes back to it once we're at 2.
/// So the stack is kept full until the wall (no using one early "to make room") and spent only
/// when a coffer actually has another one.
/// </summary>
public sealed partial class Runner
{
    private const uint PomanderOvercapLog = 7222;

    private Pomander overcap = Pomander.None;
    private DateTime overcapAt = DateTime.MinValue;
    /// <summary>When a full stack was left in its coffer (nothing gained by using one): stop going back to it.</summary>
    private DateTime overcapLeftAt = DateTime.MinValue;

    private void OnOvercapLogMessage(ILogMessage message)
    {
        if (message.LogMessageId != PomanderOvercapLog) return;
        try
        {
            if (!message.TryGetIntParameter(0, out var id) || id <= 0) return;
            // The message names the item by its DeepDungeonItem row.
            var item = Dungeon.Current.ItemOfRow((uint)id);
            if (item == Pomander.None) return;
            overcap = item;
            overcapAt = DateTime.UtcNow;
            Plugin.Log.Info("Floor {Floor}: the coffer holds a {Pomander} and we have 3: using one to take it", floor, overcap);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read the pomander overcap message");
        }
    }

    /// <summary>Use one of the full stack, so the coffer can be opened again.</summary>
    private void UseOvercapPomander(DateTime now)
    {
        if (overcap == Pomander.None) return;
        var p = overcap;
        // Stale (VBM went elsewhere, or the floor changed): forget it.
        if (now - overcapAt > TimeSpan.FromSeconds(60) || Snap.Count(p) < 3)
        {
            overcap = Pomander.None;
            return;
        }
        if (GameActions.InCombat || GameActions.IsDead || GameActions.HasStatus(Ids.Transfigured)) return;
        // Nothing to gain: a transformation, Witching, Petrification or Storms out of combat would just be burnt (Storms' HP loss
        // comes back out of combat), and a second Raising is refused while one is armed. The coffer stays for later.
        // Alteration never: a mimic or a mandragora on the next floor is nothing we want.
        if (Array.IndexOf(Dungeon.Current.Transformations, p) >= 0 || p is Pomander.Witching or Pomander.Alteration or Pomander.Storms or Pomander.Petrification
            || (p == Pomander.Raising && (raisingArmed || GameActions.HasStatusNamed("Raising"))))
        {
            Plugin.Log.Debug("Floor {Floor}: {Pomander} at 3, nothing gained by using one: coffer left", floor, p);
            overcapLeftAt = now;
            overcap = Pomander.None;
            return;
        }
        if (UsePomanderTracked(p, now))
        {
            Note($"Floor {floor}: {Palace.Name(p)} used to take the coffer's one (we had 3).");
            overcap = Pomander.None;
        }
    }
}
