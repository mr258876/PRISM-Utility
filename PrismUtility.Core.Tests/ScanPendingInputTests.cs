using PRISM_Utility.ViewModels;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanSavedProfileHandoffBehaviorTests
{
    [Fact]
    public async Task IncompleteScan_SaveAndOpenBeforePageActivation_PreservesEditsAndBlocksCapture()
    {
        var source = CreateHarness();
        var destination = CreateHarness();
        var editor = source.ViewModel;
        var reopened = destination.ViewModel;
        try
        {
            await editor.SynchronizeWorkspaceDraftAsync();
            editor.SelectedRows = "";
            editor.OutputGamma = "2..";
            editor.MotorDistancePerLineValue = " ";
            editor.IsWarmUpEnabled = false;
            Assert.True(editor.HasUnsavedScanInputs);
            var text = Assert.IsType<string>(editor.CapturePendingScanInputs());
            Assert.True(ScanViewModel.ArePendingScanInputsValid(text));
            editor.AcceptPendingScanInputs(text);
            Assert.False(editor.HasUnsavedScanInputs);
            Assert.True(editor.HasUnpublishedScanInput);

            reopened.RestorePendingScanInputs(text);
            Assert.Equal(text, reopened.CapturePendingScanInputs());
            Assert.True(reopened.HasUnpublishedScanInput);
            Assert.False(reopened.HasUnsavedScanInputs);
            await reopened.SynchronizeWorkspaceDraftAsync();
            await reopened.SynchronizeWorkspaceDraftAsync();
            Assert.Equal("", reopened.SelectedRows);
            Assert.Equal("2..", reopened.OutputGamma);
            Assert.Equal(" ", reopened.MotorDistancePerLineValue);
            Assert.False(reopened.IsWarmUpEnabled);
            Assert.False(reopened.IsConfigProfileLoaded);
            Assert.False(reopened.StartScanCommand.CanExecute(null));
            Assert.False(reopened.UseSavedFilmProfileCommand.CanExecute(null));
            Assert.False(reopened.HasUnsavedScanInputs);
            Assert.Equal(0, destination.Repository.ReplaceCount);

            reopened.SelectedRows = "512";
            reopened.OutputGamma = "2.7";
            Assert.True(reopened.HasUnsavedScanInputs);
            Assert.True(reopened.HasUnpublishedScanInput);
            reopened.MotorDistancePerLineValue = "0.01";
            await reopened.SynchronizeWorkspaceDraftAsync();
            Assert.Null(reopened.CapturePendingScanInputs());
            Assert.False(reopened.HasUnpublishedScanInput);
            Assert.True(reopened.HasUnsavedScanInputs);
            var current = destination.Workspace.Snapshot.CurrentDraft;
            Assert.Equal(512, current.AcquisitionSettings!.Rows);
            Assert.False(current.AcquisitionSettings.WarmUpEnabled);
            Assert.Equal(2.7, current.ScanRecipeSettings!.ColorManagement!.OutputGamma);
            reopened.AcceptPendingScanInputs(null);
            Assert.False(reopened.HasUnsavedScanInputs);
        }
        finally
        {
            await editor.CleanupAsync();
            await reopened.CleanupAsync();
        }
    }

    [Fact]
    public async Task IncompleteScan_SaveInFlightAndRepairToOriginalValue_TrackTheActualSavedText()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        try
        {
            await vm.SynchronizeWorkspaceDraftAsync();
            var rows = vm.SelectedRows;
            vm.SelectedRows = "invalid";
            var text = vm.CapturePendingScanInputs();
            vm.SelectedRows = "invalid later";
            vm.AcceptPendingScanInputs(text);
            Assert.True(vm.HasUnsavedScanInputs);
            Assert.Equal("invalid later", vm.SelectedRows);
            vm.SelectedRows = "invalid";
            Assert.False(vm.HasUnsavedScanInputs);
            vm.RestorePendingScanInputs(text);
            await vm.SynchronizeWorkspaceDraftAsync();
            vm.SelectedRows = rows;
            Assert.True(vm.HasUnsavedScanInputs);
            Assert.False(vm.HasUnpublishedScanInput);
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.True(vm.IsConfigProfileLoaded, vm.WorkspaceReadinessText);
            vm.SelectedRows = "not saved";
            vm.RestorePendingScanInputs(null);
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.False(vm.HasUnsavedScanInputs);
            Assert.False(vm.HasUnpublishedScanInput);
            Assert.Equal(rows, vm.SelectedRows);
        }
        finally { await vm.CleanupAsync(); }
    }

    [Fact]
    public async Task IncompleteScan_RestoreMergesOnlyLocalInputsOverNewerTuningEdits()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        try
        {
            await vm.SynchronizeWorkspaceDraftAsync();
            vm.SelectedRows = "unfinished";
            var current = harness.Workspace.Snapshot.CurrentDraft;
            var recipe = current.ScanRecipeSettings! with
            {
                ColorManagement = current.ScanRecipeSettings!.ColorManagement! with { OutputGamma = 2.8 }
            };
            harness.Workspace.SetCurrentDraft(new(current.ProfileName, current.SavedAtUtc, current.ChannelProfiles,
                current.SelectedCalibrationChannel, current.AcquisitionSettings, recipe));
            var text = vm.CapturePendingScanInputs();
            vm.RestorePendingScanInputs(text);
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.Equal("unfinished", vm.SelectedRows);
            Assert.Equal("2.8", vm.OutputGamma);
            vm.SelectedRows = "1024";
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.Equal(2.8, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!.OutputGamma);
        }
        finally { await vm.CleanupAsync(); }
    }

    [Fact]
    public async Task IncompleteScan_OpeningAnotherFileInvalidatesAnOlderDelayedProjection()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            harness.ColorSettings.NextInitialization = release.Task;
            var loading = vm.SynchronizeWorkspaceDraftAsync();
            vm.RestorePendingScanInputs("""{"Rows":"unfinished"}""");
            release.SetResult();
            await loading;
            Assert.False(vm.IsConfigProfileLoaded);
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.Equal("unfinished", vm.SelectedRows);
            Assert.False(vm.HasUnsavedScanInputs);
            Assert.True(vm.HasUnpublishedScanInput);
            Assert.False(vm.StartScanCommand.CanExecute(null));
        }
        finally
        {
            release.TrySetResult();
            await vm.CleanupAsync();
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"Rows":12}""")]
    [InlineData("""{"Rows":null}""")]
    [InlineData("""{"Rows":"","Rows":"a"}""")]
    [InlineData("""{"Rows":"","Unknown":true}""")]
    [InlineData("""{"Rows":""}{}""")]
    [InlineData("""{"LineDistance":"unfinished"}""")]
    [InlineData("""{"Gamma":"","AlignmentMode":999}""")]
    [InlineData("""{"WhitePointMode":"not-an-option"}""")]
    public void IncompleteScan_MalformedRawState_IsRejected(string raw)
        => Assert.False(ScanViewModel.ArePendingScanInputsValid(raw));
}
