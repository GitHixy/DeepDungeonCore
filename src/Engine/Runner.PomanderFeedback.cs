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
        Plugin.ChatGui.LogMessage += OnHoardLogMessage;
        Plugin.ToastGui.ErrorToast += OnPomanderErrorToast;
    }

    private void UnhookPomanderFeedback()
    {
        Plugin.ChatGui.LogMessage -= OnPomanderLogMessage;
        Plugin.ChatGui.LogMessage -= OnOvercapLogMessage;
        Plugin.ChatGui.LogMessage -= OnHoardLogMessage;
        Plugin.ToastGui.ErrorToast -= OnPomanderErrorToast;
    }

    /// <summary>Only what arrives while a pomander request is pending counts as its answer.</summary>
    private bool AwaitingPomanderReply => pomanderPending.Count > 0;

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
