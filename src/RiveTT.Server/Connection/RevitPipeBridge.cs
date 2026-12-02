using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RiveTT.Server.Connection;

/// <summary>
/// Discovers the currently running RiveTT Revit process and speaks the local
/// JSON-RPC protocol through a Windows named pipe. No TCP port is opened.
/// </summary>
public sealed class RevitPipeBridge : IDisposable
{
    private readonly TimeSpan _commandTimeout;
    private int _requestCounter;

    public RevitPipeBridge(int commandTimeoutSeconds = 300)
    {
        _commandTimeout = TimeSpan.FromSeconds(commandTimeoutSeconds);
    }

    public async Task<JToken> SendCommandAsync(string method, JObject parameters, CancellationToken cancellationToken,
        string? publicToolName = null, string? selectedPipe = null)
    {
        var pipeName = selectedPipe ?? RevitSessionDiscovery.FindPreferredPipe();
        if (pipeName == null)
        {
            throw new InvalidOperationException(
                "No RiveTT Revit session is available. Open Revit (2026.5+ or 2027) and wait for the project window to appear.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_commandTimeout);
        await using var pipe = new NamedPipeClientStream(
            ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Timed out connecting to the Revit pipe '{pipeName}'.");
        }

        using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
            bufferSize: 1024, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), bufferSize: 1024, leaveOpen: true)
        {
            AutoFlush = true
        };

        var id = Interlocked.Increment(ref _requestCounter).ToString();
        var request = new JObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
            ["params"] = parameters,
            ["id"] = id
        };
        if (!string.IsNullOrEmpty(publicToolName)) request["publicTool"] = publicToolName;
        await writer.WriteLineAsync(request.ToString(Formatting.None)).ConfigureAwait(false);
        string? line;
        try { line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out waiting for the Revit response; the operation may still be running.");
        }
        if (line == null) throw new IOException("The Revit pipe closed before returning a result.");

        var response = JObject.Parse(line);
        if (response["id"]?.ToString() != id)
            throw new IOException("The Revit pipe returned a response for a different request.");
        if (response["error"] is JObject error)
        {
            var data = error["data"] as JObject;
            return new JObject
            {
                ["success"] = false,
                ["error"] = data?.DeepClone() ?? new JObject
                {
                    ["message"] = error["message"]?.ToString() ?? "Unknown Revit error"
                }
            };
        }
        return response["result"] ?? JValue.CreateNull();
    }

    public void Dispose() { }
}

public sealed class RevitSessionRecord
{
    public int ProcessId { get; set; }
    public string PipeName { get; set; } = "";
    public string StartedAtUtc { get; set; } = "";
}

internal static class RevitSessionDiscovery
{
    private static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RiveTT", "sessions");

    public static string? FindPreferredPipe() => List().FirstOrDefault()?.PipeName;

    public static System.Collections.Generic.List<RevitSessionRecord> List()
    {
        if (!Directory.Exists(DirectoryPath)) return new();
        // Never delete a record here: another Revit process may be publishing it.
        return Directory.EnumerateFiles(DirectoryPath, "*.json")
            .Select(Read)
            .Where(record => record != null && record.ProcessId > 0 &&
                record.PipeName == $"RiveTT.Revit.{record.ProcessId}" && IsRunning(record.ProcessId))
            .Cast<RevitSessionRecord>()
            .OrderByDescending(record => record.StartedAtUtc, StringComparer.Ordinal)
            .ToList();
    }

    private static RevitSessionRecord? Read(string path)
    {
        try { return JsonConvert.DeserializeObject<RevitSessionRecord>(File.ReadAllText(path)); }
        catch { return null; }
    }

