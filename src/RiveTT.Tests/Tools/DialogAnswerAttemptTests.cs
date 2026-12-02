using RiveTT.Tools.Project;
using Xunit;

namespace RiveTT.Tests.Tools;

public class DialogAnswerAttemptTests
{
    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(false, true, 2)]
    public void UnknownSupportedDialogAttemptsCancel(bool task, bool message, int expected)
    {
        Assert.Equal(expected, DialogAnswerAttempt.ChooseResult("unknown", "", task, message, out _));
    }

    [Fact]
    public void UnknownGenericDialogIsNeverGivenAnArbitraryResult()
    {
        Assert.Null(DialogAnswerAttempt.ChooseResult("unknown", "", false, false, out _));
    }

    [Fact]
    public void AcceptedAnswerIsReportedAsAccepted()
    {
        var attempt = DialogAnswerAttempt.Try("dialog", true, "message", 2, "cancel", () => true);
        Assert.True(attempt.overrideAccepted);
        Assert.Null(attempt.overrideFailure);
        Assert.Contains("accepted", Assert.Single(DialogAnswerAttempt.DescribeWarnings(new[] { attempt })));
    }

    [Fact]
    public void RejectedAnswerIsNotReportedAsDismissed()
    {
        var attempt = DialogAnswerAttempt.Try("dialog", true, "message", 2, "cancel", () => false);
        Assert.False(attempt.overrideAccepted);
        Assert.NotNull(attempt.overrideFailure);
        Assert.Contains("not accepted", Assert.Single(DialogAnswerAttempt.DescribeWarnings(new[] { attempt })));
    }

    [Fact]
    public void ExceptionIsReportedWithoutLeakingItsMessage()
    {
        var attempt = DialogAnswerAttempt.Try("dialog", false, new string('x', 250), 1, "ok",
            () => throw new InvalidOperationException("private"));
        Assert.False(attempt.overrideAccepted);
        Assert.DoesNotContain("private", attempt.overrideFailure!);
        Assert.Equal(200, attempt.message.Length);
    }
}
