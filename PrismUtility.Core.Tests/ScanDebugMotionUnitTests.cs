using System.Reflection;
using PRISM_Utility.Core.Models;
using PRISM_Utility.ViewModels;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    [Fact]
    public async Task MotionUnits_AllAxesConvertPhysicalValuesWithoutChangingTheRequest()
    {
        var device = new StatusDeviceSettings(ScanDeviceSettings.CreateDefault() with
        {
            Motor1 = new ScanMotorMechanicalSettings(200, 16, 8),
            Motor2 = new ScanMotorMechanicalSettings(200, 32, 8),
            Motor3 = new ScanMotorMechanicalSettings(200, 8, 8)
        });
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null, deviceSettings: device);
        var vm = harness.ViewModel;
        var before = harness.Workspace.Snapshot;
        var original = new[] { MotionRequest(vm, 0), MotionRequest(vm, 1), MotionRequest(vm, 2) };
        vm.Motor1MoveUnit = vm.Motor1SpeedUnit = "mm";
        vm.Motor2MoveUnit = vm.Motor2SpeedUnit = "mm";
        vm.Motor3MoveUnit = vm.Motor3SpeedUnit = "um";
        Assert.Equal("0.5", vm.Motor1MoveValue);
        Assert.Equal("5", vm.Motor1SpeedValue);
        Assert.Equal("0.25", vm.Motor2MoveValue);
        Assert.Equal("2.5", vm.Motor2SpeedValue);
        Assert.Equal("1000", vm.Motor3MoveValue);
        Assert.Equal("10000", vm.Motor3SpeedValue);
        for (byte i = 0; i < original.Length; i++)
            Assert.Equal(original[i], MotionRequest(vm, i));
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.False(vm.HasUnsavedProfileChanges);
    }

    [Fact]
    public async Task MotionUnits_PreserveEditedTransportIntervalAcrossRoundingAndRebinding()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        var vm = harness.ViewModel;
        vm.SelectedScanMotor = "Motor2";
        vm.MotorDistancePerLineValue = string.Empty;
        vm.Motor2SpeedValue = "1234.5678";
        var request = MotionRequest(vm, 1);
        var before = harness.Workspace.Snapshot;
        Assert.True(vm.HasUnsavedProfileChanges);

        foreach (var unit in new[] { "mm", "um", "steps", "um", "mm" })
        {
            vm.Motor2SpeedUnit = unit;
            vm.Motor2MoveUnit = unit;
            var speed = vm.Motor2SpeedValue;
            var distance = vm.Motor2MoveValue;
            using (vm.BeginMotionInputBindingInitialization())
            {
                vm.Motor2MoveUnit = vm.Motor2SpeedUnit = null!;
                vm.Motor2MoveUnit = vm.Motor2SpeedUnit = unit;
            }
            Assert.Equal(speed, vm.Motor2SpeedValue);
            Assert.Equal(distance, vm.Motor2MoveValue);
            Assert.Equal(request, MotionRequest(vm, 1));
            Assert.Same(before, harness.Workspace.Snapshot);
            Assert.True(vm.HasUnsavedProfileChanges);
        }

        vm.Motor2SpeedValue = "4";
        Assert.NotEqual(request, MotionRequest(vm, 1));
        Assert.NotEqual(before.CurrentDraft.AcquisitionSettings!.MotorIntervalNs,
            harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings!.MotorIntervalNs);
    }

    [Fact]
    public async Task MotionUnits_InvalidNumbersNeverBecomeValidThroughAUnitChange()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null, connected: true);
        var vm = harness.ViewModel;
        vm.Motor1MoveValue = "0.5";
        vm.Motor1MoveUnit = "mm";
        Assert.Empty(vm.Motor1MoveValue);
        Assert.False(vm.MoveMotorCommand.CanExecute("1"));
        vm.Motor1MoveValue = "0.5";
        vm.Motor1SpeedValue = "1E40";
        vm.Motor1SpeedUnit = "um";
        Assert.Empty(vm.Motor1SpeedValue);
        Assert.False(vm.MoveMotorCommand.CanExecute("1"));
        vm.Motor1SpeedValue = "5000";
        Assert.Equal((200u, 500000u), MotionRequest(vm, 0));
        typeof(ScanDebugViewModel).GetMethod("ResetMotionInputs", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(vm, null);
        Assert.Equal("steps", vm.Motor1MoveUnit);
        Assert.Equal("steps", vm.Motor1SpeedUnit);
        Assert.Equal("200", vm.Motor1MoveValue);
        Assert.Equal((200u, 500000u), MotionRequest(vm, 0));
    }

    private static (uint Steps, uint Interval) MotionRequest(ScanDebugViewModel vm, byte motorId)
    {
        object?[] args = [motorId, null, null];
        var valid = (bool)typeof(ScanDebugViewModel).GetMethod("TryBuildMotorMoveRequest",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, args)!;
        Assert.True(valid, args[2]?.ToString());
        var request = args[1]!;
        uint Read(string name) => (uint)request.GetType().GetProperty(name)!.GetValue(request)!;
        return (Read("Steps"), Read("IntervalNs"));
    }
}
