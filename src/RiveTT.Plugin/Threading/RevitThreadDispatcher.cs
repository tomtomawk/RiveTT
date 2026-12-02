using System;
using System.Collections.Generic;
using System.Diagnostics;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RiveTT.Core.Results;
using RiveTT.Core.Session;
using RiveTT.Core.Tools;

namespace RiveTT.Plugin.Threading;

public class RevitThreadDispatcher
{
    private readonly ToolExecutionHandler _handler;
    private readonly ExternalEvent _externalEvent;
    private readonly object _lock = new object();

    public RevitThreadDispatcher(ToolExecutionHandler handler, ExternalEvent externalEvent)
    {
        _handler = handler;
        _externalEvent = externalEvent;
    }

    public RiveTTResult<object> Execute(IRiveTTTool tool, JObject input, RiveTTSession session,
        int timeoutMs = 120000)
    {
        // H5: only the prepare + Raise pair must be atomic against other requests; the
        // shared ToolExecutionHandler already rejects a concurrent request via
        // TryPrepareExecution. Holding _lock across WaitForCompletion (up to 120s) would
        // serialize *every* tool call behind a single slow/hung operation, so the wait is
        // done OUTSIDE the lock.
        lock (_lock)
        {
            if (!_handler.TryPrepareExecution(tool, input, session))
            {
                return RiveTTResult<object>.Fail(RiveTTErrorCode.Timeout,
                    $"Tool '{tool.Name}' could not start because a previous Revit event is still pending or running",
                    suggestion: "Wait for Revit to finish the previous operation, then try again.");
            }

            var raiseResult = _externalEvent.Raise();
            if (raiseResult != ExternalEventRequest.Accepted)
            {
                _handler.ClearPreparedExecution();
                return RiveTTResult<object>.Fail(RiveTTErrorCode.Timeout,
                    $"Revit rejected the event request: {raiseResult}",
                    suggestion: "Revit may be busy with another operation. Try again.");
            }
        }

        if (!_handler.WaitForCompletionOrBlocked(timeoutMs, out var blocked))
        {
            if (blocked != null)
            {
                _handler.ClearPreparedExecution();
                return RiveTTResult<object>.Fail(RiveTTErrorCode.Timeout,
                    $"Revit is blocked by a dialog while executing '{tool.Name}'; no response was accepted.",
                    suggestion: "Switch to the identified Revit process and cancel or resolve the dialog. The operation may still finish; check the result before retrying.",
                    context: new Dictionary<string, object> {
                        ["revitProcessId"] = Process.GetCurrentProcess().Id,
                        ["dialogId"] = blocked.DialogId, ["dialogMessage"] = blocked.Message,
                        ["attemptedResult"] = (object?)blocked.AttemptedResult ?? "none",
                        ["overrideAccepted"] = false, ["operationMayStillBeRunning"] = true,
                        ["cancellationConfirmed"] = false, ["modelChanged"] = "unknown" });
            }
            // A queued request can be cleared, but a running operation keeps the slot
            // until Revit returns: a timeout does not cancel work on the UI thread.
            _handler.ClearPreparedExecution();
            return RiveTTResult<object>.Fail(RiveTTErrorCode.Timeout,
                $"Tool '{tool.Name}' timed out after {timeoutMs}ms",
                suggestion: "The operation took too long. If it was already running it may still complete inside Revit after this error (it would be logged as completed_after_timeout_or_blocked in the audit log) — verify the model state before retrying. Try with fewer elements.");
        }

        return _handler.Result ?? RiveTTResult<object>.Fail(
            RiveTTErrorCode.Unknown, "No result from tool execution");
    }
}
