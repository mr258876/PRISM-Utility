using System.Reflection;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Models;
using PRISM_Utility.ViewModels;
using Windows.Storage;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanSavedProfileHandoffBehaviorTests
{
    [Fact]
    public async Task SharedScanPlan_InspectionParticipationAndOrientationStayIndependent()
    {
        var harness = CreateHarness();
        await harness.DeviceSettings.SetSettingsAsync(harness.DeviceSettings.Settings with
        {
            Channel1Role = "IR", Channel2Role = "Blue", Channel3Role = "White", Channel4Role = "Red"
        });
        var vm = harness.ViewModel;
        await vm.SynchronizeWorkspaceDraftAsync();
        var before = harness.Workspace.Snapshot.CurrentDraft;
        vm.SelectedPlanRole = "White";
        Assert.False(vm.SelectedPlanPass!.IsIncluded);
        Assert.Same(before, harness.Workspace.Snapshot.CurrentDraft);
        Assert.True(vm.SetPlanChannelIncluded("White", true));
        Assert.True(vm.SelectedPlanPass.IsIncluded);
        Assert.Equal(before.ScanRecipeSettings, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings);
        Assert.True(vm.SetPlanChannelIncluded("Blue", false));
        Assert.True(vm.SetPlanChannelIncluded("Red", false));
        Assert.True(vm.SetPlanChannelIncluded("IR", false));
        Assert.False(vm.SetPlanChannelIncluded("White", false));
        var last = Assert.Single(vm.ScanPassPlan, pass => pass.IsIncluded);
        Assert.Equal("White", last.Role);
        Assert.False(last.CanToggle);
        Assert.False(vm.IsDualFileDngExportAvailable);
        Assert.Equal(new[] { "Unused", "Unused", "White", "Unused" },
            harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings!.AcquisitionChannelAssignment!.Roles);
        await vm.SynchronizeWorkspaceDraftAsync();
        Assert.Equal("White", Assert.Single(vm.ScanPassPlan, pass => pass.IsIncluded).Role);
        Assert.True(vm.SetPlanChannelIncluded("Blue", true));
        Assert.True(GetProjectedScanAssignment(vm).Channel2Reversed);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task SharedScanPlan_PendingTuningInputsBlockCaptureWhileRowsAndChannelsCanStillBeRepaired()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        vm.TryPublishWorkspaceDraft = () => false;
        await vm.SynchronizeWorkspaceDraftAsync();
        Assert.False(vm.IsConfigProfileLoaded);
        var before = harness.Workspace.Snapshot.CurrentDraft;
        Assert.Equal(before.AcquisitionSettings!.Rows.ToString(), vm.SelectedRows);
        vm.SelectedRows = "unfinished";
        Assert.True(vm.HasUnpublishedScanInput);
        Assert.False(Assert.Single(vm.PreparationSteps, step => step.Action == ScanPreparationAction.UseSavedConfiguration).IsEnabled);
        Assert.False(vm.UseSavedFilmProfileCommand.CanExecute(null));
        vm.SelectedRows = "777";
        Assert.True(Assert.Single(vm.PreparationSteps, step => step.Action == ScanPreparationAction.UseSavedConfiguration).IsEnabled);
        Assert.True(vm.SetPlanChannelIncluded("IR", false));
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.True(vm.HasWorkspaceReadinessMessage);
        var edited = harness.Workspace.Snapshot.CurrentDraft;
        Assert.Equal(777, edited.AcquisitionSettings!.Rows);
        Assert.DoesNotContain("IR", edited.AcquisitionSettings.AcquisitionChannelAssignment!.Roles);
        Assert.Equal(before.ScanRecipeSettings, edited.ScanRecipeSettings);
        vm.TryPublishWorkspaceDraft = () => true;
        await vm.SynchronizeWorkspaceDraftAsync();
        Assert.True(vm.IsConfigProfileLoaded, vm.WorkspaceReadinessText);
        Assert.Equal("777", vm.SelectedRows);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task SharedDraft_ProjectsWithoutReplacingLibraryAndValidScanEditsReturnToTheSameDraft()
    {
        var harness = CreateHarness();
        var draft = harness.Workspace.Snapshot.CurrentDraft;
        var edited = new ScanFilmProfileDraft("Working configuration", draft.SavedAtUtc, draft.ChannelProfiles,
            draft.SelectedCalibrationChannel, draft.AcquisitionSettings! with { Rows = 777 }, draft.ScanRecipeSettings);
        harness.Workspace.SetCurrentDraft(edited);

        await harness.ViewModel.SynchronizeWorkspaceDraftAsync();

        Assert.True(harness.ViewModel.IsConfigProfileLoaded, harness.ViewModel.WorkspaceReadinessText);
        Assert.Equal("Working configuration", harness.ViewModel.SelectedConfigProfileName);
        Assert.Equal("777", harness.ViewModel.SelectedRows);
        Assert.Equal(0, harness.Repository.ReplaceCount);
        Assert.False(harness.ViewModel.HasUnpublishedScanInput);
        Assert.Equal(edited.AcquisitionSettings, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings);
        Assert.Equal(edited.ScanRecipeSettings, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings);
        Assert.Equal(harness.Document.ProfileName, harness.Workspace.Snapshot.BaselineDraft.ProfileName);

        harness.ViewModel.SelectedRows = "2048";
        Assert.Equal(2048, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings!.Rows);
        Assert.Equal(2750u, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings.MotorIntervalNs);
        Assert.Equal(12.5, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings.TargetLinePitchMicrometers);
        Assert.Equal(edited.AcquisitionSettings!.AcquisitionChannelAssignment, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings.AcquisitionChannelAssignment);
        Assert.Equal(edited.ScanRecipeSettings, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings);
        Assert.True(harness.Workspace.Snapshot.IsDirty);
        Assert.Equal("Working configuration", harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        Assert.Equal(0, harness.Repository.ReplaceCount);
        await harness.ViewModel.CleanupAsync();
    }

    [Fact]
    public async Task SharedDraft_QueuedNotificationsDoNotRepublishTheSameEditorInput()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        var dispatcher = GetScanField<RecordingUiDispatcher>(vm, "_dispatcher");
        dispatcher.AutoDrain = false;
        var publications = 0;
        vm.TryPublishWorkspaceDraft = () =>
        {
            if (++publications > 1) return false; // Bound a regression instead of allowing an event loop.
            var current = harness.Workspace.Snapshot.CurrentDraft;
            harness.Workspace.SetCurrentDraft(new(current.ProfileName, current.SavedAtUtc, current.ChannelProfiles,
                current.SelectedCalibrationChannel, current.AcquisitionSettings, current.ScanRecipeSettings));
            return true;
        };

        await vm.SynchronizeWorkspaceDraftAsync();
        dispatcher.DrainAll();

        Assert.Equal(1, publications);
        Assert.True(vm.IsConfigProfileLoaded, vm.WorkspaceReadinessText);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task SharedDraft_InvalidTuningInputsCannotLeaveAnOlderConfigurationRunnable()
    {
        var harness = CreateHarness();
        await harness.ViewModel.SynchronizeWorkspaceDraftAsync();
        Assert.True(harness.ViewModel.IsConfigProfileLoaded);
        harness.ViewModel.TryPublishWorkspaceDraft = () => false;

        await harness.ViewModel.SynchronizeWorkspaceDraftAsync();

        Assert.False(harness.ViewModel.IsConfigProfileLoaded);
        Assert.True(harness.ViewModel.HasWorkspaceReadinessMessage);
        Assert.Null(harness.ViewModel.LoadedFilmProfileEditRequest);
        Assert.Equal(harness.Document.ProfileName, harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        await harness.ViewModel.CleanupAsync();
    }

    [Fact]
    public async Task SharedDraft_IncompleteScanTextIsRetainedUntilItCanBePublished()
    {
        var harness = CreateHarness();
        await harness.ViewModel.SynchronizeWorkspaceDraftAsync();
        var rows = harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings!.Rows;
        harness.ViewModel.SelectedRows = "unfinished";

        Assert.True(harness.ViewModel.HasUnpublishedScanInput);
        Assert.Equal(rows, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings.Rows);
        await harness.ViewModel.SynchronizeWorkspaceDraftAsync();
        Assert.Equal("unfinished", harness.ViewModel.SelectedRows);

        harness.ViewModel.SelectedRows = "1024";
        Assert.False(harness.ViewModel.HasUnpublishedScanInput);
        Assert.Equal(1024, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings.Rows);
        await harness.ViewModel.CleanupAsync();
    }

    [Fact]
    public async Task SharedDraft_PendingScanInputSurvivesTuningChangesAndMergesOnlyTheEditedScanField()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        await vm.SynchronizeWorkspaceDraftAsync();
        vm.SelectedRows = "unfinished";
        var current = harness.Workspace.Snapshot.CurrentDraft;
        var recipe = current.ScanRecipeSettings! with
        {
            ColorManagement = current.ScanRecipeSettings!.ColorManagement! with { OutputGamma = 2.8 }
        };
        harness.Workspace.SetCurrentDraft(new(current.ProfileName, current.SavedAtUtc, current.ChannelProfiles,
            current.SelectedCalibrationChannel, current.AcquisitionSettings, recipe));
        await vm.SynchronizeWorkspaceDraftAsync();

        Assert.Equal("unfinished", vm.SelectedRows);
        Assert.True(vm.HasUnpublishedScanInput);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.Equal(2.8, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!.OutputGamma);

        vm.SelectedRows = "2048";
        await vm.SynchronizeWorkspaceDraftAsync();
        Assert.Equal(2048, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings!.Rows);
        Assert.Equal(2.8, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!.OutputGamma);
        Assert.Equal("2.8", vm.OutputGamma);
        Assert.False(vm.HasUnpublishedScanInput);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task Results_KeepTheSelectedAcquisitionWhileLaterCapturesEvictOtherOldRecords()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        await vm.StartScanCommand.ExecuteAsync(null);
        var first = Assert.Single(vm.CapturedResults);
        first.Processing.OutputGamma = "1.8";
        var source = first.Result;
        Assert.Same(source, GetScanField<ScanWorkflowResult>(vm, "_lastResult"));
        for (var index = 0; index < 3; index++)
            await vm.StartScanCommand.ExecuteAsync(null);

        Assert.Equal(new[] { 4, 3, 1 }, vm.CapturedResults.Select(item => item.Sequence).ToArray());
        Assert.Same(first, vm.SelectedCaptureResult);
        Assert.Same(source, first.Result);
        Assert.True(vm.HasResultHistoryNotice);
        var latest = vm.CapturedResults[0];
        Assert.NotSame(source, latest.Result);
        Assert.Same(latest.Result, GetScanField<ScanWorkflowResult>(vm, "_lastResult"));
        Assert.NotSame(first.Processing, latest.Processing);
        Assert.NotEqual("1.8", latest.Processing.OutputGamma);
        Assert.Equal(new[] { ScanDngExportMode.LinearRaw4 }, vm.ResultDngModeOptions);
        Assert.True(vm.HasSingleResultDngMode);
        Assert.False(vm.CanChooseResultDngMode);
        Assert.Equal($"{first.Name} · {first.Caption} · {first.ChannelSummary}", first.SelectionSummary);
        await vm.CleanupAsync();
        Assert.Empty(vm.CapturedResults);
        Assert.Empty(vm.ResultDngModeOptions);
    }

    [Fact]
    public async Task Results_OutputContextFreezesSelectedHistoryAndItsOwnProcessingWithoutReplacingLiveSource()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        await vm.StartScanCommand.ExecuteAsync(null);
        var first = vm.SelectedCaptureResult!;
        first.Processing.OutputGamma = "1.8";
        await vm.StartScanCommand.ExecuteAsync(null);
        var latest = vm.CapturedResults[0];
        vm.OutputGamma = "3.1";
        object?[] args = [true, null, string.Empty];
        var captured = (bool)typeof(ScanViewModel).GetMethod("TryCaptureOutputContext", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, args)!;
        Assert.True(captured, (string?)args[2]);
        var context = args[1]!;
        object? Property(string name) => context.GetType().GetProperty(name)!.GetValue(context);

        vm.SelectLatestResult();
        latest.Processing.OutputGamma = "2.4";

        Assert.Same(first.Result, Property("Result"));
        Assert.Same(first.ChannelProfiles, Property("Profiles"));
        Assert.Equal(1.8, Assert.IsType<ScanColorManagementOptions>(Property("Color")).OutputGamma);
        Assert.Same(latest.Result, GetScanField<ScanWorkflowResult>(vm, "_lastResult"));
        Assert.Same(latest, vm.SelectedCaptureResult);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task Scan_ChangedParametersDuringValidationCannotStartAnOutdatedRequest()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        var coordinator = (CapturedOutputCoordinator)GetScanField<IScanWorkflowSessionCoordinator>(vm, "_scanSessionCoordinator");
        coordinator.BeforeValidationReturns = () =>
        {
            vm.SelectedRows = vm.SelectedRows == "512" ? "1024" : "512";
            return Task.CompletedTask;
        };
        var workflow = (CapturedOutputWorkflow)GetScanField<IScanWorkflowService>(vm, "_workflow");

        await vm.StartScanCommand.ExecuteAsync(null);

        Assert.Null(workflow.Request);
        Assert.Empty(vm.CapturedResults);
        Assert.False(vm.IsRunning);
        Assert.Contains("changed during preparation", vm.StatusText, StringComparison.Ordinal);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task Results_OutputFailureStaysVisibleInTheIndependentResultWorkspace()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        await vm.StartScanCommand.ExecuteAsync(null);
        var images = DispatchProxy.Create<IScanChannelImageService, HeldResultsPicker>();
        ((HeldResultsPicker)(object)images).Failure = new IOException("Output location unavailable");
        SetScanPrivateField(vm, "_channelImages", images);

        await vm.ExportDngChannelsCommand.ExecuteAsync(null);

        Assert.False(vm.IsOutputOperationRunning);
        Assert.True(vm.HasOutputFeedback);
        Assert.Equal(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error, vm.OutputFeedbackSeverity);
        Assert.Equal(vm.OutputFeedbackText, vm.SelectedCaptureResult!.OutputFeedback);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task Results_LeavingDuringOutputDoesNotCancelAndExplicitCancelRemainsBusyUntilPickerReturns()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        await vm.StartScanCommand.ExecuteAsync(null);
        var selected = vm.SelectedCaptureResult;
        var images = DispatchProxy.Create<IScanChannelImageService, HeldResultsPicker>();
        var picker = (HeldResultsPicker)(object)images;
        SetScanPrivateField(vm, "_channelImages", images);
        var output = vm.ExportDngChannelsCommand.ExecuteAsync(null);
        await picker.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsOutputOperationRunning);

        vm.Deactivate();
        Assert.True(GetScanField<bool>(vm, "_areSessionEventsSubscribed"));
        Assert.False(vm.ExportDngChannelsCommand.IsCancellationRequested);
        Assert.False(vm.IsResultSelectionEnabled);
        vm.ExportDngChannelsCancelCommand.Execute(null);
        Assert.True(vm.IsOutputOperationRunning);
        Assert.Contains("Waiting for the current output step", vm.StatusText, StringComparison.Ordinal);

        picker.Completion.SetResult(null);
        await output;
        Assert.False(vm.IsOutputOperationRunning);
        Assert.False(GetScanField<bool>(vm, "_areSessionEventsSubscribed"));
        Assert.Same(selected, vm.SelectedCaptureResult);
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task Results_LeavingWhileScanningKeepsCaptureAliveAndThePreviouslySelectedResultStable()
    {
        var harness = await CreateResultsHarnessAsync();
        var vm = harness.ViewModel;
        var workflow = new PreviewLifecycleWorkflow(DispatchProxy.Create<IScanWorkflowService, CapturedOutputWorkflow>());
        SetScanPrivateField(vm, "_workflow", workflow);
        await vm.StartScanCommand.ExecuteAsync(null);
        var first = vm.SelectedCaptureResult!;
        var next = vm.StartScanCommand.ExecuteAsync(null);
        await workflow.SecondRunEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        vm.Deactivate();
        Assert.True(vm.IsRunning);
        Assert.False(GetScanField<CancellationTokenSource>(vm, "_scanCts").IsCancellationRequested);
        Assert.Same(first, vm.SelectedCaptureResult);
        workflow.SecondRunCompletion.SetResult(first.Result with { CaptureId = Guid.NewGuid() });
        await next;

        Assert.False(vm.IsRunning);
        Assert.Equal(2, vm.CapturedResults.Count);
        Assert.Same(first, vm.SelectedCaptureResult);
        Assert.False(GetScanField<bool>(vm, "_areSessionEventsSubscribed"));
        await vm.CleanupAsync();
    }

    [Fact]
    public async Task ResultColorActionsFollowTheChannelsActuallyCapturedInEachHistoryEntry()
    {
        var vm = CreateHarness().ViewModel;
        ScanCaptureRecord Capture(int sequence, params byte[] slots)
        {
            var passes = slots.Select((slot, index) =>
                new ScanPassCapture(index + 1, slot, true, 1, 0, new byte[ScanDebugConstants.BytesPerLine])).ToList();
            return new ScanCaptureRecord(sequence, DateTimeOffset.UtcNow, "Test",
                new ScanWorkflowResult(1, passes, 0, 0, 1200, 52000),
                new ScanChannelAssignment("Red", "Green", "Blue", "White", false, false, false, false),
                WhiteLightSource.DedicatedLed, new Dictionary<string, ScanChannelCalibrationProfile>(),
                ScanColorManagementOptions.CreateDefault(), ScanChannelAlignmentMode.Ecc, ScanDngExportMode.LinearRaw4);
        }

        var rgb = Capture(1, 0, 1, 2);
        var raw = Capture(2, 0, 1, 3);
        vm.CapturedResults.Add(rgb);
        vm.CapturedResults.Add(raw);
        vm.SelectedCaptureResult = rgb;
        Assert.True(vm.HasSelectedResultRgb);
        Assert.True(vm.SaveRgbImageCommand.CanExecute(null));
        vm.SelectedCaptureResult = raw;
        Assert.False(vm.HasSelectedResultRgb);
        Assert.False(vm.SaveRgbImageCommand.CanExecute(null));
        Assert.True(vm.ExportDngChannelsCommand.CanExecute(null));
        vm.SelectedCaptureResult = null;
        Assert.False(vm.HasSelectedResultRgb);
        await vm.CleanupAsync();
    }

    private static async Task<Harness> CreateResultsHarnessAsync()
    {
        var harness = await CreateWhiteScanHarnessAsync(WhiteLightSource.RgbComposite, whiteOnly: true);
        var vm = harness.ViewModel;
        vm.IsPreviewEnabled = false;
        var session = DispatchProxy.Create<IScanSessionService, CapturedOutputSession>();
        var coordinator = DispatchProxy.Create<IScanWorkflowSessionCoordinator, CapturedOutputCoordinator>();
        ((CapturedOutputCoordinator)(object)coordinator).Session = session;
        SetScanPrivateField(vm, "_scanSessionCoordinator", coordinator);
        SetScanPrivateField(vm, "_workflow", DispatchProxy.Create<IScanWorkflowService, CapturedOutputWorkflow>());
        SetScanPrivateField(vm, "_channelImages", DispatchProxy.Create<IScanChannelImageService, CapturedOutputImages>());
        vm.IsDevicesPresent = true;
        vm.IsConnected = true;
        return harness;
    }

    private static T GetScanField<T>(ScanViewModel vm, string name)
        => (T)typeof(ScanViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;

    public class HeldResultsPicker : DispatchProxy
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Exception? Failure { get; set; }
        public TaskCompletionSource<StorageFolder?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != "PickDngExportFolderAsync")
                throw new InvalidOperationException($"Unexpected output call: {method.Name}");
            Entered.TrySetResult();
            return Failure is null ? Completion.Task : Task.FromException<StorageFolder?>(Failure);
        }
    }
}
