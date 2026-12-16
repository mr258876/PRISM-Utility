using System.Globalization;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;
using PRISM_Utility.ViewModels;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    [Fact]
    public async Task ObservationCopy_ExplicitDestinationLeavesPreviewAndAppliedRangesAlone()
    {
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) };
        var harness = await CreateAttachedHarnessAsync(profiles, CreateDraft(profiles, "Red"), previewSample: 321, connected: true);
        var vm = harness.ViewModel;
        InvokeApplyScanFrame(vm);
        await harness.FlushAsync();
        vm.SetPreviewRoiOwner(ScanRoiOperationOwner.AdcCalibration);
        vm.SelectedAdcRoiSelection = "BW Shield";
        vm.IsRoiEditModeEnabled = true;
        Assert.Equal("BW Shield", vm.ObservationCopyTarget);
        var before = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings;
        var start = (before.FocusLeftRange.Start + 1).ToString(CultureInfo.InvariantCulture);
        var end = before.FocusLeftRange.EndInclusive.ToString(CultureInfo.InvariantCulture);

        vm.ObservationCopyTarget = "Focus Left";
        vm.ObservationStartInput = start;
        vm.ObservationEndInput = end;
        Assert.Equal("BW Shield", vm.SelectedRoiSelection);
        Assert.True(vm.CanMutateRoiFromPreview);
        Assert.Null(vm.PendingFocusRoiSelection);
        Assert.True(vm.UseObservationRangeForCalibrationCommand.CanExecute(null));
        vm.UseObservationRangeForCalibrationCommand.Execute(null);

        Assert.Equal("BW Shield", vm.SelectedRoiSelection);
        Assert.Equal("BW Shield", vm.SelectedAdcRoiSelection);
        Assert.Equal("Focus Overall", vm.SelectedFocusRoiSelection);
        Assert.Equal("Focus Left", vm.PendingFocusRoiSelection);
        Assert.Equal(before, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings);
        vm.SetPreviewRoiOwner(ScanRoiOperationOwner.AutoFocus);
        vm.SelectedFocusRoiSelection = vm.PendingFocusRoiSelection!;
        Assert.Equal(start, vm.FocusRoiStartInput);
        Assert.Equal(end, vm.FocusRoiEndInput);
        Assert.True(vm.CanApplyFocusRoiInput);
    }

    [Fact]
    public async Task ObservationCopy_DefaultDestinationTracksTheSelectedRange()
    {
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) };
        var harness = await CreateAttachedHarnessAsync(profiles, CreateDraft(profiles, "Red"));
        var vm = harness.ViewModel;
        var changes = new List<string?>();
        vm.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        vm.SelectedRoiSelection = "BW Shield";
        Assert.Contains(nameof(vm.ObservationCopyTarget), changes);
        Assert.Equal(vm.SelectedRoiSelection, vm.ObservationCopyTarget);
        var before = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings;
        vm.ObservationStartInput = (before.ShieldRange.Start + 1).ToString(CultureInfo.InvariantCulture);
        vm.ObservationEndInput = before.ShieldRange.EndInclusive.ToString(CultureInfo.InvariantCulture);
        Assert.True(vm.UseObservationRangeForCalibrationCommand.CanExecute(null));
        vm.UseObservationRangeForCalibrationCommand.Execute(null);
        Assert.Equal(vm.ObservationStartInput, vm.AdcShieldStartInput);
        Assert.Equal(vm.ObservationEndInput, vm.AdcShieldEndInput);
        Assert.Equal(before, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings);
    }

    [Fact]
    public async Task ObservationTools_OnlyInvalidOrReadOnlySelectionsShowHints()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        vm.PreviewFrame = new([1, 2, 3, 255], 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 1);
        var changes = new List<string?>();
        vm.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        vm.ObservationEndInput = "9";
        vm.ObservationStartInput = "10";
        Assert.Contains(nameof(vm.ObservationSelectionHintText), changes);
        Assert.NotEmpty(vm.ObservationSelectionHintText);
        Assert.False(vm.UseObservationRangeForCalibrationCommand.CanExecute(null));
        vm.ObservationStartInput = "5";
        Assert.Empty(vm.ObservationSelectionHintText);
        Assert.NotEmpty(vm.ObservationSelectionStatusText);
        Assert.Empty(vm.ObservationBaselineReadoutText);
        vm.SetObservationBaselineCommand.Execute(null);
        Assert.Contains(nameof(vm.ObservationBaselineReadoutText), changes);
        Assert.Equal("A · 1 × 1", vm.ObservationBaselineReadoutText);
        changes.Clear();
        vm.ToggleObservationBaselineCommand.Execute(null);
        Assert.Contains(nameof(vm.ObservationSelectionHintText), changes);
        Assert.NotEmpty(vm.ObservationSelectionHintText);
        Assert.False(vm.UseObservationRangeForCalibrationCommand.CanExecute(null));
        vm.ClearObservationBaselineCommand.Execute(null);
        Assert.Empty(vm.ObservationSelectionHintText);
        Assert.Empty(vm.ObservationBaselineReadoutText);
    }

    [Fact]
    public async Task ObservationTools_BaselineKeepsTheCapturedChannelMeanAndIdentifier()
    {
        var session = new StatusSession(isConnected: true,
            startScan: (rows, _, _) => Task.FromResult(new ScanStartResult(true, "sampled", new byte[rows * ScanDebugConstants.BytesPerLine])));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, scanSession: session, previewSample: 42, previewPresenter: new StatusPreviewPresenter(succeed: true));
        var vm = harness.ViewModel;
        foreach (var channel in vm.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        vm.SelectedCalibrationChannel = "Red";
        vm.IsPreviewEnabled = true;
        await InvokeRunSingleScanAsync(vm, 1, CancellationToken.None);
        for (var attempt = 0; attempt < 100 && vm.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }
        var raw = Assert.IsType<ScanRawSignalResult>(vm.RawSignalResult);
        var id = ReadPrivateField<Guid>(vm, "_rawCaptureId");
        vm.SetObservationBaselineCommand.Execute(null);
        var baseline = vm.ObservationBaselineReadoutText;
        Assert.Contains(ScanDebugViewModel.GetCalibrationChannelDisplayName("Red"), baseline);
        Assert.Contains(raw.Mean.ToString("F2", CultureInfo.CurrentCulture), baseline);
        Assert.Contains("#" + id.ToString("N")[..8], baseline);
        vm.SelectedCalibrationChannel = "Green";
        Assert.Equal(baseline, vm.ObservationBaselineReadoutText);
    }
}
