using System.Globalization;
using Microsoft.UI.Xaml;
using PRISM_Utility.Core.Models;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    private static Task<StatusHarness> CreateFocusInteractionHarnessAsync()
    {
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) };
        return CreateAttachedHarnessAsync(profiles, CreateDraft(profiles, "Red"), previewSample: 321, connected: true);
    }

    [Fact]
    public async Task FocusInteraction_PreviewFollowsTaskAndClearsCompetingDragModes()
    {
        var harness = await CreateFocusInteractionHarnessAsync();
        var vm = harness.ViewModel;
        InvokeApplyScanFrame(vm);
        await harness.FlushAsync();
        vm.SetPreviewRoiOwner(ScanRoiOperationOwner.AdcCalibration);
        vm.IsRoiEditModeEnabled = true;
        Assert.True(vm.CanMutateRoiFromPreview);
        vm.SetPreviewRoiOwner(ScanRoiOperationOwner.AutoFocus);
        Assert.False(vm.CanMutateRoiFromPreview);
        Assert.Equal("Focus Overall", vm.SelectedRoiSelection);

        // Choosing another copy destination in observation tools must not redirect the drag.
        vm.SelectedRoiSelection = "BW Active";
        vm.IsRoiEditModeEnabled = true;
        Assert.Equal(vm.SelectedFocusRoiSelection, vm.SelectedRoiSelection);
        var before = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings;
        var range = before.FocusOverallRange with { Start = before.FocusOverallRange.Start - 1 };
        vm.UpdateSelectedRoiRange(range.Start, range.EndInclusive, ScanDebugConstants.DecodedPixelsPerLine);
        var after = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings;
        Assert.Equal(before.EffectiveRange, after.EffectiveRange);
        Assert.Equal(range, after.FocusOverallRange);

        vm.IsColumnSampleEditModeEnabled = true;
        Assert.True(vm.CanMutateColumnSampleFromPreview);
        Assert.False(vm.IsRoiEditModeEnabled);
        vm.IsRoiEditModeEnabled = true;
        Assert.False(vm.IsColumnSampleEditModeEnabled);
        vm.IsObservationSelectionEnabled = true;
        Assert.False(vm.IsRoiEditModeEnabled);
        vm.SetPreviewRoiOwner(null);
        Assert.False(vm.IsObservationSelectionEnabled);
        Assert.False(vm.IsRoiEditModeEnabled);
        Assert.False(vm.IsColumnSampleEditModeEnabled);
    }

    [Theory]
    [InlineData("Focus Overall", -1)]
    [InlineData("Focus Left", 1)]
    [InlineData("Focus Right", 1)]
    public async Task FocusInteraction_PendingRangeBlocksAutofocusEvenAfterChangingTargets(string selection, int delta)
    {
        var harness = await CreateFocusInteractionHarnessAsync();
        var vm = harness.ViewModel;
        vm.SetPreviewRoiOwner(ScanRoiOperationOwner.AutoFocus);
        vm.SelectedFocusRoiSelection = selection;
        Assert.True(vm.CanRunAutoFocusAction);
        var start = int.Parse(vm.FocusRoiStartInput, CultureInfo.InvariantCulture) + delta;
        vm.FocusRoiStartInput = "0" + start.ToString(CultureInfo.InvariantCulture);
        Assert.True(vm.CanApplyFocusRoiInput);
        Assert.False(vm.CanRunAutoFocusAction);
        vm.SelectedFocusRoiSelection = selection == "Focus Overall" ? "Focus Left" : "Focus Overall";
        Assert.Equal(selection, vm.PendingFocusRoiSelection);
        Assert.Equal(Visibility.Visible, vm.PendingFocusRoiVisibility);
        Assert.False(vm.AutoFocusCommand.CanExecute(null));
        Assert.False(vm.QuickFocusCommand.CanExecute(null));
        Assert.False(vm.FineFocusCommand.CanExecute(null));
        Assert.False(InvokeTryBuildAutofocusRequest(vm, out _));

        vm.SelectedFocusRoiSelection = selection;
        vm.ApplyFocusRoiInputsCommand.Execute(null);
        Assert.Equal(start.ToString(CultureInfo.InvariantCulture), vm.FocusRoiStartInput);
        Assert.Null(vm.PendingFocusRoiSelection);
        Assert.True(vm.CanRunAutoFocusAction);
        vm.FocusRoiStartInput = "invalid";
        Assert.False(vm.CanApplyFocusRoiInput);
        Assert.False(vm.CanRunAutoFocusAction);
        vm.ReloadFocusRoiInputsCommand.Execute(null);
        Assert.True(vm.CanRunAutoFocusAction);
    }

    [Fact]
    public async Task FocusInteraction_CustomSearchTextSurvivesPresetSwitchIncludingInvalidFields()
    {
        var harness = await CreateFocusInteractionHarnessAsync();
        var vm = harness.ViewModel;
        vm.SelectedAutofocusPreset = ScanAutofocusPresetKind.Custom;
        vm.AutofocusSampleRows = "0";
        vm.AutofocusTiltProbeSteps = "0.37";
        vm.AutofocusZProbeSteps = "1.2";
        vm.AutofocusMotorIntervalUs = "610";
        vm.AutofocusMaxTiltIterations = "5";
        vm.AutofocusMaxZIterations = "7";
        vm.SelectedAutofocusPreset = ScanAutofocusPresetKind.Standard;
        Assert.Equal(Visibility.Collapsed, vm.AutofocusBoundsErrorVisibility);
        vm.SelectedAutofocusPreset = ScanAutofocusPresetKind.Quick;
        vm.SelectedAutofocusPreset = ScanAutofocusPresetKind.Custom;
        Assert.Equal("0", vm.AutofocusSampleRows);
        Assert.Equal("0.37", vm.AutofocusTiltProbeSteps);
        Assert.Equal("1.2", vm.AutofocusZProbeSteps);
        Assert.Equal("610", vm.AutofocusMotorIntervalUs);
        Assert.Equal("5", vm.AutofocusMaxTiltIterations);
        Assert.Equal("7", vm.AutofocusMaxZIterations);
        Assert.Equal(Visibility.Visible, vm.AutofocusBoundsErrorVisibility);
        Assert.False(vm.CanStartManualFocusAction);
        Assert.False(vm.CanRunAutoFocusAction);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FocusInteraction_KeyboardJogsOnceAndLeavingTaskAbortsInFlightHold(bool singleStep)
    {
        var motion = new FocusMotionProbe { BlockFirstManualMove = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var vm = harness.ViewModel;
        vm.BeginManualFocusHold(positive: true, singleStep: singleStep);
        var task = ReadPrivateField<Task>(vm, "_manualFocusTask")!;
        await motion.FirstManualMoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (!singleStep)
            vm.EndManualFocusHold(abortCurrent: true);
        motion.ReleaseFirstManualMove.TrySetResult(null);
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(singleStep ? 2 : 1, motion.ManualMoveRequests.Count);
        Assert.Equal(singleStep ? 1 : 0, motion.ScanRequests.Count);
        Assert.False(vm.IsManualFocusing);
    }
}