    private static bool IsRunning(int processId)
    {
        try
        {
            var process = Process.GetProcessById(processId);
            return !process.HasExited && process.ProcessName.StartsWith("Revit", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}

/// <summary>Serializes calls because Revit ExternalEvent executes one request at a time.</summary>
public sealed class RevitConnectionManager
{
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly ExecutionBlockCompactor _compactor = new();
    private RevitSessionRecord? _selected;
    private readonly Func<System.Collections.Generic.List<RevitSessionRecord>> _discover;

    public RevitConnectionManager() : this(RevitSessionDiscovery.List) { }
    public RevitConnectionManager(Func<System.Collections.Generic.List<RevitSessionRecord>> discover) => _discover = discover;

    public async Task<JObject> ListSessionsAsync(CancellationToken cancellationToken = default)
    {
        await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sessions = _discover();
            return new JObject { ["success"] = true, ["selectedProcessId"] = _selected?.ProcessId,
                ["sessions"] = new JArray(sessions.Select(s => new JObject {
                    ["processId"] = s.ProcessId, ["startedAtUtc"] = s.StartedAtUtc,
                    ["selected"] = SameSession(_selected, s) })) };
        }
        finally { _mutex.Release(); }
    }

    public async Task<JObject> SelectSessionAsync(int processId, CancellationToken cancellationToken = default)
    {
        await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var session = _discover().FirstOrDefault(s => s.ProcessId == processId);
            if (session == null) return new JObject { ["success"] = false, ["error"] = new JObject {
                ["code"] = "RevitSessionNotFound", ["message"] = $"No available Revit session has process ID {processId}. Use list_revit_sessions." } };
            _selected = session;
            return new JObject { ["success"] = true, ["selectedProcessId"] = session.ProcessId,
                ["startedAtUtc"] = session.StartedAtUtc,
                ["message"] = "Target selected. Check get_project_info and execution.writesAllowed before writing." };
        }
        finally { _mutex.Release(); }
    }

    private static bool SameSession(RevitSessionRecord? a, RevitSessionRecord b) =>
        a != null && a.ProcessId == b.ProcessId && a.StartedAtUtc == b.StartedAtUtc && a.PipeName == b.PipeName;

    public async Task<JToken> ExecuteAsync(string method, JObject parameters, CancellationToken cancellationToken = default,
        string? publicToolName = null)
        => await ExecuteAsync(method, parameters, 300, cancellationToken, publicToolName).ConfigureAwait(false);

    public async Task<JToken> ExecuteAsync(string method, JObject parameters, int commandTimeoutSeconds,
        CancellationToken cancellationToken = default, string? publicToolName = null)
    {
        await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sessions = _discover();
            if (_selected == null) _selected = sessions.FirstOrDefault();
            if (_selected == null) throw new InvalidOperationException("No RiveTT Revit session is available. Open Revit and wait for its session to be published.");
            if (!sessions.Any(s => SameSession(_selected, s)))
                return new JObject { ["success"] = false, ["error"] = new JObject {
                    ["code"] = "RevitSessionUnavailable", ["tool"] = method,
                    ["message"] = $"Selected Revit session {_selected.ProcessId} is no longer available.",
                    ["suggestion"] = "Use list_revit_sessions and select_revit_session to choose a target.",
                    ["stage"] = "transport", ["modelChanged"] = false } };
            using var bridge = new RevitPipeBridge(commandTimeoutSeconds);
            var response = await bridge.SendCommandAsync(method, parameters, cancellationToken, publicToolName, _selected?.PipeName)
                .ConfigureAwait(false);
            // Single choke point for every tool, which is why the version stamp goes
            // here: the server and the plugin are installed separately and can end up
            // mismatched, and no individual tool is in a position to notice. Compaction
            // runs AFTER the stamp, so a mismatch is always seen before it could be trimmed.
            return _compactor.Compact(publicToolName ?? method, ConnectorVersions.Stamp(response));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller cancelled: let the host see a cancellation, not a result.
            throw;
        }
        catch (Exception exception)
        {
            // Single choke point for every transport failure. Letting these escape
            // surfaced as the MCP host's generic "An error occurred invoking '<tool>'",
            // which reads as "the tool is broken" and sent past sessions hunting
            // through paths, caches and document state for a problem that was a dead
            // pipe or a timeout.
            return ConnectorVersions.Stamp(
                TransportError.Describe(method, exception, commandTimeoutSeconds));
        }
        finally
        {
            _mutex.Release();
        }
    }
}

/// <summary>
/// Turns a transport-layer exception into a structured error payload.
///
/// Separate and public so it can be unit-tested without a Revit session: the
/// behavior being locked is that a dead pipe, a timeout or a missing session
/// arrives as DATA the caller can read, never as the MCP host's generic
/// "An error occurred invoking '&lt;tool&gt;'".
/// </summary>
public static class TransportError
{
    public static JObject Describe(string method, Exception exception, int timeoutSeconds)
    {
        var (code, suggestion) = exception switch
        {
            InvalidOperationException => ("NoRevitSession",
                "Start Revit (2026.5+ or 2027), open a project, and wait for its session to be published."),
            TimeoutException => ("Timeout",
                $"The Revit session did not answer within {timeoutSeconds}s. Revit may be busy, showing a " +
                "modal dialog, or executing a long operation. The operation may still complete; check Revit and verify the model before retrying."),
            IOException => ("PipeClosed",
                "The Revit pipe closed mid-request (Revit closed, crashed, or the add-in was reloaded). " +
                "Re-check the session with get_project_info before retrying a write."),
            UnauthorizedAccessException => ("PipeAccessDenied",
                "The named pipe is restricted to the current user; Revit must run under the same account."),
            _ => ("TransportFailure",
                "Inspect the local audit log at %LOCALAPPDATA%\\RiveTT\\audit.jsonl.")
        };

        return new JObject
        {
            ["success"] = false,
            ["error"] = new JObject
            {
                ["code"] = code,
                ["tool"] = method,
                ["message"] = exception.Message,
                ["suggestion"] = suggestion,
                // A response timeout or closed pipe can happen after dispatch: only
                // missing sessions and rejected access establish that nothing ran.
                ["stage"] = "transport",
                ["modelChanged"] = exception is InvalidOperationException or UnauthorizedAccessException
                    ? JToken.FromObject(false) : JValue.CreateNull(),
                ["operationMayStillBeRunning"] = exception is not (InvalidOperationException or UnauthorizedAccessException)
            }
        };
    }
}
