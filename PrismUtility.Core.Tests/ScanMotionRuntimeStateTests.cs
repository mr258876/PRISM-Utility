using PRISM_Utility.Core.Models;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "Todo18")]
public sealed class ScanMotionRuntimeStateTests
{
    [Fact]
    public void GlobalStop_CancelsCapturedProducerAndRejectsItsDelayedSubmission()
    {
        using var state = new ScanMotionRuntimeState();
        var producer = state.CaptureProducer();

        state.BeginGlobalStop();

        Assert.True(producer.CancellationToken.IsCancellationRequested);
        Assert.False(state.IsCurrent(producer));
    }

    [Fact]
    public void NewerFault_PreventsAnEarlierCompleteReadFromClearingReadRequired()
    {
        using var state = new ScanMotionRuntimeState();
        var read = state.CaptureRead();

        state.MarkReadRequired();

        Assert.False(state.TryAcceptCompleteRead(read, CreateCompleteStates()));
        Assert.True(state.RequiresRead);
    }

    [Fact]
    public void SuccessfulGlobalStop_PreventsAnEarlierCompleteReadFromChangingFreshness()
    {
        using var state = new ScanMotionRuntimeState();
        var read = state.CaptureRead();

        state.BeginGlobalStop();

        Assert.False(state.TryAcceptCompleteRead(read, CreateCompleteStates()));
        Assert.False(state.RequiresRead);
    }

    [Fact]
    public void CompleteCurrentRead_ClearsReadRequiredButIncompleteReadDoesNot()
    {
        using var state = new ScanMotionRuntimeState();
        state.MarkReadRequired();
        var read = state.CaptureRead();

        Assert.False(state.TryAcceptCompleteRead(read, CreateCompleteStates()[..2]));
        Assert.True(state.RequiresRead);
        Assert.True(state.TryAcceptCompleteRead(read, CreateCompleteStates()));
        Assert.False(state.RequiresRead);
    }

    [Fact]
    public void MissingMotorRead_BlocksMotorCommandsButAllowsAStationaryTrial()
    {
        using var state = new ScanMotionRuntimeState();
        Assert.True(state.TryMarkReadUnavailable(state.CaptureRead()));

        Assert.True(state.RequiresRead);
        Assert.True(state.CanSampleWithoutMotor);

        state.MarkReadRequired();
        Assert.True(state.TryMarkReadUnavailable(state.CaptureRead()));
        Assert.False(state.CanSampleWithoutMotor);
        Assert.True(state.TryAcceptCompleteRead(state.CaptureRead(), CreateCompleteStates()));
        Assert.True(state.CanSampleWithoutMotor);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void RunningOrArmedMotor_BlocksStationaryOverrideUntilACompleteIdleRead(bool running, int remainingSteps)
    {
        using var state = new ScanMotionRuntimeState();
        var moving = CreateCompleteStates();
        moving[0] = moving[0] with { Running = running, RemainingSteps = (uint)remainingSteps };
        Assert.False(state.TryAcceptCompleteRead(state.CaptureRead(), moving[..1]));
        Assert.False(state.CanSampleWithoutMotor);
        Assert.True(state.TryAcceptCompleteRead(state.CaptureRead(), moving));
        Assert.False(state.RequiresRead);
        Assert.False(state.CanSampleWithoutMotor);

        Assert.True(state.TryMarkReadUnavailable(state.CaptureRead()));
        Assert.False(state.CanSampleWithoutMotor);
        Assert.True(state.TryAcceptCompleteRead(state.CaptureRead(), CreateCompleteStates()));
        Assert.True(state.CanSampleWithoutMotor);
    }

    [Fact]
    public void DelayedReadFailureCannotOverwriteStopOrNewSession()
    {
        using var state = new ScanMotionRuntimeState();
        var staleRead = state.CaptureRead();
        state.AdvanceSession();
        Assert.False(state.TryMarkReadUnavailable(staleRead, motionMayBeActive: true));
        Assert.True(state.CanSampleWithoutMotor);

        staleRead = state.CaptureRead();
        state.MarkReadRequired();
        Assert.False(state.TryMarkReadUnavailable(staleRead));
        Assert.False(state.CanSampleWithoutMotor);
    }

    [Fact]
    public void SessionChange_PreventsPriorSessionReadFromChangingFreshness()
    {
        using var state = new ScanMotionRuntimeState();
        var read = state.CaptureRead();
        state.AdvanceSession();

        Assert.False(state.TryAcceptCompleteRead(read, CreateCompleteStates()));
    }

    private static ScanMotorState[] CreateCompleteStates()
        =>
        [
            new(0, true, false, false, 0, 1_000, 0),
            new(1, true, false, false, 0, 1_000, 0),
            new(2, true, false, false, 0, 1_000, 0)
        ];
}
