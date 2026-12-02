using System;
using System.Collections.Generic;
using System.Linq;

namespace RiveTT.Tools.Project;

/// <summary>Reports the attempted response separately from Revit's acceptance.</summary>
internal sealed class DialogAnswerAttempt
{
    public string dialogId { get; private init; } = "";
    public bool isTaskDialog { get; private init; }
    public int? answeredWith { get; private init; }
    public string reason { get; private init; } = "";
    public string message { get; private init; } = "";
    public bool overrideAccepted { get; private init; }
    public string? overrideFailure { get; private init; }

    internal static int? ChooseResult(string dialogId, string message, bool isTaskDialog,
        bool isMessageBox, out string reason)
    {
        var haystack = (dialogId + " " + message).ToLowerInvariant();
        if (isTaskDialog && (haystack.Contains("unresolved") || haystack.Contains("referenc")))
        {
            reason = "unresolved references: ignore and continue opening the project";
            return 1002;
        }
        if (isTaskDialog || isMessageBox)
        {
            reason = "unknown dialog: attempt cancellation";
            return 2;
        }
        // A generic dialog accepts any non-zero result; the meaning is unknown.
        reason = "unknown generic dialog: no safe cancellation result is known";
        return null;
    }

    internal static DialogAnswerAttempt Try(string id, bool isTask, string message, int? result,
        string reason, Func<bool> apply)
    {
        bool accepted = false;
        string? failure = null;
        try
        {
            accepted = apply();
            if (!accepted) failure = result.HasValue ? "Revit did not accept the requested response." : "No safe response was attempted.";
        }
        catch (Exception)
        {
            failure = "Revit could not apply the requested response.";
        }
        return new DialogAnswerAttempt { dialogId = id, isTaskDialog = isTask, answeredWith = result,
            reason = reason, message = message.Length > 200 ? message.Substring(0, 200) : message,
            overrideAccepted = accepted, overrideFailure = failure };
    }

    internal static string[] DescribeWarnings(IEnumerable<DialogAnswerAttempt> attempts)
    {
        var list = attempts.ToList();
        var accepted = list.Count(x => x.overrideAccepted);
        var refused = list.Count - accepted;
        var warnings = new List<string>();
        if (accepted > 0)
            warnings.Add($"{accepted} Revit dialog response(s) were accepted during the open — see dismissedDialogs. Review decisions such as missing links or upgrades in Revit.");
        if (refused > 0)
            warnings.Add($"{refused} Revit dialog response(s) were not accepted — see dismissedDialogs; check Revit for a dialog requiring attention.");
        return warnings.ToArray();
    }
}
