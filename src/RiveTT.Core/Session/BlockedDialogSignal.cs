using System.Threading;

namespace RiveTT.Core.Session;

/// <summary>A dialog whose automatic response was rejected, for the currently executing command.</summary>
public static class BlockedDialogSignal
{
    private static readonly object Gate = new();
    private static readonly ManualResetEvent Signal = new(false);
    private static BlockedDialogInfo? _current;
    public static WaitHandle WaitHandle => Signal;
    public static void Reset() { lock (Gate) { _current = null; Signal.Reset(); } }
    public static void Publish(BlockedDialogInfo info) { lock (Gate) { _current = info; Signal.Set(); } }
    public static BlockedDialogInfo? Current { get { lock (Gate) return _current; } }
}

public sealed record BlockedDialogInfo(string DialogId, string Message, int? AttemptedResult, string? Failure);
