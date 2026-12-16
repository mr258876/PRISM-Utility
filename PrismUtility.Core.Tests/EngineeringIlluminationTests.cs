using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    [Fact]
    public async Task EngineeringMotorTestUsesSavedAssignmentEvenWhenTuningHasNotReloaded()
    {
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var settings = new StatusDeviceSettings();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null,
            connected: true, scanSession: session, deviceSettings: settings,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var vm = harness.ViewModel;
        var originalEditor = vm.FocusMappingLeftMotor;
        await settings.SetSettingsAsync(settings.Settings with
        {
            FocusMotorMapping = new ScanFocusMotorMapping(2, 0, ZPositiveDirection: true, TiltPositiveDirection: false)
        });
        await vm.TestLeftFocusMappingCommand.ExecuteAsync(null);
        await vm.TestRightFocusMappingCommand.ExecuteAsync(null);

        Assert.Equal(new byte[] { 2, 2, 0, 0 }, session.MoveAndWaitRequests.Select(request => request.MotorId));
        Assert.Equal(new[] { true, false, true, false }, session.MoveAndWaitRequests.Select(request => request.Direction));
        Assert.Equal(originalEditor, vm.FocusMappingLeftMotor);
    }

    [Fact]
    public async Task EngineeringIlluminationReadbackRequiresExplicitFillAndLeavesDraftUntouched()
    {
        var (harness, _, probe) = await CreateEngineeringHarnessAsync();
        var vm = harness.ViewModel;
        var draft = harness.Workspace.Snapshot.CurrentDraft;
        vm.RawLed1Level = "25";
        Assert.False(vm.TryFillRawFromSnapshot());
        probe.State = new ScanIlluminationState(101, 102, 103, 104, 5, 10, 0, 3, 4, 5, 6);
        await vm.RefreshIlluminationCommand.ExecuteAsync(null);
        Assert.Equal("25", vm.RawLed1Level);

        Assert.True(vm.TryFillRawFromSnapshot());
        Assert.Equal(new[] { "101", "102", "103", "104" }, new[] { vm.RawLed1Level, vm.RawLed2Level, vm.RawLed3Level, vm.RawLed4Level });
        Assert.Equal(new[] { "3", "4", "5", "6" }, new[] { vm.RawLed1PulseClock, vm.RawLed2PulseClock, vm.RawLed3PulseClock, vm.RawLed4PulseClock });
        Assert.True(vm.IsRawLed1SteadyEnabled && vm.IsRawLed2SyncEnabled && vm.IsRawLed3SteadyEnabled && vm.IsRawLed4SyncEnabled);
        Assert.False(vm.IsRawLed1SyncEnabled || vm.IsRawLed2SteadyEnabled || vm.IsRawLed3SyncEnabled || vm.IsRawLed4SteadyEnabled);
        Assert.False(vm.HasPendingEngineeringIllumination);
        Assert.Equal(draft, harness.Workspace.Snapshot.CurrentDraft);
    }

    [Fact]
    public async Task EngineeringIllumination_ReadingAnAlreadyLitDeviceDoesNotClaimOrChangeIt()
    {
        var (harness, _, probe) = await CreateEngineeringHarnessAsync();
        var vm = harness.ViewModel;
        probe.State = probe.State with { SteadyMask = 1, Led1Level = 200 };

        await vm.RefreshIlluminationCommand.ExecuteAsync(null);

        Assert.Equal(probe.State, vm.DeviceIlluminationSnapshot);
        Assert.False(vm.HasPendingEngineeringIllumination);
        Assert.True(await vm.TurnOffEngineeringIlluminationAsync());
        Assert.Equal(0, probe.OffCount);
    }

    [Fact]
    public async Task EngineeringIllumination_OffRemainsAvailableWithInvalidEditorInputs()
    {
        var (harness, _, probe) = await CreateEngineeringHarnessAsync();
        var vm = harness.ViewModel;
        await vm.TestIlluminationSteadyCommand.ExecuteAsync(null);
        Assert.True(vm.HasPendingEngineeringIllumination);
        Assert.Equal(1, probe.State.SteadyMask);
        vm.SessionTestLedIndex = "invalid";
        vm.SessionTestLedLevel = "invalid";
        vm.SessionTestPulseClock = "invalid";
        vm.RawLed1Level = "invalid";

        Assert.True(vm.TestIlluminationOffCommand.CanExecute(null));
        Assert.True(await vm.TurnOffEngineeringIlluminationAsync());
        Assert.False(vm.HasPendingEngineeringIllumination);
        Assert.Equal(1, probe.OffCount);
        Assert.Equal(0, probe.State.SteadyMask);
        Assert.True(vm.TestIlluminationSteadyCommand.CanExecute(null));
    }

    [Fact]
    public async Task EngineeringIllumination_LeavingDuringSyncWriteWaitsAndThenTurnsOff()
    {
        var (harness, _, probe) = await CreateEngineeringHarnessAsync();
        var vm = harness.ViewModel;
        probe.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var write = vm.TestIlluminationAcquisitionSyncCommand.ExecuteAsync(null);
        Assert.True(vm.HasPendingEngineeringIllumination);
        Assert.Equal(1, probe.State.SyncMask);
        Assert.False(vm.ApplyIlluminationCommand.CanExecute(null));

        var leave = vm.TurnOffEngineeringIlluminationAsync();
        Assert.False(leave.IsCompleted);
        Assert.Equal(0, probe.OffCount);
        probe.Hold.SetResult();
        await write;
        Assert.True(await leave);
        Assert.Equal(1, probe.OffCount);
        Assert.Equal(0, probe.State.SyncMask);
        Assert.False(vm.HasPendingEngineeringIllumination);
    }

    [Fact]
    public async Task EngineeringIllumination_RawWriteAndUnconfirmedOffRemainPendingUntilDarkReadback()
    {
        var (harness, _, probe) = await CreateEngineeringHarnessAsync();
        var vm = harness.ViewModel;
        var draft = vm.Led1Level;
        vm.RawLed1Level = "120";
        vm.IsRawLed1SteadyEnabled = true;
        probe.ReadFails = true;

        await vm.ApplyIlluminationCommand.ExecuteAsync(null);
        Assert.Equal(120, probe.State.Led1Level);
        Assert.Equal(draft, vm.Led1Level);
        Assert.True(vm.HasPendingEngineeringIllumination);
        probe.ReadFails = false;
        probe.IgnoreOff = true;
        Assert.False(await vm.TurnOffEngineeringIlluminationAsync());
        Assert.True(vm.HasPendingEngineeringIllumination);
        probe.IgnoreOff = false;
        Assert.True(await vm.TurnOffEngineeringIlluminationAsync());
        Assert.Equal(2, probe.OffCount);
        Assert.False(vm.HasPendingEngineeringIllumination);
    }

    [Fact]
    public async Task EngineeringIllumination_DisconnectDoesNotRedirectShutoffToAnotherDevice()
    {
        var (harness, coordinator, probe) = await CreateEngineeringHarnessAsync();
        var vm = harness.ViewModel;
        var original = coordinator.Snapshot;
        await vm.TestIlluminationSteadyCommand.ExecuteAsync(null);

        coordinator.PublishSnapshot(ScannerDeviceSessionSnapshot.Disconnected(DateTimeOffset.UtcNow));
        await harness.FlushAsync();
        Assert.False(await vm.TurnOffEngineeringIlluminationAsync());
        coordinator.PublishSnapshot(original with { DeviceId = "another-scanner" });
        await harness.FlushAsync();
        Assert.True(vm.IsConnected);
        Assert.False(await vm.TurnOffEngineeringIlluminationAsync());
        Assert.True(vm.HasPendingEngineeringIllumination);
        Assert.Equal(0, probe.OffCount);
    }

    [Fact]
    public async Task EngineeringIllumination_CalibrationPreventsCompetingHardwareCommands()
    {
        var (harness, coordinator, _) = await CreateEngineeringHarnessAsync();
        var vm = harness.ViewModel;
        vm.IsAutoCalibrating = true;
        var initialCalls = coordinator.UseConnectedSessionCallCount;
        Assert.False(vm.TestIlluminationSteadyCommand.CanExecute(null));
        Assert.False(vm.TestIlluminationOffCommand.CanExecute(null));
        Assert.False(vm.ApplyIlluminationCommand.CanExecute(null));
        Assert.False(vm.RefreshIlluminationCommand.CanExecute(null));
        await vm.TestIlluminationSteadyCommand.ExecuteAsync(null);
        await vm.TestIlluminationOffCommand.ExecuteAsync(null);
        Assert.Equal(initialCalls, coordinator.UseConnectedSessionCallCount);
        Assert.False(vm.HasPendingEngineeringIllumination);
    }

    private static async Task<(StatusHarness, StatusSessionCoordinator, EngineeringLightingProbe)> CreateEngineeringHarnessAsync()
    {
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var probe = new EngineeringLightingProbe();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null,
            attachRuntimeBindings: true, connected: true, scanSession: session,
            sessionCoordinator: coordinator, illumination: probe);
        harness.ViewModel.SessionTestLedLevel = "111";
        return (harness, coordinator, probe);
    }

    private sealed class EngineeringLightingProbe : IScanIlluminationService
    {
        public ScanIlluminationState State { get; set; } = new(0, 0, 0, 0, 0, 0, 0, 2, 2, 2, 2);
        public TaskCompletionSource? Hold { get; set; }
        public bool ReadFails { get; set; }
        public bool IgnoreOff { get; set; }
        public int OffCount { get; private set; }

        public Task<ScanIlluminationState> GetStateAsync(IScanSessionService session, CancellationToken ct)
            => ReadFails ? Task.FromException<ScanIlluminationState>(new IOException("Read failed")) : Task.FromResult(State);

        public Task ApplyStateWithSafeTransitionAsync(IScanSessionService session, ScanIlluminationState state, CancellationToken ct)
        {
            State = state;
            return Hold?.Task ?? Task.CompletedTask;
        }

        public Task TurnOffAsync(IScanSessionService session, CancellationToken ct)
        {
            OffCount++;
            if (!IgnoreOff) State = State with { SteadyMask = 0, SyncMask = 0, SyncActiveMask = 0 };
            return Task.CompletedTask;
        }

        public Task ApplyStateAsync(IScanSessionService session, ScanIlluminationState state, CancellationToken ct)
            => throw new NotSupportedException();

        public Task ApplySingleChannelAsync(IScanSessionService session, ScanFilmAcquisitionSettings settings, byte ledIndex, CancellationToken ct)
            => throw new NotSupportedException();

        public Task RestoreStateAsync(IScanSessionService session, ScanIlluminationState state, CancellationToken ct)
            => throw new NotSupportedException();
    }
}
