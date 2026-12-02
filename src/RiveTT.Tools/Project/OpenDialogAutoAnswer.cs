using System;
using System.Collections.Generic;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RiveTT.Core.Session;

namespace RiveTT.Tools.Project;

/// <summary>
/// Auto-answers the modal dialogs Revit raises while opening a document.
///
/// Opening a real project routinely stops on a task dialog — "Revit could not
/// find or read N references" is the common one, raised when a CAD/DWF link has
/// moved. That dialog is modal on the UI thread, which is the same thread the
/// ExternalEvent handler runs on: nobody is there to click it, the pipe waits,
/// and the open only completes if a human intervenes. Observed exactly that when
/// opening the sandbox model.
///
/// Known dialogs receive a chosen response; unknown dialogs are cancelled when
/// supported, or reported as blocked. Every attempt is reported to the caller.
/// </summary>
internal sealed class OpenDialogAutoAnswer : IDisposable
{

    private readonly UIApplication? _uiApplication;
    private readonly List<DialogAnswerAttempt> _answered = new();

    internal OpenDialogAutoAnswer(UIApplication? uiApplication)
    {
        _uiApplication = uiApplication;
        if (_uiApplication != null)
            _uiApplication.DialogBoxShowing += OnDialogBoxShowing;
    }

    internal IReadOnlyList<DialogAnswerAttempt> Answered => _answered;

    internal string[] Warnings => DialogAnswerAttempt.DescribeWarnings(_answered);

    private void OnDialogBoxShowing(object? sender, DialogBoxShowingEventArgs args)
    {
        var dialogId = args.DialogId ?? "";
        var taskDialog = args as TaskDialogShowingEventArgs;
        var message = taskDialog?.Message ?? "";
        var result = DialogAnswerAttempt.ChooseResult(dialogId, message, taskDialog != null,
            args is MessageBoxShowingEventArgs, out var reason);
        var attempt = DialogAnswerAttempt.Try(dialogId, taskDialog != null, message,
            result, reason, () => result.HasValue && args.OverrideResult(result.Value));
        _answered.Add(attempt);
        if (!attempt.overrideAccepted)
            BlockedDialogSignal.Publish(new BlockedDialogInfo(dialogId, attempt.message,
                attempt.answeredWith, attempt.overrideFailure));
    }

    public void Dispose()
    {
        if (_uiApplication == null) return;
        try { _uiApplication.DialogBoxShowing -= OnDialogBoxShowing; } catch { }
    }
}
