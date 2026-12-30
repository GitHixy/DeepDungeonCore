using System;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.Text.SeStringHandling;
using Lumina.Excel.Sheets;

namespace AutoPalace.Engine;

/// <summary>
/// Listens to what the game answers when a pomander is asked for. Refusals used to be silent to us
/// (only "the count didn't go down"); the game does say why, in the log or as a red toast.
/// </summary>
public sealed partial class Runner
{
    /// <summary>The last thing the game said after a pomander request, with when.</summary>
    private (string Text, uint LogId, DateTime At) pomanderReply = ("", 0, DateTime.MinValue);

    private void HookPomanderFeedback()
    {
        Plugin.ChatGui.LogMessage += OnPomanderLogMessage;
        Plugin.ChatGui.LogMessage += OnOvercapLogMessage;
        Plugin.ChatGui.LogMessage += OnHiddenLogMessage;
        Plugin.ChatGui.LogMessage += OnStoneFullLogMessage;
        Plugin.ChatGui.LogMessage += OnHoardLogMessage;
        Plugin.ChatGui.LogMessage += OnMissingItemLogMessage;
        Plugin.ToastGui.ErrorToast += OnPomanderErrorToast;
    }

    private void UnhookPomanderFeedback()
    {
        Plugin.ChatGui.LogMessage -= OnPomanderLogMessage;
        Plugin.ChatGui.LogMessage -= OnOvercapLogMessage;
        Plugin.ChatGui.LogMessage -= OnHiddenLogMessage;
        Plugin.ChatGui.LogMessage -= OnStoneFullLogMessage;
        Plugin.ChatGui.LogMessage -= OnHoardLogMessage;
        Plugin.ChatGui.LogMessage -= OnMissingItemLogMessage;
        Plugin.ToastGui.ErrorToast -= OnPomanderErrorToast;
    }

    /// <summary>Only what arrives while a pomander request is pending counts as its answer.</summary>
    private bool AwaitingPomanderReply => pomanderPending.Count > 0;

    private void OnHiddenLogMessage(ILogMessage message)
    {
        const uint outOfSight = 562;
        if (message.LogMessageId != outOfSight || !Snap.InPalace || Game.GameActions.Player is not { } me || Plugin.TargetManager.Target is not { } target) return;
        hidden.Told(target.GameObjectId, new(me.Position.X, me.Position.Z), DateTime.UtcNow);
    }

    private void OnPomanderLogMessage(ILogMessage message)
    {
        if (!AwaitingPomanderReply) return;
        try
        {
            var row = Plugin.DataManager.GetExcelSheet<LogMessage>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(message.LogMessageId);
            var text = row?.Text.ExtractText() ?? "";
            // Only refusals: "cannot", "unable", "already" and the like.
            if (!LooksLikeRefusal(text)) return;
            pomanderReply = (text, message.LogMessageId, DateTime.UtcNow);
            Plugin.Log.Info("Floor {Floor}: the game says, about the pomander: \"{Text}\" (log #{Id})", floor, text, message.LogMessageId);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read a log message");
        }
    }

    private void OnPomanderErrorToast(ref SeString message, ref bool isHandled)
    {
        if (!AwaitingPomanderReply) return;
        var text = message.TextValue;
        pomanderReply = (text, 0, DateTime.UtcNow);
        Plugin.Log.Info("Floor {Floor}: the game says, about the pomander: \"{Text}\" (toast)", floor, text);
    }

    private DateTime lastMissingItemLog = DateTime.MinValue;

    /// <summary>
    /// "You do not have that item.": something asked for an item that isn't in the bag (VBM's own potion use with
    /// none left, or ours). Logged with what was going on and what we last used, so the source shows.
    /// </summary>
    private void OnMissingItemLogMessage(ILogMessage message)
    {
        try
        {
            var text = Plugin.DataManager.GetExcelSheet<LogMessage>(Dalamud.Game.ClientLanguage.English)
                .GetRowOrDefault(message.LogMessageId)?.Text.ExtractText() ?? "";
            if (!text.Contains("do not have", StringComparison.OrdinalIgnoreCase)) return;
            var now = DateTime.UtcNow;
            if (now - lastMissingItemLog < TimeSpan.FromSeconds(5)) return;
            lastMissingItemLog = now;
            Plugin.Log.Info("Floor {Floor}: the game says \"{Text}\" (log #{Id}) at HP {Hp:P0}, {Step}, in combat {Combat}; "
                            + "{Potion} {Count} in bag, ours last {PotionAgo:F0}s ago, instant {InstantAgo:F0}s ago",
                floor, text, message.LogMessageId, Game.GameActions.HpRatio, Step, Game.GameActions.InCombat,
                Dungeons.Dungeon.Current.PotionName, Game.GameActions.ItemCount(Dungeons.Dungeon.Current.PotionItem),
                (now - lastPotion).TotalSeconds, (now - lastInstantPotion).TotalSeconds);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read a log message");
        }
    }

    private static bool LooksLikeRefusal(string text)
    {
        var t = text.ToLowerInvariant();
        return new[] { "cannot", "unable", "already", "not available", "can't", "no effect", "while" }.Any(t.Contains);
    }

    /// <summary>The game's reason for the refusal of a pomander asked for at <paramref name="askedAt"/>, if it gave one.</summary>
    private string? PomanderRefusalReason(DateTime askedAt)
        => pomanderReply.At >= askedAt.AddMilliseconds(-200) && pomanderReply.Text.Length > 0 ? pomanderReply.Text : null;

    /// <summary>
    /// "Already in effect" means there's nothing to fix: count it as done so it isn't asked again.
    /// Anything else is a real refusal, retried as before.
    /// </summary>
    private static bool MeansAlreadyActive(string reason)
    {
        var t = reason.ToLowerInvariant();
        return t.Contains("already") || t.Contains("same effect") || t.Contains("in effect");
    }
}
