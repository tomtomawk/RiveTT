using RiveTT.Core.Session;
using Xunit;

namespace RiveTT.Tests.Threading;

public class BlockedDialogSignalTests
{
    [Fact]
    public void SignalPublishesDetailsAndResetRemovesThem()
    {
        BlockedDialogSignal.Reset();
        Assert.False(BlockedDialogSignal.WaitHandle.WaitOne(0));
        var dialog = new BlockedDialogInfo("id", "message", 2, "refused");
        BlockedDialogSignal.Publish(dialog);
        Assert.True(BlockedDialogSignal.WaitHandle.WaitOne(0));
        Assert.Equal(dialog, BlockedDialogSignal.Current);
        BlockedDialogSignal.Reset();
        Assert.False(BlockedDialogSignal.WaitHandle.WaitOne(0));
        Assert.Null(BlockedDialogSignal.Current);
    }
}
