using System;
using System.Threading;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RiveTT.Core.Results;
using RiveTT.Core.Security;
using RiveTT.Core.Session;
using RiveTT.Core.Tools;

namespace RiveTT.Plugin.Threading;

public class ToolExecutionHandler : IExternalEventHandler
{
    private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
    private readonly object _stateLock = new object();
    private readonly AuditLogger _auditLogger;
    private int _executionId;
    private bool _hasPendingOrRunning;
    private bool _started;
    private bool _abandoned;

    public ToolExecutionHandler(AuditLogger? auditLogger = null)
    {
        _auditLogger = auditLogger ?? new AuditLogger();
    }

    public IRiveTTTool? PendingTool { get; set; }
    public JObject? PendingInput { get; set; }
    public RiveTTSession? PendingSession { get; set; }
    public RiveTTResult<object>? Result { get; private set; }

    public void Execute(UIApplication app)
    {
        int myId;
        IRiveTTTool? tool;
        JObject? input;
        RiveTTSession? session;

        lock (_stateLock)
        {
            myId = _executionId;
            tool = PendingTool;
            input = PendingInput;
            session = PendingSession;
            if (tool != null) _started = true;
        }

        var discarded = false;

        try
        {
            if (tool == null || input == null || session == null)
            {
                // Stale Raise: the state was cleared by a timeout and no new request
                // has been prepared. Never touch Result here — overwriting it could
                // clobber the response of a request that just completed but whose
                // dispatcher has not read Result yet.
                return;
            }

            var result = tool.Execute(input, session);
            lock (_stateLock)
            {
                // Only store the result if this execution is still current
                // (not superseded by a timeout + new prepare).
                if (_executionId == myId && !_abandoned)
                    Result = result;
                else
                    discarded = true;
            }

            if (discarded)
            {
                // The caller already received Timeout, but the tool ran to completion:
                // the model may differ from what the caller observed. Record the
                // divergence — the audit log is the source of truth.
                _auditLogger.LogWithPerf(tool.Name,
                    "completed_after_timeout_or_blocked (result discarded; model may have changed)",
                    result.Success, result.Error?.Code,
                    errorMessage: result.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            lock (_stateLock)
            {
                if (_executionId == myId)
                    Result = RiveTTResult<object>.Fail(
                        RiveTTErrorCode.Unknown, $"Unhandled exception: {ex.Message}");
            }
        }
        finally
        {
            lock (_stateLock)
            {
                if (_executionId == myId)
                {
                    PendingTool = null;
                    PendingInput = null;
                    PendingSession = null;
                    _hasPendingOrRunning = false;
                    _resetEvent.Set();
                }
            }
        }
    }

    public bool TryPrepareExecution(IRiveTTTool tool, JObject input, RiveTTSession session)
    {
        lock (_stateLock)
        {
            if (_hasPendingOrRunning)
                return false;

            _executionId++;
            _started = false;
            _abandoned = false;
            BlockedDialogSignal.Reset();
            PendingTool = tool;
            PendingInput = input;
            PendingSession = session;
            Result = null;
            _hasPendingOrRunning = true;
            _resetEvent.Reset();
            return true;
        }
    }

    public bool WaitForCompletion(int timeoutMs = 120000)
    {
        return _resetEvent.WaitOne(timeoutMs);
    }

    public bool WaitForCompletionOrBlocked(int timeoutMs, out BlockedDialogInfo? blocked)
    {
        int result = WaitHandle.WaitAny(new[] { _resetEvent, BlockedDialogSignal.WaitHandle }, timeoutMs);
        blocked = result == 1 ? BlockedDialogSignal.Current : null;
        return result == 0;
    }

    public void ClearPreparedExecution()
    {
        lock (_stateLock)
        {
            if (_started && _hasPendingOrRunning)
            {
                // Revit cannot be cancelled from this thread. Keep the slot reserved until
                // its UI-thread execution actually returns, even after the caller leaves.
                _abandoned = true;
                return;
            }
            PendingTool = null;
            PendingInput = null;
            PendingSession = null;
            _hasPendingOrRunning = false;
            _resetEvent.Set();
        }
    }

    public string GetName() => "RiveTT Tool Execution";
}
