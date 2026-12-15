using System.Reflection;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.ViewModels;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanSavedProfileHandoffBehaviorTests
{
    [Fact]
    public async Task ClockChange_RefreshesPlanAndSubmittedTicksWithoutOverwritingExplicitDistanceOrProfile()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        var reader = GetClockReader(vm);
        var original = reader.Snapshot;
        var session = GetScanField<IScanWorkflowSessionCoordinator>(vm, "_scanSessionCoordinator");
        ApplySessionState(vm, ScannerSessionState.Connected);
        vm.SelectedRows = "512";
        vm.MotorDistancePerLineUnit = ScanMotorDistanceText.MicrometersUnit;
        vm.MotorDistancePerLineValue = "5";

        vm.OnDeviceClockApplicationChanged(true);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.Equal("—", Assert.Single(vm.ScanPassPlan, pass => pass.IsIncluded).Exposure);
        reader.Snapshot = original with { SysClockKhz = 125_000 };
        vm.OnDeviceClockApplicationChanged(false);
        Assert.True(vm.StartScanCommand.CanExecute(null), vm.ReadinessReasonText);
        var plan = Assert.Single(vm.ScanPassPlan, pass => pass.IsIncluded);
        Assert.Equal($"{125d:N3} MHz", plan.Clock);
        Assert.Equal($"{ScanTimingMath.ExposureTicksToMicroseconds(original.ExposureTicks, 125_000):N1} µs", plan.Exposure);

        await vm.StartScanCommand.ExecuteAsync(null);
        var capture = Assert.Single(vm.CapturedResults);
        var request = ((CapturedOutputWorkflow)GetScanField<IScanWorkflowService>(vm, "_workflow")).Request!;
        Assert.Equal(512, request.Rows);
        Assert.Equal(5d, request.LinePitchInput!.TargetLinePitchMicrometers);
        Assert.NotEqual(0u, request.MotorIntervalNs % 1000);
        Assert.Equal(125_000u, request.SysClockKhz);
        Assert.Equal(reader.Snapshot, request.PassParameterProfiles[4]);
        Assert.Equal(plan.Exposure, Assert.Single(capture.Passes).Exposure);
        Assert.Equal(original, harness.Repository.Snapshot.Profiles["White"].Parameters);
        Assert.Equal(2, reader.ReadCount);
        Assert.Same(session.ConnectedSession, reader.LastSession);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task ClockChangeBeforeSubmission_BlocksOldWriteAndRecalculatesIntervalBasedPlanForRetry()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        var reader = GetClockReader(vm);
        var workflow = (CapturedOutputWorkflow)GetScanField<IScanWorkflowService>(vm, "_workflow");
        var old = BuildMappedScanRequest(vm);
        reader.Snapshot = reader.Snapshot with { SysClockKhz = 100_000 };

        await vm.StartScanCommand.ExecuteAsync(null);

        Assert.Null(workflow.Request);
        Assert.Empty(vm.CapturedResults);
        Assert.Contains("clock changed", vm.TopRiskBannerText, StringComparison.Ordinal);
        Assert.True(vm.StartScanCommand.CanExecute(null), vm.ReadinessReasonText);
        await vm.StartScanCommand.ExecuteAsync(null);
        var updated = Assert.IsType<ScanWorkflowRequest>(workflow.Request);
        Assert.Equal(100_000u, updated.SysClockKhz);
        Assert.Equal(old.MotorIntervalNs, updated.MotorIntervalNs);
        Assert.Equal(old.LinePitchInput!.TargetLinePitchMicrometers * old.SysClockKhz / updated.SysClockKhz,
            updated.LinePitchInput!.TargetLinePitchMicrometers, 8);
        Assert.Single(vm.CapturedResults);
        await vm.CleanupAsync();
    }

    [Theory]
    [InlineData(29_999u)]
    [InlineData(200_001u)]
    public async Task InvalidClock_DoesNotWriteCachedClockOrLeavePlanReady(uint invalidClock)
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        var reader = GetClockReader(vm);
        reader.Snapshot = reader.Snapshot with { SysClockKhz = invalidClock };

        await vm.StartScanCommand.ExecuteAsync(null);

        Assert.Null(((CapturedOutputWorkflow)GetScanField<IScanWorkflowService>(vm, "_workflow")).Request);
        Assert.Contains("clock could not be verified", vm.TopRiskBannerText, StringComparison.Ordinal);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.Equal("—", Assert.Single(vm.ScanPassPlan, pass => pass.IsIncluded).Clock);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task DisconnectedDuringPreparation_ReturnsToSetupWithoutStartingAWorkflow()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        var coordinator = (CapturedOutputCoordinator)GetScanField<IScanWorkflowSessionCoordinator>(vm, "_scanSessionCoordinator");
        ApplySessionState(vm, ScannerSessionState.Connected);
        await LoadTimingAsync(vm);
        coordinator.BeforeValidationReturns = () =>
        {
            ApplySessionState(vm, ScannerSessionState.Disconnected);
            throw new InvalidOperationException("Scanner not connected.");
        };

        await vm.StartScanCommand.ExecuteAsync(null);

        Assert.True(vm.IsTopRiskBannerVisible);
        Assert.False(vm.IsRunning);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.Null(((CapturedOutputWorkflow)GetScanField<IScanWorkflowService>(vm, "_workflow")).Request);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task Reconnection_LateReadFromPreviousSessionCannotOverrideNewDeviceTiming()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        var coordinator = (CapturedOutputCoordinator)GetScanField<IScanWorkflowSessionCoordinator>(vm, "_scanSessionCoordinator");
        var reader = GetClockReader(vm);
        var held = new TaskCompletionSource<ScanParameterSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.NextRead = held.Task;
        ApplySessionState(vm, ScannerSessionState.Connected);
        var staleRead = LoadTimingAsync(vm);
        Assert.False(staleRead.IsCompleted);

        ApplySessionState(vm, ScannerSessionState.Disconnected);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.Contains("Profile clock", Assert.Single(vm.ScanPassPlan, pass => pass.IsIncluded).Clock, StringComparison.Ordinal);
        coordinator.Session = DispatchProxy.Create<IScanSessionService, CapturedOutputSession>();
        reader.Snapshot = reader.Snapshot with { SysClockKhz = 125_000 };
        ApplySessionState(vm, ScannerSessionState.Connected);
        await LoadTimingAsync(vm);
        held.SetResult(reader.Snapshot with { SysClockKhz = 48_000 });
        await staleRead;

        Assert.Equal(2, reader.ReadCount);
        Assert.Same(coordinator.Session, reader.LastSession);
        Assert.Equal(125_000u, BuildMappedScanRequest(vm).SysClockKhz);
        await vm.CleanupAsync();
    }

    private static void ApplySessionState(ScanViewModel vm, ScannerSessionState state)
    {
        var snapshot = ScannerDeviceSessionSnapshot.Disconnected(DateTimeOffset.UnixEpoch, "scanner") with { State = state };
        typeof(ScanViewModel).GetMethod("ApplyManagerSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, [snapshot]);
    }

    private static Task LoadTimingAsync(ScanViewModel vm)
        => (Task)typeof(ScanViewModel).GetMethod("LoadConnectedSessionStateIfNeededAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null)!;

    private static ScanClockReader GetClockReader(ScanViewModel vm)
        => (ScanClockReader)GetScanField<IScanParameterService>(vm, "_parameters");

    public class ScanClockReader : DispatchProxy
    {
        public ScanParameterSnapshot Snapshot { get; set; } = null!;
        public Task<ScanParameterSnapshot>? NextRead { get; set; }
        public int ReadCount { get; private set; }
        public IScanSessionService? LastSession { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(IScanParameterService.LoadAsync))
                throw new InvalidOperationException($"Unexpected parameter operation: {method.Name}");
            ReadCount++;
            LastSession = (IScanSessionService)args![0]!;
            var read = NextRead;
            NextRead = null;
            return read ?? Task.FromResult(Snapshot);
        }
    }
}
