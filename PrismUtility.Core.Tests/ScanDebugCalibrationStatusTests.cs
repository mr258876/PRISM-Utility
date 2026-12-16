using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;
using PRISM_Utility.ViewModels;
using Windows.Storage;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    public ScanDebugCalibrationStatusTests()
        // The managed test host has no application resource package.
        => AppContext.SetSwitch("PRISM.Utility.UseResourceFallbacks", true);

    [Fact]
    public async Task FilmProfileSave_OfflineValidConfigurationIsSaveableAndPublishesSuccessfulExport()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        Assert.False(harness.ViewModel.IsConnected);
        Assert.True(harness.ViewModel.CanSaveFilmProfileFile);
        harness.FilmProfileFiles.ExportSucceeds = true;

        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(1, harness.ViewModel.FilmProfileExportVersion);
        Assert.NotNull(harness.Workspace.LastSavedDocument);
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
    }

    [Theory]
    [InlineData(null, "1380")]
    [InlineData(null, "unfinished")]
    [InlineData("SaveAs", "1380")]
    [InlineData("SaveAs", "unfinished")]
    public async Task FilmProfileSave_AdvancesFileBaselineWithoutReplacingEditsDuringWrite(string? mode, string edit)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        var vm = harness.ViewModel;
        var files = harness.FilmProfileFiles;
        files.ExportSucceeds = true;
        files.ExportFileName = "Original.json";
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.True(await vm.TrySelectCalibrationChannelAsync("Red"));
        await harness.FlushAsync();
        vm.ExposureMicroseconds = "1320";
        Assert.True(vm.SaveFilmProfileJsonCommand.CanExecute(mode));

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        files.ExportGate = release.Task;
        files.ExportFileName = mode == "SaveAs" ? "Renamed.json" : "Original.json";
        var saving = vm.SaveFilmProfileJsonCommand.ExecuteAsync(mode);
        Assert.False(saving.IsCompleted);
        var written = Assert.IsType<ScanFilmParameterProfileSet>(files.ExportedProfile);
        vm.ExposureMicroseconds = edit;
        await harness.FlushAsync();
        var edited = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"];
        release.SetResult();
        await saving;
        await harness.FlushAsync();

        FilmProfileRoundTripAssertions.EqualCompleteDocument(written, harness.Workspace.LastSavedDocument!);
        Assert.True(harness.Workspace.Snapshot.BaselineDraft.HasSameContentAs(ScanFilmProfileDraft.FromDocument(written).Draft));
        Assert.Equal(written.ProfileName, vm.FilmProfileName);
        Assert.Equal(written.ProfileName, harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        Assert.Equal(files.ExportFileName, vm.CurrentProfileNameText);
        Assert.Equal(edit, vm.ExposureMicroseconds);
        Assert.Equal(edited, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.Equal(edit == "unfinished", vm.HasUnpublishedWorkbenchInput);
        Assert.True(vm.CanSaveFilmProfileFile);
        Assert.Equal(edit != "unfinished", vm.CanSaveFilmProfileForScan);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.Equal("ScanDebug_ProfileStateUnsaved".GetLocalized(), vm.ProfileSaveStateText);
        Assert.Equal(InfoBarSeverity.Informational, vm.FilmProfileOperationSeverity);

        vm.ExposureMicroseconds = "1320";
        await harness.FlushAsync();
        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
    }

    [Fact]
    public async Task FilmProfileSave_CancelAfterPreviousSuccessDoesNotPublishAnotherExport()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        harness.FilmProfileFiles.ExportSucceeds = true;
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        var exportVersion = harness.ViewModel.FilmProfileExportVersion;
        var saved = harness.Workspace.LastSavedDocument;
        Assert.NotNull(saved);
        Assert.Equal(1, exportVersion);
        harness.FilmProfileFiles.ExportSucceeds = false;

        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(exportVersion, harness.ViewModel.FilmProfileExportVersion);
        FilmProfileRoundTripAssertions.EqualCompleteDocument(saved!, harness.Workspace.LastSavedDocument!);
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
    }

    [Fact]
    public async Task FilmProfileSave_UnmappedSelectedRolePersistsWithoutPublishingARunnableDocument()
    {
        // The compatibility fixture selects IR, which the default device does not map.
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var gateway = UseProfileFiles(harness);
        var missing = Assert.Single(harness.ViewModel.AcquisitionChannels, channel => channel.Role == "IR");
        Assert.True(missing.IsSelected);
        Assert.True(missing.LedIndex >= 5);
        Assert.True(harness.ViewModel.CanSaveFilmProfileFile);
        Assert.False(harness.ViewModel.CanSaveFilmProfileForScan);

        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Contains(harness.ViewModel.CurrentFilmProfileValidationIssues,
            issue => issue.FieldPath == "AcquisitionSettings.ChannelAssignment"
                && issue.Severity == ScanFilmProfileValidationSeverity.Error);
        Assert.NotNull(new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState);
        Assert.True(Assert.Single(harness.ViewModel.AcquisitionChannels, channel => channel.Role == "IR").IsSelected);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.Null(harness.Workspace.LastSavedDocument);
        Assert.Equal(0, harness.ViewModel.FilmProfileExportVersion);
    }

    [Fact]
    public async Task FilmProfileSave_InvalidInputStillAllowsSavingAndNotifiesWhyScanIsBlocked()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        Assert.True(harness.ViewModel.CanSaveFilmProfileFile);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        harness.ViewModel.SelectedRows = "invalid";

        Assert.True(harness.ViewModel.CanSaveFilmProfileFile);
        Assert.False(harness.ViewModel.CanSaveFilmProfileForScan);
        Assert.True(harness.ViewModel.SaveFilmProfileJsonCommand.CanExecute(null));
        Assert.False(string.IsNullOrWhiteSpace(harness.ViewModel.FilmProfileSaveHintText));
        Assert.Contains(nameof(ScanDebugViewModel.CanSaveFilmProfileFile), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.FilmProfileSaveHintText), notifications);
        Assert.Equal(0, harness.ViewModel.FilmProfileExportVersion);
    }

    [Fact]
    public async Task WorkbenchAdcRanges_AppliesBothRowsAtomicallyAndPreservesOtherOwnersAndChannels()
    {
        var red = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var green = CreateProfile(2000);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, red), ["Green"] = green }, "Red"),
            attachRuntimeBindings: true, parameters: parameters);
        var viewModel = harness.ViewModel;
        Assert.False(viewModel.ApplyWorkbenchAdcRangesCommand.CanExecute(null));
        Assert.False(viewModel.ReloadWorkbenchAdcRangesCommand.CanExecute(null));

        // Swapping the two ranges is valid as a pair. Applying either row alone
        // would overlap the other row's old range and must not be required.
        viewModel.AdcActiveStartInput = "20";
        viewModel.AdcActiveEndInput = "80";
        Assert.False(viewModel.ApplyWorkbenchAdcRangesCommand.CanExecute(null));
        Assert.True(viewModel.ReloadWorkbenchAdcRangesCommand.CanExecute(null));
        viewModel.AdcShieldStartInput = "100";
        viewModel.AdcShieldEndInput = "500";
        Assert.True(viewModel.ApplyWorkbenchAdcRangesCommand.CanExecute(null));
        Assert.Empty(viewModel.WorkbenchAdcRoiValidationIssueDisplays);
        Assert.Equal(red, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings);

        viewModel.ApplyWorkbenchAdcRangesCommand.Execute(null);
        await harness.FlushAsync();

        var actual = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles;
        Assert.Equal(red with { EffectiveRange = red.ShieldRange, ShieldRange = red.EffectiveRange }, actual["Red"].RoiSettings);
        Assert.Equal(green, actual["Green"]);
        Assert.Empty(viewModel.WorkbenchAdcRoiValidationIssueDisplays);
        Assert.Empty(viewModel.WorkbenchAdcRangeStatusText);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkbenchAdcRanges_CalibrationWaitsForApplyOrConflictReload(bool overlayChanged)
    {
        var red = CreateProfile(1000, CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400));
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red };
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var calibration = new StatusAutoCalibration(CreateProfile(1100).Parameters);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(profiles, CreateDraft(profiles, "Red"),
            attachRuntimeBindings: true, autoCalibration: calibration, connected: true,
            scanSession: session, sessionCoordinator: coordinator, parameters: parameters);
        await PrepareTodo15CandidateAsync(harness, coordinator);
        var vm = harness.ViewModel;
        var commands = new[] { vm.AutoBlackAdjustCommand, vm.AutoWhiteAdjustCommand, vm.AutoCalibrateCommand };
        Assert.All(commands, command => Assert.True(command.CanExecute(null)));
        vm.AdcActiveEndInput = "0490";
        if (overlayChanged)
        {
            vm.SelectedRoiSelection = "BW Active";
            vm.UpdateSelectedRoiRange(100, 600, ScanDebugConstants.DecodedPixelsPerLine);
        }
        Assert.Empty(vm.WorkbenchAdcRoiValidationIssueDisplays);
        Assert.NotEmpty(vm.WorkbenchAdcRangeStatusText);
        var loads = parameters.LoadCount;
        foreach (var command in commands)
        {
            Assert.False(command.CanExecute(null));
            await command.ExecuteAsync(null);
        }
        Assert.Equal(loads, parameters.LoadCount);
        Assert.Null(vm.PendingCalibrationResult);

        vm.ApplyWorkbenchAdcRangesCommand.Execute(null);
        if (overlayChanged)
        {
            Assert.All(commands, command => Assert.False(command.CanExecute(null)));
            vm.ReloadWorkbenchAdcRangesCommand.Execute(null);
        }
        Assert.Empty(vm.WorkbenchAdcRangeStatusText);
        Assert.Equal(overlayChanged ? "600" : "490", vm.AdcActiveEndInput);
        Assert.All(commands, command => Assert.True(command.CanExecute(null)));
        await vm.AutoBlackAdjustCommand.ExecuteAsync(null);
        Assert.Equal(overlayChanged ? 600 : 490, calibration.LastAutoBlackRoiSettings?.EffectiveRange.EndInclusive);
    }

    [Theory]
    [InlineData("not-a-number", ScanRoiValidationCode.Missing)]
    [InlineData("200", ScanRoiValidationCode.Overlap)]
    [InlineData("999999", ScanRoiValidationCode.OutOfBounds)]
    public async Task WorkbenchAdcRanges_InvalidShieldNeverPartiallyAppliesValidEffectiveRange(string shieldEnd, ScanRoiValidationCode code)
    {
        var red = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, red) }, "Red"),
            attachRuntimeBindings: true, parameters: parameters);
        var viewModel = harness.ViewModel;
        viewModel.AdcActiveEndInput = "490";
        viewModel.AdcShieldEndInput = shieldEnd;
        var draftBefore = harness.Workspace.Snapshot.CurrentDraft;
        var dirtyBefore = viewModel.HasUnsavedProfileChanges;
        Assert.Contains(viewModel.WorkbenchAdcRoiValidationIssueDisplays,
            display => display.Issue.FieldPath == "ShieldRange" && display.Issue.Code == code);

        viewModel.ApplyWorkbenchAdcRangesCommand.Execute(null);
        await harness.FlushAsync();

        Assert.True(draftBefore.HasSameContentAs(harness.Workspace.Snapshot.CurrentDraft));
        Assert.Equal(red, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings);
        Assert.Equal(dirtyBefore, viewModel.HasUnsavedProfileChanges);
        Assert.Equal("490", viewModel.AdcActiveEndInput);
        Assert.Equal(shieldEnd, viewModel.AdcShieldEndInput);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
    }

    [Fact]
    public async Task WorkbenchAdcRanges_AppliedOverlayChangePreventsStaleInputFromOverwritingNewBaseline()
    {
        var original = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var replacement = original with { EffectiveRange = new ScanColumnRange(100, 600) };
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, original) }, "Red"));
        harness.ViewModel.AdcActiveEndInput = "490";
        harness.ViewModel.SelectedRoiSelection = "BW Active";
        harness.ViewModel.UpdateSelectedRoiRange(100, 600, ScanDebugConstants.DecodedPixelsPerLine);
        await harness.FlushAsync();
        Assert.Equal("490", harness.ViewModel.AdcActiveEndInput);
        Assert.Contains("ScanDebug_Runtime_RoiNumericConflict".GetLocalizedFormat(harness.ViewModel.AdcRoiTargetText),
            harness.ViewModel.WorkbenchAdcRangeStatusText, StringComparison.Ordinal);

        harness.ViewModel.ApplyWorkbenchAdcRangesCommand.Execute(null);
        await harness.FlushAsync();

        Assert.Equal(replacement, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings);
        Assert.Equal("490", harness.ViewModel.AdcActiveEndInput);
        harness.ViewModel.ReloadWorkbenchAdcRangesCommand.Execute(null);
        Assert.Equal("600", harness.ViewModel.AdcActiveEndInput);
        Assert.Empty(harness.ViewModel.WorkbenchAdcRangeStatusText);
    }

    private static readonly IReadOnlyDictionary<string, ScanChannelCalibrationProfile> EmptyProfiles =
        new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase);

    private static ScanParameterSnapshot Todo15InputSnapshot { get; } = new(1_000, 0, 1, 0, 1, 48_000);

    [Theory]
    [InlineData(nameof(ScanDebugViewModel.IsAutoFocusing), "ScanDebug_RunActivityAutoFocus", "Auto focusing")]
    [InlineData(nameof(ScanDebugViewModel.IsManualFocusing), "ScanDebug_RunActivityManualFocus", "Manual focusing")]
    [InlineData(nameof(ScanDebugViewModel.IsAutoCalibrating), "ScanDebug_RunActivityAutoCalibration", "Auto calibrating")]
    [InlineData(nameof(ScanDebugViewModel.IsApplyingParameters), "ScanDebug_RunActivityApplyingParameters", "Applying channel parameters")]
    [InlineData(nameof(ScanDebugViewModel.IsApplyingDeviceClock), "ScanDebug_RunActivityApplyingDeviceClock", "Applying device clock")]
    [InlineData(nameof(ScanDebugViewModel.IsApplyingIllumination), "ScanDebug_RunActivityApplyingIllumination", "Applying illumination")]
    [InlineData(nameof(ScanDebugViewModel.IsApplyingMotion), "ScanDebug_RunActivityApplyingMotion", "Applying motion settings")]
    [InlineData(nameof(ScanDebugViewModel.IsUpdatingFocusMapping), "ScanDebug_RunActivityUpdatingFocusMapping", "Updating focus mapping")]
    [InlineData(nameof(ScanDebugViewModel.IsOutputOperationRunning), "ScanDebug_RunActivityOutputOperation", "Processing output")]
    [InlineData(nameof(ScanDebugViewModel.IsFilmProfileOperationRunning), "ScanDebug_RunActivityFilmProfileOperation", "Working with film profile")]
    [InlineData(nameof(ScanDebugViewModel.IsCalibrationRepositoryOperationRunning), "ScanDebug_RunActivityCalibrationRepositoryOperation", "Saving calibration profile")]
    public async Task RunActivity_WhenOperationIsActive_NamesThatOperation(string flag, string key, string fallback)
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        typeof(ScanDebugViewModel).GetProperty(flag)!.SetValue(viewModel, true);

        Assert.Equal(key.GetLocalizedOrFallback(fallback), viewModel.RunActivityText);
        Assert.Equal(viewModel.RunActivityText, viewModel.RunPresentationText);
        Assert.Equal(viewModel.DeviceStateText, viewModel.RunContextText);
        Assert.Contains(nameof(ScanDebugViewModel.RunActivityText), notifications);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunActivity_WhenWorkflowProgressArrives_ShowsTypedPassAndStageWithoutReplacingDiagnostic(bool controlIllumination)
    {
        var release = new TaskCompletionSource<ScanWorkflowResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workflow = new StatusWorkflow((_, _, _) => release.Task);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow);
        var viewModel = harness.ViewModel;
        viewModel.IsRunning = true;
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        var request = CreateStreamingPreviewRequest() with { EnableLedAutoControl = controlIllumination };
        var scan = InvokeRunWorkflowScanAsync(viewModel, request);

        workflow.ProgressCallback!(new ScanWorkflowProgress(2, 3, 1, true, "Waiting for motor"));
        harness.Dispatcher.DrainAll();

        var stage = ScanRuntimeMessageLocalizer.LocalizeScanWorkflowStage("Waiting for motor");
        Assert.Equal("ScanDebug_RunActivityWorkflowProgress".GetLocalizedFormatOrFallback("Scanning · pass {0}/{1} · {2}", 2, 3, stage), viewModel.RunActivityText);
        Assert.Equal(viewModel.RunActivityText, viewModel.RunPresentationText);
        Assert.Contains(stage, viewModel.RunActivityText);
        Assert.DoesNotContain("Waiting for motor", viewModel.RunActivityText);
        var expectedStatus = controlIllumination
            ? "ScanDebug_Runtime_StatusMultiChannelProgress".GetLocalizedFormat(2, 3, stage, 2)
            : $"{"Prototype_TrialUncontrolledIllumination".GetLocalizedOrFallback("Uncontrolled lighting")} · {stage}";
        Assert.Equal(expectedStatus, viewModel.StatusText);
        Assert.Contains(nameof(ScanDebugViewModel.RunPresentationText), notifications);

        var snapshot = CreateProfile(1000).Parameters;
        viewModel.PendingCalibrationResult = PendingCalibrationResult.Create(snapshot, snapshot,
            new ScanCalibrationMetrics(0, 0, 0, 0), new ScanCalibrationMetrics(0, 0, 0, 0),
            new CalibrationCandidateContext("Red", "workspace", "device"))
            .Fail(new ScanCalibrationCandidateFailure("device-apply.failed", "candidate rejected"));
        Assert.Equal(Assert.Single(viewModel.OperationNotices).Message, viewModel.RunPresentationText);
        Assert.Equal(viewModel.RunActivityText, viewModel.RunContextText);

        release.SetResult(CreateStreamingPreviewFinalResult());
        await scan;
        Assert.Equal("ScanDebug_DisabledReasonScanRunning".GetLocalized(), viewModel.RunActivityText);
    }

    [Fact]
    public async Task RunActivity_WhenWorkflowProgressIsQueuedAfterFailure_DoesNotReviveStageOrOverwriteError()
    {
        var release = new TaskCompletionSource<ScanWorkflowResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workflow = new StatusWorkflow((_, _, _) => release.Task);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow);
        harness.ViewModel.IsRunning = true;
        var scan = InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        workflow.ProgressCallback!(new ScanWorkflowProgress(1, 2, 0, true, "Scanning"));
        harness.Dispatcher.DrainAll();
        Assert.Contains("1/2", harness.ViewModel.RunActivityText);

        workflow.ProgressCallback(new ScanWorkflowProgress(2, 2, 1, false, "Returning"));
        workflow.StatusCallback!("late status");
        release.SetException(new IOException("terminal workflow error"));
        await scan;
        var terminalStatus = harness.ViewModel.StatusText;
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        harness.Dispatcher.DrainAll();
        workflow.ProgressCallback(new ScanWorkflowProgress(2, 2, 1, false, "Completed"));
        harness.Dispatcher.DrainAll();

        Assert.Equal(terminalStatus, harness.ViewModel.StatusText);
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
        Assert.Equal("ScanDebug_DisabledReasonScanRunning".GetLocalized(), harness.ViewModel.RunActivityText);
        Assert.DoesNotContain("2/2", harness.ViewModel.RunContextText);
    }

    [Fact]
    public async Task RunActivity_WhenPageOwnerChanges_RetainsProgressForTheActiveWorkbenchOperation()
    {
        var release = new TaskCompletionSource<ScanWorkflowResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workflow = new StatusWorkflow((_, _, _) => release.Task);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow);
        var oldOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(oldOwner));
        harness.ViewModel.IsRunning = true;
        var scan = InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        workflow.ProgressCallback!(new ScanWorkflowProgress(1, 2, 0, true, "Preparing"));
        var nextOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(nextOwner));

        harness.Dispatcher.DrainAll();

        var stage = ScanRuntimeMessageLocalizer.LocalizeScanWorkflowStage("Preparing");
        Assert.Equal("ScanDebug_RunActivityWorkflowProgress".GetLocalizedFormatOrFallback("Scanning · pass {0}/{1} · {2}", 1, 2, stage),
            harness.ViewModel.RunActivityText);
        release.SetResult(CreateStreamingPreviewFinalResult());
        await scan;
    }

    [Fact]
    public async Task RunContext_WhenOfflineStateIsPrimary_HasNoExtraContext()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;

        Assert.Equal(viewModel.DeviceStateText, viewModel.RunPresentationText);
        Assert.Empty(viewModel.RunContextText);

        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        viewModel.IsRunning = true;

        Assert.Equal(viewModel.RunActivityText, viewModel.RunPresentationText);
        Assert.Equal(viewModel.DeviceStateText, viewModel.RunContextText);
        Assert.Contains(nameof(ScanDebugViewModel.RunContextText), notifications);

        viewModel.IsRunning = false;
        Assert.Empty(viewModel.RunContextText);
    }

    [Fact]
    public async Task RunContext_WhenFailureIsRetainedWhileOffline_ShowsActivityAndDeviceUntilAcknowledged()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        viewModel.IsRunning = true;
        var snapshot = CreateProfile(1000).Parameters;
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        viewModel.PendingCalibrationResult = PendingCalibrationResult.Create(snapshot, snapshot,
            new ScanCalibrationMetrics(0, 0, 0, 0), new ScanCalibrationMetrics(0, 0, 0, 0),
            new CalibrationCandidateContext("Red", "workspace", "device"))
            .Fail(new ScanCalibrationCandidateFailure("device-apply.failed", "candidate rejected"));

        var notice = Assert.Single(viewModel.OperationNotices);
        Assert.Equal(notice.Message, viewModel.RunPresentationText);
        Assert.Equal($"{viewModel.RunActivityText} · {viewModel.DeviceStateText}", viewModel.RunContextText);
        Assert.Contains(nameof(ScanDebugViewModel.RunContextText), notifications);

        notifications.Clear();
        viewModel.AcknowledgeOperationNoticeCommand.Execute(notice.Id);

        Assert.Equal(viewModel.RunActivityText, viewModel.RunPresentationText);
        Assert.Equal(viewModel.DeviceStateText, viewModel.RunContextText);
        Assert.Contains(nameof(ScanDebugViewModel.RunContextText), notifications);
    }

    [Fact]
    public async Task RunContext_WhenNoticeIsRetainedWhileConnected_ShowsOnlyActivity()
    {
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: new StatusParameters(globalClockApplyFailure: new IOException("clock write rejected")));
        await SetValidParameterInputsAsync(harness, "125");
        await harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        var viewModel = harness.ViewModel;
        var notice = Assert.Single(viewModel.OperationNotices);

        Assert.Empty(viewModel.RunContextText);

        viewModel.IsRunning = true;

        Assert.Equal(notice.Message, viewModel.RunPresentationText);
        Assert.Equal(viewModel.RunActivityText, viewModel.RunContextText);

        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        viewModel.IsConnected = false;

        Assert.Equal(notice.Message, viewModel.RunPresentationText);
        Assert.Equal($"{viewModel.RunActivityText} · {viewModel.DeviceStateText}", viewModel.RunContextText);
        Assert.Contains(nameof(ScanDebugViewModel.RunContextText), notifications);
    }

    [Fact]
    public async Task RunNotice_WhenClockWriteFails_RemainsAfterDiscoveryRefreshAndDiagnosticUpdate()
    {
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: new StatusParameters(globalClockApplyFailure: new IOException("clock write rejected")));
        await SetValidParameterInputsAsync(harness, "125");
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        await harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal(InfoBarSeverity.Error, notice.Severity);
        Assert.Equal("DeviceClock", notice.Target);
        Assert.Equal(harness.ViewModel.StatusText, notice.Message);
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
        typeof(ScanDebugViewModel).GetMethod("RefreshTargets", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, null);
        harness.ViewModel.StatusText = "later diagnostic";

        Assert.Same(notice, Assert.Single(harness.ViewModel.OperationNotices));
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
        Assert.Equal("later diagnostic", harness.ViewModel.CurrentDiagnosticText);
        Assert.Contains(nameof(ScanDebugViewModel.RunPresentationText), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.CurrentDiagnosticText), notifications);
    }

    [Fact]
    public async Task RunNotice_WhenFailuresDiffer_AcknowledgesOnlyMatchingId()
    {
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: new StatusParameters(globalClockApplyFailure: new IOException("clock write rejected")));
        await SetValidParameterInputsAsync(harness, "125");
        Assert.Empty(harness.ViewModel.OperationFeedbackActionText);
        var counts = new List<int>();
        harness.ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ScanDebugViewModel.OperationFeedbackActionText))
                counts.Add(harness.ViewModel.OperationNotices.Count);
        };

        await harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        var first = Assert.Single(harness.ViewModel.OperationNotices);
        var snapshot = CreateProfile(1000).Parameters;
        harness.ViewModel.PendingCalibrationResult = PendingCalibrationResult.Create(snapshot, snapshot,
            new ScanCalibrationMetrics(0, 0, 0, 0), new ScanCalibrationMetrics(0, 0, 0, 0),
            new CalibrationCandidateContext("Red", "workspace", "device"))
            .Fail(new ScanCalibrationCandidateFailure("device-apply.failed", "candidate rejected"));

        Assert.Equal(2, harness.ViewModel.OperationNotices.Count);
        Assert.Equal("ScanDebug_OperationFeedbackWithCount".GetLocalizedFormatOrFallback("Pending · {0}", 2), harness.ViewModel.OperationFeedbackActionText);
        var second = harness.ViewModel.OperationNotices[1];
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(second.Message, harness.ViewModel.RunPresentationText);
        harness.ViewModel.AcknowledgeOperationNoticeCommand.Execute(first.Id);

        Assert.Same(second, Assert.Single(harness.ViewModel.OperationNotices));
        Assert.Equal("ScanDebug_OperationFeedbackWithCount".GetLocalizedFormatOrFallback("Pending · {0}", 1), harness.ViewModel.OperationFeedbackActionText);
        Assert.Equal(second.Message, harness.ViewModel.RunPresentationText);
        harness.ViewModel.AcknowledgeOperationNoticeCommand.Execute(second.Id);
        Assert.Equal(new[] { 1, 2, 1, 0 }, counts);
        Assert.Empty(harness.ViewModel.OperationNotices);
        Assert.Empty(harness.ViewModel.OperationFeedbackActionText);
    }

    [Fact]
    public async Task RunNotice_WhenIlluminationApplyFails_SurvivesDiscoveryAndStatusUpdate()
    {
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        await harness.ViewModel.ApplyIlluminationCommand.ExecuteAsync(null);
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("Illumination", notice.Target);
        Assert.Equal(InfoBarSeverity.Error, notice.Severity);
        Assert.Equal(harness.ViewModel.StatusText, notice.Message);

        session.RefreshTargets();
        harness.ViewModel.StatusText = "later diagnostic";
        Assert.Same(notice, Assert.Single(harness.ViewModel.OperationNotices));
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
        Assert.Equal("later diagnostic", harness.ViewModel.CurrentDiagnosticText);
    }

    [Theory]
    [InlineData("0", "1", "2")]
    [InlineData("1", "invalid", "2")]
    [InlineData("1", "1", "invalid")]
    public async Task RunNotice_WhenSessionIlluminationInputIsInvalid_RetainsFailureWithoutDeviceWrites(
        string ledIndex, string level, string pulseClock)
    {
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: coordinator);
        harness.ViewModel.SessionTestLedIndex = ledIndex;
        harness.ViewModel.SessionTestLedLevel = level;
        harness.ViewModel.SessionTestPulseClock = pulseClock;
        Assert.True(harness.ViewModel.TestIlluminationSteadyCommand.CanExecute(null));

        await harness.ViewModel.TestIlluminationSteadyCommand.ExecuteAsync(null);

        Assert.NotEmpty(harness.ViewModel.StatusText);
        Assert.Equal(0, coordinator.UseConnectedSessionCallCount);
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("IlluminationTest", notice.Target);
        Assert.Equal(InfoBarSeverity.Error, notice.Severity);
        Assert.Equal(harness.ViewModel.StatusText, notice.Message);
        harness.ViewModel.StatusText = "later routine diagnostic";
        Assert.Same(notice, Assert.Single(harness.ViewModel.OperationNotices));
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
        Assert.Equal("later routine diagnostic", harness.ViewModel.CurrentDiagnosticText);
    }

    [Fact]
    public async Task RunNotice_WhenChannelProfileInputIsRejected_SurvivesStatusUpdate()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        harness.ViewModel.SysClockMhz = "invalid";

        await harness.ViewModel.SaveChannelProfileCommand.ExecuteAsync(null);
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("ChannelProfile", notice.Target);
        Assert.Equal(harness.ViewModel.StatusText, notice.Message);

        harness.ViewModel.StatusText = "later diagnostic";
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
        Assert.Equal("later diagnostic", harness.ViewModel.CurrentDiagnosticText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunNotice_WhenColumnSampleIsUnavailable_RetainsPreflightFailure(bool black)
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        if (black)
            await harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        else
            await harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.ExecuteAsync(null);

        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("ColumnSample", notice.Target);
        Assert.Equal(harness.ViewModel.StatusText, notice.Message);
        harness.ViewModel.StatusText = "later diagnostic";
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunNotice_WhenColumnLevelPersistenceFails_DoesNotClaimSaveSucceeded(bool black)
    {
        var profile = CreateProfile(1000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = profile }, null,
            attachRuntimeBindings: true,
            autoCalibration: new StatusAutoCalibration(profile.Parameters, captureFrame: true,
                autoBlackFailure: new OperationCanceledException("capture preview without saving")),
            previewSample: 321, connected: true,
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        await harness.SelectChannelAsync("Red");
        await SetValidParameterInputsAsync(harness, "125");
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        Assert.True(black ? harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null)
            : harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.CanExecute(null));
        harness.Repository.FailProfileSave("Red", new IOException("disk rejected level"));

        if (black)
            await harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        else
            await harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.ExecuteAsync(null);

        Assert.Contains("disk rejected level", harness.ViewModel.StatusText);
        var notice = Assert.Single(harness.ViewModel.OperationNotices, item => item.Target == "ColumnSample");
        Assert.Equal("ColumnSample", notice.Target);
        Assert.Contains("disk rejected level", notice.Message);
        Assert.Equal(notice.Message, harness.ViewModel.StatusText);
        Assert.Equal(profile, harness.Repository.Snapshot.Profiles["Red"]);
        harness.ViewModel.StatusText = "later diagnostic";
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
    }

    [Fact]
    public async Task RunNotice_WhenFilmProfileErrorIsFollowedByCancel_RetainsOnlyError()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        harness.ViewModel.FilmProfileName = "Unsaved draft";
        await harness.FlushAsync();
        var requested = new TaskCompletionSource<ScanFilmProfileDiscardConfirmationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => requested.TrySetResult(request);
        var operation = harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        (await requested.Task.WaitAsync(TimeSpan.FromSeconds(3))).CompletionSource.TrySetException(new IOException("dialog failed"));
        await operation;
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("FilmProfile", notice.Target);
        Assert.Equal(InfoBarSeverity.Error, notice.Severity);

        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => request.CompletionSource.TrySetResult(false);
        await harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        Assert.Equal(InfoBarSeverity.Error, harness.ViewModel.FilmProfileOperationSeverity);
        Assert.Equal(notice.Message, harness.ViewModel.FilmProfileOperationMessage);
        Assert.Same(notice, Assert.Single(harness.ViewModel.OperationNotices));
        Assert.NotEqual(notice.Message, harness.ViewModel.RunPresentationText);
        Assert.Empty(harness.ViewModel.RunContextText);
    }

    [Fact]
    public async Task RunNotice_WhenStopScanThrows_DoesNotRethrowAndRetainsScopedFailure()
    {
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        harness.ViewModel.IsRunning = true;

        await harness.ViewModel.StopScanCommand.ExecuteAsync(null);
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("ScanStop", notice.Target);
        Assert.Equal(InfoBarSeverity.Error, notice.Severity);
        Assert.Contains("Stop scan failed", notice.Message);
        Assert.Equal(notice.Message, harness.ViewModel.StatusText);

        harness.ViewModel.StatusText = "later diagnostic";
        Assert.Equal(notice.Message, harness.ViewModel.RunPresentationText);
        Assert.Equal("later diagnostic", harness.ViewModel.CurrentDiagnosticText);
    }

    [Fact]
    public async Task RunNotice_WhenManualFocusStopFailureIsQueued_NavigationRetainsItAndCleanupRejectsIt()
    {
        var motion = new FocusMotionProbe { StopFailureMotorId = 0 };
        var session = new StatusSession(isConnected: true, focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var oldOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(oldOwner));
        var stop = typeof(ScanDebugViewModel).GetMethod("TryStopManualFocusMotorsAfterReleaseAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        await Assert.IsAssignableFrom<Task>(stop.Invoke(harness.ViewModel, null));
        harness.Dispatcher.DrainAll();
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Contains("Motor 0", notice.Message);
        harness.ViewModel.AcknowledgeOperationNoticeCommand.Execute(notice.Id);

        await Assert.IsAssignableFrom<Task>(stop.Invoke(harness.ViewModel, null));
        var nextOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(nextOwner));
        harness.Dispatcher.DrainAll();
        notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("ManualFocusStop", notice.Target);
        Assert.Contains("Motor 0", notice.Message);
        Assert.Equal(4, session.StopMotorRequests.Count);
        harness.ViewModel.AcknowledgeOperationNoticeCommand.Execute(notice.Id);

        await Assert.IsAssignableFrom<Task>(stop.Invoke(harness.ViewModel, null));
        await harness.ViewModel.CleanupAsync();
        harness.Dispatcher.DrainAll();

        Assert.Empty(harness.ViewModel.OperationNotices);
        Assert.Equal(6, session.StopMotorRequests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunNotice_WhenReleaseStopFailsAfterSessionAdmission_RetainsFailureAcrossNavigation(bool switchOwner)
    {
        var admissionEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var admitSession = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopCompleted = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var motion = new FocusMotionProbe { StopFailureMotorId = 0, PendingStop = stopCompleted };
        var session = new StatusSession(isConnected: true, focusMotion: motion);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true)
        {
            BeforeCallbackAdmission = async () =>
            {
                admissionEntered.TrySetResult(null);
                await admitSession.Task;
            }
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: coordinator);
        var oldOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(oldOwner));
        var stop = typeof(ScanDebugViewModel).GetMethod("TryStopManualFocusMotorsAfterReleaseAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        var operation = Assert.IsAssignableFrom<Task>(stop.Invoke(harness.ViewModel, null));
        await admissionEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (switchOwner)
        {
            var nextOwner = harness.ViewModel.ReservePageActivation();
            Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(nextOwner));
        }

        admitSession.SetResult(null);
        await motion.StopMotorEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stopCompleted.SetException(new IOException("delayed stop failure"));
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        harness.Dispatcher.DrainAll();

        Assert.Equal([(byte)0, (byte)2], session.StopMotorRequests.Select(request => request.MotorId).ToArray());
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("ManualFocusStop", notice.Target);
        Assert.Contains("Motor 0: delayed stop failure", notice.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunNotice_WhenManualFocusJogFails_RetainsFailureAcrossNavigation(bool switchOwner)
    {
        var motion = new FocusMotionProbe { BlockFirstManualMove = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var oldOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(oldOwner));

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var operation = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await motion.FirstManualMoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (switchOwner)
        {
            var nextOwner = harness.ViewModel.ReservePageActivation();
            Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(nextOwner));
            harness.ViewModel.StatusText = "new owner diagnostic";
        }

        motion.ReleaseFirstManualMove.SetException(new IOException("delayed jog failure"));
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        harness.Dispatcher.DrainAll();

        Assert.Single(motion.ManualMoveRequests);
        Assert.False(harness.ViewModel.IsManualFocusing);
        var notice = Assert.Single(harness.ViewModel.OperationNotices);
        Assert.Equal("ManualFocus", notice.Target);
        Assert.Equal("ScanDebug_Runtime_StatusManualFocusFailed".GetLocalizedFormat("delayed jog failure"), notice.Message);
        Assert.Equal(notice.Message, harness.ViewModel.StatusText);
    }

    [Fact]
    public async Task FocusSummary_WhenPreviewSelectionChanges_UsesFocusEditorRange()
    {
        var roi = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, roi) }, "Red"));
        var viewModel = harness.ViewModel;
        viewModel.SelectedFocusRoiSelection = "Focus Left";
        viewModel.UpdateSelectedRoiRange(170, 230, ScanDebugConstants.DecodedPixelsPerLine);
        var focusSummary = viewModel.FocusRoiSummaryText;
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        viewModel.SelectedRoiSelection = "BW Active";

        Assert.Equal(focusSummary, viewModel.FocusRoiSummaryText);
        Assert.Contains("170", viewModel.FocusRoiSummaryText);
        Assert.DoesNotContain("BW Active", viewModel.FocusRoiSummaryText);
        viewModel.SelectedFocusRoiSelection = "Focus Right";
        Assert.NotEqual(focusSummary, viewModel.FocusRoiSummaryText);
        Assert.Contains(nameof(ScanDebugViewModel.FocusRoiSummaryText), notifications);
    }

    [Fact]
    public async Task R01_FirstFocusOpenOfflineWithoutBwOrChannelReselect_LoadsSelectedChannelRoi()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var pageOwner = viewModel.ReservePageActivation();

        Assert.True(viewModel.AttachRuntimeBindingsForPage(pageOwner));
        await harness.FlushAsync();

        var expected = ScanCalibrationRoiSettings.CreateDefault().FocusOverallRange;
        Assert.Equal("Red", viewModel.SelectedCalibrationChannel);
        Assert.Equal("Focus Overall", viewModel.SelectedFocusRoiSelection);
        Assert.Equal(expected.Start.ToString(CultureInfo.InvariantCulture), viewModel.FocusRoiStartInput);
        Assert.Equal(expected.EndInclusive.ToString(CultureInfo.InvariantCulture), viewModel.FocusRoiEndInput);
        Assert.Equal("ScanDebug_Runtime_RoiNumericMirror".GetLocalizedFormat(
            "ScanDebug_Runtime_RoiSelectionFocusOverall".GetLocalized(), expected.Start, expected.EndInclusive),
            viewModel.FocusRoiInputStatusText);
        Assert.True(viewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Theory]
    [InlineData(null, "Red")]
    [InlineData("Green", "Green")]
    public async Task R01_LateEmptyWorkspaceProjectionWithoutReselect_KeepsFocusOnAnEditableChannel(
        string? draftChannel, string expectedChannel)
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var pageOwner = viewModel.ReservePageActivation();
        Assert.True(viewModel.AttachRuntimeBindingsForPage(pageOwner));
        await harness.FlushAsync();

        var emptyDraft = new ScanFilmProfileDraft(string.Empty, DateTimeOffset.UnixEpoch,
            EmptyProfiles, draftChannel, ScanFilmAcquisitionSettings.CreateDefault(), null);
        harness.Workspace.SetCurrentDraft(emptyDraft);
        await harness.FlushAsync();
        var load = ReadPrivateField<object>(viewModel, "_selectedCalibrationChannelLoad")!;
        var completed = (Task<bool>)load.GetType().GetProperty("Completion")!.GetValue(load)!;
        Assert.True(await completed.WaitAsync(TimeSpan.FromSeconds(5)));
        await harness.FlushAsync();

        var expected = ScanCalibrationRoiSettings.CreateDefault().FocusOverallRange;
        Assert.Equal(expectedChannel, viewModel.SelectedCalibrationChannel);
        Assert.Equal("Focus Overall", viewModel.SelectedFocusRoiSelection);
        Assert.Equal(expected.Start.ToString(CultureInfo.InvariantCulture), viewModel.FocusRoiStartInput);
        Assert.Equal(expected.EndInclusive.ToString(CultureInfo.InvariantCulture), viewModel.FocusRoiEndInput);
        Assert.Equal("ScanDebug_Runtime_RoiNumericMirror".GetLocalizedFormat(
            "ScanDebug_Runtime_RoiSelectionFocusOverall".GetLocalized(), expected.Start, expected.EndInclusive),
            viewModel.FocusRoiInputStatusText);
        Assert.True(viewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Fact]
    public async Task R01_FirstFocusOpenWithExistingDraftWithoutReselect_ProjectsSelectedChannelRoi()
    {
        var green = CreateRoi(700, 1100, 600, 680, 760, 840, 940, 1020, 760, 1020);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Green"] = CreateProfile(2000, green) }, "Green"));
        var pageOwner = harness.ViewModel.ReservePageActivation();

        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(pageOwner));
        await harness.FlushAsync();

        Assert.Equal("Green", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal("760", harness.ViewModel.FocusRoiStartInput);
        Assert.Equal("1020", harness.ViewModel.FocusRoiEndInput);
        Assert.True(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Fact]
    public async Task R01_FirstFocusOpen_WhenChannelLoadFails_ReportsUnavailableInsteadOfLoading()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        harness.Repository.BlockSelectedChannelWrite("Red", new IOException("ROI selection failed"));
        var pageOwner = harness.ViewModel.ReservePageActivation();

        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(pageOwner));
        Assert.Equal("ScanDebug_BwRoiUnknown".GetLocalizedOrFallback("Loading channel ROI…"),
            harness.ViewModel.FocusRoiInputStatusText);
        harness.Repository.ReleaseSelectedChannelWrite("Red");
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Red");
        var load = ReadPrivateField<object>(harness.ViewModel, "_selectedCalibrationChannelLoad")!;
        var completed = (Task<bool>)load.GetType().GetProperty("Completion")!.GetValue(load)!;
        Assert.False(await completed.WaitAsync(TimeSpan.FromSeconds(5)));
        await harness.FlushAsync();

        Assert.Empty(harness.ViewModel.FocusRoiStartInput);
        Assert.False(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.Equal("ScanDebug_BwRoiUnavailable".GetLocalized(), harness.ViewModel.FocusRoiInputStatusText);
        Assert.Contains("LoadFailed", harness.ViewModel.CalibrationChannelStatusText);
    }

    [Fact]
    public async Task R01_FirstFocusOpenWithoutReselect_ProjectsFocusRangeAndAppliesOnlyFocus()
    {
        var red = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var green = CreateRoi(700, 1100, 600, 680, 760, 840, 940, 1020, 760, 1020);
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile>
        {
            ["Red"] = CreateProfile(1000, red), ["Green"] = CreateProfile(2000, green)
        };
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(profiles, "Red"));
        await harness.SelectChannelAsync("Green");
        var viewModel = harness.ViewModel;

        Assert.Equal("Focus Overall", viewModel.SelectedFocusRoiSelection);
        Assert.Equal("BW Active", viewModel.SelectedRoiSelection);
        Assert.Equal("760", viewModel.FocusRoiStartInput);
        Assert.Equal("1020", viewModel.FocusRoiEndInput);
        Assert.Equal("700", viewModel.AdcRoiStartInput);
        Assert.Contains("Green", viewModel.FocusRoiTargetText);
        viewModel.FocusRoiEndInput = "1030";
        viewModel.ApplyFocusRoiInputsCommand.Execute(null);
        await harness.FlushAsync();

        var updated = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles;
        Assert.Equal(new ScanColumnRange(760, 1030), updated["Green"].RoiSettings.FocusOverallRange);
        Assert.Equal(green.EffectiveRange, updated["Green"].RoiSettings.EffectiveRange);
        Assert.Equal(green.ShieldRange, updated["Green"].RoiSettings.ShieldRange);
        Assert.Equal(green.FocusLeftRange, updated["Green"].RoiSettings.FocusLeftRange);
        Assert.Equal(green.FocusRightRange, updated["Green"].RoiSettings.FocusRightRange);
        Assert.Equal(red, updated["Red"].RoiSettings);
    }

    [Fact]
    public async Task R01_DirtyDraftSurvivesPreviewDragTargetAndChannelChanges_ConflictBlocksApply()
    {
        var red = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var green = CreateRoi(700, 1100, 600, 680, 760, 840, 940, 1020, 760, 1020);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>
            {
                ["Red"] = CreateProfile(1000, red), ["Green"] = CreateProfile(2000, green)
            }, "Red"));
        await harness.SelectChannelAsync("Green");
        var viewModel = harness.ViewModel;
        viewModel.FocusRoiStartInput = "invalid";
        Assert.Equal("ScanDebug_Runtime_RoiNumericPendingInput".GetLocalizedFormat(viewModel.FocusRoiTargetText),
            viewModel.FocusRoiInputStatusText);
        Assert.Equal("FocusOverallRange", Assert.Single(viewModel.FocusRoiValidationIssues).FieldPath);
        Assert.Empty(viewModel.AdcRoiValidationIssues);
        viewModel.SelectedRoiSelection = "Focus Left";
        viewModel.UpdateSelectedRoiRange(780, 830, ScanDebugConstants.DecodedPixelsPerLine);
        Assert.Equal("invalid", viewModel.FocusRoiStartInput);
        viewModel.SelectedFocusRoiSelection = "Focus Right";
        Assert.Equal("940", viewModel.FocusRoiStartInput);
        viewModel.SelectedFocusRoiSelection = "Focus Overall";
        await harness.SelectChannelAsync("Red");
        Assert.Equal("160", viewModel.FocusRoiStartInput);
        await harness.SelectChannelAsync("Green");
        Assert.Equal("invalid", viewModel.FocusRoiStartInput);
        viewModel.FocusRoiEndInput = "1030";
        viewModel.SelectedRoiSelection = "Focus Overall";
        viewModel.UpdateSelectedRoiRange(760, 1035, ScanDebugConstants.DecodedPixelsPerLine);
        Assert.Equal("ScanDebug_Runtime_RoiNumericConflict".GetLocalizedFormat(viewModel.FocusRoiTargetText),
            viewModel.FocusRoiInputStatusText);
        viewModel.ApplyFocusRoiInputsCommand.Execute(null);
        Assert.Equal("1030", viewModel.FocusRoiEndInput);
        Assert.Contains("1035", viewModel.FocusRoiSummaryText);
        viewModel.ResetFocusRoiCommand.Execute(null);
        Assert.Equal("1030", viewModel.FocusRoiEndInput);
        Assert.Contains("1035", viewModel.FocusRoiSummaryText);
        Assert.Equal(green.EffectiveRange, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"].RoiSettings.EffectiveRange);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R01_ReloadConflictedTarget_DiscardsOnlySelectedTextWithoutChangingAppliedRoi(bool focus)
    {
        var green = CreateRoi(700, 1100, 600, 680, 760, 840, 940, 1020, 760, 1020);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Green"] = CreateProfile(2000, green) }, "Green"));
        await harness.SelectChannelAsync("Red");
        await harness.SelectChannelAsync("Green");
        var viewModel = harness.ViewModel;
        var target = focus ? "Focus Overall" : "BW Active";
        viewModel.SelectedRoiSelection = target;
        if (focus)
        {
            viewModel.AdcRoiStartInput = "pending ADC";
            viewModel.FocusRoiEndInput = "1030";
            Assert.Equal("ScanDebug_Runtime_RoiNumericPendingInput".GetLocalizedFormat(viewModel.FocusRoiTargetText),
                viewModel.FocusRoiInputStatusText);
        }
        else
        {
            viewModel.FocusRoiStartInput = "pending Focus";
            viewModel.AdcRoiEndInput = "1090";
            Assert.Equal("ScanDebug_Runtime_RoiNumericPendingInput".GetLocalizedFormat(viewModel.AdcRoiTargetText),
                viewModel.AdcRoiInputStatusText);
        }
        viewModel.UpdateSelectedRoiRange(focus ? 760 : 700, focus ? 1035 : 1095, ScanDebugConstants.DecodedPixelsPerLine);
        await harness.FlushAsync();
        var applied = harness.Workspace.Snapshot.CurrentDraft;
        var selectedRange = focus ? new ScanColumnRange(760, 1035) : new ScanColumnRange(700, 1095);
        Assert.Equal(selectedRange, focus ? applied.ChannelProfiles["Green"].RoiSettings.FocusOverallRange
            : applied.ChannelProfiles["Green"].RoiSettings.EffectiveRange);

        if (focus)
        {
            Assert.Equal("1030", viewModel.FocusRoiEndInput);
            Assert.Equal("ScanDebug_Runtime_RoiNumericConflict".GetLocalizedFormat(viewModel.FocusRoiTargetText),
                viewModel.FocusRoiInputStatusText);
            viewModel.ApplyFocusRoiInputsCommand.Execute(null);
            Assert.Same(applied, harness.Workspace.Snapshot.CurrentDraft);
            viewModel.ReloadFocusRoiInputsCommand.Execute(null);
            Assert.Equal("1035", viewModel.FocusRoiEndInput);
            Assert.Equal("ScanDebug_Runtime_RoiNumericMirror".GetLocalizedFormat(
                "ScanDebug_Runtime_RoiSelectionFocusOverall".GetLocalized(), 760, 1035),
                viewModel.FocusRoiInputStatusText);
            Assert.Equal("pending ADC", viewModel.AdcRoiStartInput);
            Assert.Equal("1100", viewModel.AdcRoiEndInput);
        }
        else
        {
            Assert.Equal("1090", viewModel.AdcRoiEndInput);
            Assert.Equal("ScanDebug_Runtime_RoiNumericConflict".GetLocalizedFormat(viewModel.AdcRoiTargetText),
                viewModel.AdcRoiInputStatusText);
            viewModel.ApplyAdcRoiInputsCommand.Execute(null);
            Assert.Same(applied, harness.Workspace.Snapshot.CurrentDraft);
            viewModel.ReloadAdcRoiInputsCommand.Execute(null);
            Assert.Equal("1095", viewModel.AdcRoiEndInput);
            Assert.Equal("ScanDebug_Runtime_RoiNumericMirror".GetLocalizedFormat(
                "ScanDebug_Runtime_RoiSelectionBwActive".GetLocalized(), 700, 1095),
                viewModel.AdcRoiInputStatusText);
            Assert.Equal("pending Focus", viewModel.FocusRoiStartInput);
            Assert.Equal("1020", viewModel.FocusRoiEndInput);
        }

        Assert.Same(applied, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Equal(selectedRange, focus ? harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"].RoiSettings.FocusOverallRange
            : harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"].RoiSettings.EffectiveRange);

        if (focus)
        {
            viewModel.FocusRoiEndInput = "1040";
            viewModel.ApplyFocusRoiInputsCommand.Execute(null);
            Assert.Equal(new ScanColumnRange(760, 1040), harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"].RoiSettings.FocusOverallRange);
        }
        else
        {
            viewModel.AdcRoiEndInput = "1090";
            viewModel.ApplyAdcRoiInputsCommand.Execute(null);
            Assert.Equal(new ScanColumnRange(700, 1090), harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"].RoiSettings.EffectiveRange);
        }
    }

    [Theory]
    [InlineData("en-us", "ROI was changed", "Reload current range", "Local ROI input not applied", "Channel ROI unavailable")]
    [InlineData("zh-CN", "ROI 已更改", "重新载入当前范围", "本地 ROI 输入尚未应用", "通道 ROI 不可用")]
    public void R01_RoiDraftStatuses_HaveLocalizedTargetConflictAndPendingActions(
        string cultureName, string conflictDetail, string reloadAction, string pendingDetail, string unavailableDetail)
    {
        var resources = FilmProfileContractSource.ReadResources(cultureName);
        var target = $"Green · {resources["ScanDebug_Runtime_RoiSelectionFocusOverall"]}";
        var conflict = string.Format(CultureInfo.GetCultureInfo(cultureName), resources["ScanDebug_Runtime_RoiNumericConflict"], target);
        var pending = string.Format(CultureInfo.GetCultureInfo(cultureName), resources["ScanDebug_Runtime_RoiNumericPendingInput"], target);

        Assert.StartsWith(target, conflict);
        Assert.Contains(conflictDetail, conflict, StringComparison.Ordinal);
        Assert.Contains(reloadAction, conflict, StringComparison.Ordinal);
        Assert.Contains(pendingDetail, pending, StringComparison.Ordinal);
        Assert.Contains(target, pending, StringComparison.Ordinal);
        Assert.Contains(unavailableDetail, resources["ScanDebug_BwRoiUnavailable"], StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", conflict, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", pending, StringComparison.Ordinal);
        if (cultureName == "zh-CN")
        {
            Assert.DoesNotContain("ROI was changed", conflict, StringComparison.Ordinal);
            Assert.DoesNotContain("Local ROI input not applied", pending, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task R01_PendingChannelLoad_RejectsOldDraftApplyAndReset()
    {
        var green = CreateRoi(700, 1100, 600, 680, 760, 840, 940, 1020, 760, 1020);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>
            {
                ["Red"] = CreateProfile(1000), ["Green"] = CreateProfile(2000, green)
            }, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green");
        harness.ViewModel.SelectedCalibrationChannel = "Green";
        Assert.Empty(harness.ViewModel.FocusRoiStartInput);
        Assert.False(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.False(harness.ViewModel.ResetAdcRoiCommand.CanExecute(null));
        Assert.False(harness.ViewModel.ReloadFocusRoiInputsCommand.CanExecute(null));
        Assert.False(harness.ViewModel.ReloadAdcRoiInputsCommand.CanExecute(null));
        harness.ViewModel.FocusRoiStartInput = "100";
        harness.ViewModel.ApplyFocusRoiInputsCommand.Execute(null);
        harness.ViewModel.ReloadFocusRoiInputsCommand.Execute(null);
        Assert.Equal(green, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"].RoiSettings);
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Green");
        var load = ReadPrivateField<object>(harness.ViewModel, "_selectedCalibrationChannelLoad")!;
        var completed = (Task<bool>)load.GetType().GetProperty("Completion")!.GetValue(load)!;
        Assert.True(await completed.WaitAsync(TimeSpan.FromSeconds(5)));
        await harness.FlushAsync();
        Assert.Equal("760", harness.ViewModel.FocusRoiStartInput);
    }

    [Fact]
    public async Task R01_NumericCommands_NotifyTheirOwnersAcrossSelectionLoadAndRuntimeGate()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        await harness.SelectChannelAsync("Blue");
        await harness.SelectChannelAsync("Red");
        var viewModel = harness.ViewModel;
        var commands = new System.Windows.Input.ICommand[]
        {
            viewModel.ApplyAdcRoiInputsCommand, viewModel.ResetAdcRoiCommand, viewModel.ReloadAdcRoiInputsCommand,
            viewModel.ApplyFocusRoiInputsCommand, viewModel.ResetFocusRoiCommand, viewModel.ReloadFocusRoiInputsCommand
        };
        var notifications = new int[commands.Length];
        for (var index = 0; index < commands.Length; index++)
        {
            var owner = index;
            commands[index].CanExecuteChanged += (_, _) => notifications[owner]++;
        }

        harness.Repository.BlockSelectedChannelWrite("Green");
        viewModel.SelectedCalibrationChannel = "Green";
        Assert.All(commands, command => Assert.False(command.CanExecute(null)));
        Assert.All(notifications, count => Assert.True(count > 0));
        Array.Clear(notifications);

        harness.Repository.ReleaseSelectedChannelWrite("Green");
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Green");
        var load = ReadPrivateField<object>(viewModel, "_selectedCalibrationChannelLoad")!;
        Assert.True(await ((Task<bool>)load.GetType().GetProperty("Completion")!.GetValue(load)!).WaitAsync(TimeSpan.FromSeconds(5)));
        await harness.FlushAsync();
        Assert.All(commands, command => Assert.True(command.CanExecute(null)));
        Assert.All(notifications, count => Assert.True(count > 0));
        Array.Clear(notifications);

        viewModel.IsCalibrationRepositoryOperationRunning = true;
        viewModel.IsFilmProfileOperationRunning = true;
        Assert.All(commands, command => Assert.False(command.CanExecute(null)));
        Assert.All(notifications, count => Assert.True(count > 0));
        Array.Clear(notifications);
        viewModel.IsCalibrationRepositoryOperationRunning = false;
        viewModel.IsFilmProfileOperationRunning = false;
        Assert.All(commands, command => Assert.True(command.CanExecute(null)));
        Assert.All(notifications, count => Assert.True(count > 0));
    }

    [Fact]
    public async Task R01_CopyCurrentChannel_KeepsEditorReadyAndDirtyRangeConflicts()
    {
        var red = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var green = CreateRoi(700, 1100, 600, 680, 760, 840, 940, 1020, 760, 1020);
        var harness = await CreateAttachedHarnessAsync(new Dictionary<string, ScanChannelCalibrationProfile>
        {
            ["Green"] = CreateProfile(2000, green)
        }, CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, red) }, "Red"));
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        var viewModel = harness.ViewModel;
        Assert.True(viewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        viewModel.FocusRoiEndInput = "410";
        viewModel.SelectedCalibrationCopySourceChannel = "Green";
        viewModel.CopyCalibrationProfileFromChannelCommand.Execute(null);
        await harness.FlushAsync();

        Assert.Equal("410", viewModel.FocusRoiEndInput);
        Assert.Equal("ScanDebug_Runtime_RoiNumericConflict".GetLocalizedFormat(viewModel.FocusRoiTargetText), viewModel.FocusRoiInputStatusText);
        Assert.True(viewModel.ReloadFocusRoiInputsCommand.CanExecute(null));
        viewModel.ReloadFocusRoiInputsCommand.Execute(null);
        Assert.Equal("1020", viewModel.FocusRoiEndInput);
        viewModel.AdcRoiEndInput = "1090";
        viewModel.ApplyAdcRoiInputsCommand.Execute(null);
        Assert.Equal(new ScanColumnRange(700, 1090), harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings.EffectiveRange);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"].RoiSettings);
    }

    [Fact]
    public async Task R01_SaveCurrentChannel_KeepsBothNumericEditorsReady()
    {
        var red = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var green = CreateProfile(2000);
        var harness = await CreateAttachedHarnessAsync(new Dictionary<string, ScanChannelCalibrationProfile> { ["Green"] = green },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, red) }, "Red"));
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        var viewModel = harness.ViewModel;
        Assert.True(viewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        viewModel.FocusRoiEndInput = "410";
        await viewModel.SaveChannelProfileCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("410", viewModel.FocusRoiEndInput);
        Assert.True(viewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        viewModel.ApplyFocusRoiInputsCommand.Execute(null);
        Assert.Equal(new ScanColumnRange(160, 410), harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings.FocusOverallRange);
        viewModel.AdcRoiEndInput = "490";
        viewModel.ApplyAdcRoiInputsCommand.Execute(null);
        Assert.Equal(new ScanColumnRange(100, 490), harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings.EffectiveRange);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task R01_SaveCurrentSampleLevel_KeepsNumericEditorReady(bool black)
    {
        var red = CreateProfile(1000, blackLevel: 10, whiteLevel: 60000);
        var green = CreateProfile(2000);
        var harness = await CreateAttachedHarnessAsync(new Dictionary<string, ScanChannelCalibrationProfile>
        {
            ["Red"] = red, ["Green"] = green
        }, CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red }, "Red"),
            previewSample: 321, connected: true);
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        var viewModel = harness.ViewModel;
        Assert.True(viewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        viewModel.SelectedFocusRoiSelection = "Focus Left";
        viewModel.FocusRoiStartInput = (red.RoiSettings.FocusLeftRange.Start + 1).ToString(CultureInfo.InvariantCulture);
        if (black)
            await viewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        else
            await viewModel.SaveColumnSampleAsWhiteLevelCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.True(viewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        viewModel.ApplyFocusRoiInputsCommand.Execute(null);
        Assert.Equal(red.RoiSettings.FocusLeftRange.Start + 1,
            harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].RoiSettings.FocusLeftRange.Start);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
    }

    [Fact]
    public async Task R01_FakeConnection_ReplacesSelectedLoadWithoutReselection()
    {
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session) { ConnectResult = new ScanOperationResult(true, "connected") };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            scanSession: session, sessionCoordinator: coordinator);
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        Assert.True(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        coordinator.PublishSnapshot(ScannerDeviceSessionSnapshot.Disconnected(DateTimeOffset.UtcNow));
        await harness.FlushAsync();

        await harness.ViewModel.ConnectDevicesCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        Assert.True(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        harness.ViewModel.FocusRoiStartInput = "1";
        Assert.Equal("1", harness.ViewModel.FocusRoiStartInput);
    }

    [Fact]
    public async Task R01_CopyDuringPendingSelection_RejectsOldLoadAndProjectsCopyOnce()
    {
        var red = CreateProfile(1000);
        var harness = await CreateAttachedHarnessAsync(new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red }, null);
        harness.Repository.BlockSelectedChannelWrite("Green");
        harness.ViewModel.SelectedCalibrationChannel = "Green";
        var staleLoad = ReadPrivateField<object>(harness.ViewModel, "_selectedCalibrationChannelLoad")!;
        harness.ViewModel.SelectedCalibrationCopySourceChannel = "Red";
        harness.ViewModel.CopyCalibrationProfileFromChannelCommand.Execute(null);
        Assert.False(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        Assert.False(await ((Task<bool>)staleLoad.GetType().GetProperty("Completion")!.GetValue(staleLoad)!).WaitAsync(TimeSpan.FromSeconds(5)));
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Green");
        var currentLoad = ReadPrivateField<object>(harness.ViewModel, "_selectedCalibrationChannelLoad")!;
        Assert.NotSame(staleLoad, currentLoad);
        Assert.True(await ((Task<bool>)currentLoad.GetType().GetProperty("Completion")!.GetValue(currentLoad)!).WaitAsync(TimeSpan.FromSeconds(5)));
        await harness.FlushAsync();

        Assert.True(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.Equal(red.RoiSettings.FocusOverallRange.Start.ToString(CultureInfo.InvariantCulture), harness.ViewModel.FocusRoiStartInput);
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Green"));
    }

    [Fact]
    public async Task R01_AdcApplyAndFocusReset_AreBoundToTheirOwnTargetAndChannel()
    {
        var red = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var defaults = ScanCalibrationRoiSettings.CreateDefault();
        var green = defaults with
        {
            ShieldRange = new ScanColumnRange(defaults.ShieldRange.Start + 10, defaults.ShieldRange.EndInclusive),
            FocusRightRange = new ScanColumnRange(defaults.FocusRightRange.Start + 1, defaults.FocusRightRange.EndInclusive)
        };
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>
            {
                ["Red"] = CreateProfile(1000, red), ["Green"] = CreateProfile(2000, green)
            }, "Red"));
        await harness.SelectChannelAsync("Green");
        var viewModel = harness.ViewModel;
        viewModel.SelectedAdcRoiSelection = "BW Shield";
        viewModel.AdcRoiStartInput = (green.ShieldRange.Start + 1).ToString(CultureInfo.InvariantCulture);
        viewModel.SelectedRoiSelection = "Focus Right";
        viewModel.ApplyAdcRoiInputsCommand.Execute(null);
        await harness.FlushAsync();
        var updated = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles;
        Assert.Equal(new ScanColumnRange(green.ShieldRange.Start + 1, green.ShieldRange.EndInclusive), updated["Green"].RoiSettings.ShieldRange);
        Assert.Equal(green.EffectiveRange, updated["Green"].RoiSettings.EffectiveRange);
        Assert.Equal(green.FocusOverallRange, updated["Green"].RoiSettings.FocusOverallRange);
        Assert.Equal(red, updated["Red"].RoiSettings);

        viewModel.SelectedFocusRoiSelection = "Focus Right";
        viewModel.FocusRoiStartInput = (defaults.FocusRightRange.Start + 2).ToString(CultureInfo.InvariantCulture);
        viewModel.ResetFocusRoiCommand.Execute(null);
        await harness.FlushAsync();
        updated = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles;
        Assert.Equal(ScanCalibrationRoiSettings.CreateDefault().FocusRightRange, updated["Green"].RoiSettings.FocusRightRange);
        Assert.Equal(new ScanColumnRange(green.ShieldRange.Start + 1, green.ShieldRange.EndInclusive), updated["Green"].RoiSettings.ShieldRange);
        Assert.Equal(green.FocusLeftRange, updated["Green"].RoiSettings.FocusLeftRange);
        Assert.Equal(red, updated["Red"].RoiSettings);
    }

    [Fact]
    public async Task ObservationFooter_WhenFrameAppearsAndClears_UsesOnlyFrameEvidence()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        Assert.Empty(viewModel.ObservationFooterText);
        Assert.Equal(Visibility.Collapsed, viewModel.ObservationFooterVisibility);

        viewModel.PreviewFrame = new ScanPreviewFrame(new byte[16], 2, 2, 8, ScanPreviewPixelFormat.Bgra8, 1);

        Assert.Contains("2 × 2", viewModel.ObservationFooterText);
        Assert.Equal(Visibility.Visible, viewModel.ObservationFooterVisibility);
        Assert.DoesNotContain(viewModel.SelectedCalibrationChannel, viewModel.ObservationFooterText);
        viewModel.PreviewFrame = null;
        Assert.Empty(viewModel.ObservationFooterText);
        Assert.Equal(Visibility.Collapsed, viewModel.ObservationFooterVisibility);
        Assert.Contains(nameof(ScanDebugViewModel.ObservationFooterVisibility), notifications);
    }

    [Fact]
    public async Task PageReentry_ReservationKeepsPreviewAndStaleOwnerCannotDetachNewAttachment()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var oldOwner = viewModel.ReservePageActivation();
        Assert.True(viewModel.AttachRuntimeBindingsForPage(oldOwner));
        var frame = new ScanPreviewFrame(new byte[4], 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 1);
        viewModel.PreviewFrame = frame;

        var newOwner = viewModel.ReservePageActivation();
        Assert.Same(frame, viewModel.PreviewFrame);
        Assert.False(viewModel.IsCurrentPageOwner(oldOwner));
        Assert.False(viewModel.AttachRuntimeBindingsForPage(oldOwner));
        Assert.True(viewModel.AttachRuntimeBindingsForPage(newOwner));

        await viewModel.DeactivateForPageAsync(oldOwner);
        Assert.Same(frame, viewModel.PreviewFrame);
        Assert.True(ReadPrivateField<bool>(viewModel, "_areRuntimeBindingsAttached"));

        await viewModel.DeactivateForPageAsync(newOwner);
        Assert.Same(frame, viewModel.PreviewFrame);
        Assert.True(ReadPrivateField<bool>(viewModel, "_areRuntimeBindingsAttached"));
        await viewModel.CleanupAsync();
        Assert.Null(viewModel.PreviewFrame);
        Assert.False(ReadPrivateField<bool>(viewModel, "_areRuntimeBindingsAttached"));
    }

    [Fact]
    public async Task Cleanup_ReservedPageOwnerCannotActivateAfterTerminalCleanup()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var owner = viewModel.ReservePageActivation();
        Assert.True(viewModel.IsCurrentPageOwner(owner));

        await viewModel.CleanupAsync();

        Assert.False(viewModel.IsCurrentPageOwner(owner));
        Assert.False(viewModel.AttachRuntimeBindingsForPage(owner));
        var lateOwner = viewModel.ReservePageActivation();
        Assert.False(viewModel.IsCurrentPageOwner(lateOwner));
        Assert.False(viewModel.AttachRuntimeBindingsForPage(lateOwner));
        Assert.False(ReadPrivateField<bool>(viewModel, "_areRuntimeBindingsAttached"));
    }

    [Fact]
    public async Task Cleanup_WhenCalledTwice_RejectsClaimsAndIgnoresQueuedAndNewCoordinatorSnapshots()
    {
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: coordinator, attachRuntimeBindings: true);
        Assert.Equal(1, coordinator.SnapshotSubscriberCount);
        Assert.True(harness.ViewModel.GetRuntimeOperationGateResult(ScanDebugRuntimeCommandKind.RefreshMotion).CanExecute);

        coordinator.PublishSnapshot(new ScannerDeviceSessionSnapshot(ScannerSessionState.Connecting, null, null, null,
            ScannerReconnectPromptState.None, DateTimeOffset.UtcNow));
        await harness.ViewModel.CleanupAsync();
        await harness.ViewModel.CleanupAsync();
        harness.ViewModel.AttachRuntimeBindings();
        coordinator.PublishSnapshot(new ScannerDeviceSessionSnapshot(ScannerSessionState.Connected, "late-device", null, null,
            ScannerReconnectPromptState.None, DateTimeOffset.UtcNow));
        await harness.FlushAsync();

        Assert.Equal(0, coordinator.SnapshotSubscriberCount);
        Assert.True(harness.ViewModel.IsConnected);
        Assert.False(harness.ViewModel.IsConnecting);
        var claimArguments = new object?[] { ScanDebugRuntimeCommandKind.RefreshMotion, null };
        Assert.False(Assert.IsType<bool>(typeof(ScanDebugViewModel)
            .GetMethod("TryClaimRuntimeOperation", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, claimArguments)));
        Assert.Null(claimArguments[1]);
        Assert.False(harness.ViewModel.RefreshMotionCommand.CanExecute(null));
        Assert.False(ReadPrivateField<bool>(harness.ViewModel, "_areRuntimeBindingsAttached"));
        Assert.False(ReadPrivateField<bool>(harness.ViewModel, "_isFilmProfileWorkspaceSubscribed"));
    }

    [Fact]
    public async Task Cleanup_WhenVmWorkIsActive_CancelsOwnedTokensWithoutDisposingThem()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true);
        var producer = ReadPrivateField<ScanMotionRuntimeState>(harness.ViewModel, "_motionRuntimeState")!;
        var captured = producer.CaptureProducer();
        var fields = new[] { "_scanCts", "_autoCalibrationCts", "_autoFocusCts", "_manualFocusCts",
            "_manualFocusStopAllCts", "_focusMappingTestCts" };
        var sources = fields.Select(field =>
        {
            var source = new CancellationTokenSource();
            SetPrivateField(harness.ViewModel, field, source);
            return source;
        }).ToArray();
        var activeWork = Task.Delay(Timeout.InfiniteTimeSpan, sources[0].Token);

        await harness.ViewModel.CleanupAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => activeWork.WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.All(sources, source =>
        {
            Assert.True(source.IsCancellationRequested);
            Assert.True(source.Token.CanBeCanceled);
        });
        Assert.False(producer.IsCurrent(captured));
        Assert.Equal(0, ReadPrivateField<StatusSessionCoordinator>(harness.ViewModel, "_sessionCoordinator")!.StopAllMotionCallCount);
        foreach (var source in sources)
            source.Dispose();
    }

    [Fact]
    public async Task Observation_EmptyAndOfflineSamplesDoNotPromptForParameterVerification()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        Assert.False(vm.HasObservationSample);
        Assert.Empty(vm.ObservationModeText);
        Assert.Empty(vm.ObservationFullSourceText);
        Assert.Empty(vm.ObservationBaselineSummaryText);

        vm.PreviewFrame = new([1, 2, 3, 255], 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 1);
        Assert.Equal("ScanDebug_ObservationHistorical".GetLocalized(), vm.ObservationModeText);
        Assert.Empty(vm.ObservationFullSourceText);
        Assert.Equal(Visibility.Collapsed, vm.ObservationRawSourceVisibility);
        await vm.DeactivateAsync();
        Assert.Empty(vm.ObservationModeText);
    }

    [Fact]
    public async Task Observation_UsesOneHistoricalLabelAndKeepsCapturedReadbackAfterDisconnect()
    {
        var captureId = Guid.NewGuid();
        var capturedAt = new DateTimeOffset(2026, 10, 13, 4, 20, 30, TimeSpan.Zero);
        var result = CreateStreamingPreviewFinalResult();
        result = result with
        {
            Passes = [result.Passes[0] with
            {
                Provenance = new ScanPassCaptureProvenance(captureId, "Blue", 0, 1,
                    CreateProfile(1000).Parameters, 1, 1, capturedAt, capturedAt, 1)
                { DeviceReadbackParameters = CreateProfile(1000).Parameters }
            }],
            CaptureId = captureId
        };
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)),
            previewPresenter: new StatusPreviewPresenter(succeed: true),
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var vm = harness.ViewModel;
        await harness.SelectChannelAsync("Blue");
        vm.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(vm, CreateStreamingPreviewRequest());
        await harness.FlushAsync();

        Assert.True(vm.HasObservationSample);
        Assert.Empty(vm.ObservationModeText);
        var source = vm.ObservationFullSourceText;
        Assert.Contains(captureId.ToString(), source);
        Assert.Contains("device readback", source);
        Assert.Contains(capturedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture), source);

        vm.ToggleObservationFreezeCommand.Execute(null);
        Assert.Equal("ScanDebug_ObservationFrozen".GetLocalized(), vm.ObservationModeText);
        vm.IsConnected = false;

        Assert.Equal(source, vm.ObservationFullSourceText);
        Assert.Equal("ScanDebug_ObservationHistorical".GetLocalized(), vm.ObservationModeText);
        await vm.DeactivateAsync();
    }

    [Fact]
    public async Task Observation_RetainedFrameStaysHistoricalAfterRetryUntilNewFrameArrives()
    {
        var pass = 0;
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            previewPresenter: new StatusPreviewPresenter(succeed: true),
            workflow: new StatusWorkflow((_, _, _) => ++pass == 2
                ? Task.FromException<ScanWorkflowResult>(new IOException("Sensor readback failed"))
                : Task.FromResult(CreateStreamingPreviewFinalResult() with { CaptureId = Guid.NewGuid() })));
        var vm = harness.ViewModel;
        vm.IsPreviewEnabled = true;
        var request = CreateStreamingPreviewRequest();

        await InvokeRunWorkflowScanAsync(vm, request);
        Assert.True(vm.HasObservationSample);
        Assert.Empty(vm.ObservationModeText);
        var source = vm.ObservationFullSourceText;
        await InvokeRunWorkflowScanAsync(vm, request);
        Assert.Equal(source, vm.ObservationFullSourceText);
        Assert.Equal("ScanDebug_ObservationHistorical".GetLocalized(), vm.ObservationModeText);

        vm.SetObservationBaselineCommand.Execute(null);
        await InvokeRunWorkflowScanAsync(vm, request);
        Assert.NotEqual(source, vm.ObservationFullSourceText);
        Assert.Empty(vm.ObservationModeText);
        vm.ToggleObservationBaselineCommand.Execute(null);
        Assert.Equal(source, vm.ObservationFullSourceText);
        Assert.Equal("ScanDebug_ObservationHistorical".GetLocalized(), vm.ObservationModeText);
    }

    [Fact]
    public async Task Observation_FreezeAndBaselineKeepCopiesWhileLiveFramesAdvance()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        harness.ViewModel.IsPreviewEnabled = true;
        byte[] pixels = [1, 2, 3, 255];
        harness.ViewModel.PreviewFrame = new(pixels, 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 1);
        harness.ViewModel.ToggleObservationFreezeCommand.Execute(null);
        pixels[0] = 99;
        var next = new ScanPreviewFrame([7, 8, 9, 255], 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 2);
        harness.ViewModel.PreviewFrame = next;
        Assert.True(harness.ViewModel.IsObservationSnapshotVisible);
        Assert.Equal(1, harness.ViewModel.ObservationFrame!.Pixels[0]);
        Assert.False(harness.ViewModel.TryGetPreviewSample16(0, 0, out _));
        Assert.False(harness.ViewModel.CanMutateRoiFromPreview);
        Assert.False(harness.ViewModel.CanMutateColumnSampleFromPreview);
        Assert.Null(harness.ViewModel.ObservationRawSignalResult);

        harness.ViewModel.SetObservationBaselineCommand.Execute(null);
        harness.ViewModel.ToggleObservationFreezeCommand.Execute(null);
        Assert.Same(next, harness.ViewModel.ObservationFrame);
        harness.ViewModel.ToggleObservationBaselineCommand.Execute(null);
        Assert.Equal(1, harness.ViewModel.ObservationFrame!.Pixels[0]);
        harness.ViewModel.ClearObservationBaselineCommand.Execute(null);
        Assert.Same(next, harness.ViewModel.ObservationFrame);
        Assert.False(harness.ViewModel.HasObservationBaseline);
    }

    [Fact]
    public async Task Observation_GammaEditingTracksGammaAndDisplayModeChanges()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        vm.IsGammaCorrectionEnabled = false;
        var notifications = 0;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.CanEditObservationGamma))
                notifications++;
        };
        Assert.False(vm.CanEditObservationGamma);
        // Gamma changes must notify bindings even before a valid scan buffer exists.
        vm.IsGammaCorrectionEnabled = true;
        Assert.True(vm.CanEditObservationGamma);
        Assert.Equal(1, notifications);
        vm.PreviewFrame = new([1, 2, 3, 255], 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 1);

        void ChangeDisplayMode(Action action, bool expectedEnabled)
        {
            var previousNotifications = notifications;
            action();
            Assert.Equal(expectedEnabled, vm.CanEditObservationGamma);
            Assert.True(notifications > previousNotifications);
        }

        ChangeDisplayMode(() => vm.ToggleObservationFreezeCommand.Execute(null), false);
        vm.SetObservationBaselineCommand.Execute(null);
        ChangeDisplayMode(() => vm.ToggleObservationFreezeCommand.Execute(null), true);
        ChangeDisplayMode(() => vm.ToggleObservationBaselineCommand.Execute(null), false);
        ChangeDisplayMode(() => vm.ClearObservationBaselineCommand.Execute(null), true);
        vm.IsGammaCorrectionEnabled = false;
        Assert.False(vm.CanEditObservationGamma);
    }

    [Fact]
    public async Task Observation_RangeEditsDoNotMutateAlgorithmRoiAndSnapshotsAreReleasedOnDeactivation()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var roi = ReadPrivateField<ScanCalibrationRoiSettings>(harness.ViewModel, "_roiSettings");
        harness.ViewModel.ObservationStartInput = "17";
        harness.ViewModel.ObservationEndInput = "23";
        Assert.True(harness.ViewModel.TryGetObservationRange(100, out var range));
        Assert.Equal(new ScanColumnRange(17, 23), range);
        Assert.Equal(roi, ReadPrivateField<ScanCalibrationRoiSettings>(harness.ViewModel, "_roiSettings"));
        harness.ViewModel.ObservationStartInput = "24";
        Assert.False(harness.ViewModel.TryGetObservationRange(100, out _));
        harness.ViewModel.PreviewFrame = new([1, 2, 3, 255], 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 1);
        harness.ViewModel.SetObservationBaselineCommand.Execute(null);
        harness.ViewModel.ToggleObservationFreezeCommand.Execute(null);
        await harness.ViewModel.DeactivateAsync();
        Assert.False(harness.ViewModel.HasObservationBaseline);
        Assert.False(harness.ViewModel.IsObservationSnapshotVisible);
        Assert.Null(harness.ViewModel.ObservationFrame);
    }

    [Fact]
    public async Task RawSignalSelection_WhenNoSampleExists_DisablesTheRowTools()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        Assert.False(harness.ViewModel.CanSelectRawSignalRow);
        Assert.False(harness.ViewModel.CanSelectRawSignalRowFromPreview);
        Assert.False(harness.ViewModel.SelectRawSignalPreviewRow(0));
        Assert.False(harness.ViewModel.MoveRawSignalRow(1));
        harness.ViewModel.RawSignalDisplayRowInput = "1";
        Assert.Empty(harness.ViewModel.RawSignalRowInput);
        Assert.Equal(harness.ViewModel.RawSignalSelectionHintText, harness.ViewModel.RawSignalPresentationText);
    }

    [Fact]
    public async Task RawSignalSelection_UsesOneBasedPrecisionAndSwitchesBetweenFixedAndLatestRows()
    {
        var session = new StatusSession(isConnected: true,
            startScan: (rows, _, _) => Task.FromResult(new ScanStartResult(true, "sampled", new byte[rows * ScanDebugConstants.BytesPerLine])));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, scanSession: session, previewSample: 42,
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        harness.ViewModel.IsPreviewEnabled = true;
        await InvokeRunSingleScanAsync(harness.ViewModel, 3, CancellationToken.None);
        harness.ViewModel.PreviewFrame = new(new byte[12], 1, 3, 4, ScanPreviewPixelFormat.Bgra8, 50);

        Assert.True(harness.ViewModel.CanSelectRawSignalRow);
        Assert.True(harness.ViewModel.IsRawSignalFollowingLatest);
        Assert.Equal("3", harness.ViewModel.RawSignalDisplayRowInput);
        harness.ViewModel.RawSignalDisplayRowInput = harness.ViewModel.RawSignalDisplayRowInput;
        Assert.True(harness.ViewModel.IsRawSignalFollowingLatest);
        Assert.True(harness.ViewModel.SelectRawSignalPreviewRow(0));
        Assert.False(harness.ViewModel.IsRawSignalFollowingLatest);
        Assert.Equal("1", harness.ViewModel.RawSignalDisplayRowInput);
        harness.ViewModel.RawSignalDisplayRowInput = "2";
        Assert.Equal("1", harness.ViewModel.RawSignalRowInput);
        harness.ViewModel.RawSignalDisplayRowInput = "4";
        Assert.Equal("ScanDebug_RawSignalInvalidRow".GetLocalized(), harness.ViewModel.RawSignalPresentationText);
        harness.ViewModel.RawSignalDisplayRowInput = "2";
        Assert.True(harness.ViewModel.MoveRawSignalRow(-1));
        Assert.True(harness.ViewModel.MoveRawSignalRow(-1));
        Assert.Equal("0", harness.ViewModel.RawSignalRowInput);
        harness.ViewModel.IsRawSignalFollowingLatest = true;
        Assert.Equal("2", harness.ViewModel.RawSignalRowInput);
        Assert.True(harness.ViewModel.TryGetRawSignalPreviewRow(out var selected));
        Assert.Equal(2, selected);

        harness.ViewModel.ToggleObservationFreezeCommand.Execute(null);
        Assert.False(harness.ViewModel.CanSelectRawSignalRow);
        Assert.False(harness.ViewModel.SelectRawSignalPreviewRow(0));
        Assert.False(harness.ViewModel.MoveRawSignalRow(-1));
        Assert.Equal(harness.ViewModel.RawSignalSelectionHintText, harness.ViewModel.RawSignalPresentationText);
        await harness.ViewModel.DeactivateAsync();
    }

    [Fact]
    public async Task RawSignalSelection_CanInspectAnEarlierCompletedStreamingRowWithoutAnotherFrame()
    {
        var release = new TaskCompletionSource<ScanStartResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ScanRowsAvailableHandler? callback = null;
        var session = new StatusSession(true, (_, _, available) =>
        {
            callback = available;
            return release.Task;
        });
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, scanSession: session, previewSample: 47,
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        harness.ViewModel.IsPreviewEnabled = true;
        var scan = InvokeRunSingleScanAsync(harness.ViewModel, 3, CancellationToken.None);
        Assert.NotNull(callback);
        callback!(new byte[3 * ScanDebugConstants.BytesPerLine], 2);
        harness.Dispatcher.DrainAll();
        harness.ViewModel.PreviewFrame = new(new byte[8], 1, 2, 4, ScanPreviewPixelFormat.Bgra8, 50);
        Assert.True(harness.ViewModel.SelectRawSignalPreviewRow(0));
        for (var attempt = 0; attempt < 100 && harness.ViewModel.RawSignalResult?.ProfileRow != 0; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }
        Assert.Equal(0, Assert.IsType<ScanRawSignalResult>(harness.ViewModel.RawSignalResult).ProfileRow);
        Assert.False(harness.ViewModel.IsRawSignalFollowingLatest);
        Assert.Equal(harness.ViewModel.RawSignalSelectionHintText, harness.ViewModel.RawSignalPresentationText);
        release.SetResult(new ScanStartResult(false, "Stopped", null));
        await scan;
    }

    [Fact]
    public async Task RawSignal_WhenNoCaptureExists_InitialChannelSelectionReportsNoSample()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true);

        Assert.Equal("ScanDebug_RawSignalUnavailable".GetLocalized(), harness.ViewModel.RawSignalStatusText);
        harness.ViewModel.SelectedCalibrationChannel = "Green";

        Assert.Equal("ScanDebug_RawSignalUnavailable".GetLocalized(), harness.ViewModel.RawSignalStatusText);
        Assert.Null(harness.ViewModel.RawSignalResult);
    }

    [Fact]
    public async Task RawSignal_WhenSingleCaptureHasNoVersion_DisplaysUnknownAndRetainsChannelChangeReason()
    {
        var session = new StatusSession(isConnected: true,
            startScan: (rows, _, _) => Task.FromResult(new ScanStartResult(true, "sampled", new byte[rows * ScanDebugConstants.BytesPerLine])));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, scanSession: session, previewSample: 42,
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        for (var attempt = 0; attempt < 100 && harness.ViewModel.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }

        Assert.IsType<ScanRawSignalResult>(harness.ViewModel.RawSignalResult);
        Assert.Contains("ScanDebug_CaptureUnknown".GetLocalized(), harness.ViewModel.RawSignalSourceText);
        Assert.DoesNotContain("version 0", harness.ViewModel.RawSignalSourceText, StringComparison.Ordinal);

        harness.ViewModel.SelectedCalibrationChannel = "Green";
        Assert.Equal("ScanDebug_RawSignalUnavailableChannel".GetLocalized(), harness.ViewModel.RawSignalStatusText);
    }

    [Fact]
    public async Task RawSignal_WhenWorkflowPassHasProvenance_UsesActualPassAndInvalidatesOnRowAndChannel()
    {
        var captureId = Guid.NewGuid();
        var pass = new ScanPassCapture(0, 0, true, 1, 101, new byte[ScanDebugConstants.BytesPerLine])
        {
            Provenance = new ScanPassCaptureProvenance(captureId, "Blue", 0, 0,
                CreateProfile(1000).Parameters, 1, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 7)
        };
        var result = CreateStreamingPreviewFinalResult() with
        {
            Passes = [pass], CaptureId = captureId, CompletedResultVersion = 7
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            previewSample: 321, connected: true, workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)),
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        harness.ViewModel.IsPreviewEnabled = true;
        harness.ViewModel.SelectedCalibrationChannel = "Blue";

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        for (var attempt = 0; attempt < 100 && harness.ViewModel.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }

        Assert.Equal("0", harness.ViewModel.RawSignalRowInput);
        Assert.Equal((ushort)321, Assert.IsType<ScanRawSignalResult>(harness.ViewModel.RawSignalResult).Minimum);
        Assert.Contains("321–321 ADU", harness.ViewModel.ObservationRawReadoutText);
        Assert.Contains("Row 1", harness.ViewModel.ObservationRawContextText);
        Assert.Contains("row 1,", harness.ViewModel.RawSignalSourceText);
        Assert.Contains(captureId.ToString("N")[..8], harness.ViewModel.ObservationRawContextText);
        Assert.NotEmpty(harness.ViewModel.ObservationRawSampleCountText);
        Assert.Contains(captureId.ToString(), harness.ViewModel.RawSignalSourceText);
        Assert.Contains("pass 0", harness.ViewModel.RawSignalSourceText);
        Assert.Contains("version 7", harness.ViewModel.RawSignalSourceText);
        var rawResult = harness.ViewModel.RawSignalResult;
        harness.ViewModel.IsGammaCorrectionEnabled = !harness.ViewModel.IsGammaCorrectionEnabled;
        harness.ViewModel.IsWhiteLevelPreviewEnabled = !harness.ViewModel.IsWhiteLevelPreviewEnabled;
        Assert.Same(rawResult, harness.ViewModel.RawSignalResult);

        harness.ViewModel.RawSignalRowInput = "1";
        Assert.Null(harness.ViewModel.RawSignalResult);
        Assert.Empty(harness.ViewModel.RawSignalStatisticsText);
        Assert.Empty(harness.ViewModel.ObservationRawReadoutText);
        harness.ViewModel.RawSignalRowInput = "0";
        harness.ViewModel.RawSignalRowInput = "1";
        await harness.FlushAsync();
        Assert.Null(harness.ViewModel.RawSignalResult);
        harness.ViewModel.SelectedCalibrationChannel = "Green";
        Assert.Null(harness.ViewModel.RawSignalResult);
        Assert.Empty(harness.ViewModel.RawSignalSourceText);
    }

    [Fact]
    public async Task RawSignal_WhenFrameHasNoMatchingCapture_ReportsUnavailableWithoutNumbers()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, previewSample: 123);

        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();

        Assert.Null(harness.ViewModel.RawSignalResult);
        Assert.Empty(harness.ViewModel.RawSignalStatisticsText);
        Assert.Empty(harness.ViewModel.RawSignalSourceText);
        Assert.NotEmpty(harness.ViewModel.RawSignalStatusText);
    }

    [Fact]
    public async Task RawSignal_WhenFinalRenderFails_DoesNotAdmitCompletedSamples()
    {
        var captureId = Guid.NewGuid();
        var pass = CreateStreamingPreviewFinalResult().Passes[0] with
        {
            Provenance = new ScanPassCaptureProvenance(captureId, "Blue", 0, 0,
                CreateProfile(1000).Parameters, 1, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 3)
        };
        var result = CreateStreamingPreviewFinalResult() with { Passes = [pass], CaptureId = captureId };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)));
        harness.ViewModel.SelectedCalibrationChannel = "Blue";
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        await harness.FlushAsync();

        Assert.Null(harness.ViewModel.RawSignalResult);
        Assert.Null(ReadPrivateField<byte[]>(harness.ViewModel, "_rawFinalRows"));
        Assert.Empty(harness.ViewModel.RawSignalSourceText);
        harness.ViewModel.PreviewFrame = new ScanPreviewFrame(new byte[4], 1, 1, 4, ScanPreviewPixelFormat.Bgra8, 1);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        harness.ViewModel.SelectedCalibrationChannel = "Blue";
        Assert.Null(ReadPrivateField<byte[]>(harness.ViewModel, "_rawFinalRows"));
    }

    [Fact]
    public async Task RawSignal_WhenCompositeIsRendered_UsesUniqueSelectedRawPassAndItsCoordinates()
    {
        var captureId = Guid.NewGuid();
        var red = new byte[ScanDebugConstants.BytesPerLine];
        var green = new byte[ScanDebugConstants.BytesPerLine];
        green[0] = 42;
        var parameters = CreateProfile(1000).Parameters;
        var result = CreateStreamingPreviewFinalResult() with
        {
            CaptureId = captureId,
            Passes = [
                new ScanPassCapture(0, 0, true, 1, 101, red) { Provenance = new(captureId, "Red", 0, 0, parameters, 1, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 2) },
                new ScanPassCapture(1, 1, true, 1, 101, green) { Provenance = new(captureId, "Green", 1, 0, parameters, 1, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 2) }
            ]
        };
        var request = CreateStreamingPreviewRequest() with { LedLevels = [0, 0], PassChannelRoles = ["Red", "Green"], PassParameterProfiles = [parameters, parameters] };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            previewSample: 42, connected: true, workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)),
            channelImages: new StatusChannelImages(succeed: true));
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, request);
        harness.ViewModel.SelectedCalibrationChannel = "Green";
        for (var attempt = 0; attempt < 100 && harness.ViewModel.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }

        Assert.Same(green, ReadPrivateField<byte[]>(harness.ViewModel, "_rawFinalRows"));
        Assert.Contains("pass 1", harness.ViewModel.RawSignalSourceText);
        Assert.EndsWith("ScanDebug_RawSignalCompositeCoordinates".GetLocalized(), harness.ViewModel.RawSignalSourceText, StringComparison.Ordinal);
        Assert.Equal((ushort)42, Assert.IsType<ScanRawSignalResult>(harness.ViewModel.RawSignalResult).Minimum);
    }

    [Fact]
    public async Task RawSignal_WhenPageDeactivatesBeforeFinalCallback_RejectsOldCaptureAfterReattach()
    {
        var release = new TaskCompletionSource<ScanWorkflowResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, workflow: new StatusWorkflow((_, _, _) => release.Task),
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        harness.ViewModel.IsPreviewEnabled = true;
        harness.ViewModel.SelectedCalibrationChannel = "Blue";

        var scan = InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        await harness.ViewModel.DeactivateAsync();
        harness.ViewModel.AttachRuntimeBindings();
        release.SetResult(CreateStreamingPreviewFinalResult());
        await scan;
        await harness.FlushAsync();

        Assert.Null(harness.ViewModel.RawSignalResult);
        Assert.Null(harness.ViewModel.PreviewFrame);
        Assert.Null(ReadPrivateField<byte[]>(harness.ViewModel, "_rawFinalRows"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RawSignal_WhenStreamingRowIsQueued_AdmitsOnlyAfterSuccessfulPreview(bool renderSucceeds)
    {
        var release = new TaskCompletionSource<ScanStartResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ScanRowsAvailableHandler? callback = null;
        var session = new StatusSession(true, (_, _, available) =>
        {
            callback = available;
            return release.Task;
        });
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, scanSession: session, previewSample: 47,
            previewPresenter: new StatusPreviewPresenter(succeed: renderSucceeds));
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        harness.ViewModel.IsPreviewEnabled = true;

        var scan = InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        Assert.NotNull(callback);
        harness.ViewModel.SelectedCalibrationChannel = "Green";
        Assert.Equal("ScanDebug_RawSignalUnavailableChannel".GetLocalized(), harness.ViewModel.RawSignalStatusText);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        callback!(new byte[ScanDebugConstants.BytesPerLine], 1);
        Assert.Null(harness.ViewModel.RawSignalResult);
        Assert.Null(harness.ViewModel.PreviewFrame);
        harness.Dispatcher.DrainAll();
        for (var attempt = 0; attempt < 100 && renderSucceeds && harness.ViewModel.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }

        Assert.Equal(renderSucceeds, harness.ViewModel.RawSignalResult is not null);
        if (renderSucceeds)
            Assert.Contains("ScanDebug_CaptureUnknown".GetLocalized(), harness.ViewModel.RawSignalSourceText);
        release.SetResult(new ScanStartResult(false, "Stopped", null));
        await scan;
    }

    [Fact]
    public async Task RawSignal_WhenWorkerPublicationIsRejected_NextRowEditCanStartAnotherWorker()
    {
        var captureId = Guid.NewGuid();
        var pass = CreateStreamingPreviewFinalResult().Passes[0] with
        {
            Provenance = new ScanPassCaptureProvenance(captureId, "Blue", 0, 0,
                CreateProfile(1000).Parameters, 1, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 4)
        };
        var result = CreateStreamingPreviewFinalResult() with { CaptureId = captureId, Passes = [pass] };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            previewSample: 42, connected: true, workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)),
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        harness.ViewModel.SelectedCalibrationChannel = "Blue";
        harness.ViewModel.IsPreviewEnabled = true;
        harness.Dispatcher.RejectEnqueue = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        Assert.Same(pass.ImageBytes, ReadPrivateField<byte[]>(harness.ViewModel, "_rawFinalRows"));
        for (var attempt = 0; attempt < 100 && ReadPrivateField<int>(harness.ViewModel, "_rawWorkerRunning") != 0; attempt++)
            await Task.Delay(10);
        Assert.Equal(0, ReadPrivateField<int>(harness.ViewModel, "_rawWorkerRunning"));
        Assert.Null(harness.ViewModel.RawSignalResult);

        harness.Dispatcher.RejectEnqueue = false;
        harness.ViewModel.RawSignalRowInput = "1";
        harness.ViewModel.RawSignalRowInput = "0";
        for (var attempt = 0; attempt < 100 && harness.ViewModel.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }
        Assert.True(harness.ViewModel.RawSignalResult is not null,
            $"status={harness.ViewModel.RawSignalStatusText}; running={ReadPrivateField<int>(harness.ViewModel, "_rawWorkerRunning")}; row={harness.ViewModel.RawSignalRowInput}; epoch={ReadPrivateField<int>(harness.ViewModel, "_rawPageEpoch")}");
    }

    [Fact]
    public async Task RawSignal_WhenPreviewIsThrottled_DoesNotPublishUntilDelayedRenderCommits()
    {
        var release = new TaskCompletionSource<ScanStartResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ScanRowsAvailableHandler? callback = null;
        var session = new StatusSession(true, (_, _, available) =>
        {
            callback = available;
            return release.Task;
        });
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, scanSession: session, previewSample: 47,
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        harness.ViewModel.IsPreviewEnabled = true;

        var scan = InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        harness.Dispatcher.DrainAll();
        SetPrivateField(harness.ViewModel, "_lastStreamingPreviewEnqueueTick", Environment.TickCount64);
        callback!(new byte[ScanDebugConstants.BytesPerLine], 1);
        Assert.Null(harness.ViewModel.RawSignalResult);
        Assert.Null(harness.ViewModel.PreviewFrame);

        await harness.Dispatcher.WaitForPendingAsync();
        harness.Dispatcher.DrainAll();
        for (var attempt = 0; attempt < 100 && harness.ViewModel.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }
        Assert.NotNull(harness.ViewModel.PreviewFrame);
        Assert.NotNull(harness.ViewModel.RawSignalResult);
        release.SetResult(new ScanStartResult(false, "Stopped", null));
        await scan;
    }

    [Fact]
    public async Task RawSignal_WhenPreviewEnqueueIsRejected_NextRowCanRenderAndPublish()
    {
        var release = new TaskCompletionSource<ScanStartResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ScanRowsAvailableHandler? callback = null;
        var session = new StatusSession(true, (_, _, available) =>
        {
            callback = available;
            return release.Task;
        });
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true,
            connected: true, scanSession: session, previewSample: 47,
            previewPresenter: new StatusPreviewPresenter(succeed: true));
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.SelectedCalibrationChannel = "Red";
        harness.ViewModel.IsPreviewEnabled = true;

        var scan = InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        harness.Dispatcher.RejectEnqueue = true;
        callback!(new byte[ScanDebugConstants.BytesPerLine], 1);
        Assert.False(ReadPrivateField<bool>(harness.ViewModel, "_isStreamingPreviewQueued"));
        Assert.Null(harness.ViewModel.RawSignalResult);

        harness.Dispatcher.RejectEnqueue = false;
        callback!(new byte[ScanDebugConstants.BytesPerLine], 1);
        harness.Dispatcher.DrainAll();
        for (var attempt = 0; attempt < 100 && harness.ViewModel.RawSignalResult is null; attempt++)
        {
            await Task.Delay(10);
            await harness.FlushAsync();
        }
        Assert.NotNull(harness.ViewModel.RawSignalResult);
        release.SetResult(new ScanStartResult(false, "Stopped", null));
        await scan;
    }

    [Fact]
    public async Task ManualReference_EditAndApply_PatchesOnlyDraftAndUndoReadsLatest()
    {
        var red = CreateProfile(1000, blackLevel: 100, whiteLevel: 200);
        var green = CreateProfile(2000, blackLevel: 300, whiteLevel: 400);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red, ["Green"] = green }, "Red"));
        var before = harness.Workspace.Snapshot;
        harness.ViewModel.ManualBlackLevelInput = "0";
        harness.ViewModel.ManualWhiteLevelInput = "65535";
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.True(harness.ViewModel.ApplyManualReferenceLevelsCommand.CanExecute(null));

        harness.ViewModel.ApplyManualReferenceLevelsCommand.Execute(null);

        var draft = harness.Workspace.Snapshot.CurrentDraft;
        Assert.Equal((ushort)0, draft.ChannelProfiles["Red"].BlackLevel);
        Assert.Equal(ushort.MaxValue, draft.ChannelProfiles["Red"].WhiteLevel);
        Assert.Equal(red.Parameters, draft.ChannelProfiles["Red"].Parameters);
        Assert.Equal(red.RoiSettings, draft.ChannelProfiles["Red"].RoiSettings);
        Assert.Equal(green, draft.ChannelProfiles["Green"]);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.True(harness.Workspace.Snapshot.IsDirty);

        harness.ViewModel.ManualBlackLevelInput = "1";
        harness.ViewModel.RevertManualReferenceLevelsCommand.Execute(null);
        Assert.Equal("0", harness.ViewModel.ManualBlackLevelInput);
        Assert.Equal("65535", harness.ViewModel.ManualWhiteLevelInput);
    }

    [Fact]
    public async Task ManualReference_SuccessfulApplyShowsFeedbackUntilNextLocalEdit()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>
            {
                ["Red"] = CreateProfile(1000, blackLevel: 100, whiteLevel: 200)
            }, "Red"));
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);

        harness.ViewModel.ManualBlackLevelInput = "120";
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualReferenceFeedbackVisibility);
        Assert.True(harness.ViewModel.ApplyManualReferenceLevelsCommand.CanExecute(null));

        harness.ViewModel.ApplyManualReferenceLevelsCommand.Execute(null);

        Assert.Equal((ushort)120, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].BlackLevel);
        Assert.Equal("ScanDebug_ManualReferenceApplied".GetLocalized(), harness.ViewModel.ManualReferenceStatusText);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualReferenceFeedbackVisibility);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Contains(nameof(ScanDebugViewModel.ManualReferenceFeedbackVisibility), notifications);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);

        harness.ViewModel.ManualBlackLevelInput = "121";
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualReferenceFeedbackVisibility);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualReferenceLocalEditVisibility);
    }

    [Theory]
    [InlineData("-1", "200")]
    [InlineData("1.5", "200")]
    [InlineData("NaN", "200")]
    [InlineData("65536", "200")]
    [InlineData("100", "65536")]
    [InlineData("100", "Infinity")]
    [InlineData("100", "0.5")]
    [InlineData("100", "0")]
    [InlineData("200", "200")]
    [InlineData("201", "200")]
    public async Task ManualReference_InvalidInputs_DoNotPatch(string black, string white)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, "Red"));
        var before = harness.Workspace.Snapshot;
        harness.ViewModel.ManualBlackLevelInput = black;
        harness.ViewModel.ManualWhiteLevelInput = white;
        harness.ViewModel.ApplyManualReferenceLevelsCommand.Execute(null);
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Equal(black, harness.ViewModel.ManualBlackLevelInput);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
    }

    [Theory]
    [InlineData("65535", "", (ushort)65535, null)]
    [InlineData("", "1", null, (ushort)1)]
    [InlineData("", "", null, null)]
    public async Task ManualReference_OptionalLevelsAreCommittedOnlyOnApply(
        string black, string white, ushort? expectedBlack, ushort? expectedWhite)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>
            {
                ["Red"] = CreateProfile(1000, blackLevel: 100, whiteLevel: 200)
            }, "Red"));
        var original = harness.Workspace.Snapshot;
        harness.ViewModel.ManualBlackLevelInput = black;
        harness.ViewModel.ManualWhiteLevelInput = white;
        Assert.Same(original, harness.Workspace.Snapshot);

        harness.ViewModel.ApplyManualReferenceLevelsCommand.Execute(null);

        var saved = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"];
        Assert.Equal(expectedBlack, saved.BlackLevel);
        Assert.Equal(expectedWhite, saved.WhiteLevel);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
    }

    [Fact]
    public async Task ManualReference_ChannelSwitchDropsOldLocalEditWithoutChangingOtherChannel()
    {
        var red = CreateProfile(1000, blackLevel: 100, whiteLevel: 200);
        var green = CreateProfile(2000, blackLevel: 300, whiteLevel: 400);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red, ["Green"] = green }, "Red"));
        harness.ViewModel.ManualBlackLevelInput = "150";
        await harness.SelectChannelAsync("Green");
        Assert.Equal("300", harness.ViewModel.ManualBlackLevelInput);
        harness.ViewModel.ApplyManualReferenceLevelsCommand.Execute(null);
        Assert.Equal(red, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.Equal(green, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"]);
    }

    [Fact]
    public async Task ManualReference_CompactStateSeparatesMissingProfileFromUnappliedLocalInput()
    {
        var missing = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, "Red"));
        await missing.SelectChannelAsync("Green");
        var before = missing.Workspace.Snapshot;
        var validationSummary = missing.ViewModel.CurrentFilmProfileValidationHeadline;
        var validationIssues = missing.ViewModel.CurrentFilmProfileValidationIssues.ToArray();
        var notifications = new List<string?>();
        missing.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);

        Assert.Equal(Visibility.Visible, missing.ViewModel.MissingCalibrationProfileVisibility);
        Assert.Equal(Visibility.Collapsed, missing.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Equal(Visibility.Collapsed, missing.ViewModel.ManualReferenceOtherDisabledReasonVisibility);
        missing.ViewModel.ManualBlackLevelInput = "65536";

        Assert.Equal("65536", missing.ViewModel.ManualBlackLevelInput);
        Assert.Equal(Visibility.Visible, missing.ViewModel.MissingCalibrationProfileVisibility);
        Assert.Equal(Visibility.Visible, missing.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Equal(Visibility.Collapsed, missing.ViewModel.ManualReferenceFeedbackVisibility);
        Assert.Same(before, missing.Workspace.Snapshot);
        Assert.Equal(validationSummary, missing.ViewModel.CurrentFilmProfileValidationHeadline);
        Assert.Equal(validationIssues, missing.ViewModel.CurrentFilmProfileValidationIssues);
        Assert.False(missing.ViewModel.ApplyManualReferenceLevelsCommand.CanExecute(null));
        Assert.Contains(nameof(ScanDebugViewModel.ManualReferenceLocalEditVisibility), notifications);
        Assert.Empty(missing.Repository.SavedProfileRoles);
        Assert.Null(missing.FilmProfileFiles.ExportedProfile);

        missing.ViewModel.RevertManualReferenceLevelsCommand.Execute(null);
        Assert.Equal(string.Empty, missing.ViewModel.ManualBlackLevelInput);
        Assert.Equal(Visibility.Collapsed, missing.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Equal(Visibility.Visible, missing.ViewModel.MissingCalibrationProfileVisibility);
    }

    [Fact]
    public async Task ManualReference_CompactStateShowsLocalEditWithoutInventingMissingProfileOrValidation()
    {
        var red = CreateProfile(1000, blackLevel: 100, whiteLevel: 200);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red }, "Red"));
        var before = harness.Workspace.Snapshot;
        var validationSummary = harness.ViewModel.CurrentFilmProfileValidationHeadline;
        var validationIssues = harness.ViewModel.CurrentFilmProfileValidationIssues.ToArray();

        harness.ViewModel.ManualBlackLevelInput = "65536";

        Assert.Equal(Visibility.Collapsed, harness.ViewModel.MissingCalibrationProfileVisibility);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualReferenceFeedbackVisibility);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualReferenceOtherDisabledReasonVisibility);
        Assert.Equal(validationSummary, harness.ViewModel.CurrentFilmProfileValidationHeadline);
        Assert.Equal(validationIssues, harness.ViewModel.CurrentFilmProfileValidationIssues);
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Equal(red, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task ManualReference_ChannelSelectionPreflightCancelPreservesInputAndDoesNotRunCommands()
    {
        var red = CreateProfile(1000, blackLevel: 100, whiteLevel: 200);
        var green = CreateProfile(2000, blackLevel: 300, whiteLevel: 400);
        var session = new StatusSession(isConnected: false);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red, ["Green"] = green }, "Red"), scanSession: session);
        harness.ViewModel.AttachRuntimeBindings();
        ScanFilmProfileDiscardConfirmationRequest? confirmation = null;
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => confirmation = request;
        harness.ViewModel.ManualBlackLevelInput = "65536";
        var before = harness.Workspace.Snapshot;
        var writeCount = harness.Repository.SelectedChannelWriteRoles.Count;

        var change = harness.ViewModel.TrySelectCalibrationChannelAsync("Green");
        Assert.NotNull(confirmation);
        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        Assert.False(change.IsCompleted);
        confirmation!.CompletionSource.TrySetResult(false);

        Assert.False(await change);
        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal("65536", harness.ViewModel.ManualBlackLevelInput);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Equal(writeCount, harness.Repository.SelectedChannelWriteRoles.Count);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.Empty(session.MoveAndWaitRequests);
        Assert.Empty(session.StopMotorRequests);

        confirmation = null;
        var acceptedChange = harness.ViewModel.TrySelectCalibrationChannelAsync("Green");
        Assert.NotNull(confirmation);
        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        confirmation!.CompletionSource.TrySetResult(true);
        Assert.True(await acceptedChange);
        await harness.FlushAsync();

        Assert.Equal("Green", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal("300", harness.ViewModel.ManualBlackLevelInput);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Equal(red, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.Equal(green, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"]);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.Empty(session.MoveAndWaitRequests);
        Assert.Empty(session.StopMotorRequests);
    }

    [Fact]
    public async Task ManualReference_ChannelSelectionPreflightRejectsStaleEditBeforeConfirmedSwitch()
    {
        var red = CreateProfile(1000, blackLevel: 100, whiteLevel: 200);
        var green = CreateProfile(2000, blackLevel: 300, whiteLevel: 400);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = red, ["Green"] = green }, "Red"));
        harness.ViewModel.AttachRuntimeBindings();
        ScanFilmProfileDiscardConfirmationRequest? confirmation = null;
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => confirmation = request;
        harness.ViewModel.ManualBlackLevelInput = "150";

        var change = harness.ViewModel.TrySelectCalibrationChannelAsync("Green");
        Assert.NotNull(confirmation);
        harness.ViewModel.ManualBlackLevelInput = "151";
        confirmation!.CompletionSource.TrySetResult(true);

        Assert.False(await change);
        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal("151", harness.ViewModel.ManualBlackLevelInput);
        Assert.Equal(red, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.Equal(green, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"]);
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Fact]
    public async Task BwIdentity_WhenDeviceMappingChanges_UpdatesBoundLedAndPreservesSelectedRole()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, "Red"));
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal("LED1", harness.ViewModel.CurrentCalibrationLedName);
        var redItem = Assert.Single(harness.ViewModel.CalibrationChannelItems, item => item.Role == "Red");
        Assert.True(redItem.IsSelected);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);

        await ConfigureDeviceChannelRolesAsync(harness, "Green", "Blue", "Red", "IR");

        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal("LED3", harness.ViewModel.CurrentCalibrationLedName);
        Assert.True(redItem.IsSelected);
        Assert.DoesNotContain(nameof(ScanDebugViewModel.SelectedCalibrationChannel), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.CurrentCalibrationLedName), notifications);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
    }

    [Fact]
    public async Task BwRoiSummary_WhenChannelChanges_ProjectsBothCurrentStructuredRanges()
    {
        var redRoi = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var greenRoi = CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>
            {
                ["Red"] = CreateProfile(1000, redRoi),
                ["Green"] = CreateProfile(2000, greenRoi)
            }, "Red"));
        Assert.Contains("100–500", harness.ViewModel.BwActiveRoiRangeText, StringComparison.Ordinal);
        Assert.Contains("401\u00a0px", harness.ViewModel.BwActiveRoiRangeText, StringComparison.Ordinal);
        Assert.Contains("20–80", harness.ViewModel.BwShieldRoiRangeText, StringComparison.Ordinal);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);

        await harness.SelectChannelAsync("Green");

        Assert.Contains("700–1100", harness.ViewModel.BwActiveRoiRangeText, StringComparison.Ordinal);
        Assert.Contains("401\u00a0px", harness.ViewModel.BwActiveRoiRangeText, StringComparison.Ordinal);
        Assert.Contains("600–680", harness.ViewModel.BwShieldRoiRangeText, StringComparison.Ordinal);
        Assert.Contains("81\u00a0px", harness.ViewModel.BwShieldRoiRangeText, StringComparison.Ordinal);
        Assert.Contains(nameof(ScanDebugViewModel.BwActiveRoiRangeText), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.BwShieldRoiRangeText), notifications);
    }

    [Fact]
    public async Task BwRoiSummary_WhenShieldRangeChanges_UpdatesOnlyCurrentStructuredValue()
    {
        var greenRoi = CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Green"] = CreateProfile(2000, greenRoi) }, "Green"));
        harness.ViewModel.SelectedAdcRoiSelection = "BW Shield";
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);

        harness.ViewModel.UpdateSelectedRoiRange(620, 680, ScanDebugConstants.DecodedPixelsPerLine);

        Assert.Contains("620–680", harness.ViewModel.BwShieldRoiRangeText, StringComparison.Ordinal);
        Assert.Contains("61\u00a0px", harness.ViewModel.BwShieldRoiRangeText, StringComparison.Ordinal);
        Assert.Contains("700–1100", harness.ViewModel.BwActiveRoiRangeText, StringComparison.Ordinal);
        Assert.Contains(nameof(ScanDebugViewModel.BwShieldRoiRangeText), notifications);
    }

    [Fact]
    public async Task BwRoiSummary_WhenChannelLoadIsPending_DoesNotAttributePreviousRangesToNewChannel()
    {
        var redRoi = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var greenRoi = CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>
            {
                ["Red"] = CreateProfile(1000, redRoi),
                ["Green"] = CreateProfile(2000, greenRoi)
            }, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green");

        harness.ViewModel.SelectedCalibrationChannel = "Green";

        Assert.Equal("Loading channel ROI…", harness.ViewModel.BwActiveRoiRangeText);
        Assert.Equal("Loading channel ROI…", harness.ViewModel.BwShieldRoiRangeText);
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Green");
        await harness.FlushAsync();
    }

    [Fact]
    public async Task ManualReference_LegacyFrameWithoutCaptureEvidenceCannotFillSample()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, "Red"),
            previewSample: 321, connected: true);
        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));
        Assert.False(harness.ViewModel.UseColumnSampleAsManualBlackLevelCommand.CanExecute(null));
        Assert.False(harness.ViewModel.UseColumnSampleAsManualWhiteLevelCommand.CanExecute(null));
        Assert.Equal("14", harness.ViewModel.ManualBlackLevelInput);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
    }

    [Fact]
    public async Task ManualReference_AbsentTargetAndPendingCandidate_BlockCommit()
    {
        var absent = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        Assert.False(absent.ViewModel.ApplyManualReferenceLevelsCommand.CanExecute(null));
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, "Red"));
        var before = harness.Workspace.Snapshot;
        harness.ViewModel.PendingCalibrationResult = PendingCalibrationResult.Create(
            CreateProfile(1000).Parameters, CreateProfile(1001).Parameters,
            new ScanCalibrationMetrics(0, 0, 0, 0), new ScanCalibrationMetrics(0, 0, 0, 0),
            new CalibrationCandidateContext("Red", "workspace", "device"));
        Assert.False(harness.ViewModel.ApplyManualReferenceLevelsCommand.CanExecute(null));
        Assert.Same(before, harness.Workspace.Snapshot);
    }

    [Fact]
    public async Task ManualReference_ExternalUpdatePreservesUnsavedInputAndRejectsStaleApply()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, blackLevel: 100) }, "Red"));
        harness.ViewModel.ManualBlackLevelInput = "321";
        var external = harness.Workspace.Snapshot.CurrentDraft;
        harness.Workspace.SetCurrentDraft(new ScanFilmProfileDraft(
            "external", external.SavedAtUtc, external.ChannelProfiles, external.SelectedCalibrationChannel,
            external.AcquisitionSettings, external.ScanRecipeSettings));
        Assert.Equal("321", harness.ViewModel.ManualBlackLevelInput);
        Assert.False(harness.ViewModel.ApplyManualReferenceLevelsCommand.CanExecute(null));
        harness.ViewModel.RevertManualReferenceLevelsCommand.Execute(null);
        Assert.Equal("100", harness.ViewModel.ManualBlackLevelInput);
        Assert.True(harness.ViewModel.ApplyManualReferenceLevelsCommand.CanExecute(null));
    }

    [Fact]
    public async Task ManualReference_ClearRequiresConfirmationAndRejectsChangedContext()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, blackLevel: 100, whiteLevel: 200) }, "Red"));
        harness.ViewModel.AttachRuntimeBindings();
        ScanFilmProfileDiscardConfirmationRequest? confirmation = null;
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => confirmation = request;
        var clear = harness.ViewModel.ClearManualReferenceLevelsCommand.ExecuteAsync(null);
        Assert.NotNull(confirmation);
        await harness.SelectChannelAsync("Green");
        confirmation!.CompletionSource.TrySetResult(true);
        await clear;
        Assert.Equal((ushort)100, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].BlackLevel);
        await harness.SelectChannelAsync("Red");
        confirmation = null;
        clear = harness.ViewModel.ClearManualReferenceLevelsCommand.ExecuteAsync(null);
        confirmation!.CompletionSource.TrySetResult(true);
        await clear;
        Assert.Null(harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].BlackLevel);
        Assert.Null(harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].WhiteLevel);
    }

    [Fact]
    public async Task CaptureEvidence_WorkflowResultRetainsPassProvenanceAcrossDisplayEditsAndContextChange()
    {
        var captureId = Guid.NewGuid();
        var result = CreateStreamingPreviewFinalResult();
        var pass = result.Passes[0];
        result = result with
        {
            Passes = [pass with
            {
                Provenance = new ScanPassCaptureProvenance(captureId, "Red", 0, 1,
                    CreateProfile(1000).Parameters, 1, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1)
            }],
            CaptureId = captureId
        };
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            previewPresenter: new StatusPreviewPresenter(succeed: true),
            workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)), parameters: parameters);
        harness.ViewModel.IsPreviewEnabled = true;
        var request = CreateStreamingPreviewRequest();
        await InvokeRunWorkflowScanAsync(harness.ViewModel, request);
        var source = harness.ViewModel.ObservationFullSourceText;
        Assert.Contains(captureId.ToString(), source);
        Assert.Contains("Red", source);
        Assert.Contains("1000", source);
        Assert.Contains("ScanDebug_CaptureRawStage".GetLocalized(), source);
        Assert.DoesNotContain("ScanDebug_CaptureAlignedChannelStage".GetLocalized(), source);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        harness.ViewModel.IsGammaCorrectionEnabled = !harness.ViewModel.IsGammaCorrectionEnabled;
        await harness.FlushAsync();
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        harness.ViewModel.IsWhiteLevelPreviewEnabled = !harness.ViewModel.IsWhiteLevelPreviewEnabled;
        await harness.FlushAsync();
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        await harness.SelectChannelAsync("Green");
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.True(harness.ViewModel.HasObservationSample);
        Assert.Empty(harness.ViewModel.ObservationModeText);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptureEvidence_DelayedOldSessionCallbackCannotReplaceCurrentSession(bool reconnect)
    {
        var captureId = Guid.NewGuid();
        var result = CreateStreamingPreviewFinalResult();
        result = result with
        {
            Passes = [result.Passes[0] with
            {
                Provenance = new ScanPassCaptureProvenance(captureId, "Red", 0, 1,
                    CreateProfile(1000).Parameters, 1, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1)
            }],
            CaptureId = captureId
        };
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: coordinator, previewPresenter: new StatusPreviewPresenter(succeed: true),
            workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)));
        harness.ViewModel.IsPreviewEnabled = true;
        var oldSnapshot = new ScannerDeviceSessionSnapshot(ScannerSessionState.Connected, "old-device", null, null,
            ScannerReconnectPromptState.None, DateTimeOffset.UtcNow);
        coordinator.PublishSnapshot(oldSnapshot);
        await harness.FlushAsync();
        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        var source = harness.ViewModel.ObservationFullSourceText;
        Assert.Contains(captureId.ToString(), source);
        Assert.Contains("old-device", source);

        coordinator.PublishSnapshot(ScannerDeviceSessionSnapshot.Disconnected(DateTimeOffset.UtcNow));
        await harness.FlushAsync();
        if (reconnect)
            coordinator.PublishSnapshot(new ScannerDeviceSessionSnapshot(ScannerSessionState.Connected, "new-device", null, null,
                ScannerReconnectPromptState.None, DateTimeOffset.UtcNow));

        var currentSnapshot = coordinator.Snapshot;
        Assert.NotSame(oldSnapshot, currentSnapshot);
        typeof(ScanDebugViewModel).GetMethod("OnSessionCoordinatorSnapshotChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, [coordinator, oldSnapshot]);
        await harness.FlushAsync();

        Assert.Same(currentSnapshot, coordinator.Snapshot);
        Assert.Equal(reconnect, harness.ViewModel.IsConnected);
        Assert.Equal(reconnect ? "new-device" : null, coordinator.Snapshot.DeviceId);
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.Equal("ScanDebug_ObservationHistorical".GetLocalized(), harness.ViewModel.ObservationModeText);
    }

    [Fact]
    public async Task CaptureEvidence_MultipleWorkflowRolesReportCompositeDisplayStage()
    {
        var firstPass = CreateStreamingPreviewFinalResult().Passes[0];
        var result = CreateStreamingPreviewFinalResult() with
        {
            Passes = [firstPass, firstPass with { PassIndex = 2, LedChannelIndex = 1 }]
        };
        var request = CreateStreamingPreviewRequest() with
        {
            LedLevels = [0, 0],
            PassChannelRoles = ["Red", "Green"],
            PassParameterProfiles = [CreateProfile(1000).Parameters, CreateProfile(2000).Parameters]
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)));

        await InvokeRunWorkflowScanAsync(harness.ViewModel, request);

        Assert.Contains("Scan_Runtime_PreviewModeRgbComposite".GetLocalized(), harness.ViewModel.ObservationFullSourceText);
        Assert.DoesNotContain("ScanDebug_CaptureAlignedChannelStage".GetLocalized(), harness.ViewModel.ObservationFullSourceText);
    }

    [Fact]
    public async Task CaptureEvidence_DraftOnlyReferenceEditDoesNotMakeCaptureHistorical()
    {
        var session = new StatusSession(isConnected: true,
            startScan: (rows, _, _) => Task.FromResult(new ScanStartResult(true, "sampled", new byte[rows * ScanDebugConstants.BytesPerLine])));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, "Red"),
            connected: true, scanSession: session);
        harness.ViewModel.AttachRuntimeBindings();
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.IsPreviewEnabled = true;
        await InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        var source = harness.ViewModel.ObservationFullSourceText;
        var comparison = harness.ViewModel.ObservationModeText;
        Assert.Contains("Red", source);
        Assert.Contains("ScanDebug_CaptureRawStage".GetLocalized(), source);
        Assert.NotEqual("ScanDebug_ObservationHistorical".GetLocalized(), comparison);

        harness.ViewModel.ManualBlackLevelInput = "25";
        harness.ViewModel.ApplyManualReferenceLevelsCommand.Execute(null);

        Assert.Equal((ushort)25, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].BlackLevel);
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.Equal(comparison, harness.ViewModel.ObservationModeText);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
    }

    [Fact]
    public async Task CaptureEvidence_SuccessfulChannelApplyMakesEarlierCaptureHistoricalWithoutChangingItsSource()
    {
        var captureId = Guid.NewGuid();
        var result = CreateStreamingPreviewFinalResult() with { CaptureId = captureId };
        var request = CreateStreamingPreviewRequest();
        var applyEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parameters = new StatusParameters(applyEntered, releaseApply);
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            workflow: new StatusWorkflow((_, _, _) => Task.FromResult(result)),
            previewPresenter: new StatusPreviewPresenter(succeed: true),
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await harness.SelectChannelAsync("Blue");
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, request);
        var source = harness.ViewModel.ObservationFullSourceText;
        Assert.Contains(captureId.ToString(), source);
        Assert.Contains(request.PassParameterProfiles[0].ToString(), source);
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        var workspaceBeforeApply = harness.Workspace.Snapshot;
        var comparisonBeforeApply = harness.ViewModel.ObservationModeText;
        var loadCountBeforeApply = parameters.LoadCount;
        Assert.Empty(comparisonBeforeApply);
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.True(harness.ViewModel.ApplyParametersCommand.CanExecute(null));

        var applyTask = harness.ViewModel.ApplyParametersCommand.ExecuteAsync(null);
        await applyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(comparisonBeforeApply, harness.ViewModel.ObservationModeText);
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.NotEqual("ScanDebug_Runtime_StatusParametersUpdated".GetLocalized(), harness.ViewModel.StatusText);
        releaseApply.TrySetResult(null);
        await applyTask;
        await harness.FlushAsync();

        Assert.Equal(1, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.NotEqual(request.PassParameterProfiles[0], Assert.Single(parameters.AppliedSnapshots));
        Assert.Equal(loadCountBeforeApply, parameters.LoadCount);
        Assert.Same(workspaceBeforeApply, harness.Workspace.Snapshot);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.Equal(source, harness.ViewModel.ObservationFullSourceText);
        Assert.Equal("ScanDebug_ObservationHistorical".GetLocalized(), harness.ViewModel.ObservationModeText);
        Assert.Equal("ScanDebug_Runtime_StatusParametersUpdated".GetLocalized(), harness.ViewModel.StatusText);
    }

    [Fact]
    public async Task ManualReference_SampleFillUsesRawMeanWithoutSavingAndRejectsStaleOwner()
    {
        const ushort rawSample = 321;
        var session = new StatusSession(isConnected: true,
            startScan: (rows, _, _) => Task.FromResult(new ScanStartResult(true, "sampled", new byte[rows * ScanDebugConstants.BytesPerLine])));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, "Red"),
            connected: true, previewSample: rawSample, scanSession: session);
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = string.Equals(channel.Role, "Red", StringComparison.OrdinalIgnoreCase);
        harness.ViewModel.IsPreviewEnabled = true;
        var before = harness.Workspace.Snapshot;
        await InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        var width = ScanDebugConstants.DecodedPixelsPerLine;
        harness.ViewModel.PreviewFrame = new ScanPreviewFrame(new byte[width * 4], width, 1,
            width * 4, ScanPreviewPixelFormat.Bgra8, 1);
        typeof(ScanDebugViewModel).GetMethod("RefreshColumnSampleStatus", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, null);
        Assert.True(harness.ViewModel.UseColumnSampleAsManualBlackLevelCommand.CanExecute(null));
        harness.ViewModel.UseColumnSampleAsManualBlackLevelCommand.Execute(null);
        Assert.Equal(rawSample.ToString(CultureInfo.InvariantCulture), harness.ViewModel.ManualBlackLevelInput);
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Empty(harness.Repository.Snapshot.Profiles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualReferenceSampleSourceVisibility);
        Assert.Contains("Red", harness.ViewModel.ManualReferenceSourceText);
        var captureId = Regex.Match(harness.ViewModel.ObservationFullSourceText,
            @"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}").Value;
        Assert.True(Guid.TryParse(captureId, out _));
        Assert.Contains(captureId, harness.ViewModel.ManualReferenceSourceText);

        await harness.SelectChannelAsync("Green");
        Assert.False(harness.ViewModel.UseColumnSampleAsManualBlackLevelCommand.CanExecute(null));
    }

    [Fact]
    public async Task StopScanDisabledReason_TracksActualCommandAvailabilityWithoutInvokingHardware()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true);
        var viewModel = harness.ViewModel;
        var changes = new List<string?>();
        viewModel.PropertyChanged += (_, eventArgs) => changes.Add(eventArgs.PropertyName);

        Assert.False(viewModel.StopScanCommand.CanExecute(null));
        Assert.Equal("ScanDebug_DisabledReasonNoActiveScan".GetLocalized(), viewModel.StopDisabledReasonText);

        viewModel.IsRunning = true;
        Assert.True(viewModel.StopScanCommand.CanExecute(null));
        Assert.Equal(string.Empty, viewModel.StopDisabledReasonText);
        Assert.Contains(nameof(viewModel.StopDisabledReasonText), changes);

        changes.Clear();
        viewModel.IsRunning = false;
        Assert.False(viewModel.StopScanCommand.CanExecute(null));
        Assert.Equal("ScanDebug_DisabledReasonNoActiveScan".GetLocalized(), viewModel.StopDisabledReasonText);
        Assert.Contains(nameof(viewModel.StopDisabledReasonText), changes);
    }

    [Fact]
    public async Task StatusOwnership_PersistedRedDraftDiffersThenSelectGreen_ReportsRedModified()
    {
        var persistedRed = CreateProfile(1000);
        var draftRed = CreateProfile(1001);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = persistedRed
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Green"));

        await harness.SelectChannelAsync("Green");

        Assert.Equal(persistedRed, harness.Repository.Snapshot.Profiles["Red"]);
        Assert.Equal(draftRed, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.Modified);
    }

    [Fact]
    public async Task StatusOwnership_ValidDraftBlueWithoutRepositoryProfile_ReportsModified()
    {
        var draftBlue = CreateProfile(1002);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Blue"] = draftBlue
            }, "Blue"));

        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Blue"));
        Assert.Equal(draftBlue, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Blue"]);
        AssertStatus(harness.ViewModel, "Blue", CalibrationChannelStatusKind.Modified);
    }

    [Fact]
    public async Task StatusOwnership_SelectedAbsentBlueWithoutRepositoryDraftOrLiveCandidate_ReportsMissing()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        await harness.SelectChannelAsync("Blue");

        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Blue"));
        Assert.False(harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey("Blue"));
        AssertStatus(harness.ViewModel, "Blue", CalibrationChannelStatusKind.Missing);
    }

    [Fact]
    public async Task StatusOwnership_SelectedPersistedOrDraftWithClearedEditors_ReportsInvalid()
    {
        var persistedRed = CreateProfile(1000);
        var persistedHarness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = persistedRed
            },
            null);
        await ClearCurrentEditorAsync(persistedHarness);

        Assert.Equal(persistedRed, persistedHarness.Repository.Snapshot.Profiles["Red"]);
        AssertStatus(persistedHarness.ViewModel, "Red", CalibrationChannelStatusKind.Invalid);

        var draftRed = CreateProfile(1001);
        var draftHarness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Red"));
        await ClearCurrentEditorAsync(draftHarness);

        Assert.False(draftHarness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        Assert.Equal(draftRed, draftHarness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        AssertStatus(draftHarness.ViewModel, "Red", CalibrationChannelStatusKind.Invalid);
    }

    [Fact]
    public async Task StatusOwnership_InitialBlankAbsentSelectedChannel_ReportsMissing()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        await ClearCurrentEditorAsync(harness);

        var selectedRole = harness.ViewModel.SelectedCalibrationChannel;
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey(selectedRole));
        Assert.False(harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey(selectedRole));
        AssertStatus(harness.ViewModel, selectedRole, CalibrationChannelStatusKind.Missing);
    }

    [Fact]
    public async Task StatusOwnership_NormalizedEqualPersistedAndDraftRoi_ReportsSaved()
    {
        var normalizedRoi = ScanCalibrationRoiSettings.CreateDefault().Normalize();
        var unnormalizedRoi = new ScanCalibrationRoiSettings(
            new ScanColumnRange(normalizedRoi.EffectiveRange.EndInclusive, normalizedRoi.EffectiveRange.Start),
            normalizedRoi.ShieldRange,
            normalizedRoi.FocusLeftRange,
            normalizedRoi.FocusRightRange,
            normalizedRoi.FocusOverallRange);
        var persistedRed = CreateProfile(1000, normalizedRoi);
        var draftRed = CreateProfile(1000, unnormalizedRoi);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = persistedRed
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Green"));

        await harness.SelectChannelAsync("Green");

        Assert.Equal(persistedRed, harness.Repository.Snapshot.Profiles["Red"]);
        Assert.Equal(draftRed, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.Saved);
    }

    [Fact]
    public async Task CopiedCalibration_NewProfileReplacement_ClearsCopiedTargetAndRestoresRepositoryProjection()
    {
        var persistedRed = CreateProfile(1000);
        var persistedGreen = CreateProfile(2000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = persistedRed,
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);
        AssertCurrentParameters(harness.ViewModel, persistedGreen.Parameters);

        var draftBeforeReset = harness.Workspace.Snapshot.CurrentDraft;
        Assert.Empty(draftBeforeReset.ChannelProfiles);
        Assert.True(harness.ViewModel.NewFilmProfileCommand.CanExecute(null));
        await harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.NotSame(draftBeforeReset, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Empty(harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles);
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        await harness.FlushAsync();

        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.Saved);
        AssertCurrentParameters(harness.ViewModel, persistedRed.Parameters);
    }

    [Fact]
    public async Task DraftOnlyRed_SwitchingViaGreen_RestoresDraftCalibrationWithoutRepositoryFallback()
    {
        var draftRed = CreateProfile(
            1001,
            CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400),
            blackLevel: 123,
            whiteLevel: 60_000);
        var persistedGreen = CreateProfile(
            2000,
            CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020),
            blackLevel: 456,
            whiteLevel: 61_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Red"));

        await harness.SelectChannelAsync("Green");
        AssertCurrentParameters(harness.ViewModel, persistedGreen.Parameters);
        await harness.SelectChannelAsync("Red");

        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        AssertCurrentParameters(harness.ViewModel, draftRed.Parameters);
        Assert.Equal(draftRed.RoiSettings.EffectiveRange.Start.ToString(CultureInfo.InvariantCulture), harness.ViewModel.RoiStartInput);
        Assert.Equal(draftRed.RoiSettings.EffectiveRange.EndInclusive.ToString(CultureInfo.InvariantCulture), harness.ViewModel.RoiEndInput);
        var exported = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document);
        Assert.Equal(draftRed, exported.ChannelProfiles["Red"]);
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.Modified);
    }

    [Fact]
    public async Task SliceF_RepositoryAndDraftRedDiffer_SelectAwayAndBackPreservesDraftEditorExportAndDraft()
    {
        var repositoryRed = CreateProfile(
            1000,
            CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400),
            blackLevel: 111,
            whiteLevel: 60_000);
        var draftRed = CreateProfile(
            2000,
            CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020),
            blackLevel: 222,
            whiteLevel: 61_000);
        var persistedGreen = CreateProfile(3000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = repositoryRed,
                ["Green"] = persistedGreen
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Red"));

        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");

        AssertCurrentParameters(harness.ViewModel, draftRed.Parameters);
        Assert.Equal(draftRed.RoiSettings.EffectiveRange.Start.ToString(CultureInfo.InvariantCulture), harness.ViewModel.RoiStartInput);
        Assert.Equal(draftRed.RoiSettings.EffectiveRange.EndInclusive.ToString(CultureInfo.InvariantCulture), harness.ViewModel.RoiEndInput);
        Assert.Equal(draftRed, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        var exported = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document);
        Assert.Equal(draftRed, exported.ChannelProfiles["Red"]);
        Assert.Equal(repositoryRed, harness.Repository.Snapshot.Profiles["Red"]);
    }

    [Fact]
    public async Task SliceF_SelectedDraftDifferingOnlyInReferenceLevelsReportsModified()
    {
        var repositoryRed = CreateProfile(1000, blackLevel: 111, whiteLevel: 60_000);
        var draftRed = CreateProfile(1000, blackLevel: 222, whiteLevel: 61_000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = repositoryRed
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Red"));

        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");

        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.Modified);
    }

    [Fact]
    public async Task SliceF_CopiedRedWinsOverDraftAndRepositoryWhenSelected()
    {
        var repositoryRed = CreateProfile(1000, blackLevel: 111, whiteLevel: 60_000);
        var draftRed = CreateProfile(2000, blackLevel: 222, whiteLevel: 61_000);
        var copiedGreen = CreateProfile(3000, blackLevel: 333, whiteLevel: 62_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = repositoryRed,
                ["Green"] = copiedGreen
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Red"));

        await CopyCalibrationAsync(harness, "Green", "Red");
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");

        AssertCurrentParameters(harness.ViewModel, copiedGreen.Parameters);
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);
        Assert.Equal(copiedGreen, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.Equal(repositoryRed, harness.Repository.Snapshot.Profiles["Red"]);
    }

    [Fact]
    public async Task SliceF_SaveBlackLevelUsesDraftWhiteLevelAndWritesOnlySelectedRole()
    {
        const ushort sample = 321;
        var repositoryRed = CreateProfile(1000, blackLevel: 111, whiteLevel: 1_000);
        var draftRed = CreateProfile(2000, blackLevel: 222, whiteLevel: 60_000);
        var persistedGreen = CreateProfile(3000, blackLevel: 333, whiteLevel: 61_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = repositoryRed,
                ["Green"] = persistedGreen
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Red"),
            autoCalibration: new StatusAutoCalibration(draftRed.Parameters, captureFrame: true),
            previewSample: sample,
            connected: true);

        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        InvokeApplyScanFrame(harness.ViewModel);
        await harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var savedRed = harness.Repository.Snapshot.Profiles["Red"];
        Assert.Equal(sample, savedRed.BlackLevel);
        Assert.Equal(draftRed.WhiteLevel, savedRed.WhiteLevel);
        Assert.Equal(draftRed.Parameters, savedRed.Parameters);
        Assert.All(harness.Repository.SavedProfileRoles, role => Assert.Equal("Red", role));
        Assert.Equal(persistedGreen, harness.Repository.Snapshot.Profiles["Green"]);
    }

    [Fact]
    public async Task SliceF_SaveSelectedProfileUsesDraftReferenceLevelsAndWritesOnlySelectedRole()
    {
        var repositoryRed = CreateProfile(1000, blackLevel: 111, whiteLevel: 1_000);
        var draftRed = CreateProfile(2000, blackLevel: 222, whiteLevel: 60_000);
        var persistedGreen = CreateProfile(3000, blackLevel: 333, whiteLevel: 61_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = repositoryRed,
                ["Green"] = persistedGreen
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = draftRed
            }, "Red"));

        await harness.ViewModel.SaveChannelProfileCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var savedRed = harness.Repository.Snapshot.Profiles["Red"];
        Assert.Equal(draftRed, savedRed);
        Assert.Equal(new[] { "Red" }, harness.Repository.SavedProfileRoles);
        Assert.Equal(persistedGreen, harness.Repository.Snapshot.Profiles["Green"]);
    }

    [Fact]
    public async Task CopiedCalibration_ExternalCurrentDraftReplacement_ClearsCopiedTargetAndAppliesDraftValues()
    {
        var persistedGreen = CreateProfile(2000);
        var loadedRed = CreateProfile(3000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);

        harness.Workspace.SetCurrentDraft(CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = loadedRed
            },
            "Red"));
        await harness.FlushAsync();

        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
        AssertCurrentParameters(harness.ViewModel, loadedRed.Parameters);
    }

    [Fact]
    public async Task CopiedCalibration_StagedImportApply_ClearsCopiedTargetAndAppliesImportedValues()
    {
        var persistedGreen = CreateProfile(2000);
        var importedRed = CreateProfile(4000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);

        var staged = harness.Workspace.StageImport(new ScanFilmParameterProfileSet(
            ScanFilmProfileDocumentService.CurrentSchemaVersionValue,
            "Imported profile",
            DateTimeOffset.UnixEpoch,
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = importedRed
            },
            "Red",
            ScanFilmAcquisitionSettings.CreateDefault(),
            null));
        Assert.True(staged.Staged);

        await harness.ViewModel.ApplyStagedFilmProfileImportCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
        Assert.Equal(importedRed, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        AssertCurrentParameters(harness.ViewModel, importedRed.Parameters);
    }

    [Fact]
    public async Task CopiedCalibration_OrdinaryEdit_RetainsCopiedTarget()
    {
        var persistedGreen = CreateProfile(2000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        harness.ViewModel.ExposureTicks = "2001";
        await harness.FlushAsync();

        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);
        Assert.Equal("2001", harness.ViewModel.ExposureTicks);
    }

    [Fact]
    public async Task CopiedCalibration_ChannelSwitchRoundTrip_RetainsCopiedTarget()
    {
        var persistedGreen = CreateProfile(2000);
        var persistedBlue = CreateProfile(3000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen,
                ["Blue"] = persistedBlue
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        await harness.SelectChannelAsync("Blue");
        await harness.SelectChannelAsync("Red");

        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);
        AssertCurrentParameters(harness.ViewModel, persistedGreen.Parameters);
    }

    [Fact]
    public async Task CopiedCalibration_SuccessfulJsonExport_RetainsMarkerCopiedValuesAndRepositoryIsolation()
    {
        var persistedGreen = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        harness.FilmProfileFiles.ExportSucceeds = true;
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var exported = Assert.IsType<ScanFilmParameterProfileSet>(harness.FilmProfileFiles.ExportedProfile);
        Assert.Equal(exported.SavedAtUtc, harness.Workspace.Snapshot.CurrentDraft.SavedAtUtc);
        Assert.Equal(persistedGreen, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.Equal(persistedGreen, exported.ChannelProfiles["Red"]);
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);
    }

    [Fact]
    public async Task CopiedCalibration_ExportThenChannelRoundTrip_RetainsCopiedValues()
    {
        var persistedGreen = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        harness.FilmProfileFiles.ExportSucceeds = true;
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");

        AssertCurrentParameters(harness.ViewModel, persistedGreen.Parameters);
        Assert.Equal(persistedGreen, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);
    }

    [Fact]
    public async Task Todo8_ConstructorLeavesEditableProfileNameEmptyAndShowsPresentationFallback()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        Assert.Equal(string.Empty, harness.ViewModel.FilmProfileName);
        Assert.Equal(string.Empty, harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        Assert.Equal("ScanDebug_Runtime_FilmProfileUntitled".GetLocalized(), harness.ViewModel.CurrentProfileNameText);
    }

    [Fact]
    public async Task FileNameChangesNotifyDisplay_LegacyMetadataDoesNotOverrideIt()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var changed = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => changed.Add(eventArgs.PropertyName);
        harness.ViewModel.FilmProfileFileName = "5207.json";
        harness.ViewModel.FilmProfileName = "Unrelated legacy name";
        await harness.FlushAsync();
        Assert.Equal("5207.json", harness.ViewModel.CurrentProfileNameText);
        harness.ViewModel.FilmProfileFileName = null;
        await harness.FlushAsync();
        Assert.Equal("ScanDebug_Runtime_FilmProfileUntitled".GetLocalized(), harness.ViewModel.CurrentProfileNameText);
        Assert.True(changed.Count(name => name == nameof(ScanDebugViewModel.CurrentProfileNameText)) >= 2);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("zh-CN")]
    public async Task Todo8_NewAndExportKeepEmptyProfileNameDataWhileFallbackStaysPresentationOnly(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            ResourceExtensions.ResetResourceLoader();

            var draft = new ScanFilmProfileDraft(
                string.Empty,
                DateTimeOffset.UnixEpoch,
                new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Red"] = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000)
                },
                "Red",
                ScanFilmAcquisitionSettings.CreateDefault(),
                null);
            var harness = await CreateAttachedHarnessAsync(EmptyProfiles, draft);
            harness.FilmProfileFiles.ExportSucceeds = true;

            Assert.Equal(string.Empty, harness.ViewModel.FilmProfileName);
            Assert.Equal(string.Empty, harness.Workspace.Snapshot.CurrentDraft.ProfileName);
            Assert.Equal("ScanDebug_Runtime_FilmProfileUntitled".GetLocalized(), harness.ViewModel.CurrentProfileNameText);
            Assert.DoesNotContain(harness.ViewModel.CurrentFilmProfileValidationIssues, issue =>
                issue.Code == ScanFilmProfileValidationCode.InvalidProfileName
                && issue.FieldPath == "profileName");
            Assert.True(harness.ViewModel.SaveFilmProfileJsonCommand.CanExecute(null));

            await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
            await harness.FlushAsync();

            var exported = Assert.IsType<ScanFilmParameterProfileSet>(harness.FilmProfileFiles.ExportedProfile);
            Assert.Equal("film_profile", exported.ProfileName);
            Assert.Equal("film_profile.json", harness.ViewModel.CurrentProfileNameText);
            Assert.Equal("film_profile", harness.Workspace.Snapshot.CurrentDraft.ProfileName);
            Assert.DoesNotContain("Untitled Film Profile", exported.ProfileName, StringComparison.Ordinal);
            Assert.DoesNotContain("未命名胶片配置", exported.ProfileName, StringComparison.Ordinal);

            await harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
            await harness.FlushAsync();

            Assert.Equal(string.Empty, harness.ViewModel.FilmProfileName);
            Assert.Equal(string.Empty, harness.Workspace.Snapshot.CurrentDraft.ProfileName);
            Assert.Equal("ScanDebug_Runtime_FilmProfileUntitled".GetLocalized(), harness.ViewModel.CurrentProfileNameText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
            ResourceExtensions.ResetResourceLoader();
        }
    }

    [Fact]
    public async Task CopiedCalibration_MetadataOnlyExternalSnapshot_RetainsCopiedMarkerAndValues()
    {
        var persistedGreen = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        harness.ViewModel.FilmProfileName = "Copied draft";
        await harness.FlushAsync();
        var currentDraft = harness.Workspace.Snapshot.CurrentDraft;
        harness.Workspace.SetCurrentDraft(new ScanFilmProfileDraft(
            "Renamed copied draft",
            currentDraft.SavedAtUtc.AddMinutes(1),
            currentDraft.ChannelProfiles,
            currentDraft.SelectedCalibrationChannel,
            currentDraft.AcquisitionSettings,
            currentDraft.ScanRecipeSettings));
        await harness.FlushAsync();

        Assert.Equal("Renamed copied draft", harness.ViewModel.FilmProfileName);
        AssertCurrentParameters(harness.ViewModel, persistedGreen.Parameters);
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        AssertStatus(harness.ViewModel, "Red", CalibrationChannelStatusKind.CopiedUnverified);
    }

    [Fact]
    public async Task CopiedCalibration_OpenThenApply_ClearsMarkerAndAppliesReplacement()
    {
        var persistedGreen = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var importedRed = CreateProfile(4000, blackLevel: 234, whiteLevel: 59_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        harness.ViewModel.FilmProfileName = "Copied draft";
        await harness.FlushAsync();
        harness.FilmProfileFiles.ImportedProfile = new ScanFilmParameterProfileSet(
            ScanFilmProfileDocumentService.CurrentSchemaVersionValue,
            "Opened profile",
            DateTimeOffset.UnixEpoch.AddDays(1),
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = importedRed
            },
            "Red",
            ScanFilmAcquisitionSettings.CreateDefault(),
            null);

        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
        await harness.ViewModel.ApplyStagedFilmProfileImportCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(importedRed, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        AssertCurrentParameters(harness.ViewModel, importedRed.Parameters);
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
    }

    [Fact]
    public async Task CopiedCalibration_StagedApplySameChannelData_ClearsMarkerAtAuthoritativeApply()
    {
        var persistedGreen = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        harness.ViewModel.FilmProfileName = "Copied draft";
        await harness.FlushAsync();
        var copiedDraft = harness.Workspace.Snapshot.CurrentDraft;
        var staged = harness.Workspace.StageImport(new ScanFilmParameterProfileSet(
            ScanFilmProfileDocumentService.CurrentSchemaVersionValue,
            "Replacement with same calibration data",
            copiedDraft.SavedAtUtc.AddMinutes(1),
            copiedDraft.ChannelProfiles.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            copiedDraft.SelectedCalibrationChannel,
            copiedDraft.AcquisitionSettings,
            copiedDraft.ScanRecipeSettings));
        Assert.True(staged.Staged);

        await harness.ViewModel.ApplyStagedFilmProfileImportCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(persistedGreen, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        AssertCurrentParameters(harness.ViewModel, persistedGreen.Parameters);
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
    }

    [Fact]
    public async Task CopiedCalibration_SuccessfulSave_RemovesOnlySavedTargetAndPreservesCopiedLevels()
    {
        var persistedGreen = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        await CopyCalibrationAsync(harness, "Green", "Blue");
        await harness.SelectChannelAsync("Red");

        await harness.ViewModel.SaveChannelProfileCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var savedRed = harness.Repository.Snapshot.Profiles["Red"];
        Assert.Equal(persistedGreen.Parameters, savedRed.Parameters);
        Assert.Equal(persistedGreen.BlackLevel, savedRed.BlackLevel);
        Assert.Equal(persistedGreen.WhiteLevel, savedRed.WhiteLevel);
        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
        AssertStatus(harness.ViewModel, "Blue", CalibrationChannelStatusKind.CopiedUnverified);
    }

    [Fact]
    public async Task CopiedCalibration_SuccessfulClear_RemovesOnlyClearedTargetAndPreservesSiblingCopy()
    {
        var persistedGreen = CreateProfile(2000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = persistedGreen
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        await CopyCalibrationAsync(harness, "Green", "Blue");
        await harness.SelectChannelAsync("Red");

        await harness.ViewModel.ClearChannelProfileCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
        AssertStatus(harness.ViewModel, "Blue", CalibrationChannelStatusKind.CopiedUnverified);
    }

    [Fact]
    public async Task SelectionPersistence_InitialRedThenRapidGreenBlue_WritesBlueLastAndKeepsBlueProjection()
    {
        var red = CreateProfile(1000);
        var green = CreateProfile(2000);
        var blue = CreateProfile(3000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green,
                ["Blue"] = blue
            },
            null);
        harness.Repository.BlockSelectedChannelWrite("Green");
        harness.Repository.BlockSelectedChannelWrite("Blue");
        var blueProjection = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(ScanDebugViewModel.ExposureTicks)
                && harness.ViewModel.ExposureTicks == blue.Parameters.ExposureTicks.ToString(CultureInfo.InvariantCulture))
            {
                blueProjection.TrySetResult(null);
            }
        };

        Assert.Equal("Red", harness.ViewModel.SelectedCalibrationChannel);
        harness.ViewModel.SelectedCalibrationChannel = "Green";
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        harness.ViewModel.SelectedCalibrationChannel = "Blue";

        harness.Repository.ReleaseSelectedChannelWrite("Blue");
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Green");
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Blue");
        await blueProjection.Task;
        await harness.FlushAsync();

        Assert.Equal("Blue", harness.Repository.Snapshot.SelectedChannel);
        Assert.Equal("Blue", harness.ViewModel.SelectedCalibrationChannel);
        AssertCurrentParameters(harness.ViewModel, blue.Parameters);
        var selectedWrites = harness.Repository.SelectedChannelWriteRoles;
        var blueWriteIndex = selectedWrites.ToList().IndexOf("Blue");
        Assert.True(blueWriteIndex >= 0);
        Assert.DoesNotContain(selectedWrites.Skip(blueWriteIndex + 1), role => string.Equals(role, "Green", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DelayedSave_CapturesRedAndLeavesCurrentGreenStatusAndSiblingCopyUntouched()
    {
        var red = CreateProfile(1000);
        var green = CreateProfile(2000, CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020), blackLevel: 123, whiteLevel: 60_000);
        var blue = CreateProfile(3000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green,
                ["Blue"] = blue
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        await CopyCalibrationAsync(harness, "Green", "Blue");
        await harness.SelectChannelAsync("Red");
        harness.Repository.BlockProfileSave("Red");

        var saveTask = harness.ViewModel.SaveChannelProfileCommand.ExecuteAsync(null);
        await harness.Repository.WaitForProfileSaveAsync("Red").WaitAsync(TimeSpan.FromSeconds(5));
        await harness.SelectChannelAsync("Green");
        harness.ViewModel.StatusText = "green-current-status";
        harness.ViewModel.CalibrationChannelStatusText = "green-current-calibration-status";

        harness.Repository.ReleaseProfileSave("Red");
        await saveTask;
        await harness.FlushAsync();

        Assert.Equal(new[] { "Red" }, harness.Repository.SavedProfileRoles);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
        Assert.Equal(blue, harness.Repository.Snapshot.Profiles["Blue"]);
        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
        AssertStatus(harness.ViewModel, "Blue", CalibrationChannelStatusKind.CopiedUnverified);
        Assert.Equal("green-current-status", harness.ViewModel.StatusText);
        Assert.Equal("green-current-calibration-status", harness.ViewModel.CalibrationChannelStatusText);
        Assert.Equal("760", harness.ViewModel.FocusRoiStartInput);
        Assert.Equal("1020", harness.ViewModel.FocusRoiEndInput);
        Assert.Equal("700", harness.ViewModel.AdcRoiStartInput);
        Assert.Equal("1100", harness.ViewModel.AdcRoiEndInput);
        Assert.True(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.True(harness.ViewModel.ApplyAdcRoiInputsCommand.CanExecute(null));
    }

    [Fact]
    public async Task DelayedClear_CapturesRedBeforeConfirmationAndCleansOnlyRedMarker()
    {
        var red = CreateProfile(1000);
        var green = CreateProfile(2000);
        var blue = CreateProfile(3000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green,
                ["Blue"] = blue
            },
            null);

        await CopyCalibrationAsync(harness, "Green", "Red");
        await CopyCalibrationAsync(harness, "Green", "Blue");
        await harness.SelectChannelAsync("Red");
        var promptEntered = new TaskCompletionSource<ScanCalibrationPromptRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.CalibrationPromptRequested += (_, request) => promptEntered.TrySetResult(request);

        var clearTask = harness.ViewModel.ClearChannelProfileCommand.ExecuteAsync(null);
        var prompt = await promptEntered.Task;
        await harness.SelectChannelAsync("Green");
        harness.ViewModel.StatusText = "green-current-status";
        harness.ViewModel.CalibrationChannelStatusText = "green-current-calibration-status";
        prompt.CompletionSource.TrySetResult(true);

        await clearTask;
        await harness.FlushAsync();

        Assert.Equal(new[] { "Red" }, harness.Repository.ClearedProfileRoles);
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
        Assert.NotEqual(CalibrationChannelStatusKind.CopiedUnverified, GetStatus(harness.ViewModel, "Red"));
        AssertStatus(harness.ViewModel, "Blue", CalibrationChannelStatusKind.CopiedUnverified);
        Assert.Equal("green-current-status", harness.ViewModel.StatusText);
        Assert.Equal("green-current-calibration-status", harness.ViewModel.CalibrationChannelStatusText);
    }

    [Fact]
    public async Task DelayedLevelSave_CapturesRedAndPreservesGreenLevels()
    {
        const ushort sample = 321;
        var red = CreateProfile(1000, blackLevel: 12, whiteLevel: 1000);
        var green = CreateProfile(2000, CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020), blackLevel: 34, whiteLevel: 2000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            },
            null,
            autoCalibration: new StatusAutoCalibration(red.Parameters, captureFrame: true),
            previewSample: sample,
            connected: true);

        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));
        harness.Repository.BlockProfileSave("Red");

        var saveTask = harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        await harness.Repository.WaitForProfileSaveAsync("Red");
        await harness.SelectChannelAsync("Green");
        harness.ViewModel.StatusText = "green-current-status";
        harness.ViewModel.CalibrationChannelStatusText = "green-current-calibration-status";

        harness.Repository.ReleaseProfileSave("Red");
        await saveTask;
        await harness.FlushAsync();

        var savedRed = harness.Repository.Snapshot.Profiles["Red"];
        Assert.Equal(new[] { "Red" }, harness.Repository.SavedProfileRoles);
        Assert.Equal(sample, savedRed.BlackLevel);
        Assert.Equal(red.WhiteLevel, savedRed.WhiteLevel);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
        Assert.Equal("green-current-status", harness.ViewModel.StatusText);
        Assert.Equal("green-current-calibration-status", harness.ViewModel.CalibrationChannelStatusText);
        Assert.Equal("760", harness.ViewModel.FocusRoiStartInput);
        Assert.Equal("1020", harness.ViewModel.FocusRoiEndInput);
        Assert.Equal("700", harness.ViewModel.AdcRoiStartInput);
        Assert.Equal("1100", harness.ViewModel.AdcRoiEndInput);
        Assert.True(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.True(harness.ViewModel.ApplyAdcRoiInputsCommand.CanExecute(null));
    }

    [Fact]
    public async Task DelayedAutoCalibration_CapturesRedBeforeSwitchingToGreenWithoutSaving()
    {
        var red = CreateProfile(1000);
        var green = CreateProfile(2000);
        var calibratedRed = CreateProfile(1100);
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            },
            null,
            autoCalibration: new StatusAutoCalibration(calibratedRed.Parameters, autoBlackEntered: entered, autoBlackRelease: release),
            connected: true);

        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        var calibrationTask = harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await entered.Task;
        await harness.SelectChannelAsync("Green");
        release.TrySetResult(null);

        await calibrationTask;
        await harness.FlushAsync();

        Assert.Equal(red.Parameters, harness.Repository.Snapshot.Profiles["Red"].Parameters);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Fact]
    public async Task AutoCalibration_ChannelSwitch_DropsRedProgressAndFinalProjectionWithoutSaving()
    {
        var redRoi = CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400);
        var greenRoi = CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020);
        var red = CreateProfile(1000, redRoi);
        var green = CreateProfile(2000, greenRoi);
        var progressRed = CreateProfile(1100, redRoi);
        var calibratedRed = CreateProfile(1200, redRoi);
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressPublished = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completionRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var autoCalibration = new StatusAutoCalibration(
            autoBlackResult: calibratedRed.Parameters,
            autoBlackProgressSnapshot: progressRed.Parameters,
            autoBlackProgressStatus: "red-progress-status",
            autoBlackEntered: entered,
            autoBlackProgressRelease: progressRelease,
            autoBlackProgressPublished: progressPublished,
            autoBlackCompletionRelease: completionRelease);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            },
            null,
            autoCalibration: autoCalibration,
            connected: true);

        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        var calibrationTask = harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        try
        {
            await entered.Task;
            await harness.SelectChannelAsync("Green");
            harness.ViewModel.StatusText = "green-current-status";
            harness.ViewModel.CalibrationChannelStatusText = "green-current-calibration-status";

            progressRelease.TrySetResult(null);
            await progressPublished.Task;
            await harness.FlushAsync();

            AssertCurrentParameters(harness.ViewModel, green.Parameters);
            Assert.Equal("green-current-status", harness.ViewModel.StatusText);
            Assert.Equal("green-current-calibration-status", harness.ViewModel.CalibrationChannelStatusText);

            completionRelease.TrySetResult(null);
            await calibrationTask;
            await harness.FlushAsync();

            Assert.Equal(redRoi, autoCalibration.LastAutoBlackRoiSettings);
            Assert.Empty(harness.Repository.SavedProfileRoles);
            Assert.Equal(red.Parameters, harness.Repository.Snapshot.Profiles["Red"].Parameters);
            Assert.Equal(redRoi, harness.Repository.Snapshot.Profiles["Red"].RoiSettings);
            Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
            AssertCurrentParameters(harness.ViewModel, green.Parameters);
            Assert.Equal("green-current-status", harness.ViewModel.StatusText);
            Assert.Equal("green-current-calibration-status", harness.ViewModel.CalibrationChannelStatusText);
        }
        finally
        {
            completionRelease.TrySetResult(null);
            await calibrationTask;
            await harness.FlushAsync();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AutoCalibration_ChannelSwitch_CancelOrFailureDoesNotPublishRedStateToGreen(bool canceled)
    {
        var red = CreateProfile(1000, CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400));
        var green = CreateProfile(2000, CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020));
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var autoCalibration = new StatusAutoCalibration(
            autoBlackResult: red.Parameters,
            autoBlackEntered: entered,
            autoBlackCompletionRelease: release,
            autoBlackFailure: canceled
                ? new OperationCanceledException("red calibration canceled")
                : new InvalidOperationException("red calibration failed"));
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            },
            null,
            autoCalibration: autoCalibration,
            connected: true);

        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        var calibrationTask = harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await entered.Task;
        await harness.SelectChannelAsync("Green");
        harness.ViewModel.StatusText = "green-current-status";
        harness.ViewModel.CalibrationChannelStatusText = "green-current-calibration-status";

        release.TrySetResult(null);
        await calibrationTask;
        await harness.FlushAsync();

        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
        AssertCurrentParameters(harness.ViewModel, green.Parameters);
        Assert.Equal("green-current-status", harness.ViewModel.StatusText);
        Assert.Equal("green-current-calibration-status", harness.ViewModel.CalibrationChannelStatusText);
    }

    [Fact]
    public async Task CalibrationPrompt_WithoutSubscriberDeclinesAndNoticeCompletes()
    {
        var profile = CreateProfile(1_000);
        var calibration = new StatusAutoCalibration(profile.Parameters, requestPrompt: true);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = profile },
            null, autoCalibration: calibration, connected: true, scanSession: session, sessionCoordinator: coordinator);
        await PrepareTodo15CandidateAsync(harness, coordinator);

        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(calibration.PromptAccepted);
        Assert.False(harness.ViewModel.IsAutoCalibrating);
        Assert.Null(harness.ViewModel.PendingCalibrationResult);

        var notice = (Task)typeof(ScanDebugViewModel)
            .GetMethod("RequestNoticeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, ["title", "content", "close"])!;
        Assert.True(notice.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task CalibrationPrompt_TerminalCleanupCancelsWaitAndLateConfirmationCannotPublishCandidate()
    {
        var profile = CreateProfile(1_000);
        var calibration = new StatusAutoCalibration(profile.Parameters, requestPrompt: true);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = profile },
            null, autoCalibration: calibration, connected: true, scanSession: session, sessionCoordinator: coordinator);
        await PrepareTodo15CandidateAsync(harness, coordinator);
        var promptEntered = new TaskCompletionSource<ScanCalibrationPromptRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.CalibrationPromptRequested += (_, request) => promptEntered.TrySetResult(request);

        var operation = harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        var prompt = await promptEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(operation.IsCompleted);
        await harness.ViewModel.CleanupAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await operation.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Null(calibration.PromptAccepted);
        Assert.Null(harness.ViewModel.PendingCalibrationResult);
        Assert.False(harness.ViewModel.IsAutoCalibrating);

        prompt.CompletionSource.TrySetResult(true);
        await Task.Yield();
        Assert.Null(calibration.PromptAccepted);
        Assert.Null(harness.ViewModel.PendingCalibrationResult);
    }

    [Fact]
    public async Task FilmProfileConfirmation_TerminalCleanupDuringDirtyDraftNew_CancelsWaitAndIgnoresLateYes()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: false);
        harness.ViewModel.FilmProfileName = "Unsaved draft";
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.HasUnsavedProfileChanges);

        await AssertTerminalFilmProfileConfirmationAsync(
            harness, () => harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null));
    }

    [Fact]
    public async Task FilmProfileConfirmation_TerminalCleanupDuringStagedImportDiscardNew_CancelsWaitAndIgnoresLateYes()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: false);
        Assert.True(harness.Workspace.StageImport(CreateFilmProfileDocument("Staged profile")).Staged);
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.HasPendingFilmProfileImportResult);

        await AssertTerminalFilmProfileConfirmationAsync(
            harness, () => harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null));
    }

    [Fact]
    public async Task FilmProfileImport_TerminalCleanupDuringPendingReviewReplacement_IgnoresLatePickerResult()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: false);
        Assert.True(harness.Workspace.StageImport(CreateFilmProfileDocument("Staged profile")).Staged);
        var imported = new TaskCompletionSource<ScanFilmProfileFileImportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.FilmProfileFiles.PendingImport = imported.Task;
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.HasPendingFilmProfileImportResult);
        var before = harness.Workspace.Snapshot;
        var confirmations = 0;
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, _) => confirmations++;

        var operation = harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        Assert.False(operation.IsCompleted);
        await harness.ViewModel.CleanupAsync().WaitAsync(TimeSpan.FromSeconds(3));
        imported.SetResult(new ScanFilmProfileFileImportResult(false, CreateFilmProfileDocument("Replacement profile"), null));
        await operation.WaitAsync(TimeSpan.FromSeconds(3));
        await harness.FlushAsync();

        Assert.Equal(0, confirmations);
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Same(before.ImportResult, harness.Workspace.Snapshot.ImportResult);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
        Assert.DoesNotContain(ScanDebugRuntimeOperation.ProfileLifecycle, harness.ViewModel.RuntimeOperationSnapshot.ActiveOperations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FilmProfileConfirmation_DirtyDraftNewHonorsNormalResponse(bool confirmed)
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: false);
        harness.ViewModel.FilmProfileName = "Unsaved draft";
        await harness.FlushAsync();
        var before = harness.Workspace.Snapshot;
        var requested = new TaskCompletionSource<ScanFilmProfileDiscardConfirmationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => requested.TrySetResult(request);

        var operation = harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        var request = await requested.Task.WaitAsync(TimeSpan.FromSeconds(3));
        request.CompletionSource.TrySetResult(confirmed);
        await operation.WaitAsync(TimeSpan.FromSeconds(3));
        await harness.FlushAsync();

        if (confirmed)
            Assert.NotSame(before, harness.Workspace.Snapshot);
        else
            Assert.Same(before, harness.Workspace.Snapshot);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
        Assert.DoesNotContain(ScanDebugRuntimeOperation.ProfileLifecycle, harness.ViewModel.RuntimeOperationSnapshot.ActiveOperations);
    }

    [Fact]
    public async Task FilmProfileConfirmation_DirtyDraftNewShowFailurePreservesWorkspaceAndReportsFailure()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: false);
        harness.ViewModel.FilmProfileName = "Unsaved draft";
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.HasUnsavedProfileChanges);
        var before = harness.Workspace.Snapshot;
        var requested = new TaskCompletionSource<ScanFilmProfileDiscardConfirmationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => requested.TrySetResult(request);

        var operation = harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        var request = await requested.Task.WaitAsync(TimeSpan.FromSeconds(3));
        request.CompletionSource.TrySetException(new InvalidOperationException("show rejected"));
        await operation.WaitAsync(TimeSpan.FromSeconds(3));
        await harness.FlushAsync();

        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.ImportResult, harness.Workspace.Snapshot.ImportResult);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
        Assert.DoesNotContain(ScanDebugRuntimeOperation.ProfileLifecycle, harness.ViewModel.RuntimeOperationSnapshot.ActiveOperations);
        Assert.Equal(InfoBarSeverity.Error, harness.ViewModel.FilmProfileOperationSeverity);
    }

    [Fact]
    public async Task ManualReference_ClearShowFailurePreservesLevelsAndReportsError()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000, blackLevel: 100, whiteLevel: 200) }, "Red"));
        var before = harness.Workspace.Snapshot;
        ScanFilmProfileDiscardConfirmationRequest? request = null;
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, confirmation) => request = confirmation;

        var operation = harness.ViewModel.ClearManualReferenceLevelsCommand.ExecuteAsync(null);
        Assert.NotNull(request);
        request.CompletionSource.TrySetException(new InvalidOperationException("show rejected"));
        await operation.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Equal("ScanDebug_FilmProfileWorkbenchOperationFailed".GetLocalizedFormat("show rejected"), harness.ViewModel.ManualReferenceStatusText);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FilmProfileLifecycle_PageReentryKeepsGlobalPickerAndConfirmationValid(bool load, bool yesBeforeReentry)
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: false);
        var oldOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(oldOwner));
        TaskCompletionSource<ScanFilmProfileFileImportResult>? picker = null;
        if (load)
        {
            Assert.True(harness.Workspace.StageImport(CreateFilmProfileDocument("Staged profile")).Staged);
            picker = new(TaskCreationOptions.RunContinuationsAsynchronously);
            harness.FilmProfileFiles.PendingImport = picker.Task;
        }
        else
        {
            harness.ViewModel.FilmProfileName = "Unsaved draft";
            await harness.FlushAsync();
        }
        var before = harness.Workspace.Snapshot;
        var requested = new TaskCompletionSource<ScanFilmProfileDiscardConfirmationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => requested.TrySetResult(request);

        var operation = load
            ? harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null)
            : harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        ScanFilmProfileDiscardConfirmationRequest? confirmation = null;
        if (load)
            Assert.False(requested.Task.IsCompleted);
        else
            confirmation = await requested.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (yesBeforeReentry)
        {
            if (load)
                picker!.SetResult(new ScanFilmProfileFileImportResult(false, CreateFilmProfileDocument("Replacement profile"), null));
            else
                confirmation!.CompletionSource.TrySetResult(true);
        }
        var newOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(newOwner));
        if (!yesBeforeReentry)
        {
            if (load)
                picker!.SetResult(new ScanFilmProfileFileImportResult(false, CreateFilmProfileDocument("Replacement profile"), null));
            else
                confirmation!.CompletionSource.TrySetResult(true);
        }
        await operation.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.NotSame(before, harness.Workspace.Snapshot);
        if (load)
        {
            Assert.Equal("Replacement profile", harness.Workspace.Snapshot.StagedImport!.Draft.ProfileName);
            Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        }
        else
            Assert.NotEqual("Unsaved draft", harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.FilmProfileOperationSeverity);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
    }

    [Fact]
    public async Task PageUnload_InvalidatesOnlyItsReservationWithoutDetachingOrCanceling()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var oldOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(oldOwner));
        var invalidate = typeof(ScanDebugViewModel).GetMethod("InvalidatePageActivation", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(invalidate);

        invalidate.Invoke(harness.ViewModel, [new object()]);
        Assert.True(harness.ViewModel.IsCurrentPageOwner(oldOwner));
        invalidate.Invoke(harness.ViewModel, [oldOwner]);
        Assert.False(harness.ViewModel.IsCurrentPageOwner(oldOwner));
        Assert.True(ReadPrivateField<bool>(harness.ViewModel, "_areRuntimeBindingsAttached"));
        Assert.False(ReadPrivateField<CancellationTokenSource>(harness.ViewModel, "_terminalCleanupCts")!.IsCancellationRequested);
    }

    [Fact]
    public async Task FilmProfileConfirmation_AfterTerminalCleanupDoesNotRequestOrResetWorkspace()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        harness.ViewModel.FilmProfileName = "Unsaved draft";
        await harness.FlushAsync();
        var before = harness.Workspace.Snapshot;
        var requests = 0;
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, _) => requests++;

        await harness.ViewModel.CleanupAsync();
        await harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(0, requests);
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
        Assert.NotEqual(InfoBarSeverity.Success, harness.ViewModel.FilmProfileOperationSeverity);
    }

    [Fact]
    public async Task FilmProfileImport_PageReentryDuringImportKeepsGlobalReviewResult()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var oldOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(oldOwner));
        var before = harness.Workspace.Snapshot;
        var import = new TaskCompletionSource<ScanFilmProfileFileImportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.FilmProfileFiles.PendingImport = import.Task;

        var operation = harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        Assert.False(operation.IsCompleted);
        var newOwner = harness.ViewModel.ReservePageActivation();
        Assert.True(harness.ViewModel.AttachRuntimeBindingsForPage(newOwner));
        import.TrySetResult(new ScanFilmProfileFileImportResult(false, CreateFilmProfileDocument("Late profile"), null));
        await operation.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Equal("Late profile", harness.Workspace.Snapshot.StagedImport!.Draft.ProfileName);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.FilmProfileOperationSeverity);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
    }

    [Fact]
    public async Task FilmProfileImport_WithoutConfirmationSubscriberReplacesOnlyPendingReview()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: false);
        Assert.True(harness.Workspace.StageImport(CreateFilmProfileDocument("Staged profile")).Staged);
        harness.FilmProfileFiles.ImportedProfile = CreateFilmProfileDocument("Replacement profile");
        var before = harness.Workspace.Snapshot;

        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(3));
        await harness.FlushAsync();

        Assert.NotSame(before.ImportResult, harness.Workspace.Snapshot.ImportResult);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.BaselineDraft, harness.Workspace.Snapshot.BaselineDraft);
        Assert.Equal("Replacement profile", harness.Workspace.Snapshot.StagedImport!.Draft.ProfileName);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
        Assert.DoesNotContain(ScanDebugRuntimeOperation.ProfileLifecycle, harness.ViewModel.RuntimeOperationSnapshot.ActiveOperations);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.FilmProfileOperationSeverity);
        Assert.False(harness.ViewModel.FilmProfileOperationIsOpen);
    }

    private static ScanFilmParameterProfileSet CreateFilmProfileDocument(string name)
        => new(
            ScanFilmProfileDocumentService.CurrentSchemaVersionValue,
            name,
            DateTimeOffset.UnixEpoch.AddDays(1),
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = CreateProfile(1_000)
            },
            "Red",
            ScanFilmAcquisitionSettings.CreateDefault(),
            null);

    private static async Task AssertTerminalFilmProfileConfirmationAsync(StatusHarness harness, Func<Task> execute)
    {
        var before = harness.Workspace.Snapshot;
        var requested = new TaskCompletionSource<ScanFilmProfileDiscardConfirmationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ViewModel.FilmProfileDiscardConfirmationRequested += (_, request) => requested.TrySetResult(request);

        var operation = execute();
        var request = await requested.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(operation.IsCompleted);
        Assert.True(harness.ViewModel.IsFilmProfileOperationRunning);
        Assert.Contains(ScanDebugRuntimeOperation.ProfileLifecycle, harness.ViewModel.RuntimeOperationSnapshot.ActiveOperations);

        await harness.ViewModel.CleanupAsync().WaitAsync(TimeSpan.FromSeconds(3));
        try
        {
            await operation.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            request.CompletionSource.TrySetResult(true);
        }
        await harness.FlushAsync();

        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.ImportResult, harness.Workspace.Snapshot.ImportResult);
        Assert.False(harness.ViewModel.IsFilmProfileOperationRunning);
        Assert.DoesNotContain(ScanDebugRuntimeOperation.ProfileLifecycle, harness.ViewModel.RuntimeOperationSnapshot.ActiveOperations);
        Assert.NotEqual(InfoBarSeverity.Success, harness.ViewModel.FilmProfileOperationSeverity);
        Assert.True(operation.IsCompleted);
        Assert.Same(before, harness.Workspace.Snapshot);
    }

    [Fact]
    public async Task Notice_TerminalCleanupCancelsSubscribedWait()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        ScanNoticeRequest? request = null;
        harness.ViewModel.NoticeRequested += (_, notice) => request = notice;
        var noticeTask = (Task)typeof(ScanDebugViewModel)
            .GetMethod("RequestNoticeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, ["title", "content", "close"])!;
        Assert.NotNull(request);
        Assert.False(noticeTask.IsCompleted);

        await harness.ViewModel.CleanupAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => noticeTask.WaitAsync(TimeSpan.FromSeconds(3)));
        request.CompletionSource.TrySetResult();
        Assert.True(noticeTask.IsCanceled);
    }

    [Fact]
    public async Task Notice_TerminalCleanupCancelsEvenWhenLaterCallbackCompletesSuccessfullyFirst()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        ScanNoticeRequest? request = null;
        harness.ViewModel.NoticeRequested += (_, notice) =>
        {
            request = notice;
            notice.HostCancellationToken.Register(() => notice.CompletionSource.TrySetResult());
        };
        var noticeTask = (Task)typeof(ScanDebugViewModel)
            .GetMethod("RequestNoticeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, ["title", "content", "close"])!;
        Assert.NotNull(request);

        await harness.ViewModel.CleanupAsync().WaitAsync(TimeSpan.FromSeconds(3));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => noticeTask.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True(noticeTask.IsCanceled);
    }

    [Fact]
    public async Task Todo15_CandidateUsesDeviceSnapshotAndRestoresIlluminationBeforePendingReview()
    {
        var editor = CreateProfile(1_000).Parameters;
        var device = CreateProfile(1_250).Parameters;
        var candidate = CreateProfile(1_100).Parameters;
        var illuminationState = new ScanIlluminationState(11, 22, 33, 44, 3, 4, 5, 6, 7, 8, 9);
        var parameters = new StatusParameters(loadedSnapshot: device);
        var illumination = new StatusIllumination(illuminationState);
        var autoCalibration = new StatusAutoCalibration(candidate);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = CreateProfile(1_000) },
            null,
            autoCalibration: autoCalibration,
            connected: true,
            scanSession: session,
            sessionCoordinator: coordinator,
            parameters: parameters,
            illumination: illumination);
        await PrepareTodo15CandidateAsync(harness, coordinator);
        var draftBeforeCalibration = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].Parameters;

        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.NotEqual(editor, device);
        Assert.Equal(device, autoCalibration.LastAutoBlackInput);
        Assert.Equal(device, pending.OriginalSnapshot);
        Assert.Equal(candidate, pending.CandidateSnapshot);
        AssertCurrentParameters(harness.ViewModel, draftBeforeCalibration);
        Assert.Equal(draftBeforeCalibration, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].Parameters);
        Assert.Equal([device], parameters.AppliedSnapshots);
        Assert.Equal([illuminationState], illumination.RestoredStates);
        Assert.All(parameters.ApplyTokensCanBeCanceled, Assert.False);
        Assert.All(illumination.RestoreTokensCanBeCanceled, Assert.False);
    }

    [Fact]
    public async Task Todo15_AcceptApplyFailure_RollsBackOriginalDeviceParameters()
    {
        var original = CreateProfile(1_250).Parameters;
        var candidate = CreateProfile(1_100).Parameters;
        var parameters = new StatusParameters(
            loadedSnapshot: original,
            channelApplyFailure: new InvalidOperationException("planned apply failure"),
            failOnChannelApplyNumber: 2);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = CreateProfile(1_000) },
            null,
            autoCalibration: new StatusAutoCalibration(candidate),
            connected: true,
            scanSession: session,
            sessionCoordinator: coordinator,
            parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Failed, pending.State);
        Assert.Equal("device-apply.failed", pending.Failure?.Code);
        Assert.Equal([original, candidate, original], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task Todo15_AcceptAndSaveFailure_RollsBackOriginalDeviceParameters()
    {
        var original = CreateProfile(1_250).Parameters;
        var candidate = CreateProfile(1_100).Parameters;
        var parameters = new StatusParameters(loadedSnapshot: original);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = CreateProfile(1_000) },
            null,
            autoCalibration: new StatusAutoCalibration(candidate),
            connected: true,
            scanSession: session,
            sessionCoordinator: coordinator,
            parameters: parameters);
        harness.Repository.FailProfileSave("Red", new InvalidOperationException("planned save failure"));

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.ViewModel.AcceptAndSavePendingCalibrationCommand.ExecuteAsync(null);

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Failed, pending.State);
        Assert.Equal("persistence.failed-after-device-apply", pending.Failure?.Code);
        Assert.Equal([original, candidate, original], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task Todo15_CandidateSuccess_PublishesPendingMetricsAfterOriginalRestoreWithoutRepositoryWrite()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var beforeMetrics = new ScanCalibrationMetrics(12.5m, 42m, 1.25m, 3.5m);
        var afterMetrics = new ScanCalibrationMetrics(2.5m, 4m, 0.25m, 0.5m);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            attachRuntimeBindings: true,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters, beforeMetrics: beforeMetrics, afterMetrics: afterMetrics),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Pending, pending.State);
        Assert.Equal(Todo15InputSnapshot, pending.OriginalSnapshot);
        Assert.Equal(candidate.Parameters, pending.CandidateSnapshot);
        Assert.Equal(beforeMetrics, pending.BeforeMetrics);
        Assert.Equal(afterMetrics, pending.AfterMetrics);
        Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.All(parameters.ApplyTokensCanBeCanceled, Assert.False);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Todo15_CalibrationCancellationOrFailure_RestoresOriginalWithSafeTokenWithoutRepositoryWrite(bool canceled)
    {
        var original = CreateProfile(1_000);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(original.Parameters, autoBlackFailure: canceled ? new OperationCanceledException("planned cancellation") : new InvalidOperationException("planned failure")),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Null(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.All(parameters.ApplyTokensCanBeCanceled, Assert.False);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task Todo19_InvalidRawAdcRoi_BlocksCalibrationBeforeCoordinatorOrServiceSideEffects()
    {
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var autoCalibration = new StatusAutoCalibration(Todo15InputSnapshot);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            autoCalibration: autoCalibration,
            connected: true,
            scanSession: session,
            sessionCoordinator: coordinator);
        var invalid = ScanCalibrationRoiSettings.CreateDefault() with
        {
            EffectiveRange = new ScanColumnRange(int.MinValue, int.MaxValue)
        };
        SetPrivateField(harness.ViewModel, "_roiSettings", invalid);

        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(0, coordinator.RunConnectedSessionStateCallCount);
        Assert.Null(autoCalibration.LastAutoBlackInput);
        Assert.Equal(invalid, ReadPrivateField<ScanCalibrationRoiSettings>(harness.ViewModel, "_roiSettings"));
    }

    [Fact]
    public async Task Todo15_RestoreFailure_LeavesNoAcceptablePendingCandidateAndReportsFailure()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var parameters = new StatusParameters(channelApplyFailure: new InvalidOperationException("planned restore failure"));
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Null(harness.ViewModel.PendingCalibrationResult);
        Assert.False(harness.ViewModel.AcceptPendingCalibrationCommand.CanExecute(null));
        Assert.Equal(1, parameters.ChannelApplyCount);
        Assert.NotEqual("ScanDebug_Runtime_StatusAutoCalibrationSucceeded".GetLocalized(), harness.ViewModel.StatusText);
        Assert.NotEmpty(harness.ViewModel.StatusText);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task Todo15_ChannelChangeBeforePublication_InvalidatesCandidateAndDropsStaleCallbacks()
    {
        var red = CreateProfile(1_000);
        var green = CreateProfile(2_000);
        var candidate = CreateProfile(1_100);
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressPublished = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completionRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters, autoBlackEntered: entered, autoBlackProgressSnapshot: candidate.Parameters, autoBlackProgressStatus: "stale red progress", autoBlackProgressRelease: progressRelease, autoBlackProgressPublished: progressPublished, autoBlackCompletionRelease: completionRelease),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        var calibrationTask = harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        try
        {
            await entered.Task;
            await harness.SelectChannelAsync("Green");
            harness.ViewModel.StatusText = "green status";
            progressRelease.TrySetResult(null);
            await progressPublished.Task;
            await harness.FlushAsync();
            Assert.Equal("green status", harness.ViewModel.StatusText);
            AssertCurrentParameters(harness.ViewModel, green.Parameters);

            completionRelease.TrySetResult(null);
            await calibrationTask;
            await harness.FlushAsync();

            var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
            Assert.Equal(PendingCalibrationResultState.Invalidated, pending.State);
            Assert.Equal(CalibrationCandidateStaleness.Channel, pending.Staleness);
            Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
            Assert.Equal(0, harness.Repository.SaveProfileCount);
        }
        finally
        {
            progressRelease.TrySetResult(null);
            completionRelease.TrySetResult(null);
            await calibrationTask;
        }
    }

    [Fact]
    public async Task Todo15_WorkspaceChange_InvalidatesPendingCandidateBeforeAccept()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            attachRuntimeBindings: true,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        var selectedChannel = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult).SelectedChannel;
        harness.Workspace.SetCurrentDraft(CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, selectedChannel));
        await harness.FlushAsync();
        await harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Invalidated, pending.State);
        Assert.True(pending.Staleness.HasFlag(CalibrationCandidateStaleness.Workspace));
        Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Theory]
    [InlineData(ScannerSessionState.Disconnected)]
    [InlineData(ScannerSessionState.Faulted)]
    [InlineData(ScannerSessionState.ReconnectPrompt)]
    public async Task Todo15_DeviceSessionReset_InvalidatesUnknownCandidateBeforeAccept(ScannerSessionState resetState)
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        coordinator.PublishSnapshot(new ScannerDeviceSessionSnapshot(resetState, null, null, null, ScannerReconnectPromptState.None, DateTimeOffset.UtcNow));
        await harness.FlushAsync();
        coordinator.PublishSnapshot(new ScannerDeviceSessionSnapshot(ScannerSessionState.Connected, null, null, null, ScannerReconnectPromptState.None, DateTimeOffset.UtcNow));
        await harness.FlushAsync();
        await harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Invalidated, pending.State);
        Assert.Equal(CalibrationCandidateStaleness.Device, pending.Staleness);
        Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task Todo15_Accept_AppliesCandidateProjectsItAndDoesNotSave()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Accept, pending.State);
        Assert.Equal([Todo15InputSnapshot, candidate.Parameters], parameters.AppliedSnapshots);
        AssertCurrentParameters(harness.ViewModel, candidate.Parameters);
        Assert.Equal(original, harness.Repository.Snapshot.Profiles["Red"]);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptCalibration_LocksChannelUntilCandidateReachesOriginalDraft(bool save)
    {
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile>
        {
            ["Red"] = CreateProfile(1000),
            ["Green"] = CreateProfile(2000)
        };
        var candidate = CreateProfile(1100).Parameters;
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parameters = new StatusParameters(entered, release, blockOnChannelApplyNumber: 2);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(profiles, CreateDraft(profiles, "Red"),
            attachRuntimeBindings: true, autoCalibration: new StatusAutoCalibration(candidate), connected: true,
            scanSession: session, sessionCoordinator: coordinator, parameters: parameters);
        await PrepareTodo15CandidateAsync(harness, coordinator);
        var vm = harness.ViewModel;
        await vm.AutoBlackAdjustCommand.ExecuteAsync(null);
        var acceptance = (save ? vm.AcceptAndSavePendingCalibrationCommand : vm.AcceptPendingCalibrationCommand).ExecuteAsync(null);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.False(vm.CanSelectCalibrationChannel);
            Assert.False(await vm.TrySelectCalibrationChannelAsync("Green"));
            Assert.Equal("Red", vm.SelectedCalibrationChannel);
        }
        finally
        {
            release.TrySetResult(null);
            await acceptance;
        }

        Assert.True(vm.CanSelectCalibrationChannel);
        AssertCurrentParameters(vm, candidate);
        Assert.Equal(candidate, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"].Parameters);
        Assert.Equal(save ? 1 : 0, harness.Repository.SaveProfileCount);
        Assert.True(await vm.TrySelectCalibrationChannelAsync("Green"));
        await harness.FlushAsync();
        AssertCurrentParameters(vm, profiles["Green"].Parameters);
        Assert.Equal(profiles["Green"], harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"]);
    }

    [Fact]
    public async Task Todo15_AcceptAndSave_AppliesCandidateBeforeCapturedRoleWriteAndPreservesCapturedRoiLevels()
    {
        var red = CreateProfile(1_000, CreateRoi(100, 500, 20, 80, 160, 240, 320, 400, 160, 400), blackLevel: 111, whiteLevel: 61_000);
        var green = CreateProfile(2_000, CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020), blackLevel: 222, whiteLevel: 62_000);
        var candidate = CreateProfile(1_100);
        var applyEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parameters = new StatusParameters(applyEntered, releaseApply, blockOnChannelApplyNumber: 2);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var autoCalibration = new StatusAutoCalibration(candidate.Parameters);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green }, null,
            attachRuntimeBindings: true, autoCalibration: autoCalibration,
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        var acceptTask = harness.ViewModel.AcceptAndSavePendingCalibrationCommand.ExecuteAsync(null);
        try
        {
            await applyEntered.Task;
            Assert.Equal(0, harness.Repository.SaveProfileCount);
            await harness.SelectChannelAsync("Green");
            // The editor draft and the saved preset have independent reference levels.
            var greenDraftBeforeWrite = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"];
            Assert.Equal(green.Parameters, greenDraftBeforeWrite.Parameters);
            AssertCurrentParameters(harness.ViewModel, green.Parameters);
            releaseApply.TrySetResult(null);
            await acceptTask;
            await harness.FlushAsync();

            Assert.Single(harness.Repository.SavedProfileRoles, role => string.Equals("Red", role, StringComparison.OrdinalIgnoreCase));
            Assert.Equal([Todo15InputSnapshot, candidate.Parameters], parameters.AppliedSnapshots);
            AssertCurrentParameters(harness.ViewModel, green.Parameters);
            Assert.Equal(greenDraftBeforeWrite, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"]);
            Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
            Assert.False(harness.ViewModel.ApplyWorkbenchAdcRangesCommand.CanExecute(null));
            Assert.False(harness.ViewModel.ReloadWorkbenchAdcRangesCommand.CanExecute(null));
            Assert.True(harness.ViewModel.ResetWorkbenchAdcRangesCommand.CanExecute(null));
            var saved = harness.Repository.Snapshot.Profiles["Red"];
            Assert.Equal(candidate.Parameters, saved.Parameters);
            Assert.Equal(autoCalibration.LastAutoBlackRoiSettings, saved.RoiSettings);
            Assert.Equal(red.BlackLevel, saved.BlackLevel);
            Assert.Equal(red.WhiteLevel, saved.WhiteLevel);
        }
        finally
        {
            releaseApply.TrySetResult(null);
            await acceptTask;
        }
    }

    [Fact]
    public async Task Todo15_Accept_DeviceApplyFailure_WritesNothingAndPublishesTypedFailure()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var failure = new InvalidOperationException("planned device apply failure");
        var parameters = new StatusParameters(channelApplyFailure: failure, failOnChannelApplyNumber: 2);
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        var failureResult = Assert.IsType<ScanCalibrationCandidateFailure>(pending.Failure);
        Assert.Equal(PendingCalibrationResultState.Failed, pending.State);
        Assert.Equal("device-apply.failed", failureResult.Code);
        Assert.True(harness.ViewModel.CanSelectCalibrationChannel);
        Assert.Equal(failure.Message, failureResult.Detail);
        Assert.Equal([Todo15InputSnapshot, candidate.Parameters, Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task Todo15_AcceptAndSave_RepositoryFailureAfterDeviceApplyPublishesDistinctTypedFailure()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var failure = new InvalidOperationException("planned repository failure");
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);
        harness.Repository.FailProfileSave("Red", failure);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.ViewModel.AcceptAndSavePendingCalibrationCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        var failureResult = Assert.IsType<ScanCalibrationCandidateFailure>(pending.Failure);
        Assert.Equal(PendingCalibrationResultState.Failed, pending.State);
        Assert.Equal("persistence.failed-after-device-apply", failureResult.Code);
        Assert.True(harness.ViewModel.CanSelectCalibrationChannel);
        Assert.Equal(failure.Message, failureResult.Detail);
        Assert.Equal([Todo15InputSnapshot, candidate.Parameters, Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
        Assert.Contains(harness.Repository.CallLog, entry => string.Equals("SaveProfile:Red", entry, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Todo15_RuntimeConflict_RejectsPendingAcceptAtExecutionBoundaryWithoutSideEffects()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        harness.ViewModel.IsRunning = true;
        await harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);
        harness.ViewModel.IsRunning = false;
        await harness.FlushAsync();

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Pending, pending.State);
        Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task PendingCandidate_BlocksEveryCalibrationUntilDiscarded()
    {
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = CreateProfile(1000) }, null,
            autoCalibration: new StatusAutoCalibration(CreateProfile(1100).Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);
        await PrepareTodo15CandidateAsync(harness, coordinator);
        var vm = harness.ViewModel;
        Assert.Equal(Visibility.Visible, vm.CalibrationStartVisibility);
        await vm.AutoBlackAdjustCommand.ExecuteAsync(null);
        var first = Assert.IsType<PendingCalibrationResult>(vm.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Pending, first.State);
        Assert.Equal(Visibility.Collapsed, vm.CalibrationStartVisibility);
        Assert.Equal(Visibility.Visible, vm.PendingCalibrationCandidateReviewVisibility);
        Assert.Equal(ScanDebugViewModel.GetCalibrationChannelDisplayName("Red"), vm.PendingCalibrationSelectedChannelText);
        Assert.Empty(vm.PendingCalibrationValidationIssuesText);
        foreach (var command in new[] { vm.AutoBlackAdjustCommand, vm.AutoWhiteAdjustCommand, vm.AutoCalibrateCommand })
        {
            Assert.False(command.CanExecute(null));
            await command.ExecuteAsync(null);
            Assert.Same(first, vm.PendingCalibrationResult);
        }
        vm.CancelPendingCalibrationCommand.Execute(null);
        await harness.FlushAsync();

        Assert.Equal(Visibility.Visible, vm.CalibrationStartVisibility);
        Assert.Equal(Visibility.Collapsed, vm.PendingCalibrationCandidateReviewVisibility);
        Assert.True(vm.AutoCalibrateCommand.CanExecute(null));
        Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task Todo15_RestoreBeforeReview_MakesRestoreAndCancelNoOpSafeWithoutAdditionalDeviceApply()
    {
        var original = CreateProfile(1_000);
        var candidate = CreateProfile(1_100);
        var parameters = new StatusParameters();
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = original }, null,
            autoCalibration: new StatusAutoCalibration(candidate.Parameters),
            connected: true, scanSession: session, sessionCoordinator: coordinator, parameters: parameters);

        await PrepareTodo15CandidateAsync(harness, coordinator);
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        harness.ViewModel.RestorePendingCalibrationCommand.Execute(null);
        harness.ViewModel.RestorePendingCalibrationCommand.Execute(null);
        harness.ViewModel.CancelPendingCalibrationCommand.Execute(null);
        await harness.FlushAsync();

        var pending = Assert.IsType<PendingCalibrationResult>(harness.ViewModel.PendingCalibrationResult);
        Assert.Equal(PendingCalibrationResultState.Restored, pending.State);
        Assert.Equal([Todo15InputSnapshot], parameters.AppliedSnapshots);
        Assert.Equal(0, harness.Repository.SaveProfileCount);
    }

    [Fact]
    public async Task CopiedCalibration_SaveBlackLevel_PreservesCopiedWhiteLevel()
    {
        const ushort sample = 321;
        var source = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = source
            },
            null,
            autoCalibration: new StatusAutoCalibration(
                autoBlackResult: source.Parameters,
                captureFrame: true,
                autoBlackFailure: new OperationCanceledException("capture preview without saving")),
            previewSample: sample,
            connected: true);

        await CopyCalibrationAsync(harness, "Green", "Red");
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        InvokeApplyScanFrame(harness.ViewModel);

        await harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var savedRed = harness.Repository.Snapshot.Profiles["Red"];
        Assert.Equal(sample, savedRed.BlackLevel);
        Assert.Equal(source.WhiteLevel, savedRed.WhiteLevel);
        Assert.Equal(source.Parameters, savedRed.Parameters);
    }

    [Fact]
    public async Task CopiedCalibration_SaveWhiteLevel_PreservesCopiedBlackLevel()
    {
        const ushort sample = 321;
        var source = CreateProfile(2000, blackLevel: 123, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = source
            },
            null,
            autoCalibration: new StatusAutoCalibration(
                autoBlackResult: source.Parameters,
                captureFrame: true,
                autoBlackFailure: new OperationCanceledException("capture preview without saving")),
            previewSample: sample,
            connected: true);

        await CopyCalibrationAsync(harness, "Green", "Red");
        Assert.False(harness.Repository.Snapshot.Profiles.ContainsKey("Red"));
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        InvokeApplyScanFrame(harness.ViewModel);

        await harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var savedRed = harness.Repository.Snapshot.Profiles["Red"];
        Assert.Equal(source.BlackLevel, savedRed.BlackLevel);
        Assert.Equal(sample, savedRed.WhiteLevel);
        Assert.Equal(source.Parameters, savedRed.Parameters);
    }

    [Fact]
    public async Task DelayedWhiteLevelSave_CapturesRedAndLeavesGreenLevelsUnchanged()
    {
        const ushort sample = 321;
        var red = CreateProfile(1000, blackLevel: 12, whiteLevel: 1000);
        var green = CreateProfile(2000, CreateRoi(700, 1_100, 600, 680, 760, 840, 940, 1_020, 760, 1_020), blackLevel: 34, whiteLevel: 2000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            },
            null,
            autoCalibration: new StatusAutoCalibration(
                autoBlackResult: red.Parameters,
                captureFrame: true),
            previewSample: sample,
            connected: true);

        await harness.SelectChannelAsync("Green");
        await harness.SelectChannelAsync("Red");
        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.CanExecute(null));
        harness.Repository.BlockProfileSave("Red");

        var saveTask = harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.ExecuteAsync(null);
        await harness.Repository.WaitForProfileSaveAsync("Red");
        await harness.SelectChannelAsync("Green");
        harness.ViewModel.StatusText = "green-current-status";
        harness.ViewModel.CalibrationChannelStatusText = "green-current-calibration-status";

        harness.Repository.ReleaseProfileSave("Red");
        await saveTask;
        await harness.FlushAsync();

        var savedRed = harness.Repository.Snapshot.Profiles["Red"];
        Assert.All(harness.Repository.SavedProfileRoles, role => Assert.Equal("Red", role));
        Assert.Equal(red.BlackLevel, savedRed.BlackLevel);
        Assert.Equal(sample, savedRed.WhiteLevel);
        Assert.Equal(green, harness.Repository.Snapshot.Profiles["Green"]);
        Assert.Equal("green-current-status", harness.ViewModel.StatusText);
        Assert.Equal("green-current-calibration-status", harness.ViewModel.CalibrationChannelStatusText);
        Assert.Equal("760", harness.ViewModel.FocusRoiStartInput);
        Assert.Equal("1020", harness.ViewModel.FocusRoiEndInput);
        Assert.Equal("700", harness.ViewModel.AdcRoiStartInput);
        Assert.Equal("1100", harness.ViewModel.AdcRoiEndInput);
        Assert.True(harness.ViewModel.ApplyFocusRoiInputsCommand.CanExecute(null));
        Assert.True(harness.ViewModel.ApplyAdcRoiInputsCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectionPersistence_CanceledOrFailedWriteReleasesGateForCurrentBlueSelection(bool canceled)
    {
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Green"] = CreateProfile(2000),
                ["Blue"] = CreateProfile(3000)
            },
            null);
        harness.Repository.BlockSelectedChannelWrite(
            "Green",
            canceled ? new OperationCanceledException() : new InvalidOperationException("selection write failed"));

        harness.ViewModel.SelectedCalibrationChannel = "Green";
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Green");

        harness.ViewModel.SelectedCalibrationChannel = "Blue";
        await harness.Repository.WaitForSelectedChannelWriteCompletionAsync("Blue");
        await harness.FlushAsync();

        Assert.Equal("Blue", harness.Repository.Snapshot.SelectedChannel);
        Assert.Equal("Blue", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Contains(harness.Repository.SelectedChannelWriteRoles, role => string.Equals(role, "Blue", StringComparison.OrdinalIgnoreCase));
    }


    public static TheoryData<string> Todo10AcquisitionUiFieldCases => new()
    {
         { nameof(ScanFilmAcquisitionSettings.Rows) },
         { nameof(ScanFilmAcquisitionSettings.TargetLinePitchMicrometers) },
         { nameof(ScanFilmAcquisitionSettings.StartingDirectionPositive) },
        { nameof(ScanFilmAcquisitionSettings.WarmUpEnabled) },
        { nameof(ScanFilmAcquisitionSettings.TransportStrategy) },
        { nameof(ScanFilmAcquisitionSettings.AcquisitionChannelAssignment) }
    };

    [Theory]
    [MemberData(nameof(Todo10AcquisitionUiFieldCases))]
    public async Task Todo10ProfileOwnedAcquisitionUiMutations_SynchronizeDraftWithoutStaleExistingValues(string fieldName)
    {
        var device = ScanDeviceSettings.CreateDefault() with
        {
            Channel1Role = "Blue", Channel2Role = "IR", Channel3Role = "Red", Channel4Role = "Green"
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            attachRuntimeBindings: true, deviceSettings: new StatusDeviceSettings(device));

        switch (fieldName)
        {
            case nameof(ScanFilmAcquisitionSettings.Rows):
                harness.ViewModel.SelectedRows = "333";
                break;
            case nameof(ScanFilmAcquisitionSettings.TargetLinePitchMicrometers):
                harness.ViewModel.MotorDistancePerLineUnit = ScanMotorDistanceText.MicrometersUnit;
                harness.ViewModel.MotorDistancePerLineValue = "12.6";
                break;
            case nameof(ScanFilmAcquisitionSettings.StartingDirectionPositive):
                harness.ViewModel.SelectedStartingDirection = "Forward";
                break;
            case nameof(ScanFilmAcquisitionSettings.WarmUpEnabled):
                harness.ViewModel.IsWarmUpEnabled = false;
                break;
            case nameof(ScanFilmAcquisitionSettings.TransportStrategy):
                harness.ViewModel.IsAlternateMotorDirectionEnabled = true;
                break;
            case nameof(ScanFilmAcquisitionSettings.AcquisitionChannelAssignment):
                foreach (var channel in harness.ViewModel.AcquisitionChannels)
                    channel.IsSelected = channel.Role is "IR" or "Red";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(fieldName), fieldName, null);
        }

        await harness.FlushAsync();

        var acquisition = Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings);
        switch (fieldName)
        {
            case nameof(ScanFilmAcquisitionSettings.Rows):
                Assert.Equal(333, acquisition.Rows);
                break;
            case nameof(ScanFilmAcquisitionSettings.TargetLinePitchMicrometers):
                Assert.Equal(12.6, acquisition.TargetLinePitchMicrometers);
                Assert.Equal("12.6", harness.ViewModel.MotorDistancePerLineValue);
                var roundTrippedDocument = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document);
                var roundTrippedJson = new ScanFilmProfileDocumentService().Serialize(roundTrippedDocument);
                Assert.True(harness.Workspace.StageImport(roundTrippedJson).Staged);
                await harness.Workspace.ApplyStagedImportAsync(CancellationToken.None);
                await harness.FlushAsync();
                Assert.Equal("12.6", harness.ViewModel.MotorDistancePerLineValue);
                Assert.Equal(12.6, Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings).TargetLinePitchMicrometers);
                break;
            case nameof(ScanFilmAcquisitionSettings.StartingDirectionPositive):
                Assert.True(acquisition.StartingDirectionPositive);
                break;
            case nameof(ScanFilmAcquisitionSettings.WarmUpEnabled):
                Assert.False(acquisition.WarmUpEnabled);
                break;
            case nameof(ScanFilmAcquisitionSettings.TransportStrategy):
                Assert.Equal(ScanFilmTransportStrategy.AlternateDirection, acquisition.TransportStrategy);
                break;
            case nameof(ScanFilmAcquisitionSettings.AcquisitionChannelAssignment):
                Assert.Equal(new[] { "Unused", "IR", "Red", "Unused" }, acquisition.AcquisitionChannelAssignment?.Roles);
                Assert.Equal(new[] { false, false, false, false }, acquisition.AcquisitionChannelAssignment?.ReversedFlags);
                Assert.Equal(device.ChannelRoles, new[] { acquisition.Led1ChannelColor, acquisition.Led2ChannelColor,
                    acquisition.Led3ChannelColor, acquisition.Led4ChannelColor });
                break;
        }

    }

    [Fact]
    public async Task Todo10ProfileOwnedAcquisitionTargetLinePitch_DerivedIntervalChangesDoNotAuthorTargetPitchAndExplicitEditsPersist()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        var currentDraft = harness.Workspace.Snapshot.CurrentDraft;
        var nullTargetDraft = new ScanFilmProfileDraft(
            currentDraft.ProfileName,
            currentDraft.SavedAtUtc,
            currentDraft.ChannelProfiles,
            currentDraft.SelectedCalibrationChannel,
            currentDraft.AcquisitionSettings! with { TargetLinePitchMicrometers = null, MotorIntervalNs = 3000 },
            currentDraft.ScanRecipeSettings);
        harness.Workspace.SetCurrentDraft(nullTargetDraft);
        harness.Workspace.MarkExported(Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document));
        await harness.FlushAsync();

        Assert.False(harness.Workspace.Snapshot.IsDirty);
        harness.ViewModel.MotorDistancePerLineUnit = ScanMotorDistanceText.MicrometersUnit;
        harness.ViewModel.MotorIntervalUs = "123456";
        await harness.FlushAsync();

        var derivedAcquisition = Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings);
        Assert.Null(derivedAcquisition.TargetLinePitchMicrometers);
        Assert.NotEmpty(harness.ViewModel.MotorDistancePerLineValue);

        harness.ViewModel.MotorDistancePerLineValue = "12.6";
        await harness.FlushAsync();

        var authoredAcquisition = Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings);
        Assert.Equal(12.6, authoredAcquisition.TargetLinePitchMicrometers);
        Assert.Equal("12.6", harness.ViewModel.MotorDistancePerLineValue);

        harness.ViewModel.SelectedRows = "256";
        await harness.FlushAsync();

        Assert.Equal(12.6, Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings).TargetLinePitchMicrometers);
    }

    [Fact]
    public async Task Todo10ProfileOwnedAcquisitionTargetLinePitch_ImportProjectionPreservesNullDerivedStateAndRestoresExplicitState()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var currentDraft = harness.Workspace.Snapshot.CurrentDraft;
        var nullTargetDraft = new ScanFilmProfileDraft(
            currentDraft.ProfileName,
            currentDraft.SavedAtUtc,
            currentDraft.ChannelProfiles,
            currentDraft.SelectedCalibrationChannel,
            currentDraft.AcquisitionSettings! with { TargetLinePitchMicrometers = null },
            currentDraft.ScanRecipeSettings);
        harness.Workspace.SetCurrentDraft(nullTargetDraft);
        harness.ViewModel.MotorDistancePerLineUnit = ScanMotorDistanceText.MicrometersUnit;
        var service = new ScanFilmProfileDocumentService();
        var defaultDocument = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document);
        var defaultJson = service.Serialize(defaultDocument);

        Assert.True(harness.Workspace.StageImport(defaultJson).Staged);
        await harness.Workspace.ApplyStagedImportAsync(CancellationToken.None);
        await harness.FlushAsync();

        Assert.False(harness.Workspace.Snapshot.IsDirty);
        Assert.Null(Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings).TargetLinePitchMicrometers);

        var explicitDocument = defaultDocument with
        {
            AcquisitionSettings = defaultDocument.AcquisitionSettings! with { TargetLinePitchMicrometers = 12.6, MotorIntervalNs = 3000 }
        };
        var explicitJson = service.Serialize(explicitDocument);

        Assert.True(harness.Workspace.StageImport(explicitJson).Staged);
        await harness.Workspace.ApplyStagedImportAsync(CancellationToken.None);
        await harness.FlushAsync();

        Assert.Equal(12.6, Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings).TargetLinePitchMicrometers);
        Assert.Equal("12.6", harness.ViewModel.MotorDistancePerLineValue);
    }

    [Fact]
    public async Task Todo10ProfileOwnedAcquisitionApply_UsesDeviceSlotsAndProjectsSelectionAndReversalByRole()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "White");

        var currentDraft = harness.Workspace.Snapshot.CurrentDraft;
        var acquisition = currentDraft.AcquisitionSettings! with
        {
            AcquisitionChannelAssignment = new ScanChannelAssignment("Blue", "Unused", "Red", "Unused", false, false, false, false)
        };
        var recipe = new ScanFilmScanRecipeSettings(
            new ScanChannelAssignment("Blue", "White", "Red", "Green", true, false, false, true));
        var updatedDraft = new ScanFilmProfileDraft(
            currentDraft.ProfileName,
            currentDraft.SavedAtUtc,
            currentDraft.ChannelProfiles,
            currentDraft.SelectedCalibrationChannel,
            acquisition,
            recipe);
        harness.Workspace.SetCurrentDraft(updatedDraft);
        await harness.FlushAsync();

        Assert.Equal(new[] { 0, 1, 2, 3 }, harness.ViewModel.AcquisitionChannels.Select(channel => channel.LedIndex));
        Assert.Equal(new[] { "Red", "Green", "Blue", "White" }, harness.ViewModel.AcquisitionChannels.Select(channel => channel.Role));
        Assert.Equal(new[] { true, false, true, false }, harness.ViewModel.AcquisitionChannels.Select(channel => channel.IsSelected));
        Assert.False(harness.ViewModel.IsChannel1Reversed);
        Assert.True(harness.ViewModel.IsChannel2Reversed);
        Assert.True(harness.ViewModel.IsChannel3Reversed);
        Assert.False(harness.ViewModel.IsChannel4Reversed);
        Assert.Same(updatedDraft, harness.Workspace.Snapshot.CurrentDraft);
    }

    [Fact]
    public async Task Todo10ProfileOwnedAcquisitionImportProjection_ResetsOptionalOmissionsAndLeavesPreviewOnlyStateOutOfDraft()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var dirtyPreviewSnapshot = harness.Workspace.Snapshot;

        harness.ViewModel.IsPreviewEnabled = false;
        harness.ViewModel.IsWaterfallEnabled = false;
        harness.ViewModel.IsWhiteLevelPreviewEnabled = false;
        harness.ViewModel.PreviewGamma = "1.7";
        await harness.FlushAsync();

        Assert.True(harness.Workspace.Snapshot.CurrentDraft.HasSameContentAs(dirtyPreviewSnapshot.CurrentDraft));
        Assert.Equal(dirtyPreviewSnapshot.IsDirty, harness.Workspace.Snapshot.IsDirty);

        harness.ViewModel.SelectedRows = "333";
        harness.ViewModel.SelectedScanMotor = "Motor1";
        harness.ViewModel.MotorDistancePerLineUnit = ScanMotorDistanceText.MicrometersUnit;
        harness.ViewModel.MotorDistancePerLineValue = "7250";
        harness.ViewModel.SelectedStartingDirection = "Forward";
        harness.ViewModel.IsWarmUpEnabled = false;
        harness.ViewModel.IsAlternateMotorDirectionEnabled = true;
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = false;
        harness.ViewModel.AcquisitionChannels[0].IsSelected = true;
        harness.ViewModel.AcquisitionChannels[2].IsSelected = true;
        await harness.FlushAsync();

        var imported = new ScanFilmProfileDocumentService().Parse(ReadFixture("minimal-v5.json"));
        Assert.True(imported.CanApply);
        Assert.True(harness.Workspace.StageImport(ReadFixture("minimal-v5.json")).Staged);
        await harness.Workspace.ApplyStagedImportAsync(CancellationToken.None);
        await harness.FlushAsync();

        var defaults = ScanFilmAcquisitionSettings.CreateDefault();
        var acquisition = Assert.IsType<ScanFilmAcquisitionSettings>(harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings);
        Assert.Equal(defaults.Rows, acquisition.Rows);
        Assert.Equal(defaults.ScanMotorId, acquisition.ScanMotorId);
        Assert.Equal(defaults.TargetLinePitchMicrometers, acquisition.TargetLinePitchMicrometers);
        Assert.Equal(defaults.StartingDirectionPositive, acquisition.StartingDirectionPositive);
        Assert.Equal(defaults.WarmUpEnabled, acquisition.WarmUpEnabled);
        Assert.Equal(defaults.TransportStrategy, acquisition.TransportStrategy);
        Assert.Equal(defaults.AcquisitionChannelAssignment, acquisition.AcquisitionChannelAssignment);
        Assert.Equal(defaults.Rows.ToString(CultureInfo.InvariantCulture), harness.ViewModel.SelectedRows);
        Assert.Equal("Motor2", harness.ViewModel.SelectedScanMotor);
        Assert.Equal("Forward", harness.ViewModel.SelectedStartingDirection);
        Assert.False(harness.ViewModel.IsWarmUpEnabled);
        Assert.True(harness.ViewModel.IsAlternateMotorDirectionEnabled);
        Assert.Equal(defaults.Rows, int.Parse(harness.ViewModel.SelectedRows, CultureInfo.InvariantCulture));
        Assert.Equal(4, harness.ViewModel.AcquisitionChannels.Count(channel => channel.IsSelected));
        Assert.False(harness.Workspace.Snapshot.IsDirty);
    }

    [Fact]
    public async Task CaptureMode_DefaultTransportAndComputedProjectionsUseOneAuthoritativeSessionMode()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        Assert.Equal("Transport", GetCaptureModeName(harness.ViewModel));
        Assert.False(harness.ViewModel.IsContinuousScanEnabled);
        Assert.True(harness.ViewModel.IsScanMotorTransportEnabled);

        SetCaptureModeByName(harness.ViewModel, "Continuous");
        await harness.FlushAsync();

        Assert.True(harness.ViewModel.IsContinuousScanEnabled);
        Assert.False(harness.ViewModel.IsScanMotorTransportEnabled);

        SetCaptureModeByName(harness.ViewModel, "Single");
        await harness.FlushAsync();

        Assert.False(harness.ViewModel.IsContinuousScanEnabled);
        Assert.False(harness.ViewModel.IsScanMotorTransportEnabled);
    }

    [Fact]
    public async Task CaptureMode_GivenContinuousAndMultipleChannels_WhenStartRequested_ThenRetainsModeAndRejectsBeforeIo()
    {
        var startScanCalls = 0;
        var session = new StatusSession(
            isConnected: true,
            startScan: (_, _, _) =>
            {
                startScanCalls++;
                return Task.FromResult(new ScanStartResult(false, "unexpected scan", null));
            });
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var workflow = new StatusWorkflow();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, scanSession: session, sessionCoordinator: coordinator, workflow: workflow);
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = false;
        harness.ViewModel.AcquisitionChannels[0].IsSelected = true;
        harness.ViewModel.AcquisitionChannels[1].IsSelected = true;
        SetCaptureModeByName(harness.ViewModel, "Continuous");
        await harness.FlushAsync();

        Assert.False(harness.ViewModel.StartScanCommand.CanExecute(null));
        Assert.Equal("Continuous", GetCaptureModeName(harness.ViewModel));
        Assert.Equal("ScanDebug_Runtime_ErrorContinuousRequiresSingleChannel".GetLocalized(), harness.ViewModel.StartDisabledReasonText);

        await InvokeStartScanAsync(harness.ViewModel);
        await harness.FlushAsync();

        Assert.Equal("Continuous", GetCaptureModeName(harness.ViewModel));
        Assert.Equal("ScanDebug_Runtime_ErrorContinuousRequiresSingleChannel".GetLocalized(), harness.ViewModel.StatusText);
        Assert.Equal(0, workflow.ExecuteCount);
        Assert.Equal(0, coordinator.RunConnectedSessionStateCallCount);
        Assert.Equal(0, startScanCalls);
    }

    [Fact]
    public async Task PrototypeTrialSampling_DefaultFollowsGreenEditorWithoutChangingFormalPlan()
    {
        ScanWorkflowRequest? request = null;
        var workflow = new StatusWorkflow((next, _, _) =>
        {
            request = next;
            return Task.FromResult(new ScanWorkflowResult(next.Rows, [], 0, 0, 1_000, 100_000));
        });
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        await harness.SelectChannelAsync("Green");
        await SetValidParameterInputsAsync(harness, "48");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        var vm = harness.ViewModel;
        var draft = harness.Workspace.Snapshot.CurrentDraft;
        var formalRows = vm.SelectedRows;
        var formalMode = vm.SelectedCaptureMode;
        var formalChannels = vm.AcquisitionChannels.Where(channel => channel.IsSelected).Select(channel => channel.Role).ToArray();
        var formalMultiChannel = vm.IsMultiChannelScanEnabled;
        var wasWorkspaceDirty = harness.Workspace.Snapshot.IsDirty;
        var hadUnsavedChanges = vm.HasUnsavedProfileChanges;

        vm.TrialRows = "64";
        vm.TrialCaptureMode = ScanDebugCaptureMode.Single;
        Assert.Equal(0, vm.TrialTargetModeIndex);
        Assert.False(vm.TrialSkipIllumination);
        Assert.False(vm.TrialSkipMotor);
        Assert.Same(draft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.NotNull(request);
        Assert.Equal(64, request.Rows);
        Assert.Equal(["Unused", "Green", "Unused", "Unused"], request.PassChannelRoles);
        Assert.False(request.EnableMotorTransport);
        Assert.True(request.EnableLedAutoControl);
        Assert.True(draft.HasSameContentAs(harness.Workspace.Snapshot.CurrentDraft));
        Assert.Equal(wasWorkspaceDirty, harness.Workspace.Snapshot.IsDirty);
        Assert.Equal(hadUnsavedChanges, vm.HasUnsavedProfileChanges);
        Assert.Equal(formalMultiChannel, vm.IsMultiChannelScanEnabled);
        Assert.Equal(formalRows, vm.SelectedRows);
        Assert.Equal(formalMode, vm.SelectedCaptureMode);
        Assert.Equal(formalChannels, vm.AcquisitionChannels.Where(channel => channel.IsSelected).Select(channel => channel.Role));
        Assert.True(vm.CanEditTrialSampling);
        Assert.Null(ReadPrivateField<object>(vm, "_trialCaptureContext"));
    }

    [Fact]
    public async Task PrototypeTrialSampling_TransportUsesPlanMechanicsWithIndependentRowsAndMode()
    {
        ScanWorkflowRequest? request = null;
        var workflow = new StatusWorkflow((next, _, _) =>
        {
            request = next;
            return Task.FromResult(new ScanWorkflowResult(next.Rows, [], 0, 0, next.ExposureTicks, next.SysClockKhz));
        });
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        var vm = harness.ViewModel;
        Assert.Contains(ScanDebugCaptureMode.Transport, vm.TrialCaptureModeOptions);
        vm.TrialCaptureMode = ScanDebugCaptureMode.Transport;
        vm.TrialRows = "64";
        vm.MotorDistancePerLineUnit = ScanMotorDistanceText.MicrometersUnit;
        vm.MotorDistancePerLineValue = "invalid";
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.Null(request);

        vm.MotorDistancePerLineValue = "2.5";
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.Null(request);

        // One motor step per line at this pitch needs an interval representable in whole microseconds.
        // At 51.827 MHz, 1,000 exposure ticks give a 1,000 µs line and step interval.
        await SetValidParameterInputsAsync(harness, "51.827");
        InvokeSetDeviceTimingState(vm, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        vm.IsAlternateMotorDirectionEnabled = false;
        await harness.FlushAsync();
        var before = harness.Workspace.Snapshot.CurrentDraft;
        var interval = vm.MotorIntervalUs;
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null), vm.TrialSamplingValidationText);
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.NotNull(request);
        Assert.True(request.EnableMotorTransport);
        Assert.Equal(1_000_000u, request.MotorIntervalNs);
        Assert.Equal(2.5, request.LinePitchInput!.TargetLinePitchMicrometers);
        Assert.Equal(64, request.Rows);
        Assert.Equal("512", vm.SelectedRows);
        Assert.Equal(ScanDebugCaptureMode.Single, vm.SelectedCaptureMode);
        Assert.Equal(interval, vm.MotorIntervalUs);
        Assert.True(before.HasSameContentAs(harness.Workspace.Snapshot.CurrentDraft));

        vm.TrialSkipIllumination = true;
        request = null;
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.NotNull(request);
        Assert.True(request.EnableMotorTransport);
        Assert.False(request.EnableLedAutoControl);
        Assert.Equal(2.5, request.LinePitchInput!.TargetLinePitchMicrometers);

        vm.TrialSkipMotor = true;
        Assert.Equal(ScanDebugCaptureMode.Transport, vm.TrialCaptureMode);
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.Equal(2, workflow.ExecuteCount);
    }

    [Fact]
    public async Task PrototypeTrialSampling_ExplicitRedBlueRemainsSelectedAfterEditorChangesToGreen()
    {
        ScanWorkflowRequest? request = null;
        var workflow = new StatusWorkflow((next, _, _) =>
        {
            request = next;
            return Task.FromResult(new ScanWorkflowResult(next.Rows, [], 0, 0, 1_000, 100_000));
        });
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        var vm = harness.ViewModel;
        vm.TrialTargetModeIndex = 1;
        foreach (var channel in vm.TrialChannels)
            channel.IsSelected = channel.Role is "Red" or "Blue";
        await harness.SelectChannelAsync("Green");
        await SetValidParameterInputsAsync(harness, "48");
        InvokeSetDeviceTimingState(vm, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        var draft = harness.Workspace.Snapshot.CurrentDraft;
        var wasWorkspaceDirty = harness.Workspace.Snapshot.IsDirty;
        var hadUnsavedChanges = vm.HasUnsavedProfileChanges;
        var formalMultiChannel = vm.IsMultiChannelScanEnabled;
        vm.TrialRows = "32";
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null));

        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.NotNull(request);
        Assert.Equal(["Red", "Unused", "Blue", "Unused"], request.PassChannelRoles);
        Assert.Equal("Green", vm.SelectedCalibrationChannel);
        Assert.Equal(["Red", "Blue"], vm.TrialChannels.Where(channel => channel.IsSelected).Select(channel => channel.Role));
        Assert.True(draft.HasSameContentAs(harness.Workspace.Snapshot.CurrentDraft));
        Assert.Equal(wasWorkspaceDirty, harness.Workspace.Snapshot.IsDirty);
        Assert.Equal(hadUnsavedChanges, vm.HasUnsavedProfileChanges);
        Assert.Equal(formalMultiChannel, vm.IsMultiChannelScanEnabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrototypeTrialSampling_StopClearsTemporaryContextAndCanStartAgain(bool skipPeripherals)
    {
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var workflow = new StatusWorkflow(async (request, _, cancellationToken) =>
        {
            if (++calls == 1)
            {
                entered.TrySetResult(null);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return new ScanWorkflowResult(request.Rows, [], 0, 0, 1_000, 100_000);
        });
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        var vm = harness.ViewModel;
        var draft = harness.Workspace.Snapshot.CurrentDraft;
        var wasWorkspaceDirty = harness.Workspace.Snapshot.IsDirty;
        var hadUnsavedChanges = vm.HasUnsavedProfileChanges;
        var formalMultiChannel = vm.IsMultiChannelScanEnabled;
        var formalRows = vm.SelectedRows;
        var formalMode = vm.SelectedCaptureMode;
        var formalChannels = vm.AcquisitionChannels.Where(channel => channel.IsSelected).Select(channel => channel.Role).ToArray();
        vm.TrialCaptureMode = ScanDebugCaptureMode.Continuous;
        vm.TrialSkipIllumination = skipPeripherals;
        vm.TrialSkipMotor = skipPeripherals;
        if (skipPeripherals)
            await vm.RefreshMotionCommand.ExecuteAsync(null);
        vm.IsRunning = true;
        Assert.False(vm.StopTrialSampleCommand.CanExecute(null));
        Assert.Equal(Visibility.Collapsed, vm.TrialStopVisibility);
        vm.IsRunning = false;
        Assert.False(vm.StopTrialSampleCommand.CanExecute(null));
        var sampling = vm.StartTrialSampleCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsRunning);
        Assert.False(vm.CanEditTrialSampling);
        vm.TrialSkipIllumination = !skipPeripherals;
        vm.TrialSkipMotor = !skipPeripherals;
        Assert.Equal(skipPeripherals, vm.TrialSkipIllumination);
        Assert.Equal(skipPeripherals, vm.TrialSkipMotor);
        Assert.True(vm.StopActiveWorkbenchOperationCommand.CanExecute(null));

        Assert.True(vm.StopTrialSampleCommand.CanExecute(null));
        Assert.Equal(Visibility.Visible, vm.TrialStopVisibility);
        await vm.StopTrialSampleCommand.ExecuteAsync(null);
        await sampling.WaitAsync(TimeSpan.FromSeconds(5));
        await harness.FlushAsync();

        Assert.False(vm.IsRunning);
        Assert.False(vm.StopTrialSampleCommand.CanExecute(null));
        Assert.True(vm.CanEditTrialSampling);
        Assert.Null(ReadPrivateField<object>(vm, "_trialCaptureContext"));
        Assert.True(draft.HasSameContentAs(harness.Workspace.Snapshot.CurrentDraft));
        Assert.Equal(wasWorkspaceDirty, harness.Workspace.Snapshot.IsDirty);
        Assert.Equal(hadUnsavedChanges, vm.HasUnsavedProfileChanges);
        Assert.Equal(formalMultiChannel, vm.IsMultiChannelScanEnabled);
        Assert.Equal(formalRows, vm.SelectedRows);
        Assert.Equal(formalMode, vm.SelectedCaptureMode);
        Assert.Equal(formalChannels, vm.AcquisitionChannels.Where(channel => channel.IsSelected).Select(channel => channel.Role));
        vm.TrialCaptureMode = ScanDebugCaptureMode.Single;
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal(2, calls);
        Assert.True(draft.HasSameContentAs(harness.Workspace.Snapshot.CurrentDraft));
        Assert.Equal(wasWorkspaceDirty, harness.Workspace.Snapshot.IsDirty);
        Assert.Equal(hadUnsavedChanges, vm.HasUnsavedProfileChanges);
        Assert.Equal(formalMultiChannel, vm.IsMultiChannelScanEnabled);
    }

    [Fact]
    public async Task PrototypeTrialSampling_NavigatingAwayPreservesCaptureAndWorkspaceHost()
    {
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captureToken = default;
        var workflow = new StatusWorkflow(async (request, _, cancellationToken) =>
        {
            captureToken = cancellationToken;
            entered.TrySetResult(null);
            await release.Task.WaitAsync(cancellationToken);
            return new ScanWorkflowResult(request.Rows, [], 0, 0, 1_000, 100_000);
        });
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        var vm = harness.ViewModel;
        var owner = vm.ReservePageActivation();
        Assert.True(vm.AttachRuntimeBindingsForPage(owner));
        var sampling = vm.StartTrialSampleCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        vm.InvalidatePageActivation(owner);
        await vm.DeactivateForPageAsync(owner);

        Assert.True(vm.IsRunning);
        Assert.False(captureToken.IsCancellationRequested);
        Assert.True(ReadPrivateField<bool>(vm, "_areRuntimeBindingsAttached"));
        Assert.True(ReadPrivateField<bool>(vm, "_isFilmProfileWorkspaceSubscribed"));
        release.TrySetResult(null);
        await sampling.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(ReadPrivateField<object>(vm, "_trialCaptureContext"));
        await vm.CleanupAsync();
        Assert.False(ReadPrivateField<bool>(vm, "_areRuntimeBindingsAttached"));
        Assert.False(ReadPrivateField<bool>(vm, "_isFilmProfileWorkspaceSubscribed"));
    }

    [Fact]
    public async Task PrototypeTrialSampling_ContinuousWithMultipleChannelsAndOverflowRowsRejectBeforeIo()
    {
        var workflow = new StatusWorkflow();
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        var vm = harness.ViewModel;
        vm.TrialTargetModeIndex = 1;
        foreach (var channel in vm.TrialChannels)
            channel.IsSelected = channel.Role is "Red" or "Blue";
        vm.TrialCaptureMode = ScanDebugCaptureMode.Continuous;
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        vm.TrialCaptureMode = ScanDebugCaptureMode.Single;
        vm.TrialRows = "2147483648";
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        vm.TrialRows = int.MaxValue.ToString(CultureInfo.InvariantCulture);
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.Equal(0, workflow.ExecuteCount);
        Assert.Null(ReadPrivateField<object>(vm, "_trialCaptureContext"));
        Assert.True(vm.CanEditTrialSampling);
    }

    [Fact]
    public async Task PrototypeWorkbench_RevertSavedConfigurationRestoresInvalidEditorText()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        harness.FilmProfileFiles.ExportSucceeds = true;
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        var savedRows = harness.ViewModel.SelectedRows;
        var savedProfile = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.LastSavedDocument);
        harness.ViewModel.SelectedRows = "unfinished row input";
        Assert.True(harness.ViewModel.HasUnsavedProfileChanges);
        Assert.True(harness.ViewModel.HasUnpublishedWorkbenchInput);
        Assert.True(harness.ViewModel.RevertFilmProfileChangesCommand.CanExecute(null));

        await harness.ViewModel.RevertFilmProfileChangesCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(savedRows, harness.ViewModel.SelectedRows);
        Assert.False(harness.ViewModel.HasUnpublishedWorkbenchInput);
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
        Assert.True(ScanFilmProfileDraft.FromDocument(savedProfile).Draft.HasSameContentAs(harness.Workspace.Snapshot.CurrentDraft));
    }

    [Theory]
    [InlineData("Red")]
    [InlineData("White")]
    public async Task TrialSkipIllumination_CapturesOneUnmappedProfileWithoutDependingOnLedInputs(string role)
    {
        ScanWorkflowRequest? request = null;
        var workflow = new StatusWorkflow((next, _, _) =>
        {
            request = next;
            return Task.FromResult(new ScanWorkflowResult(next.Rows, [], 0, 0, next.ExposureTicks, next.SysClockKhz));
        });
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        var vm = harness.ViewModel;
        if (role == "Red")
            await ConfigureDeviceChannelRolesAsync(harness, "White", "Green", "Blue", "IR");
        await harness.SelectChannelAsync(role);
        await SetValidParameterInputsAsync(harness, "48");
        InvokeSetDeviceTimingState(vm, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));

        vm.Led1Level = "invalid";
        vm.TrialSkipIllumination = true;
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null), vm.TrialSamplingValidationText);
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.NotNull(request);
        Assert.Equal(role, Assert.Single(request.PassChannelRoles.Where(item => item != "Unused")));
        Assert.False(request.EnableLedAutoControl);
        Assert.Null(request.AcquisitionSettings);

        vm.TrialTargetModeIndex = 1;
        foreach (var channel in vm.TrialChannels)
            channel.IsSelected = channel.Role is "Red" or "Green";
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.Equal(1, workflow.ExecuteCount);
    }

    [Fact]
    public async Task TrialSkipMotor_AllowsAnUnavailableMotorButPreservesCaptureAndStopGuards()
    {
        ScanWorkflowRequest? request = null;
        var workflow = new StatusWorkflow((next, _, _) =>
        {
            request = next;
            return Task.FromResult(new ScanWorkflowResult(next.Rows, [], 0, 0, next.ExposureTicks, next.SysClockKhz));
        });
        var harness = await CreatePrototypeTrialHarnessAsync(workflow);
        var vm = harness.ViewModel;
        await vm.RefreshMotionCommand.ExecuteAsync(null);
        Assert.True(vm.IsMotionStateReadRequired);
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        vm.TrialSkipMotor = true;
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.NotNull(request);
        Assert.False(request.EnableMotorTransport);
        Assert.True(request.EnableLedAutoControl);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.True(vm.IsMotionStateReadRequired);

        vm.TrialSkipIllumination = true;
        vm.IsApplyingParameters = true;
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        vm.IsApplyingParameters = false;
        InvokeSetDeviceTimingState(vm, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red"]));
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        InvokeSetDeviceTimingState(vm, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        Assert.True(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StopMotorCommand.ExecuteAsync("1");
        await vm.RefreshMotionCommand.ExecuteAsync(null);
        Assert.False(vm.StartTrialSampleCommand.CanExecute(null));
        await vm.StartTrialSampleCommand.ExecuteAsync(null);
        Assert.Equal(1, workflow.ExecuteCount);
    }

    private static async Task<StatusHarness> CreatePrototypeTrialHarnessAsync(StatusWorkflow workflow,
        StatusChannelImages? channelImages = null, StatusPreviewPresenter? previewPresenter = null)
    {
        var profiles = CreateKnownRoleProfiles();
        var harness = await StatusHarness.CreateAsync(profiles, CreateDraft(profiles, "Red"),
            attachRuntimeBindings: true, connected: true, workflow: workflow,
            channelImages: channelImages, previewPresenter: previewPresenter);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "48");
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = channel.Role is "Red" or "Blue";
        harness.ViewModel.SelectedRows = "512";
        SetCaptureModeByName(harness.ViewModel, "Single");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        await harness.FlushAsync();
        return harness;
    }

    [Fact]
    public async Task CaptureMode_GivenSingleWithMultipleChannels_WhenStarted_ThenWorkflowRunsWithoutMotorTransport()
    {
        ScanWorkflowRequest? capturedRequest = null;
        var workflow = new StatusWorkflow((request, _, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(new ScanWorkflowResult(1, [], 0, 0, 1_000, 100_000));
        });
        var harness = await StatusHarness.CreateAsync(CreateKnownRoleProfiles(), null, connected: true, workflow: workflow);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = false;
        harness.ViewModel.AcquisitionChannels[0].IsSelected = true;
        harness.ViewModel.AcquisitionChannels[2].IsSelected = true;
        SetCaptureModeByName(harness.ViewModel, "Single");
        harness.ViewModel.TrialSkipIllumination = true;
        harness.ViewModel.TrialSkipMotor = true;
        await harness.FlushAsync();

        Assert.True(harness.ViewModel.StartScanCommand.CanExecute(null));
        await harness.ViewModel.StartScanCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.NotNull(capturedRequest);
        Assert.True(capturedRequest.EnableLedAutoControl);
        Assert.False(capturedRequest.EnableMotorTransport);
        Assert.Null(capturedRequest.LinePitchInput);
        Assert.Equal(["Red", "Unused", "Blue", "Unused"], capturedRequest.PassChannelRoles);
    }

    private static async Task ConfigureDeviceChannelRolesAsync(StatusHarness harness, params string[] roles)
    {
        var deviceSettings = ReadPrivateField<IScanDeviceSettingsService>(harness.ViewModel, "_deviceSettings");
        Assert.NotNull(deviceSettings);
        await deviceSettings.SetSettingsAsync(new ScanDeviceSettings(
            ScanMotorMechanicalSettings.CreateDefault(),
            ScanMotorMechanicalSettings.CreateDefault(),
            ScanMotorMechanicalSettings.CreateDefault(),
            roles[0],
            roles[1],
            roles[2],
            roles[3]));
        await harness.ViewModel.RefreshDeviceSettingsBindingsAsync();
        await harness.FlushAsync();
    }

    private static async Task CopyCalibrationAsync(StatusHarness harness, string sourceRole, string targetRole)
    {
        await harness.SelectChannelAsync(targetRole);
        harness.ViewModel.SelectedCalibrationCopySourceChannel = sourceRole;
        Assert.True(harness.ViewModel.CopyCalibrationProfileFromChannelCommand.CanExecute(null));
        harness.ViewModel.CopyCalibrationProfileFromChannelCommand.Execute(null);
        await harness.FlushAsync();
    }

    private static Task<StatusHarness> CreateAttachedHarnessAsync(
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile> persistedProfiles,
        ScanFilmProfileDraft? currentDraft,
        StatusAutoCalibration? autoCalibration = null,
        ushort? previewSample = null,
        bool connected = false,
        IScanDeviceSettingsService? deviceSettings = null)
        => StatusHarness.CreateAsync(
            persistedProfiles,
            currentDraft,
            attachRuntimeBindings: true,
            autoCalibration: autoCalibration,
            previewSample: previewSample,
            connected: connected,
            deviceSettings: deviceSettings);

    private static StatusDeviceSettings CreateFullV6DeviceSettings()
        // Save/check/handoff tests need a device that can acquire the fixture's IR role.
        // The original fixture and default device remain available for missing-role tests.
        => new(ScanDeviceSettings.CreateDefault() with
        {
            Channel1Role = "IR", Channel2Role = "Blue", Channel3Role = "White", Channel4Role = "Red"
        });

    private static async Task PrepareTodo15CandidateAsync(StatusHarness harness, StatusSessionCoordinator coordinator)
    {
        coordinator.NotifySnapshotChanged();
        await harness.FlushAsync();
        await SetValidParameterInputsAsync(harness, "48");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
    }

    private static CalibrationChannelStatusKind GetStatus(ScanDebugViewModel viewModel, string role)
        => Assert.Single(viewModel.CalibrationChannelItems, channel => string.Equals(channel.Role, role, StringComparison.OrdinalIgnoreCase)).StatusKind;

    private static void AssertCurrentParameters(ScanDebugViewModel viewModel, ScanParameterSnapshot expected)
    {
        Assert.Equal(expected.ExposureTicks.ToString(CultureInfo.InvariantCulture), viewModel.ExposureTicks);
        Assert.Equal(expected.Adc1Offset.ToString(CultureInfo.InvariantCulture), viewModel.Adc1Offset);
        Assert.Equal(expected.Adc1Gain.ToString(CultureInfo.InvariantCulture), viewModel.Adc1Gain);
        Assert.Equal(expected.Adc2Offset.ToString(CultureInfo.InvariantCulture), viewModel.Adc2Offset);
        Assert.Equal(expected.Adc2Gain.ToString(CultureInfo.InvariantCulture), viewModel.Adc2Gain);
        Assert.Equal(expected.SysClockKhz.ToString(CultureInfo.InvariantCulture), viewModel.SysClockKhz);
    }

    private static async Task ClearCurrentEditorAsync(StatusHarness harness)
    {
        harness.ViewModel.ExposureTicks = string.Empty;
        harness.ViewModel.Adc1Offset = string.Empty;
        harness.ViewModel.Adc1Gain = string.Empty;
        harness.ViewModel.Adc2Offset = string.Empty;
        harness.ViewModel.Adc2Gain = string.Empty;
        harness.ViewModel.SysClockKhz = string.Empty;
        harness.ViewModel.RoiStartInput = string.Empty;
        harness.ViewModel.RoiEndInput = string.Empty;
        await harness.FlushAsync();
    }

    private static void AssertStatus(ScanDebugViewModel viewModel, string role, CalibrationChannelStatusKind expectedKind)
    {
        var item = Assert.Single(viewModel.CalibrationChannelItems, channel => string.Equals(channel.Role, role, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(expectedKind, item.StatusKind);
        Assert.Equal(GetExpectedStatusText(expectedKind), item.StatusText);
    }

    private static string GetExpectedStatusText(CalibrationChannelStatusKind statusKind)
        => statusKind switch
        {
            CalibrationChannelStatusKind.Saved => "ScanDebug_Runtime_ChannelStatusSaved".GetLocalized(),
            CalibrationChannelStatusKind.Modified => "ScanDebug_Runtime_ChannelStatusModified".GetLocalized(),
            CalibrationChannelStatusKind.Invalid => "ScanDebug_Runtime_ChannelStatusInvalid".GetLocalized(),
            CalibrationChannelStatusKind.Missing => "ScanDebug_Runtime_ChannelStatusMissing".GetLocalized(),
            CalibrationChannelStatusKind.CopiedUnverified => "ScanDebug_Runtime_ChannelStatusCopiedUnverified".GetLocalized(),
            _ => throw new ArgumentOutOfRangeException(nameof(statusKind), statusKind, null)
        };

    private static ScanFilmProfileDraft CreateDraft(
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile> profiles,
        string selectedChannel)
        => new(
            "Status ownership",
            DateTimeOffset.UnixEpoch,
            profiles,
            selectedChannel,
            ScanFilmAcquisitionSettings.CreateDefault(),
            null);

    private static ScanFilmProfileDraft CreateFixtureDraft(string fileName)
        => ScanFilmProfileDraft.FromDocument(Assert.IsType<ScanFilmParameterProfileSet>(new ScanFilmProfileDocumentService().Parse(ReadFixture(fileName)).Document)).Draft;

    private static string ReadFixture(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "FilmProfile", fileName);
        Assert.True(File.Exists(path), $"Expected copied fixture at '{path}'.");
        return File.ReadAllText(path);
    }

    [Fact]
    public async Task StreamingWorkflowPreview_UsesServiceRowsMetadataForSparseActivePassesAndClearsOnFinalResult()
    {
        var firstSnapshotQueued = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecondSnapshot = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSnapshotQueued = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFinalResult = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var roles = new[] { "Unused", "Blue", "Unused", "IR" };
        var profiles = new[]
        {
            new ScanParameterSnapshot(0, 0, 0, 0, 0, 100_000),
            new ScanParameterSnapshot(1_000, 0, 0, 0, 0, 100_000),
            new ScanParameterSnapshot(0, 0, 0, 0, 0, 100_000),
            new ScanParameterSnapshot(1_000, 0, 0, 0, 0, 50_000)
        };
        var finalResult = new ScanWorkflowResult(
            2,
            new[]
            {
                new ScanPassCapture(2, 1, true, 2, 101, new byte[ScanDebugConstants.BytesPerLine * 2]),
                new ScanPassCapture(4, 3, false, 2, 202, new byte[ScanDebugConstants.BytesPerLine * 2])
            },
            101,
            111_111,
            1_000,
            100_000);
        var workflow = new StatusWorkflow(async (_, onRowsAvailable, ct) =>
        {
            onRowsAvailable!(new ScanWorkflowRowsAvailable(
                1, 2, 1, 1, true, "Blue", new byte[ScanDebugConstants.BytesPerLine * 2], 2, 101, 111_111));
            firstSnapshotQueued.TrySetResult(null);
            await releaseSecondSnapshot.Task.WaitAsync(ct);
            onRowsAvailable!(new ScanWorkflowRowsAvailable(
                2, 2, 3, 3, false, "IR", new byte[ScanDebugConstants.BytesPerLine * 2], 2, 202, 222_222));
            secondSnapshotQueued.TrySetResult(null);
            await releaseFinalResult.Task.WaitAsync(ct);
            return finalResult;
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;
        var request = new ScanWorkflowRequest(
            2,
            false,
            [0, 0, 0, 0],
            roles,
            profiles,
            0,
            999_999,
            true,
            true,
            1_000,
            100_000,
            EnableMotorTransport: true,
            EnableLedAutoControl: false,
            LinePitchInput: new ScanWorkflowLinePitchInput(
                5.0,
                new ScanMotorMechanicalSettings(200, 16, 8.0),
                ScanDebugConstants.MotionMinIntervalNs,
                [null, null, null, null]));

        var workflowTask = InvokeRunWorkflowScanAsync(harness.ViewModel, request);
        await firstSnapshotQueued.Task;
        await harness.FlushAsync();

        var firstPreview = Assert.Single(channelImages.PartialResults);
        Assert.Equal(111_111u, firstPreview.MotorIntervalNs);
        Assert.Equal(101u, firstPreview.ComputedMotorStepsPerPass);
        Assert.Equal((true, 101u), (firstPreview.Passes[1].DirectionPositive, firstPreview.Passes[1].MotorSteps));
        Assert.Equal((false, 0u), (firstPreview.Passes[3].DirectionPositive, firstPreview.Passes[3].MotorSteps));

        releaseSecondSnapshot.TrySetResult(null);
        await secondSnapshotQueued.Task;
        InvokeApplyStreamingPreviewFrame(harness.ViewModel);
        await harness.FlushAsync();

        var secondPreview = channelImages.PartialResults.Last();
        Assert.Equal(111_111u, secondPreview.MotorIntervalNs);
        Assert.Equal(101u, secondPreview.ComputedMotorStepsPerPass);
        Assert.Equal((true, 101u), (secondPreview.Passes[1].DirectionPositive, secondPreview.Passes[1].MotorSteps));
        Assert.Equal((false, 202u), (secondPreview.Passes[3].DirectionPositive, secondPreview.Passes[3].MotorSteps));

        releaseFinalResult.TrySetResult(null);
        await workflowTask;
        await harness.FlushAsync();

        Assert.Null(ReadPrivateField<ScanWorkflowResult>(harness.ViewModel, "_streamingWorkflowPreviewResult"));
        Assert.Same(finalResult, ReadPrivateField<ScanWorkflowResult>(harness.ViewModel, "_lastWorkflowResult"));
    }

    [Fact]
    public async Task StreamingWorkflowPreview_QueuedApplyReleasedAfterFinalHandoff_DoesNotClearFinalResult()
    {
        var finalResult = CreateStreamingPreviewFinalResult();
        var workflow = new StatusWorkflow((_, onRowsAvailable, _) =>
        {
            onRowsAvailable!(CreateStreamingPreviewSnapshot());
            return Task.FromResult(finalResult);
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;

        var workflowTask = InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        await harness.Dispatcher.WaitForPendingAsync();
        await workflowTask;

        Assert.Same(finalResult, ReadPrivateField<ScanWorkflowResult>(harness.ViewModel, "_lastWorkflowResult"));
        harness.Dispatcher.DrainAll();

        AssertNoStreamingPreview(harness.ViewModel, channelImages, finalResult);
    }

    [Fact]
    public async Task StreamingWorkflowPreview_CallbackAfterFinalHandoff_DoesNotResurrectStreamingState()
    {
        ScanWorkflowRowsAvailableHandler? lateCallback = null;
        var finalResult = CreateStreamingPreviewFinalResult();
        var workflow = new StatusWorkflow((_, onRowsAvailable, _) =>
        {
            lateCallback = onRowsAvailable;
            return Task.FromResult(finalResult);
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        lateCallback!(CreateStreamingPreviewSnapshot());
        harness.Dispatcher.DrainAll();

        AssertNoStreamingPreview(harness.ViewModel, channelImages, finalResult);
    }

    [Fact]
    public async Task StreamingWorkflowPreview_CallbackAfterSuccessfulNoDataResult_DoesNotResurrectStreamingState()
    {
        ScanWorkflowRowsAvailableHandler? lateCallback = null;
        var noDataResult = new ScanWorkflowResult(1, [], 0, 0, 1_000, 100_000);
        var workflow = new StatusWorkflow((_, onRowsAvailable, _) =>
        {
            lateCallback = onRowsAvailable;
            return Task.FromResult(noDataResult);
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        lateCallback!(CreateStreamingPreviewSnapshot());
        harness.Dispatcher.DrainAll();

        AssertNoStreamingPreview(harness.ViewModel, channelImages, finalResult: null);
    }

    [Fact]
    public async Task StreamingWorkflowPreview_AppliedPartialThenSuccessfulNoData_ClearsStateAndIgnoresRetainedCallback()
    {
        ScanWorkflowRowsAvailableHandler? retainedCallback = null;
        var releaseNoDataResult = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workflow = new StatusWorkflow(async (_, onRowsAvailable, ct) =>
        {
            retainedCallback = onRowsAvailable;
            onRowsAvailable!(CreateStreamingPreviewSnapshot());
            await releaseNoDataResult.Task.WaitAsync(ct);
            return new ScanWorkflowResult(1, [], 0, 0, 1_000, 100_000);
        });
        var previewPresenter = new StatusPreviewPresenter();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, previewPresenter: previewPresenter);
        harness.ViewModel.IsPreviewEnabled = true;

        var workflowTask = InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        await harness.Dispatcher.WaitForPendingAsync();
        harness.Dispatcher.DrainAll();

        Assert.NotNull(ReadPrivateField<ScanWorkflowResult>(harness.ViewModel, "_streamingWorkflowPreviewResult"));
        Assert.NotNull(ReadPrivateField<ScanChannelAssignment>(harness.ViewModel, "_streamingWorkflowPreviewAssignment"));
        var completedRows = Assert.Single(ReadPrivateField<Dictionary<int, int>>(harness.ViewModel, "_streamingWorkflowPreviewCompletedRowsByPassIndex")!);
        Assert.Equal(0, completedRows.Key);
        Assert.Equal(1, completedRows.Value);
        Assert.Single(previewPresenter.RenderedBuffers);

        releaseNoDataResult.TrySetResult(null);
        await workflowTask;

        Assert.Null(ReadPrivateField<ScanWorkflowResult>(harness.ViewModel, "_streamingWorkflowPreviewResult"));
        Assert.Null(ReadPrivateField<ScanChannelAssignment>(harness.ViewModel, "_streamingWorkflowPreviewAssignment"));
        Assert.Null(ReadPrivateField<Dictionary<int, int>>(harness.ViewModel, "_streamingWorkflowPreviewCompletedRowsByPassIndex"));
        var renderedBufferCount = previewPresenter.RenderedBuffers.Count;
        retainedCallback!(CreateStreamingPreviewSnapshot());
        harness.Dispatcher.DrainAll();

        Assert.Equal(renderedBufferCount, previewPresenter.RenderedBuffers.Count);
        Assert.False(ReadPrivateField<bool>(harness.ViewModel, "_isStreamingPreviewActive"));
    }

    [Fact]
    public async Task StreamingWorkflowPreview_PreviousGenerationCallbackAfterNewScanBegins_DoesNotRenderStaleData()
    {
        ScanWorkflowRowsAvailableHandler? previousCallback = null;
        var firstResult = CreateStreamingPreviewFinalResult();
        var secondResult = CreateStreamingPreviewFinalResult();
        var invocation = 0;
        var workflow = new StatusWorkflow((_, onRowsAvailable, _) =>
        {
            invocation++;
            if (invocation == 1)
                previousCallback = onRowsAvailable;
            else
                onRowsAvailable!(CreateStreamingPreviewSnapshot());

            return Task.FromResult(invocation == 1 ? firstResult : secondResult);
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        previousCallback!(CreateStreamingPreviewSnapshot());
        harness.Dispatcher.DrainAll();

        AssertNoStreamingPreview(harness.ViewModel, channelImages, secondResult);
    }

    [Fact]
    public async Task StreamingWorkflowPreview_CallbackAfterCancellation_DoesNotResurrectStreamingState()
    {
        ScanWorkflowRowsAvailableHandler? lateCallback = null;
        var workflow = new StatusWorkflow((_, onRowsAvailable, _) =>
        {
            lateCallback = onRowsAvailable;
            return Task.FromCanceled<ScanWorkflowResult>(new CancellationToken(canceled: true));
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        lateCallback!(CreateStreamingPreviewSnapshot());
        harness.Dispatcher.DrainAll();

        AssertNoStreamingPreview(harness.ViewModel, channelImages, finalResult: null);
    }

    [Fact]
    public async Task StreamingWorkflowPreview_CallbackAfterFailure_DoesNotResurrectStreamingState()
    {
        ScanWorkflowRowsAvailableHandler? lateCallback = null;
        var workflow = new StatusWorkflow((_, onRowsAvailable, _) =>
        {
            lateCallback = onRowsAvailable;
            return Task.FromException<ScanWorkflowResult>(new InvalidOperationException("workflow failure"));
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;

        await InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        lateCallback!(CreateStreamingPreviewSnapshot());
        harness.Dispatcher.DrainAll();

        AssertNoStreamingPreview(harness.ViewModel, channelImages, finalResult: null);
    }

    [Fact]
    public async Task SingleScanPreview_CoordinatorThrowsAfterQueuedRowsCallback_DoesNotRenderAfterReturn()
    {
        var session = new StatusSession(
            isConnected: true,
            startScan: (rows, _, onRowsAvailable) =>
            {
                onRowsAvailable!(new byte[rows * ScanDebugConstants.BytesPerLine], rows);
                return Task.FromResult(new ScanStartResult(true, "unused", []));
            });
        var coordinator = new StatusSessionCoordinator(session, new InvalidOperationException("coordinator failed"));
        var previewPresenter = new StatusPreviewPresenter();
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            previewPresenter: previewPresenter,
            scanSession: session,
            sessionCoordinator: coordinator);
        harness.ViewModel.IsPreviewEnabled = true;

        var scanTask = InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        await harness.Dispatcher.WaitForPendingAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => scanTask);
        harness.Dispatcher.DrainAll();

        AssertSingleScanPreviewEnded(harness.ViewModel, previewPresenter);
    }

    [Fact]
    public async Task SingleScanPreview_SessionThrowsAfterQueuedRowsCallback_DoesNotRenderAfterReturn()
    {
        var previewPresenter = new StatusPreviewPresenter();
        var harness = await CreateSingleScanHarnessAsync(
            previewPresenter,
            (rows, _, onRowsAvailable) =>
            {
                onRowsAvailable!(new byte[rows * ScanDebugConstants.BytesPerLine], rows);
                return Task.FromException<ScanStartResult>(new InvalidOperationException("session failed"));
            });

        var scanTask = InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        await harness.Dispatcher.WaitForPendingAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => scanTask);
        harness.Dispatcher.DrainAll();

        AssertSingleScanPreviewEnded(harness.ViewModel, previewPresenter);
    }

    [Fact]
    public async Task SingleScanPreview_SessionCancelsAfterQueuedRowsCallback_DoesNotRenderAfterReturn()
    {
        var previewPresenter = new StatusPreviewPresenter();
        var harness = await CreateSingleScanHarnessAsync(
            previewPresenter,
            (rows, _, onRowsAvailable) =>
            {
                onRowsAvailable!(new byte[rows * ScanDebugConstants.BytesPerLine], rows);
                return Task.FromCanceled<ScanStartResult>(new CancellationToken(canceled: true));
            });

        var scanTask = InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        await harness.Dispatcher.WaitForPendingAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanTask);
        harness.Dispatcher.DrainAll();

        AssertSingleScanPreviewEnded(harness.ViewModel, previewPresenter);
    }

    [Fact]
    public async Task SingleScanPreview_UnsuccessfulResultAfterQueuedRowsCallback_PreservesNoDataBehavior()
    {
        var previewPresenter = new StatusPreviewPresenter();
        var harness = await CreateSingleScanHarnessAsync(
            previewPresenter,
            (rows, _, onRowsAvailable) =>
            {
                onRowsAvailable!(new byte[rows * ScanDebugConstants.BytesPerLine], rows);
                return Task.FromResult(new ScanStartResult(false, "single scan rejected", null));
            });
        harness.ViewModel.StatusText = "before scan";

        var scanTask = InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        await harness.Dispatcher.WaitForPendingAsync();
        await scanTask;
        harness.Dispatcher.DrainAll();

        AssertSingleScanPreviewEnded(harness.ViewModel, previewPresenter);
        Assert.Equal("single scan rejected", harness.ViewModel.StatusText);
    }

    [Fact]
    public async Task StreamingWorkflowPreview_DetachedPassBuffersStayImmutableWhenRowsCallbackMutatesDuringPartialConsumer()
    {
        ScanWorkflowRowsAvailableHandler? retainedCallback = null;
        var releaseFinalResult = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var partialConsumerEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePartialConsumer = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var preMutationBytes = Enumerable.Repeat((byte)0x11, ScanDebugConstants.BytesPerLine).ToArray();
        var postMutationBytes = Enumerable.Repeat((byte)0x22, ScanDebugConstants.BytesPerLine).ToArray();
        var workflow = new StatusWorkflow(async (_, onRowsAvailable, ct) =>
        {
            retainedCallback = onRowsAvailable;
            onRowsAvailable!(CreateStreamingPreviewSnapshot(preMutationBytes));
            await releaseFinalResult.Task.WaitAsync(ct);
            return CreateStreamingPreviewFinalResult();
        });
        var previewPresenter = new StatusPreviewPresenter(partialConsumerEntered, releasePartialConsumer);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, workflow: workflow, previewPresenter: previewPresenter);
        harness.ViewModel.IsPreviewEnabled = true;

        var workflowTask = InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingPreviewRequest());
        await harness.Dispatcher.WaitForPendingAsync();
        var applyTask = Task.Run(() => InvokeApplyStreamingPreviewFrame(harness.ViewModel));
        await partialConsumerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        retainedCallback!(CreateStreamingPreviewSnapshot(postMutationBytes));
        releasePartialConsumer.TrySetResult(null);
        await applyTask;

        var detachedPreviewBuffer = Assert.Single(previewPresenter.RenderedBuffers);
        Assert.All(detachedPreviewBuffer, value => Assert.Equal((byte)0x11, value));

        releaseFinalResult.TrySetResult(null);
        await workflowTask;
        harness.Dispatcher.DrainAll();
    }

    [Fact]
    public async Task StreamingWorkflowPreview_DeltasMergeInOrderAtExactRowOffsets()
    {
        var firstRow = CreateStreamingPreviewRow(0x11);
        var secondRow = CreateStreamingPreviewRow(0x22);
        var thirdRow = CreateStreamingPreviewRow(0x33);
        var scenario = await StartStreamingDeltaPreviewAsync(
            3,
            onRowsAvailable =>
            {
                onRowsAvailable(CreateStreamingDeltaSnapshot(0, 1, 1, firstRow));
                onRowsAvailable(CreateStreamingDeltaSnapshot(1, 1, 2, secondRow));
                onRowsAvailable(CreateStreamingDeltaSnapshot(2, 1, 3, thirdRow));
            });

        try
        {
            var preview = Assert.Single(scenario.ChannelImages.PartialResults);
            AssertPassRows(preview.Passes[0], firstRow, secondRow, thirdRow);

            var completedRows = Assert.Single(scenario.ChannelImages.PartialCompletedRows);
            Assert.Equal(3, completedRows[0]);
        }
        finally
        {
            await scenario.CompleteAsync();
        }
    }

    [Fact]
    public async Task StreamingWorkflowPreview_StaleDeltaCannotOverwriteOrRegressCompletedRows()
    {
        var firstRow = CreateStreamingPreviewRow(0x41);
        var secondRow = CreateStreamingPreviewRow(0x52);
        var staleRow = CreateStreamingPreviewRow(0xF3);
        var scenario = await StartStreamingDeltaPreviewAsync(
            3,
            onRowsAvailable =>
            {
                onRowsAvailable(CreateStreamingDeltaSnapshot(0, 1, 1, firstRow));
                onRowsAvailable(CreateStreamingDeltaSnapshot(1, 1, 2, secondRow));
                onRowsAvailable(CreateStreamingDeltaSnapshot(0, 1, 1, staleRow));
            });

        try
        {
            var preview = Assert.Single(scenario.ChannelImages.PartialResults);
            AssertPassRows(preview.Passes[0], firstRow, secondRow, new byte[ScanDebugConstants.BytesPerLine]);

            var completedRows = Assert.Single(scenario.ChannelImages.PartialCompletedRows);
            Assert.Equal(2, completedRows[0]);
        }
        finally
        {
            await scenario.CompleteAsync();
        }
    }

    [Fact]
    public async Task StreamingWorkflowPreview_GappedDeltaCannotMutateOrAdvanceCompletedRows()
    {
        var firstRow = CreateStreamingPreviewRow(0x61);
        var gappedRow = CreateStreamingPreviewRow(0xD2);
        var scenario = await StartStreamingDeltaPreviewAsync(
            3,
            onRowsAvailable =>
            {
                onRowsAvailable(CreateStreamingDeltaSnapshot(0, 1, 1, firstRow));
                onRowsAvailable(CreateStreamingDeltaSnapshot(2, 1, 3, gappedRow));
            });

        try
        {
            var preview = Assert.Single(scenario.ChannelImages.PartialResults);
            AssertPassRows(
                preview.Passes[0],
                firstRow,
                new byte[ScanDebugConstants.BytesPerLine],
                new byte[ScanDebugConstants.BytesPerLine]);

            var completedRows = Assert.Single(scenario.ChannelImages.PartialCompletedRows);
            Assert.Equal(1, completedRows[0]);
        }
        finally
        {
            await scenario.CompleteAsync();
        }
    }

    [Fact]
    public async Task StreamingWorkflowPreview_MalformedDeltaLengthIsAtomicallyRejected()
    {
        var firstRow = CreateStreamingPreviewRow(0x71);
        var malformedRow = CreateStreamingPreviewRow(0xE2)[..^1];
        var scenario = await StartStreamingDeltaPreviewAsync(
            3,
            onRowsAvailable =>
            {
                onRowsAvailable(CreateStreamingDeltaSnapshot(0, 1, 1, firstRow));
                onRowsAvailable(CreateStreamingDeltaSnapshot(1, 1, 2, malformedRow));
            });

        try
        {
            var preview = Assert.Single(scenario.ChannelImages.PartialResults);
            AssertPassRows(
                preview.Passes[0],
                firstRow,
                new byte[ScanDebugConstants.BytesPerLine],
                new byte[ScanDebugConstants.BytesPerLine]);

            var completedRows = Assert.Single(scenario.ChannelImages.PartialCompletedRows);
            Assert.Equal(1, completedRows[0]);
        }
        finally
        {
            await scenario.CompleteAsync();
        }
    }

    [Fact]
    public async Task StreamingWorkflowPreview_LegacyWholeBufferCopiesOnlyCompletedPrefix()
    {
        var firstRow = CreateStreamingPreviewRow(0x81);
        var secondRow = CreateStreamingPreviewRow(0x92);
        var untouchedRow = CreateStreamingPreviewRow(0xA3);
        var fullTargetBuffer = firstRow.Concat(secondRow).Concat(untouchedRow).ToArray();
        var legacySnapshot = new ScanWorkflowRowsAvailable(
            1,
            2,
            0,
            0,
            true,
            "Red",
            fullTargetBuffer,
            2);
        Assert.Equal(-1, legacySnapshot.RowCount);
        var scenario = await StartStreamingDeltaPreviewAsync(3, onRowsAvailable => onRowsAvailable(legacySnapshot));

        try
        {
            var preview = Assert.Single(scenario.ChannelImages.PartialResults);
            AssertPassRows(preview.Passes[0], firstRow, secondRow, new byte[ScanDebugConstants.BytesPerLine]);

            var completedRows = Assert.Single(scenario.ChannelImages.PartialCompletedRows);
            Assert.Equal(2, completedRows[0]);
        }
        finally
        {
            await scenario.CompleteAsync();
        }
    }

    private static async Task<StreamingWorkflowPreviewScenario> StartStreamingDeltaPreviewAsync(
        int rows,
        Action<ScanWorkflowRowsAvailableHandler> publishRows)
    {
        var releaseFinalResult = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workflow = new StatusWorkflow(async (_, onRowsAvailable, ct) =>
        {
            publishRows(onRowsAvailable!);
            await releaseFinalResult.Task.WaitAsync(ct);
            return new ScanWorkflowResult(rows, [], 0, 0, 1_000, 100_000);
        });
        var channelImages = new StatusChannelImages();
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            workflow: workflow,
            channelImages: channelImages);
        harness.ViewModel.IsPreviewEnabled = true;

        var workflowTask = InvokeRunWorkflowScanAsync(harness.ViewModel, CreateStreamingDeltaPreviewRequest(rows));
        await harness.Dispatcher.WaitForPendingAsync();
        await harness.FlushAsync();

        return new StreamingWorkflowPreviewScenario(harness, channelImages, workflowTask, releaseFinalResult);
    }

    private static ScanWorkflowRequest CreateStreamingDeltaPreviewRequest(int rows)
        => new(
            rows,
            false,
            [0, 0],
            ["Red", "Green"],
            [
                new ScanParameterSnapshot(1_000, 0, 0, 0, 0, 100_000),
                new ScanParameterSnapshot(1_000, 0, 0, 0, 0, 100_000)
            ],
            0,
            999_999,
            true,
            false,
            1_000,
            100_000,
            EnableMotorTransport: false,
            EnableLedAutoControl: false);

    private static ScanWorkflowRowsAvailable CreateStreamingDeltaSnapshot(
        int startRow,
        int rowCount,
        int completedRows,
        byte[] imageBytes)
        => new(1, 2, 0, 0, true, "Red", imageBytes, completedRows)
        {
            StartRow = startRow,
            RowCount = rowCount
        };

    private static byte[] CreateStreamingPreviewRow(byte value)
        => Enumerable.Repeat(value, ScanDebugConstants.BytesPerLine).ToArray();

    private static void AssertPassRows(ScanPassCapture pass, params byte[][] expectedRows)
    {
        Assert.Equal(expectedRows.Length * ScanDebugConstants.BytesPerLine, pass.ImageBytes.Length);
        for (var row = 0; row < expectedRows.Length; row++)
        {
            var offset = row * ScanDebugConstants.BytesPerLine;
            Assert.Equal(expectedRows[row], pass.ImageBytes.AsSpan(offset, ScanDebugConstants.BytesPerLine).ToArray());
        }
    }

    private sealed class StreamingWorkflowPreviewScenario
    {
        private readonly StatusHarness _harness;
        private readonly Task _workflowTask;
        private readonly TaskCompletionSource<object?> _releaseFinalResult;

        public StreamingWorkflowPreviewScenario(
            StatusHarness harness,
            StatusChannelImages channelImages,
            Task workflowTask,
            TaskCompletionSource<object?> releaseFinalResult)
        {
            _harness = harness;
            ChannelImages = channelImages;
            _workflowTask = workflowTask;
            _releaseFinalResult = releaseFinalResult;
        }

        public StatusChannelImages ChannelImages { get; }

        public async Task CompleteAsync()
        {
            _releaseFinalResult.TrySetResult(null);
            await _workflowTask;
            await _harness.FlushAsync();
        }
    }

    private static ScanWorkflowRequest CreateStreamingPreviewRequest()
        => new(
            1,
            false,
            [0],
            ["Blue"],
            [new ScanParameterSnapshot(1_000, 0, 0, 0, 0, 100_000)],
            0,
            999_999,
            true,
            false,
            1_000,
            100_000,
            EnableMotorTransport: false,
            EnableLedAutoControl: false);

    private static ScanWorkflowRowsAvailable CreateStreamingPreviewSnapshot(byte[]? imageBytes = null)
        => new(1, 1, 0, 0, true, "Blue", imageBytes ?? new byte[ScanDebugConstants.BytesPerLine], 1, 101, 111_111);

    private static ScanWorkflowResult CreateStreamingPreviewFinalResult()
        => new(
            1,
            [new ScanPassCapture(1, 0, true, 1, 101, new byte[ScanDebugConstants.BytesPerLine])],
            101,
            111_111,
            1_000,
            100_000);

    private static void AssertNoStreamingPreview(ScanDebugViewModel viewModel, StatusChannelImages channelImages, ScanWorkflowResult? finalResult)
    {
        Assert.Null(ReadPrivateField<ScanWorkflowResult>(viewModel, "_streamingWorkflowPreviewResult"));
        Assert.Same(finalResult, ReadPrivateField<ScanWorkflowResult>(viewModel, "_lastWorkflowResult"));
        Assert.Empty(channelImages.PartialResults);
    }

    private static Task InvokeRunWorkflowScanAsync(ScanDebugViewModel viewModel, ScanWorkflowRequest request)
        => (Task)typeof(ScanDebugViewModel)
            .GetMethod("RunWorkflowScanAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, [request, CancellationToken.None])!;

    private static Task InvokeRunSingleScanAsync(ScanDebugViewModel viewModel, int rows, CancellationToken ct)
        => (Task)typeof(ScanDebugViewModel)
            .GetMethod("RunSingleScanAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, [rows, ct])!;

    private static Task InvokeStartScanAsync(ScanDebugViewModel viewModel)
        => (Task)typeof(ScanDebugViewModel)
            .GetMethod("StartScan", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, null)!;

    private static string GetCaptureModeName(ScanDebugViewModel viewModel)
    {
        var property = typeof(ScanDebugViewModel).GetProperty("SelectedCaptureMode");
        Assert.NotNull(property);
        return property.GetValue(viewModel)?.ToString() ?? string.Empty;
    }

    private static void SetCaptureModeByName(ScanDebugViewModel viewModel, string modeName)
    {
        var property = typeof(ScanDebugViewModel).GetProperty("SelectedCaptureMode");
        Assert.NotNull(property);
        Assert.True(property.PropertyType.IsEnum, "SelectedCaptureMode must be a typed enum.");
        property.SetValue(viewModel, Enum.Parse(property.PropertyType, modeName));
    }

    private static async Task<StatusHarness> CreateSingleScanHarnessAsync(
        StatusPreviewPresenter previewPresenter,
        Func<int, CancellationToken, ScanRowsAvailableHandler?, Task<ScanStartResult>> startScan)
    {
        var session = new StatusSession(isConnected: true, startScan: startScan);
        return await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            previewPresenter: previewPresenter,
            scanSession: session);
    }

    private static void AssertSingleScanPreviewEnded(ScanDebugViewModel viewModel, StatusPreviewPresenter previewPresenter)
    {
        Assert.False(ReadPrivateField<bool>(viewModel, "_isStreamingPreviewActive"));
        Assert.False(ReadPrivateField<bool>(viewModel, "_isStreamingPreviewQueued"));
        Assert.Equal(0, previewPresenter.RenderCallCount);
        Assert.Null(ReadPrivateField<ScanWorkflowResult>(viewModel, "_lastWorkflowResult"));
    }

    private static T? ReadPrivateField<T>(ScanDebugViewModel viewModel, string fieldName)
        => (T?)typeof(ScanDebugViewModel)
            .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(viewModel);

    private static void SetPrivateField<T>(ScanDebugViewModel viewModel, string fieldName, T value)
        => typeof(ScanDebugViewModel)
            .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(viewModel, value);

    private static void InvokeApplyStreamingPreviewFrame(ScanDebugViewModel viewModel)
    {
        var previewSessionVersion = ReadPrivateField<int>(viewModel, "_streamingPreviewSessionVersion");
        typeof(ScanDebugViewModel)
            .GetMethod("ApplyStreamingPreviewFrame", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, [previewSessionVersion]);
    }

    private static void InvokeApplyScanFrame(ScanDebugViewModel viewModel)
    {
        typeof(ScanDebugViewModel)
            .GetMethod("ApplyScanFrame", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, [new byte[ScanDebugConstants.BytesPerLine], 1, "test frame", null, null]);
        var width = ScanDebugConstants.DecodedPixelsPerLine;
        viewModel.PreviewFrame = new ScanPreviewFrame(new byte[width * 4], width, 1, width * 4, ScanPreviewPixelFormat.Bgra8, 1);
        typeof(ScanDebugViewModel)
            .GetMethod("RefreshColumnSampleStatus", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, null);
    }

    private static void InvokeSetDeviceTimingState(ScanDebugViewModel viewModel, ScanDeviceTimingState timingState)
        => typeof(ScanDebugViewModel)
            .GetMethod("SetDeviceTimingState", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, [timingState]);

    private static async Task InvokeApplyParametersAsync(ScanDebugViewModel viewModel)
    {
        var task = Assert.IsAssignableFrom<Task>(typeof(ScanDebugViewModel)
            .GetMethod("ApplyParameters", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, null));
        await task;
    }

    private static bool InvokeTryBuildDebugWorkflowRequest(ScanDebugViewModel viewModel, int rows, out string error)
    {
        object?[] arguments = [rows, null, string.Empty];
        var result = (bool)typeof(ScanDebugViewModel)
            .GetMethod("TryBuildDebugWorkflowRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, arguments)!;
        error = Assert.IsType<string>(arguments[2]);
        return result;
    }

    private static bool InvokeTryBuildAutofocusRequest(ScanDebugViewModel viewModel, out string error)
    {
        object?[] arguments = [null, string.Empty];
        var result = (bool)typeof(ScanDebugViewModel)
            .GetMethod("TryBuildAutofocusRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, arguments)!;
        error = Assert.IsType<string>(arguments[1]);
        return result;
    }

    private static async Task SetValidParameterInputsAsync(StatusHarness harness, string sysClockMhz)
    {
        var sysClockKhz = (uint)(decimal.Parse(sysClockMhz, CultureInfo.InvariantCulture) * 1_000m);
        harness.ViewModel.ExposureMicroseconds = ScanTimingMath.ExposureTicksToMicroseconds(1_000, sysClockKhz)
            .ToString("0.###", CultureInfo.InvariantCulture);
        harness.ViewModel.Adc1Offset = "0";
        harness.ViewModel.Adc1Gain = "1";
        harness.ViewModel.Adc2Offset = "0";
        harness.ViewModel.Adc2Gain = "1";
        harness.ViewModel.SysClockMhz = sysClockMhz;
        await harness.FlushAsync();
    }

    [Fact]
    public async Task ClockPresentation_EmptyInputIsNeutralWhileCompleteSaveAndDeviceApplyRemainBlocked()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"), connected: true,
            deviceSettings: CreateFullV6DeviceSettings());
        var vm = harness.ViewModel;
        Assert.True(vm.CanSaveFilmProfileFile);
        Assert.True(vm.ApplyDeviceClockCommand.CanExecute(null));

        vm.SysClockMhz = string.Empty;
        await harness.FlushAsync();

        Assert.Empty(vm.ClockInputErrorText);
        Assert.NotEmpty(vm.ChannelClockValidationMessage);
        Assert.DoesNotContain(vm.ChannelClockValidationMessage, vm.ChannelInputFeedbackText, StringComparison.Ordinal);
        Assert.Equal("ScanDebug_ClockNotSet".GetLocalizedOrFallback("Clock not entered"), vm.CompactClockStateText);
        Assert.Equal(Microsoft.UI.Xaml.Visibility.Visible, vm.ClockRangeHintVisibility);
        Assert.True(vm.CanSaveFilmProfileFile);
        Assert.False(vm.CanSaveFilmProfileForScan);
        Assert.True(vm.SaveFilmProfileJsonCommand.CanExecute(null));
        Assert.False(vm.ApplyDeviceClockCommand.CanExecute(null));
        Assert.False(vm.ApplyParametersCommand.CanExecute(null));
        Assert.True(vm.RequiresIncompleteProfileSave);
    }

    [Fact]
    public async Task ClockPresentation_InvalidInputShowsErrorAndCanStillBeSaved()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"), connected: true);
        var vm = harness.ViewModel;
        var role = vm.SelectedCalibrationChannel;
        vm.SysClockMhz = "29";
        await harness.FlushAsync();

        Assert.NotEmpty(vm.ClockInputErrorText);
        Assert.NotEqual(vm.ChannelClockValidationMessage, vm.ClockInputErrorText);
        Assert.DoesNotContain("→", vm.ClockInputErrorText);
        Assert.Equal("ScanDebug_ClockInputInvalidState".GetLocalizedOrFallback("Clock input is invalid"), vm.CompactClockStateText);
        Assert.Equal(Microsoft.UI.Xaml.Visibility.Collapsed, vm.ClockRangeHintVisibility);
        Assert.Contains("30–200 MHz", vm.ClockInputErrorText, StringComparison.Ordinal);
        Assert.True(vm.SaveFilmProfileJsonCommand.CanExecute(null));
        Assert.False(vm.ApplyDeviceClockCommand.CanExecute(null));
        Assert.True(vm.RequiresIncompleteProfileSave);

        var gateway = UseProfileFiles(harness);
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var saved = Assert.IsType<ScanFilmProfileEditState>(new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState);
        Assert.Equal("29", saved.ChannelRawFields[role][nameof(ScanDebugViewModel.SysClockMhz)]);
        Assert.Equal(gateway.FileName, vm.FilmProfileFileName);
        Assert.Equal(0, vm.FilmProfileExportVersion);
        Assert.True(vm.CanSaveFilmProfileFile);
        Assert.False(vm.CanSaveFilmProfileForScan);
    }

    [Fact]
    public async Task ClockPresentation_ValidOfflineInputShowsConfiguredValueWithoutRepeatedDeviceConfirmation()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            attachRuntimeBindings: true, parameters: new ScanParameterService(new ScanProtocolService()));
        var vm = harness.ViewModel;
        vm.SysClockMhz = "125.125";
        await harness.FlushAsync();

        Assert.False(vm.IsConnected);
        Assert.Empty(vm.ClockInputErrorText);
        Assert.Equal("ScanDebug_ClockPendingOffline".GetLocalizedFormatOrFallback("{0} MHz · Not applied (device offline)", "125.125"), vm.CompactClockStateText);
        Assert.Single(Regex.Matches(vm.CompactClockStateText, Regex.Escape("125.125")).Cast<Match>());
        Assert.DoesNotContain(vm.DeviceClockDisplay, vm.CompactClockStateText, StringComparison.Ordinal);
        Assert.DoesNotContain(vm.ClockDraftStatusText, vm.CompactClockStateText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeviceClockDisplay_WhenClockIsEditedOffline_DistinguishesConfiguredValueFromDeviceState()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null,
            parameters: new ScanParameterService(new ScanProtocolService()));

        harness.ViewModel.SysClockMhz = "100";

        Assert.Equal("ScanDebug_Runtime_ClockDraftFormat".GetLocalizedFormatOrFallback("Configured clock: {0}", "100 MHz"), harness.ViewModel.SysClockMhzDisplay);
        Assert.Equal("ScanDebug_Runtime_DeviceClockDisconnected".GetLocalizedOrFallback("Device clock: disconnected"), harness.ViewModel.DeviceClockDisplay);
        Assert.Equal("ScanDebug_Runtime_ClockDraftNotApplied".GetLocalizedOrFallback("Configured value has not been applied to the device"), harness.ViewModel.ClockDraftStatusText);
        Assert.False(harness.ViewModel.ApplyDeviceClockCommand.CanExecute(null));
    }

    [Fact]
    public async Task DeviceClockDisplay_WhenReadClockIsEdited_KeepsConfirmedDeviceValueUntilAnotherDeviceConfirmation()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            parameters: new ScanParameterService(new ScanProtocolService()));
        typeof(ScanDebugViewModel).GetMethod("ApplySnapshotToInputs", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, [new ScanParameterSnapshot(1_000, 0, 1, 0, 1, 100_000)]);
        var confirmedDisplay = harness.ViewModel.DeviceClockDisplay;
        Assert.Equal("ScanDebug_Runtime_DeviceClockFormat".GetLocalizedFormatOrFallback("Device clock: {0} MHz", "100"), confirmedDisplay);
        Assert.Equal("ScanDebug_Runtime_ClockDraftApplied".GetLocalizedOrFallback("Configured value confirmed by device"), harness.ViewModel.ClockDraftStatusText);
        Assert.Equal("ScanDebug_ClockApplied".GetLocalizedFormatOrFallback("{0} MHz · Applied", "100"), harness.ViewModel.CompactClockStateText);

        harness.ViewModel.ExposureMicroseconds = "100";
        harness.ViewModel.SysClockMhz = "125";

        Assert.Equal(confirmedDisplay, harness.ViewModel.DeviceClockDisplay);
        Assert.Equal("125000", harness.ViewModel.SysClockKhz);
        Assert.Equal(ScanDeviceClockStateKind.Edited, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal("ScanDebug_Runtime_ClockDraftNotApplied".GetLocalizedOrFallback("Configured value has not been applied to the device"), harness.ViewModel.ClockDraftStatusText);
        Assert.Equal("ScanDebug_ClockPendingApply".GetLocalizedFormatOrFallback("{0} MHz · Not applied", "125"), harness.ViewModel.CompactClockStateText);
        Assert.Empty(harness.ViewModel.ExposureTicks);
    }

    [Fact]
    public async Task DeviceClockDisplay_WhenClockWriteCompletesAfterAnotherEdit_ShowsAcknowledgedClockAndUnappliedDraft()
    {
        var applied = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(globalClockApplied: applied, releaseGlobalClockApply: release);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true), parameters: parameters);
        await SetValidParameterInputsAsync(harness, "100");

        var apply = harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        await applied.Task.WaitAsync(TimeSpan.FromSeconds(5));
        harness.ViewModel.SysClockMhz = "125";
        release.TrySetResult(null);
        await apply;

        Assert.Equal("ScanDebug_Runtime_DeviceClockFormat".GetLocalizedFormatOrFallback("Device clock: {0} MHz", "100"), harness.ViewModel.DeviceClockDisplay);
        Assert.Equal("125", harness.ViewModel.SysClockMhz);
        Assert.Equal(ScanDeviceClockStateKind.Edited, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal("ScanDebug_Runtime_ClockDraftNotApplied".GetLocalizedOrFallback("Configured value has not been applied to the device"), harness.ViewModel.ClockDraftStatusText);
    }

    [Fact]
    public async Task DeviceClockDisplay_WhenWriteFailsOrDeviceDisconnects_StopsPresentingAnEarlierClockAsConfirmed()
    {
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(globalClockApplyFailure: new IOException("clock write rejected"));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true), parameters: parameters);
        typeof(ScanDebugViewModel).GetMethod("ApplySnapshotToInputs", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(harness.ViewModel, [new ScanParameterSnapshot(1_000, 0, 1, 0, 1, 100_000)]);

        harness.ViewModel.SysClockMhz = "125";
        await harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        Assert.Equal("ScanDebug_Runtime_DeviceClockReadRequired".GetLocalizedOrFallback("Device clock: read again to confirm"), harness.ViewModel.DeviceClockDisplay);
        harness.ViewModel.IsConnected = false;
        Assert.Equal("ScanDebug_Runtime_DeviceClockDisconnected".GetLocalizedOrFallback("Device clock: disconnected"), harness.ViewModel.DeviceClockDisplay);
        harness.ViewModel.IsConnected = true;
        InvokeSetDeviceTimingState(harness.ViewModel, ScanDeviceTimingState.Unknown);
        Assert.Equal("ScanDebug_Runtime_DeviceClockUnknown".GetLocalizedOrFallback("Device clock: not read"), harness.ViewModel.DeviceClockDisplay);
    }

    [Fact]
    public async Task ExposureInput_WhenBelowFirmwareMinimum_ShowsClockDependentRangeAndClearsIssueImmediatelyAfterCorrection()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null,
            parameters: new ScanParameterService(new ScanProtocolService()));
        await SetValidParameterInputsAsync(harness, "100");

        harness.ViewModel.ExposureMicroseconds = "100";

        Assert.Equal("ScanDebug_Runtime_ExposureInputRange".GetLocalizedFormatOrFallback("Exposure at this clock: {0}–{1} μs", "458.27", "4390.37"), harness.ViewModel.ExposureInputRangeText);
        Assert.Contains(harness.ViewModel.CurrentFilmProfileValidationIssues, issue => issue.MessageKey == "FilmProfile.Validation.ExposureInputInvalid");
        Assert.Empty(harness.ViewModel.ExposureTicks);

        harness.ViewModel.ExposureMicroseconds = "500";

        Assert.DoesNotContain(harness.ViewModel.CurrentFilmProfileValidationIssues, issue => issue.MessageKey == "FilmProfile.Validation.ExposureInputInvalid");
        Assert.Equal("696", harness.ViewModel.ExposureTicks);
    }

    [Fact]
    public async Task ExposureInput_WhenClockChangesOrBecomesInvalid_RefreshesRangeWithoutKeepingStaleClockProjection()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        harness.ViewModel.ExposureMicroseconds = "100";
        harness.ViewModel.SysClockMhz = "100";
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        harness.ViewModel.SysClockMhz = "30";

        Assert.Equal("ScanDebug_Runtime_ExposureInputRange".GetLocalizedFormatOrFallback("Exposure at this clock: {0}–{1} μs", "1527.567", "14634.566"), harness.ViewModel.ExposureInputRangeText);
        Assert.Equal("30000", harness.ViewModel.SysClockKhz);
        Assert.Contains(nameof(ScanDebugViewModel.ExposureInputRangeText), notifications);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ExposureInputRangeVisibility);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ExposureClockEntryVisibility);
        harness.ViewModel.SysClockMhz = "invalid";
        Assert.Equal("ScanDebug_Runtime_ExposureInputClockRequired".GetLocalizedOrFallback("Enter a valid clock to see the exposure range"), harness.ViewModel.ExposureInputRangeText);
        Assert.Empty(harness.ViewModel.SysClockKhz);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ExposureInputRangeVisibility);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ExposureTimeDisplayVisibility);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ExposureClockEntryVisibility);
        Assert.Contains(nameof(ScanDebugViewModel.ExposureInputRangeVisibility), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.ExposureClockEntryVisibility), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.ExposureTimeDisplayVisibility), notifications);
    }

    [Fact]
    public async Task AcquisitionCalibrationSummary_WhenChannelParametersCreateDraftProfile_RefreshesSummaryAndRows()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        foreach (var channel in harness.ViewModel.AcquisitionChannels)
            channel.IsSelected = channel.Role is "Red" or "Green";
        var redChannel = harness.ViewModel.AcquisitionChannels.Single(channel => channel.Role == "Red");
        var notifications = new List<string?>();
        var rowNotifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        redChannel.PropertyChanged += (_, args) => rowNotifications.Add(args.PropertyName);
        Assert.Equal(Visibility.Visible, harness.ViewModel.AcquisitionCalibrationSummaryVisibility);

        await SetValidParameterInputsAsync(harness, "125");

        Assert.True(harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey("Red"));
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.AcquisitionCalibrationSummaryVisibility);
        Assert.Equal(Visibility.Visible, redChannel.CalibrationStatusVisibility);
        Assert.Contains(nameof(ScanDebugViewModel.AcquisitionCalibrationSummaryVisibility), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.AcquisitionCalibrationSummaryText), notifications);
        Assert.Contains(nameof(ScanDebugAcquisitionChannelViewModel.CalibrationStatusVisibility), rowNotifications);
    }

    [Fact]
    public async Task AcquisitionChannels_WhenDisplayOrderFollowsChannelRoles_PreservesPhysicalLedMappingAndSelectionInstances()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var presentationChanges = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => presentationChanges.Add(args.PropertyName);
        await ConfigureDeviceChannelRolesAsync(harness, "Blue", "White", "Red", "Green");
        var originalChannels = harness.ViewModel.AcquisitionChannels.ToArray();
        var rowChanges = new List<string?>();
        foreach (var channel in originalChannels)
            channel.PropertyChanged += (_, args) => rowChanges.Add(args.PropertyName);
        originalChannels.Single(channel => channel.Role == "Blue").IsSelected = false;

        var displayChannels = harness.ViewModel.AcquisitionChannelsInDisplayOrder;

        Assert.Equal(new[] { "Red", "Green", "Blue", "White" }, displayChannels.Select(channel => channel.Role));
        Assert.Equal(new[] { 2, 3, 0, 1 }, displayChannels.Select(channel => channel.LedIndex));
        Assert.All(displayChannels, channel => Assert.Same(originalChannels.Single(original => original.LedIndex == channel.LedIndex), channel));
        Assert.False(displayChannels.Single(channel => channel.Role == "Blue").IsSelected);
        Assert.Equal(new[] { 0, 1, 2, 3 }, harness.ViewModel.AcquisitionChannels.Select(channel => channel.LedIndex));
        Assert.Equal(Visibility.Visible, harness.ViewModel.AcquisitionCalibrationSummaryVisibility);
        Assert.All(displayChannels, channel => Assert.Equal(
            channel.IsSelected ? Visibility.Collapsed : Visibility.Visible, channel.CalibrationStatusVisibility));
        Assert.Equal("ScanDebug_AcquisitionCalibrationSummaryFormat".GetLocalizedFormatOrFallback(
            "{0} selected channels: {1}", displayChannels.Count(channel => channel.IsSelected), displayChannels[0].CalibrationStatusText),
            harness.ViewModel.AcquisitionCalibrationSummaryText);
        Assert.Contains(nameof(ScanDebugViewModel.AcquisitionCalibrationSummaryText), presentationChanges);
        Assert.Contains(nameof(ScanDebugViewModel.AcquisitionCalibrationSummaryVisibility), presentationChanges);
        Assert.Contains(nameof(ScanDebugAcquisitionChannelViewModel.CalibrationStatusVisibility), rowChanges);
    }

    private static IReadOnlyDictionary<string, ScanChannelCalibrationProfile> CreateKnownRoleProfiles()
        => new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["Red"] = CreateProfile(1_000),
            ["Green"] = CreateProfile(1_000),
            ["Blue"] = CreateProfile(1_000),
            ["IR"] = CreateProfile(1_000)
        };

    [Fact]
    public void DeviceTimingState_GivenReadRequiredRole_WhenCheckingDeviceRead_ThenReportsThatRole()
    {
        var state = new ScanDeviceTimingState(ScanDeviceClockStateKind.ReadRequired, ["Red"]);

        Assert.True(state.RequiresDeviceRead);
        Assert.True(state.RequiresDeviceReadForChannel("Red"));
        Assert.False(state.RequiresDeviceReadForChannel("Green"));
    }

    [Fact]
    public void DeviceTimingState_GivenDeviceKnownWithPendingRoles_WhenCheckingRevalidation_ThenPreservesRoleMembershipWithoutDeviceRead()
    {
        var state = new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]);

        Assert.True(state.IsRevalidationRequired("Red"));
        Assert.True(state.IsRevalidationRequired("Green"));
        Assert.False(state.RequiresDeviceRead);
        Assert.False(state.RequiresDeviceReadForChannel("Red"));
    }

    [Fact]
    public async Task DeviceTimingState_GivenDeviceKnownPendingRoles_WhenApplyingSelectedChannelParametersSucceeds_ThenOnlySelectedRoleIsRevalidated()
    {
        var applyEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(applyEntered, releaseApply);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        var exposureMicroseconds = ScanTimingMath.ExposureTicksToMicroseconds(1_000, 125_000)
            .ToString("0.###", CultureInfo.InvariantCulture);

        harness.ViewModel.ExposureMicroseconds = exposureMicroseconds;
        harness.ViewModel.Adc1Offset = "0";
        harness.ViewModel.Adc1Gain = "1";
        harness.ViewModel.Adc2Offset = "0";
        harness.ViewModel.Adc2Gain = "1";
        harness.ViewModel.SysClockMhz = "125";
        await harness.FlushAsync();
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]));

        var applyTask = harness.ViewModel.ApplyParametersCommand.ExecuteAsync(null);
        await applyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["Red", "Green"], harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
        releaseApply.TrySetResult(null);
        await applyTask;
        await harness.FlushAsync();

        var timingState = harness.ViewModel.DeviceTimingState;
        Assert.Equal(ScanDeviceClockStateKind.DeviceKnown, timingState.StateKind);
        Assert.Equal(["Green"], timingState.RevalidationRequiredChannelRoles);
        Assert.False(timingState.RequiresDeviceRead);
        Assert.False(timingState.IsRevalidationRequired("Red"));
        Assert.True(timingState.IsRevalidationRequired("Green"));
        Assert.False(timingState.RequiresDeviceReadForChannel("Green"));
    }

    [Fact]
    public async Task DeviceTimingState_GivenGlobalClockWriteThenClockCancellation_WhenApplyingDeviceClock_ThenRequiresReadForEveryKnownRole()
    {
        var globalClockApplied = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(globalClockApplied: globalClockApplied, cancelGlobalClockApply: true);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]));

        Assert.True(harness.ViewModel.ApplyDeviceClockCommand.CanExecute(null));
        var applyTask = harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        await globalClockApplied.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await applyTask;
        await harness.FlushAsync();

        var timingState = harness.ViewModel.DeviceTimingState;
        Assert.Equal(1, parameters.GlobalClockApplyCount);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(ScanDeviceClockStateKind.ReadRequired, timingState.StateKind);
        Assert.Equal(harness.ViewModel.CalibrationChannelOptions, timingState.RevalidationRequiredChannelRoles);
        Assert.Contains(harness.ViewModel.SelectedCalibrationChannel, timingState.RevalidationRequiredChannelRoles, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("ScanDebug_Runtime_StatusDeviceClockUpdateCanceled".GetLocalized(), harness.ViewModel.StatusText);
        Assert.NotEqual("ScanDebug_Runtime_StatusParametersUpdated".GetLocalized(), harness.ViewModel.StatusText);
    }

    [Fact]
    public async Task DeviceTimingState_GivenKnownClock_WhenApplyingSelectedChannelParameters_ThenNeverWritesGlobalClockAndClearsOnlyCapturedRole()
    {
        var applyEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(applyEntered, releaseApply);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]));

        var applyTask = harness.ViewModel.ApplyParametersCommand.ExecuteAsync(null);
        await applyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        harness.ViewModel.SelectedCalibrationChannel = "Blue";
        await harness.FlushAsync();
        releaseApply.TrySetResult(null);
        await applyTask;
        await harness.FlushAsync();

        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Equal(1, parameters.ChannelApplyCount);
        Assert.Equal(ScanDeviceClockStateKind.DeviceKnown, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.False(harness.ViewModel.DeviceTimingState.IsRevalidationRequired("Red"));
        Assert.True(harness.ViewModel.DeviceTimingState.IsRevalidationRequired("Green"));
        Assert.False(harness.ViewModel.DeviceTimingState.IsRevalidationRequired("Blue"));
    }

    [Theory]
    [InlineData(ScanDeviceClockStateKind.Unknown)]
    [InlineData(ScanDeviceClockStateKind.Edited)]
    [InlineData(ScanDeviceClockStateKind.ReadRequired)]
    public async Task DeviceTimingState_GivenClockStateNotDeviceKnown_WhenDirectlyApplyingSelectedChannelParameters_ThenRejectsWithoutWrites(
        ScanDeviceClockStateKind stateKind)
    {
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        var unsafeTimingState = new ScanDeviceTimingState(stateKind, ["Red", "Green"]);
        InvokeSetDeviceTimingState(harness.ViewModel, unsafeTimingState);

        Assert.False(harness.ViewModel.ApplyParametersCommand.CanExecute(null));
        await InvokeApplyParametersAsync(harness.ViewModel);
        await harness.FlushAsync();

        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Equal(stateKind, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(unsafeTimingState.RevalidationRequiredChannelRoles, harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Fact]
    public async Task DeviceTimingState_GivenClockEditWhileChannelApplyPending_WhenOriginalApplyCompletes_ThenNewerEditAndPendingRolesRemain()
    {
        var applyEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(applyEntered, releaseApply);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]));

        var applyTask = harness.ViewModel.ApplyParametersCommand.ExecuteAsync(null);
        await applyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        harness.ViewModel.SysClockMhz = "126";
        await harness.FlushAsync();
        releaseApply.TrySetResult(null);
        await applyTask;
        await harness.FlushAsync();

        Assert.Equal(1, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Equal(ScanDeviceClockStateKind.Edited, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(harness.ViewModel.CalibrationChannelOptions, harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Fact]
    public async Task DeviceTimingState_GivenReadRequiredWhileChannelApplyPending_WhenOriginalApplyCompletes_ThenNewerReadRequiredAndPendingRolesRemain()
    {
        var applyEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseApply = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(applyEntered, releaseApply);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]));

        var applyTask = harness.ViewModel.ApplyParametersCommand.ExecuteAsync(null);
        await applyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.ReadRequired, harness.ViewModel.CalibrationChannelOptions));
        releaseApply.TrySetResult(null);
        await applyTask;
        await harness.FlushAsync();

        Assert.Equal(1, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Equal(ScanDeviceClockStateKind.ReadRequired, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(harness.ViewModel.CalibrationChannelOptions, harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Fact]
    public async Task DeviceTimingState_GivenClockEditDuringSynchronousChannelApplyClaim_WhenApplyingParameters_ThenRejectsBeforeDeviceWrite()
    {
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]));
        var claims = ReadPrivateField<ScanDebugRuntimeOperationClaims>(harness.ViewModel, "_runtimeOperationClaims")!;
        var changed = 0;
        EventHandler? editClockOnClaim = null;
        editClockOnClaim = (_, _) =>
        {
            claims.Changed -= editClockOnClaim;
            changed++;
            harness.ViewModel.SysClockMhz = "126";
        };
        claims.Changed += editClockOnClaim;

        await harness.ViewModel.ApplyParametersCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(1, changed);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Equal(ScanDeviceClockStateKind.Edited, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(harness.ViewModel.CalibrationChannelOptions, harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Fact]
    public async Task DeviceTimingState_GivenSelectedChannelChangesDuringSynchronousChannelApplyClaim_WhenApplyingParameters_ThenRejectsBeforeClearingAnotherRole()
    {
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, ["Red", "Green"]));
        var claims = ReadPrivateField<ScanDebugRuntimeOperationClaims>(harness.ViewModel, "_runtimeOperationClaims")!;
        var changed = 0;
        EventHandler? changeChannelOnClaim = null;
        changeChannelOnClaim = (_, _) =>
        {
            claims.Changed -= changeChannelOnClaim;
            changed++;
            harness.ViewModel.SelectedCalibrationChannel = "Green";
        };
        claims.Changed += changeChannelOnClaim;

        await harness.ViewModel.ApplyParametersCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(1, changed);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Equal(ScanDeviceClockStateKind.DeviceKnown, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(["Red", "Green"], harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Theory]
    [InlineData(ScanDeviceClockStateKind.Edited)]
    [InlineData(ScanDeviceClockStateKind.ReadRequired)]
    public async Task DeviceTimingState_GivenUnsafeClockState_WhenCheckingRecoveryAndChannelApply_ThenOnlyDeviceClockApplyIsAvailable(ScanDeviceClockStateKind stateKind)
    {
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(
            CreateKnownRoleProfiles(),
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "126");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(stateKind, ["Red", "Green", "Blue", "IR"]));

        Assert.True(harness.ViewModel.ApplyDeviceClockCommand.CanExecute(null));
        Assert.False(harness.ViewModel.ApplyParametersCommand.CanExecute(null));
        Assert.False(harness.ViewModel.StartScanCommand.CanExecute(null));
        Assert.False(harness.ViewModel.ApplyIlluminationCommand.CanExecute(null));
        Assert.False(harness.ViewModel.EnableMotorCommand.CanExecute("1"));
        Assert.False(harness.ViewModel.MoveMotorCommand.CanExecute("1"));
        Assert.False(harness.ViewModel.ApplyMotorConfigCommand.CanExecute("1"));
        Assert.False(harness.ViewModel.AutoBlackAdjustCommand.CanExecute(null));
        Assert.False(harness.ViewModel.AutoWhiteAdjustCommand.CanExecute(null));
        Assert.False(harness.ViewModel.AutoCalibrateCommand.CanExecute(null));
        Assert.False(harness.ViewModel.AutoFocusCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(false, "125")]
    [InlineData(true, "29.999")]
    [InlineData(true, "200.001")]
    [InlineData(true, "NaN")]
    [InlineData(true, "125.0005")]
    public async Task DeviceTimingState_GivenOfflineOrInvalidClock_WhenApplyingDeviceClock_ThenRejectsWithoutWritesOrFalseKnownState(bool connected, string sysClockMhz)
    {
        var session = new StatusSession(isConnected: connected);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: connected,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(connected ? session : null, useConnectedSession: connected),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "125");
        harness.ViewModel.SysClockMhz = sysClockMhz;
        await harness.FlushAsync();
        var before = harness.ViewModel.DeviceTimingState;

        Assert.False(harness.ViewModel.ApplyDeviceClockCommand.CanExecute(null));
        await harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(before.StateKind, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(before.RevalidationRequiredChannelRoles, harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Fact]
    public async Task DeviceTimingState_GivenDeviceClockApplySucceeds_ThenOneGlobalWriteNoChannelWriteAndAllRolesNeedRevalidation()
    {
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters();
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "126.125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.Edited, ["Red", "Green"]));

        await harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(1, parameters.GlobalClockApplyCount);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(126_125u, parameters.AppliedGlobalClocks.Single());
        Assert.Equal(ScanDeviceClockStateKind.DeviceKnown, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(harness.ViewModel.CalibrationChannelOptions, harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Fact]
    public async Task DeviceTimingState_GivenClockEditWhileClockApplyPending_WhenOriginalApplyCompletes_ThenNewerEditRemainsUnsafe()
    {
        var globalClockApplied = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseClock = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true);
        var parameters = new StatusParameters(globalClockApplied: globalClockApplied, releaseGlobalClockApply: releaseClock);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true),
            parameters: parameters);
        await SetValidParameterInputsAsync(harness, "126");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.Edited, ["Red", "Green"]));

        var applyTask = harness.ViewModel.ApplyDeviceClockCommand.ExecuteAsync(null);
        await globalClockApplied.Task.WaitAsync(TimeSpan.FromSeconds(5));
        harness.ViewModel.SysClockMhz = "127";
        await harness.FlushAsync();
        releaseClock.TrySetResult(null);
        await applyTask;
        await harness.FlushAsync();

        Assert.Equal([126_000u], parameters.AppliedGlobalClocks);
        Assert.Equal(ScanDeviceClockStateKind.Edited, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Equal(harness.ViewModel.CalibrationChannelOptions, harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Theory]
    [InlineData("Red")]
    [InlineData("Green")]
    [InlineData("Blue")]
    [InlineData("IR")]
    public async Task DeviceTimingState_GivenPendingActiveWorkflowRole_WhenBuildingWorkflowRequest_ThenRejectsThatRole(string pendingRole)
    {
        var harness = await StatusHarness.CreateAsync(CreateKnownRoleProfiles(), null);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, [pendingRole]));

        var requestBuilt = InvokeTryBuildDebugWorkflowRequest(harness.ViewModel, 1, out var error);

        Assert.False(requestBuilt);
        Assert.NotEmpty(error);
    }

    [Theory]
    [InlineData(ScanDeviceClockStateKind.Edited, false)]
    [InlineData(ScanDeviceClockStateKind.ReadRequired, false)]
    [InlineData(ScanDeviceClockStateKind.DeviceKnown, true)]
    public async Task DeviceTimingState_GivenUnsafeTiming_WhenTogglingWarmUpOff_ThenRoutesOnlyDisableThroughCoordinatorAndBlocksEnable(
        ScanDeviceClockStateKind stateKind,
        bool hasPendingActiveRole)
    {
        var session = new StatusSession(isConnected: true);
        var coordinator = new StatusSessionCoordinator(session);
        var harness = await StatusHarness.CreateAsync(
            CreateKnownRoleProfiles(),
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: coordinator);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));

        harness.ViewModel.IsWarmUpEnabled = true;
        await harness.FlushAsync();
        Assert.Equal([true], coordinator.WarmUpRequests);
        Assert.Equal([true], session.WarmUpEnabledRequests);
        coordinator.WarmUpRequests.Clear();
        session.WarmUpEnabledRequests.Clear();

        InvokeSetDeviceTimingState(
            harness.ViewModel,
            new ScanDeviceTimingState(stateKind, hasPendingActiveRole ? ["Red"] : []));
        harness.ViewModel.IsWarmUpEnabled = false;
        await harness.FlushAsync();

        Assert.Equal([false], coordinator.WarmUpRequests);
        Assert.Equal([false], session.WarmUpEnabledRequests);

        harness.ViewModel.IsWarmUpEnabled = true;
        await harness.FlushAsync();

        Assert.Equal([false], coordinator.WarmUpRequests);
        Assert.Equal([false], session.WarmUpEnabledRequests);
    }

    [Fact]
    public async Task WarmUpToggle_GivenDisconnectedSession_WhenChangingState_ThenDoesNotCallCoordinator()
    {
        var coordinator = new StatusSessionCoordinator();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, sessionCoordinator: coordinator);

        harness.ViewModel.IsWarmUpEnabled = true;
        await harness.FlushAsync();
        harness.ViewModel.IsWarmUpEnabled = false;
        await harness.FlushAsync();

        Assert.Empty(coordinator.WarmUpRequests);
    }

    [Fact]
    public async Task DeviceTimingState_GivenEditedClock_WhenStartingWorkflowOrMotor_ThenRejectsBeforeFakeSessionSideEffectsAndKeepsRecoveryOperationsAvailable()
    {
        var session = new StatusSession(isConnected: true);
        var workflow = new StatusWorkflow();
        var harness = await StatusHarness.CreateAsync(
            CreateKnownRoleProfiles(),
            null,
            connected: true,
            workflow: workflow,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        harness.ViewModel.SysClockMhz = "126";
        await harness.FlushAsync();

        var timingState = harness.ViewModel.DeviceTimingState;
        Assert.Equal(ScanDeviceClockStateKind.Edited, timingState.StateKind);
        Assert.Equal(harness.ViewModel.CalibrationChannelOptions, timingState.RevalidationRequiredChannelRoles);
        Assert.False(harness.ViewModel.StartScanCommand.CanExecute(null));
        Assert.False(harness.ViewModel.EnableMotorCommand.CanExecute("1"));
        Assert.False(InvokeTryBuildDebugWorkflowRequest(harness.ViewModel, 1, out _));

        await harness.ViewModel.StartScanCommand.ExecuteAsync(null);
        await harness.ViewModel.EnableMotorCommand.ExecuteAsync("1");

        Assert.Equal(0, workflow.ExecuteCount);
        Assert.Equal(0, session.SetMotorEnabledCallCount);
        Assert.True(harness.ViewModel.ApplyDeviceClockCommand.CanExecute(null));
        Assert.False(harness.ViewModel.ApplyParametersCommand.CanExecute(null));
        Assert.True(harness.ViewModel.RefreshMotionCommand.CanExecute(null));
        Assert.True(harness.ViewModel.DisableMotorCommand.CanExecute("1"));
        Assert.True(harness.ViewModel.StopMotorCommand.CanExecute("1"));
    }

    [Fact]
    public async Task DeviceGlobalClock_GivenLiveClockAndLoadedDraftWithStaleProfileClock_ThenProfileExposureRebindsWithoutReplacingLiveClock()
    {
        var staleProfile = new ScanChannelCalibrationProfile(
            new ScanParameterSnapshot(1_000, -10, 12, 8, 15, 30_000),
            ScanCalibrationRoiSettings.CreateDefault().Normalize(),
            14,
            64_000);
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var expectedMicroseconds = ScanTimingMath.ExposureTicksToMicroseconds(staleProfile.Parameters.ExposureTicks, staleProfile.Parameters.SysClockKhz);
        var expectedTicks = ScanTimingMath.NanosecondsToExposureTicks(expectedMicroseconds * 1_000d, 125_000);

        harness.ViewModel.SysClockMhz = "125";
        harness.ViewModel.SysClockKhz = "125000";
        await harness.FlushAsync();
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        harness.FilmProfileFiles.ImportedProfile = new ScanFilmParameterProfileSet(
            ScanFilmProfileDocumentService.CurrentSchemaVersionValue,
            "Loaded stale-clock profile",
            DateTimeOffset.UnixEpoch.AddDays(1),
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = staleProfile
            },
            "Red",
            ScanFilmAcquisitionSettings.CreateDefault(),
            null);

        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        await harness.ViewModel.ApplyStagedFilmProfileImportCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("125", harness.ViewModel.SysClockMhz);
        Assert.Equal("125000", harness.ViewModel.SysClockKhz);
        Assert.Equal(expectedMicroseconds.ToString("0.###", CultureInfo.InvariantCulture), harness.ViewModel.ExposureMicroseconds);
        Assert.Equal(expectedTicks.ToString(CultureInfo.InvariantCulture), harness.ViewModel.ExposureTicks);
        Assert.Equal(ScanDeviceClockStateKind.DeviceKnown, harness.ViewModel.DeviceTimingState.StateKind);
    }

    [Fact]
    public async Task DeviceGlobalClock_GivenDeviceKnownTiming_WhenOnlyExposureChanges_ThenTicksUpdateWithoutGlobalClockEditOrAllChannelRevalidation()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var initialExposure = ScanTimingMath.ExposureTicksToMicroseconds(1_000, 125_000).ToString("0.###", CultureInfo.InvariantCulture);
        var editedExposure = ScanTimingMath.ExposureTicksToMicroseconds(2_000, 125_000).ToString("0.###", CultureInfo.InvariantCulture);

        harness.ViewModel.SysClockMhz = "125";
        harness.ViewModel.SysClockKhz = "125000";
        harness.ViewModel.ExposureMicroseconds = initialExposure;
        await harness.FlushAsync();
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));

        harness.ViewModel.ExposureMicroseconds = editedExposure;
        await harness.FlushAsync();

        Assert.Equal("2000", harness.ViewModel.ExposureTicks);
        Assert.Equal("125000", harness.ViewModel.SysClockKhz);
        Assert.Equal(ScanDeviceClockStateKind.DeviceKnown, harness.ViewModel.DeviceTimingState.StateKind);
        Assert.Empty(harness.ViewModel.DeviceTimingState.RevalidationRequiredChannelRoles);
    }

    [Fact]
    public async Task DeviceGlobalClock_GivenConflictingLegacyChannelClock_WhenSelectionChanges_ThenMicrosecondsProjectAndTicksRebindToTheLiveClock()
    {
        var red = new ScanChannelCalibrationProfile(
            new ScanParameterSnapshot(1_000, -10, 12, 8, 15, 125_000),
            ScanCalibrationRoiSettings.CreateDefault().Normalize(),
            14,
            64_000);
        var green = new ScanChannelCalibrationProfile(
            new ScanParameterSnapshot(1_000, -10, 12, 8, 15, 30_000),
            ScanCalibrationRoiSettings.CreateDefault().Normalize(),
            14,
            64_000);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            }, "Red"));
        var expectedMicroseconds = ScanTimingMath.ExposureTicksToMicroseconds(green.Parameters.ExposureTicks, green.Parameters.SysClockKhz);
        var expectedTicks = (ushort)Math.Round(
            ((expectedMicroseconds * 125_000d / 1_000d) - 45_827d) / 6d,
            MidpointRounding.AwayFromZero);

        await harness.SelectChannelAsync("Red");
        harness.ViewModel.SysClockMhz = "125";
        await harness.FlushAsync();
        await harness.SelectChannelAsync("Green");

        Assert.Equal("125", harness.ViewModel.SysClockMhz);
        Assert.Equal(expectedMicroseconds.ToString("0.###", CultureInfo.InvariantCulture), harness.ViewModel.ExposureMicroseconds);
        Assert.Equal(expectedTicks.ToString(CultureInfo.InvariantCulture), harness.ViewModel.ExposureTicks);
    }

    [Fact]
    public async Task Todo17FocusMapping_GivenPersistedMapping_WhenDeviceSettingsInitialize_ThenEditorHydratesOnceFromPersistedValues()
    {
        var persistedMapping = new ScanFocusMotorMapping(1, 2, ZPositiveDirection: true, TiltPositiveDirection: true);
        var deviceSettings = new StatusDeviceSettings(ScanDeviceSettings.CreateDefault() with { FocusMotorMapping = persistedMapping });

        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, deviceSettings: deviceSettings);

        Assert.Equal("Motor2", harness.ViewModel.FocusMappingLeftMotor);
        Assert.Equal("Motor3", harness.ViewModel.FocusMappingRightMotor);
        Assert.Equal("Dir1", harness.ViewModel.FocusMappingZPositiveDirection);
        Assert.Equal("Dir1", harness.ViewModel.FocusMappingTiltPositiveDirection);

        harness.ViewModel.FocusMappingLeftMotor = "Motor1";
        await deviceSettings.InitializeAsync();
        await harness.FlushAsync();

        Assert.Equal("Motor1", harness.ViewModel.FocusMappingLeftMotor);
    }

    [Fact]
    public async Task Todo17AutofocusInputs_WhenEdited_ThenRefreshCanRunActionAndAllAutofocusCommands()
    {
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var propertyChanged = new List<string?>();
        var commandChanges = new List<string>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => propertyChanged.Add(eventArgs.PropertyName);
        harness.ViewModel.AutoFocusCommand.CanExecuteChanged += (_, _) => commandChanges.Add(nameof(ScanDebugViewModel.AutoFocusCommand));
        harness.ViewModel.QuickFocusCommand.CanExecuteChanged += (_, _) => commandChanges.Add(nameof(ScanDebugViewModel.QuickFocusCommand));
        harness.ViewModel.FineFocusCommand.CanExecuteChanged += (_, _) => commandChanges.Add(nameof(ScanDebugViewModel.FineFocusCommand));

        void AssertAutofocusCanExecute(bool expected)
        {
            Assert.Equal(expected, harness.ViewModel.CanRunAutoFocusAction);
            Assert.Equal(expected, harness.ViewModel.AutoFocusCommand.CanExecute(null));
            Assert.Equal(expected, harness.ViewModel.QuickFocusCommand.CanExecute(null));
            Assert.Equal(expected, harness.ViewModel.FineFocusCommand.CanExecute(null));
        }

        async Task AssertEditRefreshesAutofocusAvailabilityAsync(Action edit)
        {
            propertyChanged.Clear();
            commandChanges.Clear();

            edit();
            await harness.FlushAsync();

            Assert.Contains(nameof(ScanDebugViewModel.CanRunAutoFocusAction), propertyChanged);
            Assert.Contains(nameof(ScanDebugViewModel.AutoFocusCommand), commandChanges);
            Assert.Contains(nameof(ScanDebugViewModel.QuickFocusCommand), commandChanges);
            Assert.Contains(nameof(ScanDebugViewModel.FineFocusCommand), commandChanges);
        }

        AssertAutofocusCanExecute(true);
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusSampleRows = "96");
        AssertAutofocusCanExecute(true);
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusTiltProbeSteps = "0.75");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusZProbeSteps = "1.25");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusMotorIntervalUs = "600");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusMaxTiltIterations = "9");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusMaxZIterations = "11");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusSampleRows = "0");
        AssertAutofocusCanExecute(false);
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.AutofocusSampleRows = "96");
        AssertAutofocusCanExecute(true);
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.SelectedAutofocusPreset = ScanAutofocusPresetKind.Custom);
        Assert.Equal("ScanDebug_Runtime_AutofocusPresetCustom".GetLocalized(), harness.ViewModel.SelectedAutofocusPresetDisplayName);
        harness.ViewModel.SelectedAutofocusPreset = ScanAutofocusPresetKind.Standard;
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.SelectedAutofocusPresetKey = nameof(ScanAutofocusPresetKind.Custom));
        Assert.Equal(ScanAutofocusPresetKind.Custom, harness.ViewModel.SelectedAutofocusPreset);
        harness.ViewModel.SelectedAutofocusPreset = ScanAutofocusPresetKind.Standard;
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.SelectedAutofocusPresetDisplayName = "ScanDebug_Runtime_AutofocusPresetCustom".GetLocalized());
        Assert.Equal(ScanAutofocusPresetKind.Custom, harness.ViewModel.SelectedAutofocusPreset);
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.FocusMappingLeftMotor = "Motor2");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.FocusMappingRightMotor = "Motor1");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.FocusMappingRightMotor = "Motor2");
        AssertAutofocusCanExecute(false);
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.FocusMappingRightMotor = "Motor3");
        AssertAutofocusCanExecute(true);
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.FocusMappingZPositiveDirection = "Dir1");
        await AssertEditRefreshesAutofocusAvailabilityAsync(() => harness.ViewModel.FocusMappingTiltPositiveDirection = "Dir1");
        AssertAutofocusCanExecute(true);
    }

    [Fact]
    public async Task FocusAdvanced_ValidPreset_SeparatesResolvedLimitsFromEstimatedReadouts()
    {
        var session = new StatusSession();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, scanSession: session);
        var viewModel = harness.ViewModel;
        var settings = ScanDeviceSettings.CreateDefault().Normalize();
        var resolved = ScanAutofocusPresetResolver.Resolve(
            ScanAutofocusPresetCatalog.Get(ScanAutofocusPresetKind.Standard),
            settings.GetMotorSettings((settings.FocusMotorMapping ?? new ScanFocusMotorMapping()).LeftMotorId));

        Assert.Equal("ScanDebug_Runtime_AutofocusResolutionLimits".GetLocalizedFormat(
            resolved.TiltProbeSteps, resolved.Bounds.MaxTiltSteps,
            resolved.ZProbeSteps, resolved.Bounds.MaxZSteps), viewModel.AutofocusResolutionLimitsText);
        Assert.Equal("ScanDebug_Runtime_AutofocusEstimatedCaptures".GetLocalizedFormat(resolved.Bounds.CaptureCount),
            viewModel.AutofocusEstimatedCapturesText);
        Assert.Equal("ScanDebug_Runtime_AutofocusCumulativeTravel".GetLocalizedFormat(
            resolved.Bounds.TotalMovementMillimeters.ToString("0.###", CultureInfo.InvariantCulture)),
            viewModel.AutofocusCumulativeTravelText);
        Assert.Equal("ScanDebug_Runtime_AutofocusEstimatedDuration".GetLocalizedFormat(
            TimeSpan.FromMilliseconds(resolved.Bounds.EstimatedDurationMs).ToString(@"m\:ss", CultureInfo.InvariantCulture)),
            viewModel.AutofocusEstimatedDurationText);
        Assert.Equal("ScanDebug_Runtime_AutofocusInputLimits".GetLocalizedFormat(
            session.SingleTransferMaxRows, "0.001", 1u), viewModel.AutofocusInputLimitsText);
        Assert.Equal(Visibility.Visible, viewModel.AutofocusResolvedBoundsVisibility);
        Assert.Equal(Visibility.Collapsed, viewModel.AutofocusBoundsErrorVisibility);
        Assert.Empty(viewModel.AutofocusBoundsText);
    }

    [Fact]
    public async Task FocusAdvanced_InvalidInputOrMapping_ClearsEveryPreviousEstimateUntilValidAgain()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        viewModel.SelectedAutofocusPreset = ScanAutofocusPresetKind.Custom;
        Assert.NotEmpty(viewModel.AutofocusResolutionLimitsText);
        var notifications = new List<string?>();
        viewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);

        void AssertNoEstimate()
        {
            Assert.Empty(viewModel.AutofocusResolutionLimitsText);
            Assert.Empty(viewModel.AutofocusEstimatedCapturesText);
            Assert.Empty(viewModel.AutofocusCumulativeTravelText);
            Assert.Empty(viewModel.AutofocusEstimatedDurationText);
            Assert.Equal(Visibility.Collapsed, viewModel.AutofocusResolvedBoundsVisibility);
            Assert.Equal(Visibility.Visible, viewModel.AutofocusBoundsErrorVisibility);
            Assert.NotEmpty(viewModel.AutofocusBoundsText);
        }

        viewModel.AutofocusSampleRows = "not a number";
        AssertNoEstimate();
        Assert.Contains(nameof(ScanDebugViewModel.AutofocusResolvedBoundsVisibility), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.AutofocusBoundsErrorVisibility), notifications);

        viewModel.AutofocusSampleRows = "128";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusResolvedBoundsVisibility);
        Assert.Empty(viewModel.AutofocusBoundsText);

        viewModel.FocusMappingRightMotor = viewModel.FocusMappingLeftMotor;
        AssertNoEstimate();
        viewModel.FocusMappingRightMotor = "Motor3";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusResolvedBoundsVisibility);
        Assert.Equal(Visibility.Collapsed, viewModel.AutofocusBoundsErrorVisibility);
    }

    [Fact]
    public async Task FocusAdvanced_FieldLimits_HideNormalEchoesButShowInvalidInputsAndRealLimits()
    {
        var session = new StatusSession();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, scanSession: session);
        var viewModel = harness.ViewModel;
        viewModel.SelectedAutofocusPreset = ScanAutofocusPresetKind.Custom;

        void AssertNormalFieldsHidden()
        {
            Assert.Equal(Visibility.Collapsed, viewModel.AutofocusSampleRowsLimitVisibility);
            Assert.Equal(Visibility.Collapsed, viewModel.AutofocusTiltProbeStepsLimitVisibility);
            Assert.Equal(Visibility.Collapsed, viewModel.AutofocusZProbeStepsLimitVisibility);
            Assert.Equal(Visibility.Collapsed, viewModel.AutofocusMotorIntervalLimitVisibility);
            Assert.Equal(Visibility.Collapsed, viewModel.AutofocusMaxTiltIterationsLimitVisibility);
            Assert.Equal(Visibility.Collapsed, viewModel.AutofocusMaxZIterationsLimitVisibility);
        }

        AssertNormalFieldsHidden();
        viewModel.AutofocusSampleRows = "0";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusSampleRowsLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_LimitBoundedCurrentOutOfRange".GetLocalizedFormat(
            "ScanDebug_Runtime_LimitLabelSampleRows".GetLocalized(), 1, session.SingleTransferMaxRows, 0),
            viewModel.AutofocusSampleRowsLimitText);
        viewModel.AutofocusSampleRows = "128";

        viewModel.AutofocusTiltProbeSteps = "NaN";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusTiltProbeStepsLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_LimitDistanceInvalidNumber".GetLocalizedFormat(
            "ScanDebug_Runtime_LimitLabelTiltProbeDistance".GetLocalized()), viewModel.AutofocusTiltProbeStepsLimitText);
        viewModel.AutofocusTiltProbeSteps = "0.5";

        viewModel.AutofocusZProbeSteps = "0";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusZProbeStepsLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_LimitDistanceCurrentBelowMinimum".GetLocalizedFormat(
            "ScanDebug_Runtime_LimitLabelZProbeDistance".GetLocalized(), 0.001, 0d),
            viewModel.AutofocusZProbeStepsLimitText);
        viewModel.AutofocusZProbeSteps = "1";

        viewModel.AutofocusMotorIntervalUs = "bad";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusMotorIntervalLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_ErrorAutofocusIntervalMinimum".GetLocalizedFormat(1u), viewModel.AutofocusMotorIntervalLimitText);
        viewModel.AutofocusMotorIntervalUs = "500";

        viewModel.AutofocusMaxTiltIterations = "bad";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusMaxTiltIterationsLimitVisibility);
        Assert.NotEmpty(viewModel.AutofocusMaxTiltIterationsLimitText);
        viewModel.AutofocusMaxTiltIterations = "8";
        viewModel.AutofocusMaxZIterations = "-1";
        Assert.Equal(Visibility.Visible, viewModel.AutofocusMaxZIterationsLimitVisibility);
        Assert.NotEmpty(viewModel.AutofocusMaxZIterationsLimitText);
        viewModel.AutofocusMaxZIterations = "10";

        AssertNormalFieldsHidden();
        Assert.Equal(Visibility.Visible, viewModel.AutofocusResolvedBoundsVisibility);
    }

    [Fact]
    public async Task AutofocusInitialization_PendingDeviceSettingsDisableRequestUntilLoadedMechanicsAreAvailable()
    {
        var releaseInitialization = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deviceSettings = new StatusDeviceSettings(ScanDeviceSettings.CreateDefault() with
        {
            Motor1 = new ScanMotorMechanicalSettings(200, 16, 8.0),
            Motor3 = new ScanMotorMechanicalSettings(200, 8, 8.0),
            FocusMotorMapping = new ScanFocusMotorMapping(0, 2, ZPositiveDirection: true, TiltPositiveDirection: false)
        }, releaseInitialize: releaseInitialization);
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var autoFocus = new StatusAutoFocus();
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true,
            scanSession: session, autoFocus: autoFocus, deviceSettings: deviceSettings,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        try
        {
            Assert.False(InvokeTryBuildAutofocusRequest(harness.ViewModel, out var pendingError));
            Assert.False(string.IsNullOrWhiteSpace(pendingError));
            Assert.False(harness.ViewModel.AutoFocusCommand.CanExecute(null));
        }
        finally
        {
            releaseInitialization.TrySetResult(null);
            await (Task)typeof(ScanDebugViewModel).GetMethod("EnsureDeviceSettingsInitializedAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(harness.ViewModel, null)!;
            await harness.FlushAsync();
        }

        Assert.False(InvokeTryBuildAutofocusRequest(harness.ViewModel, out var initializedError));
        Assert.Contains("mechanics", initializedError, StringComparison.OrdinalIgnoreCase);
        Assert.False(harness.ViewModel.AutoFocusCommand.CanExecute(null));
        Assert.Equal(0, autoFocus.CallCount);
        Assert.Empty(session.MoveAndWaitRequests);
    }

    [Fact]
    public async Task Todo17Autofocus_GivenUnequalMappedMechanics_WhenRunRequested_ThenRejectsBeforeSessionOrAutofocusIo()
    {
        var autoFocus = new StatusAutoFocus();
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var deviceSettings = new StatusDeviceSettings(ScanDeviceSettings.CreateDefault() with
        {
            Motor1 = new ScanMotorMechanicalSettings(200, 16, 8.0),
            Motor3 = new ScanMotorMechanicalSettings(200, 8, 8.0),
            FocusMotorMapping = new ScanFocusMotorMapping(0, 2, ZPositiveDirection: true, TiltPositiveDirection: false)
        });
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            autoFocus: autoFocus,
            deviceSettings: deviceSettings,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        Assert.False(InvokeTryBuildAutofocusRequest(harness.ViewModel, out var error));
        Assert.Contains("mechanics", error, StringComparison.OrdinalIgnoreCase);
        Assert.False(harness.ViewModel.AutoFocusCommand.CanExecute(null));
        await harness.ViewModel.AutoFocusCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(0, autoFocus.CallCount);
        Assert.Empty(session.MoveAndWaitRequests);
        Assert.Empty(session.StopMotorRequests);
    }

    [Fact]
    public async Task Todo19_ExactMinimumRoi_ProfileProjectionDoesNotWidenPersistedRanges()
    {
        var exact = CreateRoi(100, 101, 0, 1, 100, 102, 104, 106, 100, 106);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile> { ["Blue"] = CreateProfile(1_000, exact) },
            null);

        await harness.SelectChannelAsync("Blue");

        Assert.Equal(exact, ReadPrivateField<ScanCalibrationRoiSettings>(harness.ViewModel, "_roiSettings"));
    }

    [Fact]
    public async Task Todo19_InvalidPendingFocusRoi_DirectAutoFocusReturnsBeforeInitializationWarmUpOrSessionIo()
    {
        var initializationEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseInitialization = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deviceSettings = new StatusDeviceSettings(initializeEntered: initializationEntered, releaseInitialize: releaseInitialization);
        var autoFocus = new StatusAutoFocus();
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            autoFocus: autoFocus,
            deviceSettings: deviceSettings,
            sessionCoordinator: coordinator);
        await initializationEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var invalid = ScanCalibrationRoiSettings.CreateDefault() with { FocusLeftRange = new ScanColumnRange(100, 101) };
        SetPrivateField(harness.ViewModel, "_roiSettings", invalid);

        var directExecution = harness.ViewModel.AutoFocusCommand.ExecuteAsync(null);
        await Task.Delay(250);
        var returnedBeforeInitialization = directExecution.IsCompleted;
        releaseInitialization.TrySetResult(null);
        await directExecution;
        await harness.ViewModel.QuickFocusCommand.ExecuteAsync(null);
        await harness.ViewModel.FineFocusCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.True(returnedBeforeInitialization);
        Assert.Equal(0, autoFocus.CallCount);
        Assert.Empty(coordinator.WarmUpRequests);
        Assert.Equal(0, coordinator.RunConnectedSessionStateCallCount);
        Assert.Empty(session.WarmUpEnabledRequests);
        Assert.Empty(session.SetMotorEnabledRequests);
        Assert.Empty(session.MoveAndWaitRequests);
        Assert.Empty(session.StopMotorRequests);
    }

    [Fact]
    public async Task Todo17Autofocus_GivenEqualMappedMechanics_WhenRunRequested_ThenPreservesMappedIdsAndDirections()
    {
        var autoFocus = new StatusAutoFocus((_, request, _, _, _) => Task.FromResult(new ScanAutofocusResult(request.SampleRows, 0, 0, 1, 1, 1, 0)));
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var deviceSettings = new StatusDeviceSettings(ScanDeviceSettings.CreateDefault() with
        {
            Motor2 = new ScanMotorMechanicalSettings(200, 32, 8.0),
            Motor3 = new ScanMotorMechanicalSettings(200, 32, 8.0),
            FocusMotorMapping = new ScanFocusMotorMapping(1, 2, ZPositiveDirection: true, TiltPositiveDirection: false)
        });
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            autoFocus: autoFocus,
            deviceSettings: deviceSettings,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        Assert.True(harness.ViewModel.AutoFocusCommand.CanExecute(null));
        await harness.ViewModel.AutoFocusCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var request = Assert.Single(autoFocus.Requests);
        Assert.Equal(new ScanFocusMotorMapping(1, 2, ZPositiveDirection: true, TiltPositiveDirection: false), request.FocusMotorMapping);
        Assert.True(request.TiltProbeSteps > 0);
        Assert.True(request.ZProbeSteps > 0);
    }

    [Fact]
    public async Task Todo17FocusMappingTest_GivenMoveFaultAfterBoundaryEntry_ThenClaimsMoveMotorStopsMappedMotorAndPreservesFailureStatus()
    {
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates())
        {
            MoveAndWaitFailure = new IOException("injected move failure")
        };
        var deviceSettings = new StatusDeviceSettings(ScanDeviceSettings.CreateDefault() with
        {
            FocusMotorMapping = new ScanFocusMotorMapping(1, 2, ZPositiveDirection: true, TiltPositiveDirection: false)
        });
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: deviceSettings,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        await harness.ViewModel.TestLeftFocusMappingCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var move = Assert.Single(session.MoveAndWaitRequests);
        Assert.Equal((byte)1, move.MotorId);
        Assert.True(move.Direction);
        Assert.Equal(4u, move.Steps);
        var stop = Assert.Single(session.StopMotorRequests);
        Assert.Equal((byte)1, stop.MotorId);
        Assert.False(stop.TokenCanBeCanceled);
        Assert.Contains("injected move failure", harness.ViewModel.FocusMappingStatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(session.SetMotorEnabledRequests);
    }

    [Fact]
    public async Task StopAllFocus_WhenIdleOffline_IsUnavailable()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        Assert.False(harness.ViewModel.StopAllFocusCommand.CanExecute(null));
    }

    [Fact]
    public async Task Todo17StopAllFocus_GivenOnlineAutofocusCancellationSynchronouslyClearsState_ThenCapturedMappedMotorsStillStop()
    {
        var autoFocusEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var autoFocus = new StatusAutoFocus(async (_, request, _, _, ct) =>
        {
            autoFocusEntered.TrySetResult(null);
            var completion = new TaskCompletionSource<ScanAutofocusResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = ct.Register(() => completion.TrySetCanceled(ct));
            return await completion.Task;
        });
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var deviceSettings = new StatusDeviceSettings(ScanDeviceSettings.CreateDefault() with
        {
            FocusMotorMapping = new ScanFocusMotorMapping(1, 2, ZPositiveDirection: true, TiltPositiveDirection: false)
        });
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            autoFocus: autoFocus,
            deviceSettings: deviceSettings,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        var autofocusTask = harness.ViewModel.AutoFocusCommand.ExecuteAsync(null);
        await autoFocusEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(harness.ViewModel.StopAllFocusCommand.CanExecute(null));
        harness.ViewModel.FocusMappingLeftMotor = "Motor1";
        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);
        await autofocusTask;
        Assert.False(harness.ViewModel.StopAllFocusCommand.CanExecute(null));
        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal([(byte)1, (byte)2], session.StopMotorRequests.Select(request => request.MotorId).Distinct().Order().ToArray());
        Assert.DoesNotContain(session.StopMotorRequests, request => request.MotorId == 0);
        Assert.Equal("ScanDebug_Runtime_StatusStopAllFocusLocalCleanup".GetLocalized(), harness.ViewModel.StatusText);
    }

    [Fact]
    public async Task Todo17StopAllFocus_GivenManualFocusWaitingForSettings_ThenQueuesNoMoveWaitOrScan()
    {
        var initializeEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseInitialize = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var motion = new FocusMotionProbe();
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var deviceSettings = new StatusDeviceSettings(
            ScanDeviceSettings.CreateDefault(),
            initializeEntered,
            releaseInitialize);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: deviceSettings,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        await initializeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var manualFocusTask = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);
        releaseInitialize.TrySetResult(null);
        await manualFocusTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(motion.ManualMoveRequests);
        Assert.Empty(motion.WaitRequests);
        Assert.Empty(motion.ScanRequests);
    }

    [Fact]
    public async Task Todo17StopAllFocus_GivenFirstManualLeftMoveBlocked_ThenQueuesNoRightMoveWaitOrScan()
    {
        var motion = new FocusMotionProbe { BlockFirstManualMove = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var manualFocusTask = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await motion.FirstManualMoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);
        motion.ReleaseFirstManualMove.TrySetResult(null);
        await manualFocusTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(motion.ManualMoveRequests);
        Assert.Empty(motion.WaitRequests);
        Assert.Empty(motion.ScanRequests);
    }

    [Fact]
    public async Task Todo17ManualFocusRelease_GivenFirstJogInProgress_ThenCompletesExactlyOneInitialJog()
    {
        var motion = new FocusMotionProbe { BlockFirstManualMove = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var manualFocusTask = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await motion.FirstManualMoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        harness.ViewModel.EndManualFocusHold();
        motion.ReleaseFirstManualMove.TrySetResult(null);
        await manualFocusTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, motion.ManualMoveRequests.Count);
        Assert.Equal(2, motion.WaitRequests.Count);
        Assert.Single(motion.ScanRequests);
    }

    [Fact]
    public async Task Todo17StopAllFocus_GivenMappingForwardCompletionBlocked_ThenQueuesNoReverse()
    {
        var motion = new FocusMotionProbe { BlockMappingForwardCompletion = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        var mappingTask = harness.ViewModel.TestLeftFocusMappingCommand.ExecuteAsync(null);
        await motion.MappingForwardCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);
        motion.ReleaseMappingForwardCompletion.TrySetResult(null);
        await mappingTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(motion.MappingMoveRequests);
    }

    [Fact]
    public async Task Todo17StopAllFocus_GivenFirstMappedStopFails_ThenAttemptsRemainingMappedStop()
    {
        var motion = new FocusMotionProbe
        {
            BlockMappingForwardCompletion = true,
            StopFailureMotorId = 0
        };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        var mappingTask = harness.ViewModel.TestLeftFocusMappingCommand.ExecuteAsync(null);
        await motion.MappingForwardCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);
        motion.ReleaseMappingForwardCompletion.TrySetResult(null);
        await mappingTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Contains(session.StopMotorRequests, request => request.MotorId == 0);
        Assert.Contains(session.StopMotorRequests, request => request.MotorId == 2);
    }

    [Fact]
    public async Task Todo17StopAllFocus_GivenCompletedMappingTest_ThenRepeatedStopIsSafe()
    {
        var motion = new FocusMotionProbe();
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        await harness.ViewModel.TestLeftFocusMappingCommand.ExecuteAsync(null);
        var stopsAfterMappingTest = session.StopMotorRequests.Count;

        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);
        await harness.ViewModel.StopAllFocusCommand.ExecuteAsync(null);

        Assert.Equal(stopsAfterMappingTest, session.StopMotorRequests.Count);
        Assert.Equal("ScanDebug_Runtime_StatusStopAllFocusLocalCleanup".GetLocalized(), harness.ViewModel.StatusText);
    }

    [Fact]
    public async Task Todo17Disconnect_GivenFirstManualLeftMoveBlocked_ThenQueuesNoFollowOnCommands()
    {
        using var connectionCts = new CancellationTokenSource();
        var motion = new FocusMotionProbe(connectionCts.Token) { BlockFirstManualMove = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var manualFocusTask = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await motion.FirstManualMoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        connectionCts.Cancel();
        motion.ReleaseFirstManualMove.TrySetResult(null);
        await manualFocusTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(motion.ManualMoveRequests);
        Assert.Empty(motion.WaitRequests);
        Assert.Empty(motion.ScanRequests);
    }

    [Fact]
    public async Task ManualFocusDistanceLimit_WhenDefaultDistanceIsValid_HidesNormalEcho()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        Assert.Equal("0.05", harness.ViewModel.ManualFocusDistanceMm);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualFocusDistanceLimitVisibility);
    }

    [Fact]
    public async Task ManualFocusDistanceLimit_WhenBelowMinimum_ShowsMinimumWarning()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        harness.ViewModel.ManualFocusDistanceMm = "0.0005";

        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualFocusDistanceLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_LimitDistanceCurrentBelowMinimum".GetLocalizedFormat(
            "ScanDebug_Runtime_LimitLabelManualFocusDistance".GetLocalized(), 0.001, 0.0005),
            harness.ViewModel.ManualFocusDistanceLimitText);
    }

    [Fact]
    public async Task ManualFocusDistanceLimit_WhenAboveMaximum_ShowsMaximumWarning()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        harness.ViewModel.ManualFocusDistanceMm = "1.001";

        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualFocusDistanceLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_ErrorManualFocusDistanceMaximum".GetLocalizedFormat("1.0"),
            harness.ViewModel.ManualFocusDistanceLimitText);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public async Task ManualFocusDistanceLimit_WhenNonfinite_ShowsFiniteValueWarning(string distance)
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        harness.ViewModel.ManualFocusDistanceMm = distance;

        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualFocusDistanceLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_ErrorManualFocusDistancePositive".GetLocalized(),
            harness.ViewModel.ManualFocusDistanceLimitText);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task ManualFocusDistanceLimit_WhenMissing_ShowsMinimumWarning(string distance)
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        harness.ViewModel.ManualFocusDistanceMm = distance;

        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualFocusDistanceLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_LimitDistanceMinimum".GetLocalizedFormat(
            "ScanDebug_Runtime_LimitLabelManualFocusDistance".GetLocalized(), 0.001),
            harness.ViewModel.ManualFocusDistanceLimitText);
    }

    [Fact]
    public async Task ManualFocusDistanceLimit_WhenInvalid_ShowsNumberWarning()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        harness.ViewModel.ManualFocusDistanceMm = "invalid";

        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualFocusDistanceLimitVisibility);
        Assert.Equal("ScanDebug_Runtime_LimitDistanceInvalidNumber".GetLocalizedFormat(
            "ScanDebug_Runtime_LimitLabelManualFocusDistance".GetLocalized()),
            harness.ViewModel.ManualFocusDistanceLimitText);
    }

    [Fact]
    public async Task ManualFocusDistanceLimit_WhenEdited_NotifiesVisibilityInBothDirections()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        harness.ViewModel.ManualFocusDistanceMm = "1.001";

        Assert.Contains(nameof(ScanDebugViewModel.ManualFocusDistanceLimitVisibility), notifications);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualFocusDistanceLimitVisibility);

        notifications.Clear();
        harness.ViewModel.ManualFocusDistanceMm = "0.05";

        Assert.Contains(nameof(ScanDebugViewModel.ManualFocusDistanceLimitVisibility), notifications);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.ManualFocusDistanceLimitVisibility);
    }

    [Fact]
    public async Task Todo17ManualFocusSafety_GivenDistanceJustOverMaximum_ThenRejectsBeforeSessionIo()
    {
        await AssertManualFocusRejectedBeforeSessionIoAsync(
            distanceMm: "1.001",
            intervalUs: null,
            ScanDeviceSettings.CreateDefault(),
            "ScanDebug_Runtime_ErrorManualFocusDistanceMaximum".GetLocalizedFormat("1.0"));
    }

    [Fact]
    public async Task Todo17ManualFocusSafety_GivenExactMaximumDistanceWithDefaultMechanics_ThenAcceptsOneJog()
    {
        var motion = new FocusMotionProbe { BlockFirstManualMove = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(),
            sessionCoordinator: coordinator);
        harness.ViewModel.ManualFocusDistanceMm = "1";

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var manualFocusTask = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await motion.FirstManualMoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        harness.ViewModel.EndManualFocusHold();
        motion.ReleaseFirstManualMove.TrySetResult(null);
        await manualFocusTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, coordinator.RunConnectedSessionStateCallCount);
        Assert.Equal(2, motion.ManualMoveRequests.Count);
        Assert.All(motion.ManualMoveRequests, request => Assert.Equal(400u, request.Steps));
        Assert.Equal(2, motion.WaitRequests.Count);
        Assert.Single(motion.ScanRequests);
    }

    [Fact]
    public async Task Todo17ManualFocusSafety_GivenStepCountOverMaximum_ThenRejectsBeforeSessionIo()
    {
        var extremeMechanics = new ScanMotorMechanicalSettings(1_000_001, 1, 1.0);
        var settings = ScanDeviceSettings.CreateDefault() with
        {
            Motor1 = extremeMechanics,
            Motor3 = extremeMechanics
        };

        await AssertManualFocusRejectedBeforeSessionIoAsync(
            distanceMm: "1",
            intervalUs: null,
            settings,
            "ScanDebug_Runtime_ErrorManualFocusStepRange".GetLocalizedFormat(1_000_000));
    }

    [Fact]
    public async Task Todo17ManualFocusSafety_GivenEstimatedDurationOverMaximum_ThenRejectsBeforeSessionIo()
    {
        await AssertManualFocusRejectedBeforeSessionIoAsync(
            distanceMm: "1",
            intervalUs: "75001",
            ScanDeviceSettings.CreateDefault(),
            "ScanDebug_Runtime_ErrorManualFocusDurationMaximum".GetLocalizedFormat(30_000));
    }

    [Fact]
    public async Task Todo17ManualFocusSafety_GivenExactStepAndDurationMaximums_ThenAcceptsOneJog()
    {
        var boundaryMechanics = new ScanMotorMechanicalSettings(1_000_000, 1, 1.0);
        var settings = ScanDeviceSettings.CreateDefault() with
        {
            Motor1 = boundaryMechanics,
            Motor3 = boundaryMechanics
        };
        var motion = new FocusMotionProbe { BlockFirstManualMove = true };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(settings),
            sessionCoordinator: coordinator);
        harness.ViewModel.ManualFocusDistanceMm = "1";
        harness.ViewModel.AutofocusMotorIntervalUs = "30";

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var manualFocusTask = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await motion.FirstManualMoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        harness.ViewModel.EndManualFocusHold();
        motion.ReleaseFirstManualMove.TrySetResult(null);
        await manualFocusTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, coordinator.RunConnectedSessionStateCallCount);
        Assert.Equal(2, motion.ManualMoveRequests.Count);
        Assert.All(motion.ManualMoveRequests, request => Assert.Equal(1_000_000u, request.Steps));
        Assert.All(motion.ManualMoveRequests, request => Assert.Equal(30_000u, request.IntervalNs));
        Assert.Equal(2, motion.WaitRequests.Count);
        Assert.Single(motion.ScanRequests);
    }

    private static async Task AssertManualFocusRejectedBeforeSessionIoAsync(
        string distanceMm,
        string? intervalUs,
        ScanDeviceSettings settings,
        string expectedError)
    {
        var motion = new FocusMotionProbe();
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            deviceSettings: new StatusDeviceSettings(settings),
            sessionCoordinator: coordinator);
        harness.ViewModel.ManualFocusDistanceMm = distanceMm;
        if (intervalUs is not null)
            harness.ViewModel.AutofocusMotorIntervalUs = intervalUs;

        harness.ViewModel.BeginManualFocusHold(positive: true);
        var manualFocusTask = ReadPrivateField<Task>(harness.ViewModel, "_manualFocusTask")!;
        await manualFocusTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, coordinator.RunConnectedSessionStateCallCount);
        Assert.Empty(motion.ManualMoveRequests);
        Assert.Empty(motion.WaitRequests);
        Assert.Empty(motion.ScanRequests);
        Assert.Equal(expectedError, harness.ViewModel.StatusText);
    }

    [Fact]
    public async Task Todo19_InvalidPendingAdcEdit_DisablesOnlyAdcCommandsAndDoesNotMutateDraftOrSession()
    {
        var session = new StatusSession(isConnected: true);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        var originalDraft = harness.Workspace.Snapshot.CurrentDraft;
        var canExecuteNotifications = 0;
        harness.ViewModel.AutoBlackAdjustCommand.CanExecuteChanged += (_, _) => canExecuteNotifications++;

        Assert.True(harness.ViewModel.AutoBlackAdjustCommand.CanExecute(null));
        harness.ViewModel.RoiStartInput = "not-a-number";

        Assert.False(harness.ViewModel.AutoBlackAdjustCommand.CanExecute(null));
        Assert.True(harness.ViewModel.AutoFocusCommand.CanExecute(null));
        harness.ViewModel.ApplySelectedRoiInputsCommand.Execute(null);
        await harness.FlushAsync();

        Assert.Equal("not-a-number", harness.ViewModel.RoiStartInput);
        Assert.Same(originalDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Empty(session.SetMotorEnabledRequests);
        Assert.True(canExecuteNotifications > 0);
    }

    [Fact]
    public async Task Todo19_RoiIssueNavigation_MapsOnlyExactOwnerAndFieldPath()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        ScanRoiIssueNavigationRequest? request = null;
        var requestCount = 0;
        var currentDraft = harness.Workspace.Snapshot.CurrentDraft;
        harness.ViewModel.RoiIssueNavigationRequested += navigation =>
        {
            request = navigation;
            requestCount++;
        };

        Assert.True(harness.ViewModel.TryNavigateToRoiIssue(new ScanRoiValidationIssue(
            ScanRoiOperationOwner.AutoFocus,
            ScanRoiValidationCode.Overlap,
            "FocusRightRange")));

        Assert.Equal("Focus Right", harness.ViewModel.SelectedRoiSelection);
        Assert.Equal(new ScanRoiIssueNavigationRequest(ScanRoiOperationOwner.AutoFocus, ScanRoiEditorTarget.FocusRight, "FocusRightRange"), request);
        Assert.False(harness.ViewModel.TryNavigateToRoiIssue(new ScanRoiValidationIssue(
            ScanRoiOperationOwner.AutoFocus,
            ScanRoiValidationCode.Overlap,
            "UnknownRange")));
        Assert.Equal("Focus Right", harness.ViewModel.SelectedRoiSelection);
        Assert.Equal(1, requestCount);
        Assert.Same(currentDraft, harness.Workspace.Snapshot.CurrentDraft);
    }

    [Fact]
    public async Task Todo23_MalformedImportPreservesCurrentDraftAndValidationAndDisablesApply()
    {
        var currentProfile = CreateProfile(1_000);
        var harness = await CreateAttachedHarnessAsync(
            EmptyProfiles,
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = currentProfile
            }, "Red"));
        harness.ViewModel.FilmProfileName = string.Empty;
        await harness.FlushAsync();
        var currentDraft = harness.Workspace.Snapshot.CurrentDraft;
        var currentIssues = harness.ViewModel.CurrentFilmProfileValidationIssues.ToArray();
        harness.FilmProfileFiles.ImportResult = new ScanFilmProfileFileImportResult(
            false,
            null,
            new ScanFilmProfileValidationResult(
            [
                new ScanFilmProfileValidationIssue(
                    ScanFilmProfileValidationCode.MalformedJson,
                    "document",
                    ScanFilmProfileValidationSeverity.Error,
                    "FilmProfile.Validation.MalformedJson")
            ]));

        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Same(currentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Equal(currentIssues, harness.ViewModel.CurrentFilmProfileValidationIssues);
        Assert.DoesNotContain(harness.ViewModel.CurrentFilmProfileValidationIssues, issue =>
            issue.Code == ScanFilmProfileValidationCode.InvalidProfileName
            && issue.FieldPath == "profileName");
        var stagedIssue = Assert.Single(harness.ViewModel.StagedFilmProfileImportValidationIssues);
        Assert.Equal(ScanFilmProfileValidationCode.MalformedJson, stagedIssue.Code);
        Assert.Equal("document", stagedIssue.FieldPath);
        Assert.NotSame(harness.ViewModel.CurrentFilmProfileValidationIssues, harness.ViewModel.StagedFilmProfileImportValidationIssues);
        Assert.False(harness.ViewModel.IsStagedFilmProfileImportValid);
        Assert.False(harness.ViewModel.CanApplyStagedFilmProfileImport);
        Assert.False(harness.ViewModel.ApplyStagedFilmProfileImportCommand.CanExecute(null));
        Assert.True(harness.ViewModel.DiscardStagedFilmProfileImportCommand.CanExecute(null));
        Assert.Equal(string.Empty, harness.ViewModel.FilmProfileName);
    }

    [Fact]
    public async Task Todo23_ValidStagedReviewDiscardPreservesCurrentDraftUntilApply()
    {
        var currentProfile = CreateProfile(1_000);
        var importedProfile = CreateProfile(2_000);
        var harness = await CreateAttachedHarnessAsync(
            EmptyProfiles,
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = currentProfile
            }, "Red"));
        harness.ViewModel.FilmProfileName = string.Empty;
        await harness.FlushAsync();
        var currentDraft = harness.Workspace.Snapshot.CurrentDraft;
        var currentIssueSnapshot = harness.ViewModel.CurrentFilmProfileValidationIssues
            .Select(issue => new
            {
                issue.Code,
                issue.FieldPath,
                issue.Severity,
                issue.MessageKey,
                MessageArguments = issue.MessageArguments.ToArray()
            })
            .ToArray();
        Assert.Empty(currentIssueSnapshot);

        void AssertCurrentValidationIsPreserved()
        {
            var actualIssues = harness.ViewModel.CurrentFilmProfileValidationIssues;
            Assert.Equal(currentIssueSnapshot.Length, actualIssues.Count);
            for (var index = 0; index < currentIssueSnapshot.Length; index++)
            {
                var expected = currentIssueSnapshot[index];
                var actual = actualIssues[index];
                Assert.Equal(expected.Code, actual.Code);
                Assert.Equal(expected.FieldPath, actual.FieldPath);
                Assert.Equal(expected.Severity, actual.Severity);
                Assert.Equal(expected.MessageKey, actual.MessageKey);
                Assert.Equal(expected.MessageArguments, actual.MessageArguments);
            }
        }

        harness.FilmProfileFiles.ImportedProfile = new ScanFilmParameterProfileSet(
            ScanFilmProfileDocumentService.CurrentSchemaVersionValue,
            "Imported profile",
            DateTimeOffset.UnixEpoch.AddDays(1),
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = importedProfile
            },
            "Red",
            ScanFilmAcquisitionSettings.CreateDefault(),
            null);

        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Same(currentDraft, harness.Workspace.Snapshot.CurrentDraft);
        AssertCurrentValidationIsPreserved();
        Assert.True(harness.ViewModel.HasPendingFilmProfileImportResult);
        Assert.Empty(harness.ViewModel.StagedFilmProfileImportValidationIssues);
        Assert.True(harness.ViewModel.IsStagedFilmProfileImportValid);
        Assert.True(harness.ViewModel.CanApplyStagedFilmProfileImport);
        Assert.True(harness.ViewModel.ApplyStagedFilmProfileImportCommand.CanExecute(null));

        harness.ViewModel.DiscardStagedFilmProfileImportCommand.Execute(null);
        await harness.FlushAsync();

        Assert.Same(currentDraft, harness.Workspace.Snapshot.CurrentDraft);
        AssertCurrentValidationIsPreserved();
        Assert.False(harness.ViewModel.HasPendingFilmProfileImportResult);
        Assert.False(harness.ViewModel.ApplyStagedFilmProfileImportCommand.CanExecute(null));

        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Same(currentDraft, harness.Workspace.Snapshot.CurrentDraft);
        AssertCurrentValidationIsPreserved();
        await harness.ViewModel.ApplyStagedFilmProfileImportCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("Imported profile", harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        Assert.Equal(importedProfile, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Red"]);
        Assert.False(harness.ViewModel.HasPendingFilmProfileImportResult);
        Assert.Empty(harness.ViewModel.StagedFilmProfileImportValidationIssues);
    }

    [Fact]
    public async Task CalibrationGuide_OfflineReadsOnlyStateAndDoesNotAuthorDraftOrSendDeviceCommands()
    {
        var parameters = new StatusParameters();
        var calibration = new StatusAutoCalibration(CreateProfile(1200).Parameters);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, parameters: parameters, autoCalibration: calibration);
        var before = harness.Workspace.Snapshot;
        var wasDirty = harness.ViewModel.HasUnsavedProfileChanges;

        Assert.Equal(ScanDebugCalibrationGuideStep.ConnectDevice, harness.ViewModel.CalibrationGuideStep);
        Assert.True(harness.ViewModel.CalibrationGuideActionEnabled);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.CalibrationGuideActionVisibility);
        Assert.All(ReadCalibrationGuideText(harness.ViewModel), text => Assert.False(string.IsNullOrWhiteSpace(text)));
        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Equal(wasDirty, harness.ViewModel.HasUnsavedProfileChanges);
        Assert.Equal(0, parameters.LoadCount);
        Assert.Equal(0, parameters.ChannelApplyCount);
        Assert.Equal(0, parameters.GlobalClockApplyCount);
        Assert.Null(calibration.LastAutoBlackInput);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
        Assert.Equal("Configuration file not saved yet", harness.ViewModel.CalibrationGuideSaveStatus);
    }

    [Fact]
    public async Task FilmProfileNavigation_EmptyDraftChannelRoiProjectionAndMotionMirrorsRemainClean()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var before = harness.Workspace.Snapshot;
        Assert.False(viewModel.HasUnsavedProfileChanges);
        Assert.False(ReadPrivateField<bool>(viewModel, "_hasInvalidFilmProfileInput"));

        _ = ReadCalibrationGuideText(viewModel);
        Assert.True(await viewModel.TrySelectCalibrationChannelAsync(viewModel.SelectedCalibrationChannel));
        viewModel.SelectedAdcRoiSelection = "BW Shield";
        viewModel.SelectedAdcRoiSelection = "BW Active";
        typeof(ScanDebugViewModel).GetMethod("RefreshRoiStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, null);
        viewModel.Motor1SpeedValue = viewModel.Motor1SpeedValue;
        viewModel.Motor2SpeedValue = viewModel.Motor2SpeedValue;
        viewModel.Motor3SpeedValue = viewModel.Motor3SpeedValue;
        viewModel.Motor1SpeedUnit = viewModel.Motor1SpeedUnit;
        viewModel.Motor2SpeedUnit = viewModel.Motor2SpeedUnit;
        viewModel.Motor3SpeedUnit = viewModel.Motor3SpeedUnit;
        await harness.FlushAsync();

        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.False(ReadPrivateField<bool>(viewModel, "_hasInvalidFilmProfileInput"));
        Assert.False(viewModel.HasUnsavedProfileChanges);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
    }

    [Fact]
    public async Task MotionBindingInitialization_NullSelectionRoundTripDoesNotDirtyEmptyDraftOrLoseDerivedInterval()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var before = harness.Workspace.Snapshot;
        var validation = viewModel.CurrentFilmProfileValidationIssues;
        var unit = viewModel.Motor2SpeedUnit;
        Assert.True(ReadPrivateField<bool>(viewModel, "_isMotor2SpeedDerivedFromInterval"));

        using (viewModel.BeginMotionInputBindingInitialization())
        {
            // Native deferred ItemsSource realization briefly publishes null SelectedItem.
            viewModel.Motor2SpeedUnit = null!;
            viewModel.Motor2SpeedUnit = unit;
        }

        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Same(validation, viewModel.CurrentFilmProfileValidationIssues);
        Assert.False(ReadPrivateField<bool>(viewModel, "_hasInvalidFilmProfileInput"));
        Assert.True(ReadPrivateField<bool>(viewModel, "_isMotor2SpeedDerivedFromInterval"));
        Assert.False(viewModel.HasUnsavedProfileChanges);
    }

    [Fact]
    public async Task MotionBindingInitialization_NestedScopesAndExceptionRestoreRealEditTracking()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        var unit = viewModel.Motor2SpeedUnit;

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using var outer = viewModel.BeginMotionInputBindingInitialization();
            using (viewModel.BeginMotionInputBindingInitialization())
            {
                viewModel.Motor2SpeedUnit = null!;
                viewModel.Motor2SpeedUnit = unit;
            }
            Assert.Equal(1, ReadPrivateField<int>(viewModel, "_motionInputBindingInitializationDepth"));
            viewModel.Motor2SpeedUnit = null!;
            viewModel.Motor2SpeedUnit = unit;
            Assert.False(viewModel.HasUnsavedProfileChanges);
            throw new InvalidOperationException("initialization failed");
        }));

        Assert.Equal(0, ReadPrivateField<int>(viewModel, "_motionInputBindingInitializationDepth"));
        viewModel.Motor2SpeedValue = "bad";
        Assert.True(ReadPrivateField<bool>(viewModel, "_hasInvalidFilmProfileInput"));
        Assert.True(viewModel.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
    }

    [Fact]
    public async Task MotionBindingInitialization_PreservesExistingUnsavedInvalidEdits()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var viewModel = harness.ViewModel;
        viewModel.ExposureMicroseconds = "bad";
        var before = harness.Workspace.Snapshot;
        var validation = viewModel.CurrentFilmProfileValidationIssues;
        var unit = viewModel.Motor2SpeedUnit;
        Assert.True(viewModel.HasUnsavedProfileChanges);

        using (viewModel.BeginMotionInputBindingInitialization())
        {
            viewModel.Motor2SpeedUnit = null!;
            viewModel.Motor2SpeedUnit = unit;
        }

        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Same(validation, viewModel.CurrentFilmProfileValidationIssues);
        Assert.True(ReadPrivateField<bool>(viewModel, "_hasInvalidFilmProfileInput"));
        Assert.True(viewModel.HasUnsavedProfileChanges);
        Assert.Equal("bad", viewModel.ExposureMicroseconds);
    }

    [Fact]
    public async Task MotionBindingInitialization_PreservesSavedMotorIntervalAndSubsequentValidUserEditAuthorsDraft()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        var viewModel = harness.ViewModel;
        viewModel.SelectedScanMotor = "Motor2";
        viewModel.MotorDistancePerLineValue = string.Empty;
        harness.Workspace.MarkExported(Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document));
        await harness.FlushAsync();
        var before = harness.Workspace.Snapshot;
        var initialInterval = before.CurrentDraft.AcquisitionSettings!.MotorIntervalNs;
        var unit = viewModel.Motor2SpeedUnit;
        var speed = viewModel.Motor2SpeedValue;
        Assert.False(viewModel.HasUnsavedProfileChanges);

        using (viewModel.BeginMotionInputBindingInitialization())
        {
            viewModel.Motor2SpeedUnit = null!;
            viewModel.Motor2SpeedUnit = unit;
        }

        Assert.Same(before, harness.Workspace.Snapshot);
        Assert.Equal(initialInterval, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings!.MotorIntervalNs);
        Assert.False(viewModel.HasUnsavedProfileChanges);

        viewModel.Motor2SpeedValue = (decimal.Parse(speed, CultureInfo.InvariantCulture) * 2).ToString(CultureInfo.InvariantCulture);
        Assert.True(viewModel.HasUnsavedProfileChanges);
        Assert.True(harness.Workspace.Snapshot.IsDirty);
        Assert.NotEqual(initialInterval, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings!.MotorIntervalNs);
    }

    [Theory]
    [InlineData(true, ScanDebugCalibrationGuideStep.PrepareDeviceClock)]
    [InlineData(false, ScanDebugCalibrationGuideStep.PrepareChannelParameters)]
    public async Task CalibrationGuide_InvalidParametersNamesTheActualEditor(bool invalidClock, ScanDebugCalibrationGuideStep expectedStep)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"), connected: true);
        if (invalidClock)
            harness.ViewModel.SysClockMhz = "bad";
        else
            harness.ViewModel.ExposureMicroseconds = "bad";
        var before = harness.Workspace.Snapshot;

        Assert.Equal(expectedStep, harness.ViewModel.CalibrationGuideStep);
        Assert.Equal("Preparation needed", harness.ViewModel.CalibrationGuideParametersStatus);
        Assert.Same(before, harness.Workspace.Snapshot);
    }

    [Fact]
    public async Task CalibrationGuide_ReusableLibraryProfileDoesNotClaimCurrentCalibrationOrApplication()
    {
        var profile = CreateProfile(1000);
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile> { ["Red"] = profile };
        var harness = await CreateAttachedHarnessAsync(profiles, CreateDraft(profiles, "Red"), connected: true);
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));

        Assert.Equal(ScanDebugCalibrationGuideStep.ShowCalibrationActions, harness.ViewModel.CalibrationGuideStep);
        Assert.Equal(Visibility.Visible, harness.ViewModel.CalibrationGuideActionVisibility);
        Assert.Equal("Available", harness.ViewModel.CalibrationGuideParametersStatus);
        Assert.Equal("Current calibration unconfirmed", harness.ViewModel.CalibrationGuideCalibrationStatus);
        Assert.Equal("No candidate yet", harness.ViewModel.CalibrationGuideReviewStatus);
        Assert.Contains("reads the device parameters", harness.ViewModel.CalibrationGuideDetail, StringComparison.Ordinal);
        Assert.Equal(Visibility.Collapsed, harness.ViewModel.AcquisitionCalibrationSummaryVisibility);
        Assert.Empty(harness.ViewModel.AcquisitionCalibrationSummaryText);
        Assert.All(harness.ViewModel.AcquisitionChannels, channel => Assert.Equal(Visibility.Visible, channel.CalibrationStatusVisibility));
        Assert.True(harness.ViewModel.AcquisitionChannels.Select(channel => channel.CalibrationStatusText).Distinct().Count() > 1);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("150")]
    public async Task CalibrationGuide_InvalidOrUnappliedAdcRoiStaysOnRoiPreparation(string start)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"), connected: true);
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        harness.ViewModel.SelectedAdcRoiSelection = "BW Active";
        var applied = ReadPrivateField<ScanCalibrationRoiSettings>(harness.ViewModel, "_roiSettings")!;
        harness.ViewModel.AdcRoiStartInput = start;
        var before = harness.Workspace.Snapshot;

        Assert.Equal(ScanDebugCalibrationGuideStep.ReviewAdcRoi, harness.ViewModel.CalibrationGuideStep);
        Assert.NotEqual("Available", harness.ViewModel.CalibrationGuideRoiStatus);
        Assert.Contains("applied ranges", harness.ViewModel.CalibrationGuideDetail, StringComparison.Ordinal);
        Assert.Equal(applied, ReadPrivateField<ScanCalibrationRoiSettings>(harness.ViewModel, "_roiSettings"));
        Assert.Same(before, harness.Workspace.Snapshot);
    }

    [Fact]
    public async Task CalibrationGuide_PendingCandidateTakesPriorityEvenOffline()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var snapshot = CreateProfile(1000).Parameters;
        harness.ViewModel.PendingCalibrationResult = PendingCalibrationResult.Create(snapshot, snapshot,
            new ScanCalibrationMetrics(0, 0, 0, 0), new ScanCalibrationMetrics(0, 0, 0, 0),
            new CalibrationCandidateContext(harness.ViewModel.SelectedCalibrationChannel, "workspace", "device"));
        var before = harness.Workspace.Snapshot;

        Assert.Equal(ScanDebugCalibrationGuideStep.ReviewCandidate, harness.ViewModel.CalibrationGuideStep);
        Assert.Equal("Review pending", harness.ViewModel.CalibrationGuideReviewStatus);
        Assert.True(harness.ViewModel.CalibrationGuideActionEnabled);
        Assert.Equal(Visibility.Visible, harness.ViewModel.CalibrationGuideActionVisibility);
        Assert.Same(before, harness.Workspace.Snapshot);
    }

    [Fact]
    public async Task CalibrationGuide_RunningOperationDisablesNextNavigationAndNotifiesAllSteps()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"), connected: true);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        harness.ViewModel.IsAutoCalibrating = true;

        Assert.Equal(ScanDebugCalibrationGuideStep.None, harness.ViewModel.CalibrationGuideStep);
        Assert.False(harness.ViewModel.CalibrationGuideActionEnabled);
        Assert.Equal("In progress", harness.ViewModel.CalibrationGuideCalibrationStatus);
        Assert.Contains(nameof(ScanDebugViewModel.CalibrationGuideTitle), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.CalibrationGuideActionVisibility), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.CalibrationGuideCalibrationStatus), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.CalibrationGuideSaveStatus), notifications);
    }

    [Fact]
    public async Task CalibrationGuide_AutoResultRequiresReviewAndLibrarySaveStillRequiresConfigurationFileSave()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            autoCalibration: new StatusAutoCalibration(CreateProfile(1200).Parameters), connected: true,
            deviceSettings: CreateFullV6DeviceSettings());
        harness.ViewModel.SysClockMhz = "48";
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));

        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal(ScanDebugCalibrationGuideStep.ReviewCandidate, harness.ViewModel.CalibrationGuideStep);
        Assert.Equal("Review pending", harness.ViewModel.CalibrationGuideCalibrationStatus);

        await harness.ViewModel.AcceptAndSavePendingCalibrationCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal(PendingCalibrationResultState.AcceptAndSave, harness.ViewModel.PendingCalibrationResult!.State);
        Assert.NotEmpty(harness.Repository.SavedProfileRoles);
        Assert.Equal(ScanDebugCalibrationGuideStep.SaveConfiguration, harness.ViewModel.CalibrationGuideStep);
        Assert.Equal("Current candidate accepted", harness.ViewModel.CalibrationGuideReviewStatus);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);

        harness.FilmProfileFiles.ExportSucceeds = true;
        harness.FilmProfileFiles.ExportFileName = "Verified.json";
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal("Configuration file saved", harness.ViewModel.CalibrationGuideSaveStatus);
        Assert.Equal("Configuration file saved", harness.ViewModel.CalibrationGuideTitle);
    }

    [Fact]
    public async Task CalibrationGuide_AcceptedCandidateWithOtherConfigurationErrorsLeadsToReviewBeforeScan()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"), connected: true);
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        PublishAcceptedCalibrationGuideCandidate(harness.ViewModel);
        harness.ViewModel.CurrentFilmProfileValidationIssues =
        [CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "acquisitionSettings.rows", "FilmProfile.Validation.AcquisitionInputInvalid")];

        Assert.True(harness.ViewModel.SaveFilmProfileJsonCommand.CanExecute(null));
        Assert.False(harness.ViewModel.CanSaveFilmProfileForScan);
        Assert.Equal(ScanDebugCalibrationGuideStep.ReviewConfiguration, harness.ViewModel.CalibrationGuideStep);
        Assert.True(harness.ViewModel.CalibrationGuideActionEnabled);
    }

    [Fact]
    public async Task CalibrationGuide_AcceptEnumDuringDeviceApplyDoesNotClaimCandidateAcceptedYet()
    {
        var entered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parameters = new StatusParameters(applyEntered: entered, releaseApply: release);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            attachRuntimeBindings: true, connected: true, parameters: parameters);
        var context = GetCalibrationGuideCandidateContext(harness.ViewModel);
        var profile = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles[harness.ViewModel.SelectedCalibrationChannel];
        harness.ViewModel.PendingCalibrationResult = PendingCalibrationResult.Create(profile.Parameters, profile.Parameters,
            new ScanCalibrationMetrics(0, 0, 0, 0), new ScanCalibrationMetrics(0, 0, 0, 0), context,
            roiSettings: profile.RoiSettings);

        var acceptance = harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try
        {
            Assert.Equal(PendingCalibrationResultState.Accept, harness.ViewModel.PendingCalibrationResult!.State);
            Assert.Equal(ScanDebugCalibrationGuideStep.None, harness.ViewModel.CalibrationGuideStep);
            Assert.NotEqual("Current candidate accepted", harness.ViewModel.CalibrationGuideReviewStatus);
            Assert.Equal(1, parameters.ChannelApplyCount);
        }
        finally
        {
            release.TrySetResult(null);
            await acceptance;
        }
    }

    private static string[] ReadCalibrationGuideText(ScanDebugViewModel viewModel) =>
    [viewModel.CalibrationGuideTitle, viewModel.CalibrationGuideDetail, viewModel.CalibrationGuideActionText,
     viewModel.CalibrationGuideConnectionStatus, viewModel.CalibrationGuideParametersStatus,
     viewModel.CalibrationGuideRoiStatus, viewModel.CalibrationGuideCalibrationStatus,
     viewModel.CalibrationGuideReviewStatus, viewModel.CalibrationGuideSaveStatus];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CalibrationGuide_AcceptValidParametersRechecksInvalidInputWithoutMaskingOtherConfigurationErrors(bool invalidColor)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            autoCalibration: new StatusAutoCalibration(CreateProfile(1200).Parameters), connected: true,
            deviceSettings: CreateFullV6DeviceSettings());
        harness.ViewModel.SysClockMhz = "48";
        harness.ViewModel.Adc1Offset = "bad";
        if (invalidColor)
            harness.ViewModel.ScanRecipeOutputGamma = "bad";
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
        Assert.True(ReadPrivateField<bool>(harness.ViewModel, "_hasInvalidFilmProfileInput"));

        await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
        await harness.ViewModel.AcceptPendingCalibrationCommand.ExecuteAsync(null);
        harness.ViewModel.ValidateFilmProfileCommand.Execute(null);
        await harness.FlushAsync();

        Assert.Equal(PendingCalibrationResultState.Accept, harness.ViewModel.PendingCalibrationResult!.State);
        Assert.Equal(invalidColor, ReadPrivateField<bool>(harness.ViewModel, "_hasInvalidFilmProfileInput"));
        Assert.True(harness.ViewModel.SaveFilmProfileJsonCommand.CanExecute(null));
        Assert.Equal(!invalidColor, harness.ViewModel.CanSaveFilmProfileForScan);
        Assert.True(harness.ViewModel.HasUnsavedProfileChanges);
        if (invalidColor)
        {
            Assert.NotEmpty(harness.ViewModel.CurrentFilmProfileValidationIssues);
            Assert.Equal(ScanDebugCalibrationGuideStep.ReviewConfiguration, harness.ViewModel.CalibrationGuideStep);
        }
        else
        {
            Assert.Empty(harness.ViewModel.CurrentFilmProfileValidationIssues);
            Assert.Equal(ScanDebugCalibrationGuideStep.SaveConfiguration, harness.ViewModel.CalibrationGuideStep);
        }
    }

    private static CalibrationCandidateContext GetCalibrationGuideCandidateContext(ScanDebugViewModel viewModel)
        => Assert.IsType<CalibrationCandidateContext>(typeof(ScanDebugViewModel)
            .GetMethod("CreateCalibrationCandidateContext", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, null));

    private static void PublishAcceptedCalibrationGuideCandidate(ScanDebugViewModel viewModel)
    {
        var parameters = ReadPrivateField<IScanParameterService>(viewModel, "_parameters")!;
        Assert.True(parameters.TryParseInput(viewModel.ExposureMicroseconds, viewModel.Adc1Offset, viewModel.Adc1Gain,
            viewModel.Adc2Offset, viewModel.Adc2Gain, viewModel.SysClockMhz, out var snapshot, out _));
        var context = GetCalibrationGuideCandidateContext(viewModel);
        viewModel.PendingCalibrationResult = PendingCalibrationResult.Create(snapshot, snapshot,
            new ScanCalibrationMetrics(0, 0, 0, 0), new ScanCalibrationMetrics(0, 0, 0, 0), context,
            roiSettings: ReadPrivateField<ScanCalibrationRoiSettings>(viewModel, "_roiSettings")).Accept(context);
    }

    [Fact]
    public async Task Todo23_CurrentValidationIssueDisplays_ProjectGlobalAndSectionsWithoutStagedOwnership()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);
        var profileNameIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidProfileName, "profileName", "FilmProfile.Validation.ProfileNameInvalid");
        var acquisitionIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "acquisitionSettings.rows", "FilmProfile.Validation.AcquisitionInputInvalid");
        var channelIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelParameters, "channelProfiles.Red.parameters", "FilmProfile.Validation.ChannelParametersInvalid");
        var unknownIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.MissingRequiredProperty, "future.path", "FilmProfile.Validation.GenericInputInvalid", ScanFilmProfileValidationSeverity.Warning);
        var stagedIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.MalformedJson, "document", "FilmProfile.Validation.MalformedJson");

        harness.ViewModel.CurrentFilmProfileValidationIssues = [unknownIssue, channelIssue, acquisitionIssue, profileNameIssue];
        harness.ViewModel.StagedFilmProfileImportValidationIssues = [stagedIssue];
        await harness.FlushAsync();

        Assert.Equal(4, harness.ViewModel.CurrentFilmProfileValidationIssueDisplays.Count);
        Assert.Single(harness.ViewModel.BasicCurrentFilmProfileValidationIssueDisplays);
        Assert.Single(harness.ViewModel.AcquisitionCurrentFilmProfileValidationIssueDisplays);
        Assert.Contains(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays, display => ReferenceEquals(display.Issue, channelIssue) && display.CanNavigate);
        Assert.Contains(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays, display => ReferenceEquals(display.Issue, unknownIssue) && !display.CanNavigate);
        Assert.All(harness.ViewModel.StagedFilmProfileImportValidationIssueDisplays, display => Assert.False(display.CanNavigate));
        Assert.Equal(harness.ViewModel.CurrentFilmProfileValidationHeadline, harness.ViewModel.CurrentFilmProfileValidationIssueCountText);
        Assert.Equal(harness.ViewModel.BasicCurrentFilmProfileValidationHeadline, harness.ViewModel.BasicCurrentFilmProfileValidationIssueCountText);
        Assert.Equal(harness.ViewModel.AcquisitionCurrentFilmProfileValidationHeadline, harness.ViewModel.AcquisitionCurrentFilmProfileValidationIssueCountText);
        Assert.Equal(harness.ViewModel.StagedFilmProfileImportValidationHeadline, harness.ViewModel.StagedFilmProfileImportValidationIssueCountText);
        Assert.DoesNotContain(Environment.NewLine, harness.ViewModel.CurrentFilmProfileValidationHeadline, StringComparison.Ordinal);
        Assert.Contains(nameof(ScanDebugViewModel.CurrentFilmProfileValidationIssueDisplays), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.BasicCurrentFilmProfileValidationIssueDisplays), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.AcquisitionCurrentFilmProfileValidationIssueDisplays), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.StagedFilmProfileImportValidationIssueDisplays), notifications);
    }

    [Fact]
    public async Task Todo23_CurrentSectionValidationSeverity_UsesMappedCurrentIssuesOnly()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var basicWarning = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.InvalidProfileName,
            "profileName",
            "FilmProfile.Validation.ProfileNameInvalid",
            ScanFilmProfileValidationSeverity.Warning);
        var acquisitionError = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.InvalidAcquisitionInput,
            "acquisitionSettings.rows",
            "FilmProfile.Validation.AcquisitionInputInvalid");

        harness.ViewModel.CurrentFilmProfileValidationIssues = [basicWarning, acquisitionError];
        await harness.FlushAsync();

        Assert.Equal(InfoBarSeverity.Error, harness.ViewModel.CurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Warning, harness.ViewModel.BasicCurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Error, harness.ViewModel.AcquisitionCurrentFilmProfileValidationSeverity);
    }

    [Fact]
    public async Task CurrentValidation_WhenValidationHasNotRun_DoesNotReportZeroAsValid()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        Assert.Equal("Not validated", harness.ViewModel.CurrentFilmProfileValidationHeadline);
        Assert.Equal("Not validated", harness.ViewModel.BasicCurrentFilmProfileValidationHeadline);
        Assert.Equal("Not validated", harness.ViewModel.AcquisitionCurrentFilmProfileValidationHeadline);
        Assert.Equal(InfoBarSeverity.Informational, harness.ViewModel.CurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Informational, harness.ViewModel.BasicCurrentFilmProfileValidationSeverity);
    }

    [Fact]
    public async Task FilmProfileCheck_UntouchedInvalidInputsReportIssuesWithoutChangingCleanDraft()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var initialSnapshot = harness.Workspace.Snapshot;
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
        Assert.False(initialSnapshot.IsDirty);

        harness.ViewModel.ValidateFilmProfileCommand.Execute(null);
        await harness.FlushAsync();

        Assert.NotEmpty(harness.ViewModel.CurrentFilmProfileValidationIssues);
        Assert.Same(initialSnapshot.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
    }

    [Fact]
    public async Task FilmProfileCheck_ValidCleanDraftDoesNotReauthorOrExportConfiguration()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        var export = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document);
        harness.Workspace.MarkExported(export);
        await harness.FlushAsync();
        var initialDraft = harness.Workspace.Snapshot.CurrentDraft;
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);

        harness.ViewModel.ValidateFilmProfileCommand.Execute(null);
        await harness.FlushAsync();

        Assert.Empty(harness.ViewModel.CurrentFilmProfileValidationIssues);
        Assert.Same(initialDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
    }

    [Fact]
    public async Task FilmProfileCheck_UserEditedInvalidInputKeepsDirtyStateAndShowsNearbyReason()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var export = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.BuildExportDocument().Document.Document);
        harness.Workspace.MarkExported(export);
        await harness.FlushAsync();
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        harness.ViewModel.ExposureMicroseconds = "bad";
        Assert.True(harness.ViewModel.HasUnsavedProfileChanges);
        var draftBeforeCheck = harness.Workspace.Snapshot.CurrentDraft;

        harness.ViewModel.ValidateFilmProfileCommand.Execute(null);
        await harness.FlushAsync();

        Assert.True(harness.ViewModel.HasUnsavedProfileChanges);
        Assert.Same(draftBeforeCheck, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Contains("exposure", harness.ViewModel.ChannelParameterValidationMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("μs", harness.ViewModel.ChannelParameterValidationMessage, StringComparison.Ordinal);
        Assert.Contains(harness.ViewModel.ExposureInputRangeText, harness.ViewModel.ChannelParameterValidationMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("tick", harness.ViewModel.ChannelInputFeedbackText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("channel details", harness.ViewModel.ChannelInputFeedbackText, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(harness.ViewModel.ChannelClockValidationMessage);
        Assert.Contains(nameof(ScanDebugViewModel.ChannelParameterValidationMessage), notifications);
    }

    [Theory]
    [InlineData("333")]
    [InlineData("invalid")]
    public async Task FilmProfileDirty_InitialIncompleteInputReturnsToCleanWhenRowsAreReverted(string editedRows)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        var original = harness.Workspace.Snapshot;
        var rows = vm.SelectedRows;

        vm.SelectedRows = editedRows;
        Assert.True(vm.HasUnsavedProfileChanges);
        vm.SelectedRows = rows;

        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
        Assert.Same(original.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        vm.ValidateFilmProfileCommand.Execute(null);
        Assert.NotEmpty(vm.CurrentFilmProfileValidationIssues);
        Assert.False(vm.HasUnsavedProfileChanges);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("1000")]
    public async Task FilmProfileDirty_LoadedParameterReturnsToCleanAfterInvalidTextIsReverted(string editedExposure)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        harness.Workspace.MarkExported(harness.Workspace.BuildExportDocument().Document.Document!);
        await harness.FlushAsync();
        var vm = harness.ViewModel;
        var exposure = vm.ExposureMicroseconds;

        vm.ExposureMicroseconds = editedExposure;
        Assert.True(vm.HasUnsavedProfileChanges);
        vm.ExposureMicroseconds = exposure;

        var snapshot = harness.Workspace.Snapshot;
        var inputs = Assert.IsType<ScanFilmProfileEditorInputs>(typeof(ScanDebugViewModel).GetMethod("CaptureFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null));
        var baselineInputs = Assert.IsType<ScanFilmProfileEditorInputs>(ReadPrivateField<ScanFilmProfileEditorInputs>(vm, "_filmProfileEditorInputBaseline"));
        var rawDifferences = inputs.GlobalInputs.Where(pair => baselineInputs.GlobalInputs.GetValueOrDefault(pair.Key) != pair.Value)
            .Select(pair => $"{pair.Key}: {baselineInputs.GlobalInputs.GetValueOrDefault(pair.Key)} => {pair.Value}")
            .Concat(inputs.ChannelInputs.SelectMany(channel => channel.Value.Where(pair => baselineInputs.ChannelInputs.GetValueOrDefault(channel.Key)?.GetValueOrDefault(pair.Key) != pair.Value)
                .Select(pair => $"{channel.Key}.{pair.Key}: {baselineInputs.ChannelInputs.GetValueOrDefault(channel.Key)?.GetValueOrDefault(pair.Key)} => {pair.Value}")));
        Assert.False(vm.HasUnsavedProfileChanges, $"Workspace dirty: {snapshot.IsDirty}; raw differences: {string.Join("; ", rawDifferences)}; current: {System.Text.Json.JsonSerializer.Serialize(snapshot.CurrentDraft)}; baseline: {System.Text.Json.JsonSerializer.Serialize(snapshot.BaselineDraft)}");
        Assert.False(harness.Workspace.Snapshot.IsDirty);
        Assert.DoesNotContain(vm.CurrentFilmProfileValidationIssues, issue => issue.MessageKey == "FilmProfile.Validation.ExposureInputInvalid");
    }

    [Fact]
    public async Task FilmProfileDirty_InvalidChannelTextSurvivesChannelRoundTrip()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        harness.Workspace.MarkExported(harness.Workspace.BuildExportDocument().Document.Document!);
        await harness.FlushAsync();
        var vm = harness.ViewModel;
        var role = vm.SelectedCalibrationChannel;
        var nextRole = vm.CalibrationChannelOptions.First(candidate => !string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase)
            && harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey(candidate));
        vm.ExposureMicroseconds = "unfinished exposure";

        await harness.SelectChannelAsync(nextRole);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.NotEqual("unfinished exposure", vm.ExposureMicroseconds);
        await harness.SelectChannelAsync(role);

        Assert.Equal("unfinished exposure", vm.ExposureMicroseconds);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
    }

    [Fact]
    public async Task FilmProfileDirty_ExplicitNewProfileRemainsUnsavedWhenEditIsReverted()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        await harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        var vm = harness.ViewModel;
        var rows = vm.SelectedRows;
        vm.SelectedRows = "333";
        vm.SelectedRows = rows;

        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
    }

    [Fact]
    public async Task FilmProfileDirty_CanceledImportRetainsInvalidInputAndItsOriginalBaseline()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        var rows = vm.SelectedRows;
        vm.SelectedRows = "invalid";
        harness.FilmProfileFiles.ImportResult = new ScanFilmProfileFileImportResult(true, null, null);

        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal("invalid", vm.SelectedRows);
        Assert.True(vm.HasUnsavedProfileChanges);
        vm.SelectedRows = rows;

        Assert.False(vm.HasUnsavedProfileChanges);
    }

    [Theory]
    [InlineData("IsWarmUpEnabled", "not a boolean", false)]
    [InlineData("SelectedProfileAlignmentMode", "123456", false)]
    [InlineData("SelectedCaptureMode", "missing mode", false)]
    [InlineData("Roi.BW Active.Start", "not an integer", true)]
    public async Task FilmProfileDraft_RestoreRejectsInvalidTypedInputsBeforeChangingEditor(string key, string value, bool channelField)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var vm = harness.ViewModel;
        var capture = typeof(ScanDebugViewModel).GetMethod("CaptureFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var restore = typeof(ScanDebugViewModel).GetMethod("RestoreFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var validate = typeof(ScanDebugViewModel).GetMethod("TryValidateFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var input = Assert.IsType<ScanFilmProfileEditorInputs>(capture.Invoke(vm, null));
        var global = input.GlobalInputs.ToDictionary(pair => pair.Key, pair => pair.Value);
        var channels = input.ChannelInputs.ToDictionary(pair => pair.Key, pair => pair.Value);
        if (channelField)
        {
            var selected = input.ChannelInputs[vm.SelectedCalibrationChannel].ToDictionary(pair => pair.Key, pair => pair.Value);
            selected[key] = value;
            channels[vm.SelectedCalibrationChannel] = selected;
        }
        else
            global[key] = value;
        global[nameof(ScanDebugViewModel.SelectedRows)] = "changed before rejection";
        var invalid = input with { GlobalInputs = global, ChannelInputs = channels };
        var snapshot = harness.Workspace.Snapshot;
        var originalRows = vm.SelectedRows;
        object?[] validationArguments = [invalid, null];

        Assert.False(Assert.IsType<bool>(validate.Invoke(vm, validationArguments)));
        Assert.False(string.IsNullOrWhiteSpace(Assert.IsType<string>(validationArguments[1])));
        var failure = Assert.Throws<TargetInvocationException>(() => restore.Invoke(vm, [invalid]));

        Assert.IsType<InvalidDataException>(failure.InnerException);
        Assert.Equal(originalRows, vm.SelectedRows);
        Assert.Same(snapshot, harness.Workspace.Snapshot);
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Fact]
    public async Task FilmProfileDraft_RestoresCaptureModeAndUnfinishedManualReferenceText()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var vm = harness.ViewModel;
        var capture = typeof(ScanDebugViewModel).GetMethod("CaptureFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var restore = typeof(ScanDebugViewModel).GetMethod("RestoreFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        vm.SelectedCaptureMode = ScanDebugCaptureMode.Single;
        vm.ManualBlackLevelInput = "unfinished black";
        vm.ManualWhiteLevelInput = "65536";
        var input = Assert.IsType<ScanFilmProfileEditorInputs>(capture.Invoke(vm, null));
        vm.SelectedCaptureMode = ScanDebugCaptureMode.Transport;
        vm.ManualBlackLevelInput = "123";
        vm.ManualWhiteLevelInput = "456";

        restore.Invoke(vm, [input]);

        Assert.Equal(ScanDebugCaptureMode.Single, vm.SelectedCaptureMode);
        Assert.Equal("unfinished black", vm.ManualBlackLevelInput);
        Assert.Equal("65536", vm.ManualWhiteLevelInput);
        Assert.True(ReadPrivateField<bool>(vm, "_manualReferenceHasLocalEdit"));
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Theory]
    [InlineData(nameof(ScanDebugViewModel.SelectedRows), false)]
    [InlineData(nameof(ScanDebugViewModel.Adc1Offset), true)]
    [InlineData("AcquisitionLed0", false)]
    [InlineData("$MotorDistanceDerived", false)]
    [InlineData("$ManualBlackLevelInput", false)]
    public async Task FilmProfileDraft_MissingRequiredRawFieldIsRejectedWithoutPartialRestore(string missingKey, bool channelField)
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var vm = harness.ViewModel;
        var capture = typeof(ScanDebugViewModel).GetMethod("CaptureFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var restore = typeof(ScanDebugViewModel).GetMethod("RestoreFilmProfileEditorInputs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var input = Assert.IsType<ScanFilmProfileEditorInputs>(capture.Invoke(vm, null));
        var global = input.GlobalInputs.ToDictionary(pair => pair.Key, pair => pair.Value);
        var channels = input.ChannelInputs.ToDictionary(pair => pair.Key, pair => pair.Value);
        if (channelField)
        {
            var selected = channels[vm.SelectedCalibrationChannel].ToDictionary(pair => pair.Key, pair => pair.Value);
            selected.Remove(missingKey);
            channels[vm.SelectedCalibrationChannel] = selected;
        }
        else
            global.Remove(missingKey);
        var incomplete = input with { GlobalInputs = global, ChannelInputs = channels };
        var originalRows = vm.SelectedRows;
        var originalExposure = vm.ExposureMicroseconds;
        var originalSnapshot = harness.Workspace.Snapshot;

        var failure = Assert.Throws<TargetInvocationException>(() => restore.Invoke(vm, [incomplete]));

        Assert.IsType<InvalidDataException>(failure.InnerException);
        Assert.Equal(originalRows, vm.SelectedRows);
        Assert.Equal(originalExposure, vm.ExposureMicroseconds);
        Assert.Same(originalSnapshot, harness.Workspace.Snapshot);
    }

    [Fact]
    public async Task FilmProfileClockValidation_ShowsClockReasonBesideDeviceSettingAndClearsWhenFixed()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        harness.ViewModel.SysClockMhz = "29";

        Assert.Contains("30–200 MHz", harness.ViewModel.ChannelClockValidationMessage, StringComparison.Ordinal);
        Assert.Contains(nameof(ScanDebugViewModel.ChannelClockValidationMessage), notifications);

        harness.ViewModel.SysClockMhz = "48";
        await harness.FlushAsync();

        Assert.Empty(harness.ViewModel.ChannelClockValidationMessage);
    }

    [Fact]
    public async Task CheckConfiguration_ShowsAndLocatesInvalidBlackWhiteRoiWithoutApplyingIt()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateIntervalBasedTransportDraft(100_000),
            deviceSettings: CreateFullV6DeviceSettings());
        var vm = harness.ViewModel;
        var initialDraft = harness.Workspace.Snapshot.CurrentDraft;
        vm.RoiStartInput = "not-a-number";

        vm.ValidateFilmProfileCommand.Execute(null);
        var issue = Assert.Single(vm.CurrentFilmProfileValidationIssueDisplays, item =>
            item.FieldPath == "ChannelProfiles.Selected.RoiSettings");
        Assert.True(issue.CanNavigate);
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        vm.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        await vm.NavigateToCurrentFilmProfileValidationIssueCommand.ExecuteAsync(issue);

        var target = Assert.Single(requests);
        Assert.Equal(ScanFilmProfileIssueNavigationSection.ChannelCalibration, target.Section);
        Assert.Equal(ScanFilmProfileIssueEditorTarget.ChannelRoiSettings, target.EditorTarget);
        Assert.Equal(issue.FieldPath, target.FieldPath);
        Assert.Equal("not-a-number", vm.RoiStartInput);
        Assert.Same(initialDraft, harness.Workspace.Snapshot.CurrentDraft);
    }

    [Fact]
    public async Task Todo23_CurrentSectionValidationSeverity_CurrentChangesNotifyEveryDerivedSectionAndClearToSuccess()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);
        var basicWarning = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.InvalidProfileName,
            "profileName",
            "FilmProfile.Validation.ProfileNameInvalid",
            ScanFilmProfileValidationSeverity.Warning);

        harness.ViewModel.CurrentFilmProfileValidationIssues = [basicWarning];
        await harness.FlushAsync();

        Assert.Equal(InfoBarSeverity.Warning, harness.ViewModel.BasicCurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.AcquisitionCurrentFilmProfileValidationSeverity);
        Assert.Contains(nameof(ScanDebugViewModel.CurrentFilmProfileValidationSeverity), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.BasicCurrentFilmProfileValidationSeverity), notifications);
        Assert.Contains(nameof(ScanDebugViewModel.AcquisitionCurrentFilmProfileValidationSeverity), notifications);

        harness.ViewModel.CurrentFilmProfileValidationIssues = [];
        await harness.FlushAsync();

        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.CurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.BasicCurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.AcquisitionCurrentFilmProfileValidationSeverity);
        Assert.True(notifications.Count(name => name == nameof(ScanDebugViewModel.BasicCurrentFilmProfileValidationSeverity)) >= 2);
        Assert.True(notifications.Count(name => name == nameof(ScanDebugViewModel.AcquisitionCurrentFilmProfileValidationSeverity)) >= 2);
    }

    [Fact]
    public async Task Todo23_CurrentSectionValidationSeverity_StagedAndUnknownIssuesRemainOutsideSectionState()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var stagedError = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.MalformedJson,
            "document",
            "FilmProfile.Validation.MalformedJson");
        var unknownCurrentError = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.MissingRequiredProperty,
            "future.path",
            "FilmProfile.Validation.GenericInputInvalid");

        harness.ViewModel.StagedFilmProfileImportValidationIssues = [stagedError];
        await harness.FlushAsync();

        Assert.Equal(InfoBarSeverity.Informational, harness.ViewModel.CurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Informational, harness.ViewModel.BasicCurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Informational, harness.ViewModel.AcquisitionCurrentFilmProfileValidationSeverity);

        harness.ViewModel.CurrentFilmProfileValidationIssues = [unknownCurrentError];
        await harness.FlushAsync();

        Assert.Equal(InfoBarSeverity.Error, harness.ViewModel.CurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.BasicCurrentFilmProfileValidationSeverity);
        Assert.Equal(InfoBarSeverity.Success, harness.ViewModel.AcquisitionCurrentFilmProfileValidationSeverity);
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_SameRoleStructurallyEquivalentRowEmitsWithoutNewSelectionWrite()
    {
        var red = CreateProfile(1_000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red }, "Red"));
        var issue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelParameters, "channelProfiles.Red.parameters", "FilmProfile.Validation.ChannelParametersInvalid", arguments: ["Red"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var display = harness.ViewModel.CurrentFilmProfileValidationIssueDisplays.Single();
        var equivalentDisplay = new ScanFilmProfileValidationIssueDisplay
        {
            Source = ScanFilmProfileIssueSource.CurrentDraft,
            Issue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelParameters, "channelProfiles.Red.parameters", "FilmProfile.Validation.ChannelParametersInvalid", arguments: ["Red"]),
            FieldPath = "channelProfiles.Red.parameters",
            Message = display.Message,
            AutomationId = display.AutomationId,
            AutomationName = display.AutomationName,
            CanNavigate = true
        };
        var writeCount = harness.Repository.SelectedChannelWriteRoles.Count;
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        var result = await harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(equivalentDisplay);

        Assert.True(result);
        var request = Assert.Single(requests);
        Assert.Equal(ScanFilmProfileIssueNavigationSection.ChannelCalibration, request.Section);
        Assert.Equal(ScanFilmProfileIssueEditorTarget.ChannelParameters, request.EditorTarget);
        Assert.Equal("Red", request.ChannelRole);
        Assert.Equal(writeCount, harness.Repository.SelectedChannelWriteRoles.Count);
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_ChangedRoleProjectionReplacesSyntheticIssueWithoutEmitting()
    {
        var red = CreateProfile(1_000);
        var green = CreateProfile(2_000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green }, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green");
        var issue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelParameters, "channelProfiles.Green.parameters", "FilmProfile.Validation.ChannelParametersInvalid", arguments: ["Green"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var display = Assert.Single(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays);
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        var navigation = harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(display);
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        Assert.Empty(requests);
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        Assert.False(await navigation);

        Assert.Empty(requests);
        Assert.Equal("Green", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal(green.Parameters.ExposureTicks.ToString(CultureInfo.InvariantCulture), harness.ViewModel.ExposureTicks);
        Assert.Equal(["Green"], harness.Repository.SelectedChannelWriteRoles);
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Todo23_CurrentIssueNavigation_FailedOrCanceledSelectionDoesNotEmitOrWriteProfile(bool canceled)
    {
        var red = CreateProfile(1_000);
        var green = CreateProfile(0);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green }, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green", canceled ? new OperationCanceledException() : new InvalidOperationException("selection write failed"));
        var issue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelParameters, "channelProfiles.Green.parameters", "FilmProfile.Validation.ChannelParametersInvalid", arguments: ["Green"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        var navigation = harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays.Single());
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        Assert.False(await navigation);

        Assert.Empty(requests);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Empty(harness.Repository.ClearedProfileRoles);
        Assert.Contains("ScanDebug_Runtime_CalibrationChannel_LoadFailed", harness.ViewModel.CalibrationChannelStatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_StaleAwaitSuppressesRequestWhenSelectionChanges()
    {
        var red = CreateProfile(1_000);
        var green = CreateProfile(0);
        var blue = CreateProfile(3_000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green, ["Blue"] = blue },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green, ["Blue"] = blue }, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green");
        var issue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelParameters, "channelProfiles.Green.parameters", "FilmProfile.Validation.ChannelParametersInvalid", arguments: ["Green"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        var navigation = harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays.Single());
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        harness.ViewModel.SelectedCalibrationChannel = "Blue";
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        Assert.False(await navigation);

        Assert.Empty(requests);
        Assert.Equal("Blue", harness.ViewModel.SelectedCalibrationChannel);
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_ReturnWhileRoleLoadPendingDoesNotNavigateOrDiscardNewInput()
    {
        var red = CreateProfile(1_000, blackLevel: 100, whiteLevel: 200);
        var green = CreateProfile(2_000, blackLevel: 300, whiteLevel: 400);
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["Red"] = red,
            ["Green"] = green
        };
        var harness = await CreateAttachedHarnessAsync(profiles, CreateDraft(profiles, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green");
        var issue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelParameters,
            "channelProfiles.Green.parameters", "FilmProfile.Validation.ChannelParametersInvalid", arguments: ["Green"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var display = Assert.Single(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays);
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        var navigation = harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(display);
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        Assert.False(navigation.IsCompleted);
        Assert.Equal("Green", harness.ViewModel.SelectedCalibrationChannel);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        Assert.Contains(harness.ViewModel.CurrentFilmProfileValidationIssues, current => ReferenceEquals(current, issue));
        harness.ViewModel.ManualBlackLevelInput = "355";
        var draftBeforeReturn = harness.Workspace.Snapshot.CurrentDraft;

        harness.ViewModel.CancelPendingCurrentFilmProfileIssueNavigation();
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        Assert.False(await navigation);
        await harness.FlushAsync();

        Assert.Empty(requests);
        Assert.Contains(harness.ViewModel.CurrentFilmProfileValidationIssues, current => ReferenceEquals(current, issue));
        Assert.Equal("Green", harness.ViewModel.SelectedCalibrationChannel);
        Assert.Equal("355", harness.ViewModel.ManualBlackLevelInput);
        Assert.Equal(Visibility.Visible, harness.ViewModel.ManualReferenceLocalEditVisibility);
        Assert.Same(draftBeforeReturn, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Equal(green, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"]);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Null(harness.FilmProfileFiles.ExportedProfile);
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_RemovedCurrentIssueDuringBlockedGreenLoadDoesNotEmit()
    {
        var red = CreateProfile(1_000);
        var green = CreateProfile(2_000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green }, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green");
        var issue = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.InvalidChannelParameters,
            "channelProfiles.Green.parameters",
            "FilmProfile.Validation.ChannelParametersInvalid",
            arguments: ["Green"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var display = Assert.Single(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays);
        Assert.Equal(ScanFilmProfileValidationCode.InvalidChannelParameters, display.Issue.Code);
        Assert.Equal("channelProfiles.Green.parameters", display.Issue.FieldPath);
        Assert.Equal(ScanFilmProfileValidationSeverity.Error, display.Issue.Severity);
        Assert.Equal("FilmProfile.Validation.ChannelParametersInvalid", display.Issue.MessageKey);
        Assert.Equal(["Green"], display.Issue.MessageArguments);
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        void AssertSelectionProjectionValidation()
        {
            // A blocked selection has not projected its six inputs yet. All remain
            // business errors, but none may revive the removed Green issue's navigation.
            var currentIssues = harness.ViewModel.CurrentFilmProfileValidationIssues;
            Assert.Equal(new[] { "Adc1Gain", "Adc1Offset", "Adc2Gain", "Adc2Offset", "ExposureMicroseconds", "SysClockMhz" },
                currentIssues.Select(current => current.FieldPath.Split('.').Last()).OrderBy(field => field));
            Assert.All(currentIssues, parametersIssue =>
            {
                Assert.Equal(ScanFilmProfileValidationCode.InvalidChannelParameters, parametersIssue.Code);
                Assert.Equal(ScanFilmProfileValidationSeverity.Error, parametersIssue.Severity);
                Assert.True(FilmProfileValidationTextPresenter.IsPendingInput(parametersIssue));
            });
            var clock = Assert.Single(currentIssues, FilmProfileValidationTextPresenter.IsSystemClockInputIssue);
            Assert.Empty(clock.MessageArguments);
        }

        var navigation = harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(display);
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");

        AssertSelectionProjectionValidation();
        Assert.Empty(requests);
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        var result = await navigation;

        AssertSelectionProjectionValidation();
        Assert.True(!result && requests.Count == 0,
            $"A removed current issue must not request focus after await; result={result}, focusRequests={requests.Count}.");
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_PendingImportDuringBlockedGreenLoadDoesNotEmit()
    {
        var red = CreateProfile(1_000);
        var green = CreateProfile(2_000);
        var initialDraft = CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green },
            "Red");
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = green },
            initialDraft);
        harness.Repository.BlockSelectedChannelWrite("Green");
        var issue = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.InvalidChannelParameters,
            "channelProfiles.Green.parameters",
            "FilmProfile.Validation.ChannelParametersInvalid",
            arguments: ["Green"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var display = Assert.Single(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays);
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        var navigation = harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(display);
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        var currentDraftBeforeImport = harness.Workspace.Snapshot.CurrentDraft;
        var importError = new ScanFilmProfileValidationIssue(
            ScanFilmProfileValidationCode.MalformedJson,
            "document",
            ScanFilmProfileValidationSeverity.Error,
            "FilmProfile.Validation.MalformedJson");
        harness.Workspace.SetImportError(new ScanFilmProfileValidationResult([importError]));

        Assert.True(harness.ViewModel.HasPendingFilmProfileImportResult);
        Assert.Same(currentDraftBeforeImport, harness.Workspace.Snapshot.CurrentDraft);
        var stagedIssue = Assert.Single(harness.ViewModel.StagedFilmProfileImportValidationIssues);
        Assert.Equal(ScanFilmProfileValidationCode.MalformedJson, stagedIssue.Code);
        Assert.Equal("document", stagedIssue.FieldPath);
        Assert.Empty(requests);
        harness.Repository.ReleaseSelectedChannelWrite("Green");

        Assert.False(await navigation);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_WorkspaceReplacementDuringBlockedGreenLoadDoesNotEmit()
    {
        var red = CreateProfile(1_000);
        var originalGreen = CreateProfile(2_000);
        var replacementGreen = CreateProfile(3_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = originalGreen },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = originalGreen }, "Red"));
        harness.Repository.BlockSelectedChannelWrite("Green");
        var issue = CreateFilmProfileIssue(
            ScanFilmProfileValidationCode.InvalidChannelParameters,
            "channelProfiles.Green.parameters",
            "FilmProfile.Validation.ChannelParametersInvalid",
            arguments: ["Green"]);
        harness.ViewModel.CurrentFilmProfileValidationIssues = [issue];
        var display = Assert.Single(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays);
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        var navigation = harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(display);
        await harness.Repository.WaitForSelectedChannelWriteAsync("Green");
        var replacementDraft = CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red, ["Green"] = replacementGreen },
            "Green");
        harness.Workspace.SetCurrentDraft(replacementDraft);

        Assert.Same(replacementDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Equal(replacementGreen, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles["Green"]);
        Assert.Empty(harness.ViewModel.CurrentFilmProfileValidationIssues);
        Assert.Empty(requests);
        harness.Repository.ReleaseSelectedChannelWrite("Green");
        var result = await navigation;

        Assert.True(!result && requests.Count == 0,
            $"A replaced workspace draft must not request focus after await; result={result}, focusRequests={requests.Count}.");
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_RealInvalidGreenUsesSelectedParametersPath()
    {
        var green = CreateProfile(2_000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Green"] = green },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Green"] = green }, "Green"));
        await harness.SelectChannelAsync("Green");
        await ClearCurrentEditorAsync(harness);
        var issue = Assert.Single(harness.ViewModel.CurrentFilmProfileValidationIssues, candidate =>
            candidate.Code == ScanFilmProfileValidationCode.InvalidChannelParameters
                && candidate.FieldPath == "ChannelProfiles.Selected.Parameters");
        Assert.Equal(4, harness.ViewModel.CurrentFilmProfileValidationIssues.Count(candidate =>
            candidate.MessageKey is "FilmProfile.Validation.AdcOffsetInputMissing" or "FilmProfile.Validation.AdcGainInputMissing"));
        Assert.Equal("ChannelProfiles.Selected.Parameters", issue.FieldPath);
        Assert.Equal(ScanFilmProfileValidationSeverity.Error, issue.Severity);
        Assert.Equal("FilmProfile.Validation.ChannelParametersInvalid", issue.MessageKey);
        Assert.Empty(issue.MessageArguments);
        var display = Assert.Single(harness.ViewModel.CurrentFilmProfileValidationIssueDisplays, candidate => ReferenceEquals(candidate.Issue, issue));
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;
        var writeCount = harness.Repository.SelectedChannelWriteRoles.Count;

        Assert.True(await harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(display));
        var request = Assert.Single(requests);
        Assert.Equal(ScanFilmProfileIssueNavigationSection.ChannelCalibration, request.Section);
        Assert.Equal(ScanFilmProfileIssueEditorTarget.ChannelParameters, request.EditorTarget);
        Assert.Equal("ChannelProfiles.Selected.Parameters", request.FieldPath);
        Assert.Null(request.ChannelRole);
        Assert.Equal(writeCount, harness.Repository.SelectedChannelWriteRoles.Count);
    }

    [Fact]
    public async Task Todo23_CurrentIssueNavigation_RejectsImportPendingStaleUnknownAndUnsafeRows()
    {
        var red = CreateProfile(1_000);
        var harness = await StatusHarness.CreateAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red }, "Red"));
        var currentIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidProfileName, "profileName", "FilmProfile.Validation.ProfileNameInvalid");
        var importIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidProfileName, "profileName", "FilmProfile.Validation.ProfileNameInvalid");
        var unknownIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.MissingRequiredProperty, "unknown.path", "FilmProfile.Validation.GenericInputInvalid");
        var unsafeRoleIssue = CreateFilmProfileIssue(ScanFilmProfileValidationCode.InvalidChannelRole, "channelProfiles.Red.parameters", "FilmProfile.Validation.ChannelRoleInvalid");
        harness.ViewModel.CurrentFilmProfileValidationIssues = [currentIssue, unknownIssue, unsafeRoleIssue];
        harness.ViewModel.StagedFilmProfileImportValidationIssues = [importIssue];
        var staleDisplay = harness.ViewModel.CurrentFilmProfileValidationIssueDisplays.First(display => ReferenceEquals(display.Issue, currentIssue));
        var importDisplay = harness.ViewModel.StagedFilmProfileImportValidationIssueDisplays.Single();
        var unknownDisplay = harness.ViewModel.CurrentFilmProfileValidationIssueDisplays.First(display => ReferenceEquals(display.Issue, unknownIssue));
        var unsafeRoleDisplay = harness.ViewModel.CurrentFilmProfileValidationIssueDisplays.First(display => ReferenceEquals(display.Issue, unsafeRoleIssue));
        var requests = new List<ScanFilmProfileIssueNavigationRequest>();
        harness.ViewModel.CurrentFilmProfileIssueNavigationRequested += requests.Add;

        harness.ViewModel.CurrentFilmProfileValidationIssues = [];

        Assert.False(await harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(staleDisplay));
        Assert.False(await harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(importDisplay));
        harness.ViewModel.CurrentFilmProfileValidationIssues = [unknownIssue, unsafeRoleIssue];
        Assert.False(await harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(unknownDisplay));
        Assert.False(await harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(unsafeRoleDisplay));
        Assert.False(await harness.ViewModel.TryRequestCurrentFilmProfileIssueNavigationAsync(null));
        Assert.Empty(requests);
        Assert.Empty(harness.Repository.SelectedChannelWriteRoles);
    }

    [Fact]
    public async Task Todo19_CurrentInvalidAdcRoiInput_ExposesClickableOwnerIssueWithoutChangingOtherOwners()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);

        harness.ViewModel.RoiStartInput = "not-a-number";

        var issue = Assert.Single(harness.ViewModel.AdcRoiValidationIssues);
        Assert.Equal(ScanRoiOperationOwner.AdcCalibration, issue.Owner);
        Assert.Equal(ScanRoiValidationCode.Missing, issue.Code);
        Assert.Equal("EffectiveRange", issue.FieldPath);
        Assert.Empty(harness.ViewModel.FocusRoiValidationIssues);
        Assert.Equal("not-a-number", harness.ViewModel.RoiStartInput);

        Assert.True(harness.ViewModel.TryNavigateToRoiIssue(issue));
        Assert.Equal("BW Active", harness.ViewModel.SelectedRoiSelection);
        Assert.Equal("not-a-number", harness.ViewModel.RoiStartInput);
    }

    [Fact]
    public async Task Todo19_CurrentInvalidFocusRoiInput_ExposesClickableOwnerIssueWithoutChangingAdcOwner()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        harness.ViewModel.SelectedRoiSelection = "Focus Left";

        harness.ViewModel.RoiStartInput = "-1";
        harness.ViewModel.RoiEndInput = "1";

        var issue = Assert.Single(harness.ViewModel.FocusRoiValidationIssues);
        Assert.Equal(ScanRoiOperationOwner.AutoFocus, issue.Owner);
        Assert.Equal(ScanRoiValidationCode.OutOfBounds, issue.Code);
        Assert.Equal("FocusLeftRange", issue.FieldPath);
        Assert.Empty(harness.ViewModel.AdcRoiValidationIssues);
        Assert.Equal("-1", harness.ViewModel.RoiStartInput);

        Assert.True(harness.ViewModel.TryNavigateToRoiIssue(issue));
        Assert.Equal("Focus Left", harness.ViewModel.SelectedRoiSelection);
        Assert.Equal("-1", harness.ViewModel.RoiStartInput);
    }

    [Fact]
    public async Task Todo19_CurrentInvalidReferenceInput_ExposesImageReferenceNavigationIssue()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        ScanRoiIssueNavigationRequest? request = null;
        harness.ViewModel.RoiIssueNavigationRequested += navigation => request = navigation;

        harness.ViewModel.ColumnSampleStartInput = "bad-ref";

        var issue = Assert.Single(harness.ViewModel.ImageReferenceRoiValidationIssues);
        Assert.Equal(ScanRoiOperationOwner.ImageReferenceSampling, issue.Owner);
        Assert.Equal(ScanRoiValidationCode.Missing, issue.Code);
        Assert.Equal("ColumnRange", issue.FieldPath);
        Assert.Equal("bad-ref", harness.ViewModel.ColumnSampleStartInput);

        Assert.True(harness.ViewModel.TryNavigateToRoiIssue(issue));
        Assert.Equal(new ScanRoiIssueNavigationRequest(ScanRoiOperationOwner.ImageReferenceSampling, ScanRoiEditorTarget.ImageReferenceColumn, "ColumnRange"), request);
        Assert.Equal("bad-ref", harness.ViewModel.ColumnSampleStartInput);
    }

    [Fact]
    public async Task Todo19_InvalidReferenceRange_DoesNotMutateDraftOrEnableReferenceSave()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null);
        var originalDraft = harness.Workspace.Snapshot.CurrentDraft;

        harness.ViewModel.UpdateColumnSampleRange(-1, 0, 100);

        Assert.False(harness.ViewModel.TryGetColumnSampleRange(100, out _));
        Assert.False(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));
        Assert.False(harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.CanExecute(null));
        Assert.Same(originalDraft, harness.Workspace.Snapshot.CurrentDraft);
    }

    [Fact]
    public async Task Todo19_ReferenceSample_ChannelChangeRequiresNewCurrentChannelFrameBeforeSave()
    {
        const ushort sample = 123;
        var red = CreateProfile(1_000, blackLevel: 10, whiteLevel: 60_000);
        var green = CreateProfile(2_000, blackLevel: 20, whiteLevel: 61_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["Red"] = red,
                ["Green"] = green
            }, "Red"),
            previewSample: sample,
            connected: true);

        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));

        await harness.SelectChannelAsync("Green");

        Assert.False(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));
        Assert.False(harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.CanExecute(null));
        await harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Empty(harness.Repository.SavedProfileRoles);

        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));
        await harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(["Green"], harness.Repository.SavedProfileRoles);
        Assert.Equal(sample, harness.Repository.Snapshot.Profiles["Green"].BlackLevel);
        Assert.Equal(red, harness.Repository.Snapshot.Profiles["Red"]);
    }

    [Fact]
    public async Task Todo19_ReferenceSample_CurrentDraftReplacementInvalidatesSameChannelCache()
    {
        const ushort sample = 123;
        var red = CreateProfile(1_000, blackLevel: 10, whiteLevel: 60_000);
        var harness = await CreateAttachedHarnessAsync(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red },
            CreateDraft(new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red }, "Red"),
            previewSample: sample,
            connected: true);

        InvokeApplyScanFrame(harness.ViewModel);
        await harness.FlushAsync();
        Assert.True(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));

        harness.Workspace.SetCurrentDraft(CreateDraft(
            new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase) { ["Red"] = red },
            "Red"));
        await harness.FlushAsync();

        Assert.False(harness.ViewModel.SaveColumnSampleAsBlackLevelCommand.CanExecute(null));
        Assert.False(harness.ViewModel.SaveColumnSampleAsWhiteLevelCommand.CanExecute(null));
        Assert.Empty(harness.Repository.SavedProfileRoles);
    }

    private static ScanChannelCalibrationProfile CreateProfile(
        ushort exposureTicks,
        ScanCalibrationRoiSettings? roiSettings = null,
        ushort? blackLevel = 14,
        ushort? whiteLevel = 64_000)
        => new(
            new ScanParameterSnapshot(exposureTicks, -10, 12, 8, 15, 48_000),
            roiSettings ?? ScanCalibrationRoiSettings.CreateDefault().Normalize(),
            blackLevel,
            whiteLevel);

    private static ScanFilmProfileValidationIssue CreateFilmProfileIssue(
        ScanFilmProfileValidationCode code,
        string fieldPath,
        string messageKey,
        ScanFilmProfileValidationSeverity severity = ScanFilmProfileValidationSeverity.Error,
        IEnumerable<string>? arguments = null)
        => new(code, fieldPath, severity, messageKey, arguments);

    private static ScanCalibrationRoiSettings CreateRoi(
        int effectiveStart,
        int effectiveEnd,
        int shieldStart,
        int shieldEnd,
        int focusLeftStart,
        int focusLeftEnd,
        int focusRightStart,
        int focusRightEnd,
        int focusOverallStart,
        int focusOverallEnd)
        => new ScanCalibrationRoiSettings(
            new ScanColumnRange(effectiveStart, effectiveEnd),
            new ScanColumnRange(shieldStart, shieldEnd),
            new ScanColumnRange(focusLeftStart, focusLeftEnd),
            new ScanColumnRange(focusRightStart, focusRightEnd),
            new ScanColumnRange(focusOverallStart, focusOverallEnd)).Normalize();

    private static IReadOnlyList<ScanMotorState> CreateIdleMotionStates()
        =>
        [
            new ScanMotorState(0, true, false, false, 0, ScanDebugConstants.MotionDefaultIntervalNs, 0),
            new ScanMotorState(1, true, false, false, 0, ScanDebugConstants.MotionDefaultIntervalNs, 0),
            new ScanMotorState(2, true, false, false, 0, ScanDebugConstants.MotionDefaultIntervalNs, 0)
        ];

    [Fact]
    public async Task Todo18MotionCommands_FaultGateRefreshAndGlobalStopUseActualViewModelCommands()
    {
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates())
        {
            MoveAndWaitFailure = new IOException("injected move fault")
        };
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true)
        {
            GlobalStopResult = new ScanOperationResult(true, "Motor stop commands completed for IDs 0, 1, and 2. Hardware motion state was not verified.")
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, scanSession: session, sessionCoordinator: coordinator);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));

        await harness.ViewModel.MoveMotorCommand.ExecuteAsync("1");

        Assert.True(harness.ViewModel.IsMotionStateReadRequired);
        Assert.False(harness.ViewModel.MoveMotorCommand.CanExecute("1"));
        Assert.False(harness.ViewModel.EnableMotorCommand.CanExecute("1"));
        Assert.True(harness.ViewModel.DisableMotorCommand.CanExecute("1"));
        Assert.True(harness.ViewModel.RefreshMotionCommand.CanExecute(null));

        await harness.ViewModel.RefreshMotionCommand.ExecuteAsync(null);

        Assert.False(harness.ViewModel.IsMotionStateReadRequired);
        Assert.Equal(string.Empty, harness.ViewModel.MotionStateReadRequiredText);
        var notifications = new List<string?>();
        harness.ViewModel.PropertyChanged += (_, eventArgs) => notifications.Add(eventArgs.PropertyName);
        harness.ViewModel.FocusMappingLeftMotor = "Motor2";
        harness.ViewModel.FocusMappingRightMotor = "Motor3";
        await harness.ViewModel.SaveFocusMappingCommand.ExecuteAsync(null);
        Assert.Equal("left focus motor; film transport motor", harness.ViewModel.Motor2RoleText);
        Assert.Equal("right focus motor", harness.ViewModel.Motor3RoleText);
        Assert.Contains("Applies the device motor configuration to Motor2, then reads motion state", harness.ViewModel.Motor2ApplyConfigEffectText, StringComparison.Ordinal);

        harness.ViewModel.Motor1MoveValue = "not-a-number";
        Assert.Contains("Requested move is invalid", harness.ViewModel.Motor1MoveSummaryText, StringComparison.Ordinal);
        Assert.Contains("Requested move is invalid", harness.ViewModel.Motor1MovePreviewText, StringComparison.Ordinal);
        harness.ViewModel.Motor1MoveValue = "200";
        Assert.DoesNotContain("Requested move is invalid", harness.ViewModel.Motor1MoveSummaryText, StringComparison.Ordinal);
        Assert.Contains("no configured semantic role", harness.ViewModel.Motor1MoveSummaryText, StringComparison.Ordinal);
        Assert.Contains("unmapped", harness.ViewModel.Motor1MoveSummaryText, StringComparison.Ordinal);
        Assert.Matches(@"0\.5(?: |\u00a0)mm", harness.ViewModel.Motor1MoveSummaryText);
        Assert.Matches(@"0\.1(?: |\u00a0)s", harness.ViewModel.Motor1MoveSummaryText);
        Assert.Contains("physical direction unknown", harness.ViewModel.Motor1MoveSummaryText, StringComparison.Ordinal);
        Assert.DoesNotContain("Motor1:", harness.ViewModel.Motor1MoveSummaryText, StringComparison.Ordinal);
        Assert.Contains(nameof(harness.ViewModel.Motor1MoveSummaryText), notifications);
        Assert.Matches(@"0\.5(?: |\u00a0)mm", harness.ViewModel.Motor1MovePreviewText);
        Assert.Matches(@"0\.1(?: |\u00a0)s", harness.ViewModel.Motor1MovePreviewText);
        Assert.Contains("unmapped", harness.ViewModel.Motor1MovePreviewText, StringComparison.Ordinal);
        Assert.DoesNotContain("Raw direction", harness.ViewModel.Motor1MovePreviewText, StringComparison.Ordinal);
        Assert.Contains(nameof(harness.ViewModel.Motor1MovePreviewText), notifications);
        await harness.ViewModel.StopAllMotorsCommand.ExecuteAsync(null);
        Assert.Equal(1, coordinator.StopAllMotionCallCount);
        Assert.Equal("All motor stop commands were dispatched for Motor1, Motor2, and Motor3. Hardware motion state was not verified; read motion state before resuming motion.", harness.ViewModel.StatusText);
    }

    [Theory]
    [InlineData(false, "No connected scanner session is available for a global motor stop.", "Stop all motors failed:")]
    [InlineData(false, "Motor stop commands completed with failures: motor 0: IOException: boom. Hardware motion state was not verified.", "Stop all motors completed with failures:")]
    [InlineData(false, "Global motor stop timed out with an unknown outcome. The current command transaction remains quarantined. Unattempted motors: 1, 2. Hardware motion state was not verified.", "Global motor stop outcome is unknown.")]
    public async Task Todo18StopAllMotors_StatusProjectionLocalizesManagerResults(bool success, string managerMessage, string expectedStatusPrefix)
    {
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true)
        {
            GlobalStopResult = new ScanOperationResult(success, managerMessage)
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, scanSession: session, sessionCoordinator: coordinator);

        await harness.ViewModel.StopAllMotorsCommand.ExecuteAsync(null);

        Assert.Equal(1, coordinator.StopAllMotionCallCount);
        Assert.DoesNotContain(managerMessage, harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.StartsWith(expectedStatusPrefix, harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.True(harness.ViewModel.IsMotionStateReadRequired);
        Assert.Equal("Motion state is unknown. Read device motion state before starting another motion command.", harness.ViewModel.MotionStateReadRequiredText);
    }

    [Fact]
    public async Task Todo18StaleReadAfterSuccessfulGlobalStop_DoesNotOverwriteActualViewModelMotionState()
    {
        var readEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRead = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var staleStates = CreateIdleMotionStates().Select(state => state with { Running = true }).ToArray();
        var session = new StatusSession(
            isConnected: true,
            motionStateReader: async _ =>
            {
                readEntered.TrySetResult(null);
                await releaseRead.Task;
                return staleStates;
            });
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true)
        {
            GlobalStopResult = new ScanOperationResult(true, "manager stop dispatched")
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, scanSession: session, sessionCoordinator: coordinator);
        var before = harness.ViewModel.MotionSummaryText;

        var refresh = harness.ViewModel.RefreshMotionCommand.ExecuteAsync(null);
        await readEntered.Task;
        await harness.ViewModel.StopAllMotorsCommand.ExecuteAsync(null);
        releaseRead.TrySetResult(null);
        await refresh;

        Assert.Equal(before, harness.ViewModel.MotionSummaryText);
        Assert.True(harness.ViewModel.IsMotionStateReadRequired);
        Assert.Equal(1, coordinator.StopAllMotionCallCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Todo18EnableAndConfigFailure_LatchUntilExplicitCompleteRefresh(bool applyConfig)
    {
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true);
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, scanSession: session, sessionCoordinator: coordinator);

        if (applyConfig)
            await harness.ViewModel.ApplyMotorConfigCommand.ExecuteAsync("1");
        else
            await harness.ViewModel.EnableMotorCommand.ExecuteAsync("1");

        Assert.True(harness.ViewModel.IsMotionStateReadRequired);
        Assert.False(harness.ViewModel.EnableMotorCommand.CanExecute("1"));
        Assert.False(harness.ViewModel.ApplyMotorConfigCommand.CanExecute("1"));
        Assert.Equal(0, session.MotionStateCallCount);
        Assert.Equal(applyConfig ? 0 : 1, session.SetMotorEnabledCallCount);
        Assert.Equal(applyConfig ? 1 : 0, session.ApplyMotorConfigCallCount);

        await harness.ViewModel.RefreshMotionCommand.ExecuteAsync(null);

        Assert.False(harness.ViewModel.IsMotionStateReadRequired);
        Assert.True(harness.ViewModel.EnableMotorCommand.CanExecute("1"));
        Assert.True(harness.ViewModel.ApplyMotorConfigCommand.CanExecute("1"));
        Assert.Equal(1, session.MotionStateCallCount);
    }

    [Theory]
    [InlineData(ScanDebugRuntimeCommandKind.MoveMotor)]
    [InlineData(ScanDebugRuntimeCommandKind.EnableMotor)]
    [InlineData(ScanDebugRuntimeCommandKind.ApplyMotorConfig)]
    public async Task Todo18ProducerCancellationAfterLastCheck_PreventsCallbackMotorIo(ScanDebugRuntimeCommandKind command)
    {
        var callbackEntered = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCallback = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true)
        {
            GlobalStopResult = new ScanOperationResult(true, "global stop dispatched"),
            BeforeCallbackAdmission = async () =>
            {
                callbackEntered.TrySetResult(null);
                await releaseCallback.Task;
            }
        };
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, connected: true, scanSession: session, sessionCoordinator: coordinator);
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));

        var commandTask = command switch
        {
            ScanDebugRuntimeCommandKind.MoveMotor => harness.ViewModel.MoveMotorCommand.ExecuteAsync("1"),
            ScanDebugRuntimeCommandKind.EnableMotor => harness.ViewModel.EnableMotorCommand.ExecuteAsync("1"),
            ScanDebugRuntimeCommandKind.ApplyMotorConfig => harness.ViewModel.ApplyMotorConfigCommand.ExecuteAsync("1"),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        await callbackEntered.Task;
        await harness.ViewModel.StopAllMotorsCommand.ExecuteAsync(null);
        releaseCallback.TrySetResult(null);
        await commandTask;

        Assert.Empty(session.MoveAndWaitRequests);
        Assert.Empty(session.SetMotorEnabledRequests);
        Assert.Equal(0, session.ApplyMotorConfigCallCount);
        Assert.True(harness.ViewModel.IsMotionStateReadRequired);
        var claims = ReadPrivateField<ScanDebugRuntimeOperationClaims>(harness.ViewModel, "_runtimeOperationClaims")!;
        Assert.True(claims.TryClaim(new ScanDebugRuntimeOperationSnapshot(true), command, out var nextClaim, out _));
        nextClaim!.Dispose();
    }

    [Theory]
    [InlineData(ScanDebugRuntimeCommandKind.AutoFocus, false)]
    [InlineData(ScanDebugRuntimeCommandKind.StartManualFocus, false)]
    [InlineData(ScanDebugRuntimeCommandKind.StartScan, false)]
    [InlineData(ScanDebugRuntimeCommandKind.AutoBlackAdjust, false)]
    [InlineData(ScanDebugRuntimeCommandKind.AutoWhiteAdjust, false)]
    [InlineData(ScanDebugRuntimeCommandKind.AutoCalibrate, false)]
    [InlineData(ScanDebugRuntimeCommandKind.MoveMotor, false)]
    [InlineData(ScanDebugRuntimeCommandKind.MoveMotor, true)]
    [InlineData(ScanDebugRuntimeCommandKind.EnableMotor, false)]
    [InlineData(ScanDebugRuntimeCommandKind.ApplyMotorConfig, false)]
    public async Task Todo18ClaimChanged_StopAllSynchronouslyInvalidatesEveryProducerBeforeRuntimeSubmission(ScanDebugRuntimeCommandKind command, bool testLeftFocusMapping)
    {
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates());
        var coordinator = new StatusSessionCoordinator(session, useConnectedSession: true)
        {
            GlobalStopResult = new ScanOperationResult(true, "global stop dispatched")
        };
        var autoFocus = new StatusAutoFocus((_, request, _, _, _) => Task.FromResult(new ScanAutofocusResult(request.SampleRows, 0, 0, 1, 1, 1, 0)));
        var autoCalibration = new StatusAutoCalibration(autoBlackResult: Todo15InputSnapshot);
        var harness = await StatusHarness.CreateAsync(
            CreateKnownRoleProfiles(),
            null,
            attachRuntimeBindings: true,
            autoCalibration: autoCalibration,
            connected: true,
            scanSession: session,
            sessionCoordinator: coordinator,
            autoFocus: autoFocus,
            deviceSettings: new StatusDeviceSettings());
        await ConfigureDeviceChannelRolesAsync(harness, "Red", "Green", "Blue", "IR");
        await SetValidParameterInputsAsync(harness, "125");
        InvokeSetDeviceTimingState(harness.ViewModel, new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));

        var claims = ReadPrivateField<ScanDebugRuntimeOperationClaims>(harness.ViewModel, "_runtimeOperationClaims")!;
        var useConnectedSessionCalls = coordinator.UseConnectedSessionCallCount;
        var runConnectedSessionStateCalls = coordinator.RunConnectedSessionStateCallCount;
        var changed = 0;
        EventHandler? stopOnFirstClaim = null;
        stopOnFirstClaim = (_, _) =>
        {
            claims.Changed -= stopOnFirstClaim;
            changed++;
            harness.ViewModel.StopAllMotorsCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        };
        claims.Changed += stopOnFirstClaim;
        try
        {
            switch (command)
            {
                case ScanDebugRuntimeCommandKind.AutoFocus:
                    await harness.ViewModel.AutoFocusCommand.ExecuteAsync(null);
                    break;
                case ScanDebugRuntimeCommandKind.StartManualFocus:
                    harness.ViewModel.BeginManualFocusHold(positive: true);
                    break;
                case ScanDebugRuntimeCommandKind.StartScan:
                    await harness.ViewModel.StartScanCommand.ExecuteAsync(null);
                    break;
                case ScanDebugRuntimeCommandKind.AutoBlackAdjust:
                    await harness.ViewModel.AutoBlackAdjustCommand.ExecuteAsync(null);
                    break;
                case ScanDebugRuntimeCommandKind.AutoWhiteAdjust:
                    await harness.ViewModel.AutoWhiteAdjustCommand.ExecuteAsync(null);
                    break;
                case ScanDebugRuntimeCommandKind.AutoCalibrate:
                    await harness.ViewModel.AutoCalibrateCommand.ExecuteAsync(null);
                    break;
                case ScanDebugRuntimeCommandKind.MoveMotor:
                    if (testLeftFocusMapping)
                        await harness.ViewModel.TestLeftFocusMappingCommand.ExecuteAsync(null);
                    else
                        await harness.ViewModel.MoveMotorCommand.ExecuteAsync("1");
                    break;
                case ScanDebugRuntimeCommandKind.EnableMotor:
                    await harness.ViewModel.EnableMotorCommand.ExecuteAsync("1");
                    break;
                case ScanDebugRuntimeCommandKind.ApplyMotorConfig:
                    await harness.ViewModel.ApplyMotorConfigCommand.ExecuteAsync("1");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(command), command, null);
            }
        }
        finally
        {
            claims.Changed -= stopOnFirstClaim;
        }

        await harness.FlushAsync();

        Assert.Equal(1, changed);
        Assert.Equal(1, coordinator.StopAllMotionCallCount);
        Assert.Equal(useConnectedSessionCalls, coordinator.UseConnectedSessionCallCount);
        Assert.Equal(runConnectedSessionStateCalls, coordinator.RunConnectedSessionStateCallCount);
        Assert.Empty(session.MoveAndWaitRequests);
        Assert.Empty(session.SetMotorEnabledRequests);
        Assert.Equal(0, autoFocus.CallCount);
        Assert.Null(autoCalibration.LastAutoBlackInput);
        Assert.False(harness.ViewModel.IsAutoFocusing);
        Assert.False(harness.ViewModel.IsAutoCalibrating);
        Assert.False(harness.ViewModel.IsManualFocusing);
        Assert.False(harness.ViewModel.IsApplyingMotion);
        Assert.False(harness.ViewModel.IsRunning);
        Assert.True(harness.ViewModel.IsMotionStateReadRequired);

        Assert.True(claims.TryClaim(
            new ScanDebugRuntimeOperationSnapshot(true),
            ScanDebugRuntimeCommandKind.MoveMotor,
            out var nextClaim,
            out _));
        nextClaim!.Dispose();

        await harness.ViewModel.RefreshMotionCommand.ExecuteAsync(null);
        Assert.False(harness.ViewModel.IsMotionStateReadRequired);
        Assert.True(harness.ViewModel.MoveMotorCommand.CanExecute("1"));

        await harness.ViewModel.MoveMotorCommand.ExecuteAsync("1");
        Assert.Single(session.MoveAndWaitRequests);
    }

    [Fact]
    public async Task Todo18StopMotor_GivenRawStopFailure_ThenLatchesMotionStateUntilExplicitRefresh()
    {
        var motion = new FocusMotionProbe { StopFailureMotorId = 0 };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion);
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        await harness.ViewModel.StopMotorCommand.ExecuteAsync("1");

        Assert.Single(session.StopMotorRequests);
        Assert.True(harness.ViewModel.IsMotionStateReadRequired);
        Assert.Equal(
            "ScanDebug_Runtime_StatusMotorStopFailed".GetLocalizedFormat("Motor1", "injected stop failure"),
            harness.ViewModel.StatusText);

        await harness.ViewModel.RefreshMotionCommand.ExecuteAsync(null);
        Assert.False(harness.ViewModel.IsMotionStateReadRequired);
    }

    [Fact]
    public async Task Todo18FocusMapping_GivenReverseAndCleanupFailures_ThenLatchesMotionStateAfterActualCommand()
    {
        var motion = new FocusMotionProbe { StopFailureMotorId = 0 };
        var session = new StatusSession(isConnected: true, motionStates: CreateIdleMotionStates(), focusMotion: motion)
        {
            MoveAndWaitFailure = new IOException("injected reverse failure"),
            MoveAndWaitFailureOnCall = 2
        };
        var harness = await StatusHarness.CreateAsync(
            EmptyProfiles,
            null,
            connected: true,
            scanSession: session,
            sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        await harness.ViewModel.TestLeftFocusMappingCommand.ExecuteAsync(null);

        Assert.Equal(2, session.MoveAndWaitRequests.Count);
        Assert.NotEqual(session.MoveAndWaitRequests[0].Direction, session.MoveAndWaitRequests[1].Direction);
        Assert.Single(session.StopMotorRequests);
        Assert.True(harness.ViewModel.IsMotionStateReadRequired);
        Assert.Contains("injected reverse failure", harness.ViewModel.FocusMappingStatusText, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StatusHarness
    {
        private StatusHarness(
            ScanDebugViewModel viewModel,
            RecordingCalibrationProfileRepository repository,
            ScanFilmProfileWorkspace workspace,
            StatusFilmProfileFiles filmProfileFiles,
            RecordingUiDispatcher dispatcher)
        {
            ViewModel = viewModel;
            Repository = repository;
            Workspace = workspace;
            FilmProfileFiles = filmProfileFiles;
            Dispatcher = dispatcher;
        }

        public ScanDebugViewModel ViewModel { get; }
        public RecordingCalibrationProfileRepository Repository { get; }
        public ScanFilmProfileWorkspace Workspace { get; }
        public StatusFilmProfileFiles FilmProfileFiles { get; }
        public RecordingUiDispatcher Dispatcher { get; }

        public static async Task<StatusHarness> CreateAsync(
            IReadOnlyDictionary<string, ScanChannelCalibrationProfile> persistedProfiles,
            ScanFilmProfileDraft? currentDraft,
            bool attachRuntimeBindings = false,
            StatusAutoCalibration? autoCalibration = null,
            ushort? previewSample = null,
            bool connected = false,
            StatusWorkflow? workflow = null,
            StatusChannelImages? channelImages = null,
            StatusPreviewPresenter? previewPresenter = null,
            IScanSessionService? scanSession = null,
            IScanDebugSessionCoordinator? sessionCoordinator = null,
            IScanParameterService? parameters = null,
            IScanIlluminationService? illumination = null,
            IScanAutoFocusService? autoFocus = null,
            IScanDeviceSettingsService? deviceSettings = null)
        {
            var repository = new RecordingCalibrationProfileRepository
            {
                PersistedSnapshot = new ScanCalibrationProfileRepositorySnapshot(persistedProfiles, null)
            };
            await repository.InitializeAsync(CancellationToken.None);

            var workspace = new ScanFilmProfileWorkspace(repository, new ScanFilmProfileDocumentService());
            if (currentDraft is not null)
                workspace.SetCurrentDraft(currentDraft);

            var dispatcher = new RecordingUiDispatcher(autoDrain: false);
            var filmProfileFiles = new StatusFilmProfileFiles();
            var session = scanSession ?? new StatusSession(connected);
            var viewModel = new ScanDebugViewModel(
                session,
                parameters ?? new StatusParameters(),
                new StatusImageDecoder(previewSample),
                previewPresenter ?? new StatusPreviewPresenter(),
                channelImages ?? new StatusChannelImages(),
                autoCalibration ?? new StatusAutoCalibration(),
                autoFocus ?? new StatusAutoFocus(),
                illumination ?? new StatusIllumination(),
                new StatusTransferSettings(),
                workflow ?? new StatusWorkflow(),
                deviceSettings ?? new StatusDeviceSettings(),
                repository,
                workspace,
                filmProfileFiles,
                new StatusDebugOutputMirror(),
                sessionCoordinator ?? new StatusSessionCoordinator(connected ? session : null),
                dispatcher);
            if (attachRuntimeBindings)
            {
                viewModel.FilmProfileDiscardConfirmationRequested += (_, request) => request.CompletionSource.TrySetResult(true);
                viewModel.AttachRuntimeBindings();
            }
            var harness = new StatusHarness(viewModel, repository, workspace, filmProfileFiles, dispatcher);
            // A single scheduler yield is not an initialization barrier. Ordinary
            // fixtures need the actual settings and their UI projection ready.
            // The one fixture with an explicit release gate deliberately stays pending.
            if (deviceSettings is not StatusDeviceSettings { HasDeferredInitialization: true })
                await (Task)typeof(ScanDebugViewModel).GetMethod("EnsureDeviceSettingsInitializedAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, null)!;
            await harness.FlushAsync();
            return harness;
        }

        public async Task SelectChannelAsync(string role)
        {
            ViewModel.SelectedCalibrationChannel = role;
            await FlushAsync();
        }

        public async Task FlushAsync()
        {
            Dispatcher.DrainAll();
            await Task.Yield();
            Dispatcher.DrainAll();
        }
    }

    private sealed class StatusParameters : IScanParameterService
    {
        private readonly TaskCompletionSource<object?>? _applyEntered;
        private readonly TaskCompletionSource<object?>? _releaseApply;
        private readonly TaskCompletionSource<object?>? _globalClockApplied;
        private readonly TaskCompletionSource<object?>? _releaseGlobalClockApply;
        private readonly bool _cancelGlobalClockApply;
        private readonly Exception? _globalClockApplyFailure;
        private readonly bool _cancelChannelApply;
        private readonly Exception? _channelApplyFailure;
        private readonly int? _failOnChannelApplyNumber;
        private readonly int? _blockOnChannelApplyNumber;
        private readonly ScanParameterSnapshot _loadedSnapshot;

        public StatusParameters(
            TaskCompletionSource<object?>? applyEntered = null,
            TaskCompletionSource<object?>? releaseApply = null,
            TaskCompletionSource<object?>? globalClockApplied = null,
            TaskCompletionSource<object?>? releaseGlobalClockApply = null,
            bool cancelGlobalClockApply = false,
            Exception? globalClockApplyFailure = null,
            bool cancelChannelApply = false,
            Exception? channelApplyFailure = null,
            int? failOnChannelApplyNumber = null,
            int? blockOnChannelApplyNumber = null,
            ScanParameterSnapshot? loadedSnapshot = null)
        {
            _applyEntered = applyEntered;
            _releaseApply = releaseApply;
            _globalClockApplied = globalClockApplied;
            _releaseGlobalClockApply = releaseGlobalClockApply;
            _cancelGlobalClockApply = cancelGlobalClockApply;
            _globalClockApplyFailure = globalClockApplyFailure;
            _cancelChannelApply = cancelChannelApply;
            _channelApplyFailure = channelApplyFailure;
            _failOnChannelApplyNumber = failOnChannelApplyNumber;
            _blockOnChannelApplyNumber = blockOnChannelApplyNumber ?? (applyEntered is null ? null : 1);
            _loadedSnapshot = loadedSnapshot ?? Todo15InputSnapshot;
        }

        public int GlobalClockApplyCount { get; private set; }

        public int ChannelApplyCount { get; private set; }

        public List<ScanParameterSnapshot> AppliedSnapshots { get; } = [];

        public List<uint> AppliedGlobalClocks { get; } = [];

        public List<bool> ApplyTokensCanBeCanceled { get; } = [];

        public int LoadCount { get; private set; }

        public List<bool> LoadTokensCanBeCanceled { get; } = [];

        public IReadOnlyList<ScanParameterDefinition> Definitions { get; } = [];

        public bool TryParseInput(string exposureMicroseconds, string adc1Offset, string adc1Gain, string adc2Offset, string adc2Gain, string sysClockMhz, out ScanParameterSnapshot snapshot, out string error)
        {
            if (TryParseExposureMicroseconds(exposureMicroseconds, sysClockMhz, out var exposureTicks, out error)
                && int.TryParse(adc1Offset, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset1)
                && ushort.TryParse(adc1Gain, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gain1)
                && int.TryParse(adc2Offset, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset2)
                && ushort.TryParse(adc2Gain, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gain2)
                && TryParseSysClockMhz(sysClockMhz, out var clock))
            {
                snapshot = new ScanParameterSnapshot(exposureTicks, offset1, gain1, offset2, gain2, clock);
                error = string.Empty;
                return true;
            }

            snapshot = new ScanParameterSnapshot(0, 0, 0, 0, 0, 0);
            error = string.IsNullOrEmpty(error) ? "invalid status test inputs" : error;
            return false;
        }

        private static bool TryParseExposureMicroseconds(string text, string sysClockMhzText, out ushort exposureTicks, out string error)
        {
            exposureTicks = 0;
            if (!TryParseSysClockMhz(sysClockMhzText, out var sysClockKhz))
            {
                error = "System Clock must be a decimal in [30, 200] MHz with integral kHz precision.";
                return false;
            }

            var trimmed = text?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)
                || !double.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var exposureMicroseconds)
                || !ScanTimingMath.TryConvertMicrosecondsToExposureTicks(exposureMicroseconds, sysClockKhz, out exposureTicks))
            {
                error = "Exposure must be a finite exposure in microseconds that maps to a valid tick value.";
                exposureTicks = 0;
                return false;
            }

            error = string.Empty;
            return true;
        }

        private static bool TryParseSysClockMhz(string text, out uint sysClockKhz)
        {
            sysClockKhz = 0;
            var trimmed = text?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)
                || GetFractionalDigits(trimmed).Length > 3
                || !decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var sysClockMhz)
                || sysClockMhz < 30m
                || sysClockMhz > 200m)
            {
                return false;
            }

            var khz = sysClockMhz * 1000m;
            if (decimal.Truncate(khz) != khz
                || khz < ScanDebugConstants.MinSysClockKhz
                || khz > ScanDebugConstants.MaxSysClockKhz)
            {
                return false;
            }

            sysClockKhz = (uint)khz;
            return true;
        }

        private static string GetFractionalDigits(string text)
        {
            var decimalSeparatorIndex = text.IndexOf('.');
            if (decimalSeparatorIndex < 0 || decimalSeparatorIndex == text.Length - 1)
                return string.Empty;

            return text[(decimalSeparatorIndex + 1)..];
        }

        public ScanParameterDisplays BuildDisplays(string exposureTicks, string adc1Offset, string adc1Gain, string adc2Offset, string adc2Gain, string sysClockKhz)
            => new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);

        public string FormatOffsetForInput(int offset)
            => offset.ToString(CultureInfo.InvariantCulture);

        public Task<ScanParameterSnapshot> LoadAsync(IScanSessionService session, CancellationToken ct)
        {
            LoadCount++;
            LoadTokensCanBeCanceled.Add(ct.CanBeCanceled);
            return Task.FromResult(_loadedSnapshot);
        }

        public async Task ApplyGlobalClockAsync(IScanSessionService session, uint sysClockKhz, CancellationToken ct)
        {
            GlobalClockApplyCount++;
            AppliedGlobalClocks.Add(sysClockKhz);
            _globalClockApplied?.TrySetResult(null);
            if (_releaseGlobalClockApply is not null)
                await _releaseGlobalClockApply.Task.WaitAsync(ct);
            if (_cancelGlobalClockApply)
                throw new OperationCanceledException(ct);
            if (_globalClockApplyFailure is not null)
                throw _globalClockApplyFailure;
        }

        public async Task ApplyAsync(IScanSessionService session, ScanParameterSnapshot snapshot, CancellationToken ct)
        {
            ChannelApplyCount++;
            AppliedSnapshots.Add(snapshot);
            ApplyTokensCanBeCanceled.Add(ct.CanBeCanceled);
            if (_cancelChannelApply)
                throw new OperationCanceledException(ct);

            if (_channelApplyFailure is not null
                && (_failOnChannelApplyNumber is null || _failOnChannelApplyNumber == ChannelApplyCount))
            {
                throw _channelApplyFailure;
            }

            if (_blockOnChannelApplyNumber == ChannelApplyCount)
            {
                _applyEntered?.TrySetResult(null);
                await _releaseApply!.Task.WaitAsync(ct);
            }
        }
    }

    private sealed class StatusImageDecoder : IScanImageDecoder
    {
        private readonly ushort? _sample;

        public StatusImageDecoder(ushort? sample = null)
        {
            _sample = sample;
        }

        public int GetDecodedPixelsPerLine() => ScanDebugConstants.DecodedPixelsPerLine;

        public (int Start, int EndInclusive) GetEffectivePixelRange()
            => (0, ScanDebugConstants.DecodedPixelsPerLine - 1);

        public void DecodeToBgra(byte[] lineBuffer, int rows, Stream destination, bool applyGammaCorrection, double gamma, bool applyWhiteLevel, ushort whiteLevel)
            => throw new NotSupportedException();

        public void DecodeToBgra(byte[] lineBuffer, int rows, Span<byte> destination, bool applyGammaCorrection, double gamma, bool applyWhiteLevel, ushort whiteLevel)
            => throw new NotSupportedException();

        public void DecodeWaterfallStripToBgra(byte[] lineBuffer, int rows, byte[] destination, bool applyGammaCorrection, double gamma, bool applyWhiteLevel, ushort whiteLevel)
            => throw new NotSupportedException();

        public bool TryGetSample16(byte[] lineBuffer, int rows, int x, int y, out ushort sample)
        {
            sample = _sample.GetValueOrDefault();
            return _sample is not null;
        }
    }

    private sealed class StatusPreviewPresenter : IScanPreviewPresenter
    {
        private readonly TaskCompletionSource<object?>? _renderEntered;
        private readonly TaskCompletionSource<object?>? _releaseRender;
        public bool Succeed { get; set; }
        public int PreviewWidth { get; init; } = 1;

        public StatusPreviewPresenter(
            TaskCompletionSource<object?>? renderEntered = null,
            TaskCompletionSource<object?>? releaseRender = null, bool succeed = false)
        {
            _renderEntered = renderEntered;
            _releaseRender = releaseRender;
            Succeed = succeed;
        }

        public int RenderCallCount { get; private set; }
        public List<byte[]> RenderedBuffers { get; } = [];

        public bool TryRender(byte[] lineBuffer, int rows, ScanPreviewRenderOptions options, ScanPreviewFrame? reusableFrame, out ScanPreviewFrame? frame, out string error)
        {
            RenderCallCount++;
            RenderedBuffers.Add(lineBuffer);
            _renderEntered?.TrySetResult(null);
            _releaseRender?.Task.GetAwaiter().GetResult();
            var stride = PreviewWidth * 4;
            frame = Succeed ? new ScanPreviewFrame(new byte[stride], PreviewWidth, 1, stride, ScanPreviewPixelFormat.Bgra8, RenderCallCount) : null;
            error = "Preview rendering is not part of status ownership tests.";
            return Succeed;
        }

        public bool TryRender(byte[] lineBuffer, int rows, ScanPreviewRenderOptions options, WriteableBitmap? currentBitmap, out WriteableBitmap? bitmap, out string error)
        {
            RenderCallCount++;
            RenderedBuffers.Add(lineBuffer);
            _renderEntered?.TrySetResult(null);
            _releaseRender?.Task.GetAwaiter().GetResult();
            bitmap = null;
            error = "Preview rendering is not part of status ownership tests.";
            return false;
        }

        public void Reset()
        {
        }
    }

    private sealed class StatusChannelImages : IScanChannelImageService
    {
        private readonly bool _succeed;

        public StatusChannelImages(bool succeed = false) => _succeed = succeed;

        public int PreviewWidth { get; init; } = 1;
        public Func<Task<StorageFolder?>>? PickSampleOutputFolder { get; set; }
        public ScanDngGeometrySettings DngGeometry { get; set; } = ScanDngGeometrySettings.CreateDefault();
        public ScanDngCaptureMetadata? ExportedMetadata { get; private set; }
        public Task<ScanDngGeometrySettings> SnapshotDngGeometryAsync()
            => Task.FromResult(DngGeometry with { MaskedBlackRanges = [.. DngGeometry.MaskedBlackRanges] });
        public (byte[] Bytes, string Role, ushort Exposure, ScanChannelCalibrationProfile? Profile)? ExportedSample { get; private set; }
        public ScanWorkflowResult? ExportedWorkflow { get; private set; }
        public List<ScanWorkflowResult> PartialResults { get; } = [];
        public List<IReadOnlyDictionary<int, int>> PartialCompletedRows { get; } = [];

        public bool TryBuildRawPreview(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, int channelIndex, WriteableBitmap? currentBitmap, out WriteableBitmap? bitmap, out string error)
        {
            bitmap = null;
            error = "Channel image rendering is not part of status ownership tests.";
            return false;
        }

        public bool TryBuildRgbComposite(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, ScanChannelAlignmentMode alignmentMode, WriteableBitmap? currentBitmap, out ScanCompositeFrame? frame, out string error, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false)
        {
            frame = _succeed ? new ScanCompositeFrame(new ScanCompositePixelBuffer(new byte[PreviewWidth * 4], PreviewWidth, 1), null!) : null;
            error = "Channel image rendering is not part of status ownership tests.";
            return _succeed;
        }

        public bool TryBuildPartialRgbComposite(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, IReadOnlyDictionary<int, int> completedRowsByPassIndex, WriteableBitmap? currentBitmap, out ScanCompositeFrame? frame, out string error, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false)
        {
            PartialResults.Add(result);
            PartialCompletedRows.Add(new Dictionary<int, int>(completedRowsByPassIndex));
            frame = _succeed ? new ScanCompositeFrame(new ScanCompositePixelBuffer(new byte[PreviewWidth * 4], PreviewWidth, 1), null!) : null;
            error = "Channel image rendering is not part of status ownership tests.";
            return _succeed;
        }

        public Task<ScanCompositePixelBuffer> BuildRgbCompositeBufferAsync(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, ScanChannelAlignmentMode alignmentMode, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false, CancellationToken cancellationToken = default)
            => Task.FromException<ScanCompositePixelBuffer>(new NotSupportedException());

        public Task<StorageFile?> PickRgbImageFileAsync(string suggestedFileName)
            => Task.FromResult<StorageFile?>(null);

        public Task SaveRgbImageAsync(StorageFile file, ScanCompositeFrame frame, CancellationToken cancellationToken = default)
            => Task.FromException(new NotSupportedException());

        public Task SaveRgbImageAsync(StorageFile file, ScanCompositePixelBuffer buffer, CancellationToken cancellationToken = default)
            => Task.FromException(new NotSupportedException());

        public Task<StorageFolder?> PickDngExportFolderAsync()
            => PickSampleOutputFolder?.Invoke() ?? Task.FromResult<StorageFolder?>(null);

        public Task<ScanDngExportResult> ExportDngChannelsAsync(StorageFolder folder, ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, ScanDngExportMode exportMode = ScanDngExportMode.LinearRaw4, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, CancellationToken cancellationToken = default, ScanDngCaptureMetadata? captureMetadata = null)
        {
            ExportedMetadata = captureMetadata;
            ExportedWorkflow = result;
            return Task.FromResult(new ScanDngExportResult(ScanChannelAlignmentStatus.Aligned, [], []));
        }

        public Task ExportMonochromeDngAsync(StorageFolder folder, byte[] pixelData, int rows, ushort exposureTicks, uint sysClockKhz, string channelLabel, ScanChannelCalibrationProfile? profile = null, CancellationToken cancellationToken = default, ScanDngCaptureMetadata? captureMetadata = null)
        {
            ExportedMetadata = captureMetadata;
            ExportedSample = (pixelData, channelLabel, exposureTicks, profile);
            return Task.CompletedTask;
        }

        public bool TryComputeAlignedChannelColumnAverage(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, string channelRole, ScanColumnRange range, out ushort average, out string error)
        {
            average = 0;
            error = "Channel image rendering is not part of status ownership tests.";
            return false;
        }
    }

    private sealed class StatusAutoCalibration : IScanAutoCalibrationService
    {
        private readonly ScanParameterSnapshot? _autoBlackResult;
        private readonly bool _captureFrame;
        private readonly TaskCompletionSource<object?>? _autoBlackEntered;
        private readonly TaskCompletionSource<object?>? _autoBlackProgressRelease;
        private readonly TaskCompletionSource<object?>? _autoBlackProgressPublished;
        private readonly TaskCompletionSource<object?>? _autoBlackCompletionRelease;
        private readonly ScanParameterSnapshot? _autoBlackProgressSnapshot;
        private readonly string? _autoBlackProgressStatus;
        private readonly Exception? _autoBlackFailure;
        private readonly ScanCalibrationMetrics _beforeMetrics;
        private readonly ScanCalibrationMetrics _afterMetrics;
        private readonly ScanCalibrationCandidateValidation _validation;
        private readonly bool _requestPrompt;

        public StatusAutoCalibration(
            ScanParameterSnapshot? autoBlackResult = null,
            bool captureFrame = false,
            TaskCompletionSource<object?>? autoBlackEntered = null,
            TaskCompletionSource<object?>? autoBlackRelease = null,
            ScanParameterSnapshot? autoBlackProgressSnapshot = null,
            string? autoBlackProgressStatus = null,
            TaskCompletionSource<object?>? autoBlackProgressRelease = null,
            TaskCompletionSource<object?>? autoBlackProgressPublished = null,
            TaskCompletionSource<object?>? autoBlackCompletionRelease = null,
            Exception? autoBlackFailure = null,
            ScanCalibrationMetrics? beforeMetrics = null,
            ScanCalibrationMetrics? afterMetrics = null,
            ScanCalibrationCandidateValidation? validation = null,
            bool requestPrompt = false)
        {
            _autoBlackResult = autoBlackResult;
            _captureFrame = captureFrame;
            _autoBlackEntered = autoBlackEntered;
            _autoBlackProgressRelease = autoBlackProgressRelease;
            _autoBlackProgressPublished = autoBlackProgressPublished;
            _autoBlackCompletionRelease = autoBlackCompletionRelease ?? autoBlackRelease;
            _autoBlackProgressSnapshot = autoBlackProgressSnapshot;
            _autoBlackProgressStatus = autoBlackProgressStatus;
            _autoBlackFailure = autoBlackFailure;
            _beforeMetrics = beforeMetrics ?? new ScanCalibrationMetrics(20m, 80m, 2m, 4m);
            _afterMetrics = afterMetrics ?? new ScanCalibrationMetrics(5m, 20m, 0.5m, 1m);
            _validation = validation ?? ScanCalibrationCandidateValidation.Valid;
            _requestPrompt = requestPrompt;
        }

        public ScanCalibrationRoiSettings? LastAutoBlackRoiSettings { get; private set; }

        public ScanParameterSnapshot? LastAutoBlackInput { get; private set; }

        public bool? PromptAccepted { get; private set; }

        public async Task<ScanParameterSnapshot> AutoBlackAdjustAsync(IScanSessionService session, ScanParameterSnapshot currentSnapshot, ScanCalibrationRoiSettings roiSettings, Func<ScanCalibrationPrompt, Task<bool>> promptAsync, Action<string>? onStatus, Action<ScanParameterSnapshot>? onSnapshotApplied, Action<byte[], int, string>? onFrameCaptured, CancellationToken ct)
        {
            if (_autoBlackResult is null)
                throw new NotSupportedException();

            LastAutoBlackRoiSettings = roiSettings;
            LastAutoBlackInput = currentSnapshot;
            if (_requestPrompt)
            {
                PromptAccepted = await promptAsync(new ScanCalibrationPrompt("Calibration", "Ready?", "Start", "Cancel"));
                if (!PromptAccepted.Value)
                    throw new OperationCanceledException("Calibration declined.");
            }
            _autoBlackEntered?.TrySetResult(null);
            if (_autoBlackProgressRelease is not null)
                await _autoBlackProgressRelease.Task.WaitAsync(ct);

            if (_autoBlackProgressStatus is not null)
                onStatus?.Invoke(_autoBlackProgressStatus);
            if (_autoBlackProgressSnapshot is not null)
                onSnapshotApplied?.Invoke(_autoBlackProgressSnapshot);
            _autoBlackProgressPublished?.TrySetResult(null);

            if (_autoBlackCompletionRelease is not null)
                await _autoBlackCompletionRelease.Task.WaitAsync(ct);

            if (_captureFrame)
                onFrameCaptured?.Invoke([0], 1, "status-test");

            if (_autoBlackFailure is not null)
                throw _autoBlackFailure;

            return _autoBlackResult;
        }

        public Task<ScanParameterSnapshot> AutoWhiteAdjustAsync(IScanSessionService session, ScanParameterSnapshot currentSnapshot, ScanCalibrationRoiSettings roiSettings, Func<ScanCalibrationPrompt, Task<bool>> promptAsync, Action<string>? onStatus, Action<ScanParameterSnapshot>? onSnapshotApplied, Action<byte[], int, string>? onFrameCaptured, CancellationToken ct)
            => Task.FromException<ScanParameterSnapshot>(new NotSupportedException());

        public Task<ScanParameterSnapshot> AutoCalibrateAsync(IScanSessionService session, ScanParameterSnapshot currentSnapshot, ScanCalibrationRoiSettings roiSettings, Func<ScanCalibrationPrompt, Task<bool>> promptAsync, Action<string>? onStatus, Action<ScanParameterSnapshot>? onSnapshotApplied, Action<byte[], int, string>? onFrameCaptured, CancellationToken ct)
            => Task.FromException<ScanParameterSnapshot>(new NotSupportedException());

        public async Task<ScanAutoCalibrationCandidateResult> AutoBlackAdjustCandidateAsync(IScanSessionService session, ScanParameterSnapshot currentSnapshot, ScanCalibrationRoiSettings roiSettings, Func<ScanCalibrationPrompt, Task<bool>> promptAsync, Action<string>? onStatus, Action<ScanParameterSnapshot>? onSnapshotApplied, Action<byte[], int, string>? onFrameCaptured, CancellationToken ct)
            => CreateCandidate(currentSnapshot, await AutoBlackAdjustAsync(session, currentSnapshot, roiSettings, promptAsync, onStatus, onSnapshotApplied, onFrameCaptured, ct));

        public Task<ScanAutoCalibrationCandidateResult> AutoWhiteAdjustCandidateAsync(IScanSessionService session, ScanParameterSnapshot currentSnapshot, ScanCalibrationRoiSettings roiSettings, Func<ScanCalibrationPrompt, Task<bool>> promptAsync, Action<string>? onStatus, Action<ScanParameterSnapshot>? onSnapshotApplied, Action<byte[], int, string>? onFrameCaptured, CancellationToken ct)
            => Task.FromException<ScanAutoCalibrationCandidateResult>(new NotSupportedException());

        public Task<ScanAutoCalibrationCandidateResult> AutoCalibrateCandidateAsync(IScanSessionService session, ScanParameterSnapshot currentSnapshot, ScanCalibrationRoiSettings roiSettings, Func<ScanCalibrationPrompt, Task<bool>> promptAsync, Action<string>? onStatus, Action<ScanParameterSnapshot>? onSnapshotApplied, Action<byte[], int, string>? onFrameCaptured, CancellationToken ct)
            => Task.FromException<ScanAutoCalibrationCandidateResult>(new NotSupportedException());

        private ScanAutoCalibrationCandidateResult CreateCandidate(ScanParameterSnapshot original, ScanParameterSnapshot candidate)
            => new(original, candidate, _beforeMetrics, _afterMetrics, _validation);
    }

    private sealed class StatusAutoFocus : IScanAutoFocusService
    {
        private readonly Func<IScanSessionService, ScanAutofocusRequest, Action<string>?, Action<byte[], int, string>?, CancellationToken, Task<ScanAutofocusResult>>? _execute;

        public StatusAutoFocus(Func<IScanSessionService, ScanAutofocusRequest, Action<string>?, Action<byte[], int, string>?, CancellationToken, Task<ScanAutofocusResult>>? execute = null)
        {
            _execute = execute;
        }

        public int CallCount { get; private set; }

        public List<ScanAutofocusRequest> Requests { get; } = [];

        public Task<ScanAutofocusResult> AutoFocusAsync(IScanSessionService session, ScanAutofocusRequest request, Action<string>? onStatus, Action<byte[], int, string>? onFrameCaptured, CancellationToken ct)
        {
            CallCount++;
            Requests.Add(request);
            return _execute is null
                ? Task.FromException<ScanAutofocusResult>(new NotSupportedException())
                : _execute(session, request, onStatus, onFrameCaptured, ct);
        }
    }

    private sealed class StatusIllumination : IScanIlluminationService
    {
        private readonly ScanIlluminationState _state;

        public StatusIllumination(ScanIlluminationState? state = null)
        {
            _state = state ?? new ScanIlluminationState(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        public List<ScanIlluminationState> RestoredStates { get; } = [];

        public List<bool> RestoreTokensCanBeCanceled { get; } = [];

        public Task<ScanIlluminationState> GetStateAsync(IScanSessionService session, CancellationToken ct)
            => Task.FromResult(_state);

        public Task ApplyStateAsync(IScanSessionService session, ScanIlluminationState state, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task ApplyStateWithSafeTransitionAsync(IScanSessionService session, ScanIlluminationState state, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task ApplySingleChannelAsync(IScanSessionService session, ScanFilmAcquisitionSettings settings, byte ledIndex, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task TurnOffAsync(IScanSessionService session, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task RestoreStateAsync(IScanSessionService session, ScanIlluminationState state, CancellationToken ct)
        {
            RestoredStates.Add(state);
            RestoreTokensCanBeCanceled.Add(ct.CanBeCanceled);
            return Task.CompletedTask;
        }
    }

    private sealed class StatusTransferSettings : IScanTransferSettingsService
    {
        public event EventHandler? BulkInReadModeChanged;

        public ScanBulkInReadMode BulkInReadMode => ScanBulkInReadMode.SingleRequest;

        public ScanBulkInTransferOptions DefaultSettings { get; } = new(ScanBulkInReadMode.SingleRequest, 16 * 1024, 1, ScanDebugConstants.ImageReadTimeoutMs, false);

        public ScanBulkInTransferOptions Settings => DefaultSettings;

        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            _ = BulkInReadModeChanged;
            return Task.CompletedTask;
        }

        public Task SetBulkInReadModeAsync(ScanBulkInReadMode mode, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SetSettingsAsync(ScanBulkInTransferOptions settings, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class StatusWorkflow : IScanWorkflowService
    {
        private readonly Func<ScanWorkflowRequest, ScanWorkflowRowsAvailableHandler?, CancellationToken, Task<ScanWorkflowResult>>? _execute;

        public StatusWorkflow(Func<ScanWorkflowRequest, ScanWorkflowRowsAvailableHandler?, CancellationToken, Task<ScanWorkflowResult>>? execute = null)
        {
            _execute = execute;
        }

        public int ExecuteCount { get; private set; }
        public Action<ScanWorkflowProgress>? ProgressCallback { get; private set; }
        public Action<string>? StatusCallback { get; private set; }

        public Task<ScanWorkflowResult> ExecuteAsync(IScanSessionService session, ScanWorkflowRequest request, CancellationToken ct, Action<ScanWorkflowProgress>? onProgress = null, Action<string>? onStatus = null, Action<string>? onDiagnostic = null, Action<int, int>? onByteProgress = null, ScanWorkflowRowsAvailableHandler? onRowsAvailable = null)
        {
            ExecuteCount++;
            ProgressCallback = onProgress;
            StatusCallback = onStatus;
            return _execute is null
                ? Task.FromException<ScanWorkflowResult>(new NotSupportedException())
                : _execute(request, onRowsAvailable, ct);
        }
    }

    private sealed class StatusDeviceSettings : IScanDeviceSettingsService
    {
        private readonly ScanDeviceSettings _initializedSettings;
        private readonly TaskCompletionSource<object?>? _initializeEntered;
        private readonly TaskCompletionSource<object?>? _releaseInitialize;
        private bool _isInitialized;

        public StatusDeviceSettings(
            ScanDeviceSettings? initializedSettings = null,
            TaskCompletionSource<object?>? initializeEntered = null,
            TaskCompletionSource<object?>? releaseInitialize = null)
        {
            _initializedSettings = (initializedSettings ?? ScanDeviceSettings.CreateDefault()).Normalize();
            _initializeEntered = initializeEntered;
            _releaseInitialize = releaseInitialize;
        }

        public ScanDeviceSettings DefaultSettings => ScanDeviceSettings.CreateDefault();

        public bool HasDeferredInitialization => _releaseInitialize is not null;

        public ScanDeviceSettings Settings { get; private set; } = ScanDeviceSettings.CreateDefault();

        public async Task InitializeAsync()
        {
            if (_isInitialized)
                return;

            _initializeEntered?.TrySetResult(null);
            if (_releaseInitialize is not null)
                await _releaseInitialize.Task;
            else
                await Task.Yield();
            Settings = _initializedSettings;
            _isInitialized = true;
        }

        public Task SetSettingsAsync(ScanDeviceSettings settings)
        {
            Settings = settings.Normalize();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task FileIdentity_StagesWithoutRenamingCurrentThenTracksApplySaveAsCancelAndNew()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        harness.ViewModel.FilmProfileFileName = "Current.json";
        var original = harness.Workspace.Snapshot.CurrentDraft;
        var imported = new ScanFilmProfileDocumentService().Build(CreateFixtureDraft("full-v6.json")).Document! with { ProfileName = "Opened" };
        ScanFilmProfileFileWriter selectedFile = _ => throw new InvalidOperationException("The fake coordinator records the supplied destination.");
        harness.FilmProfileFiles.ImportResult = new(false, imported, null, "Opened.json", selectedFile);
        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Same(original, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Equal("Current.json", harness.ViewModel.CurrentProfileNameText);
        Assert.Equal("Opened.json", harness.ViewModel.StagedFilmProfileImportDisplayNameText);
        await harness.ViewModel.ApplyStagedFilmProfileImportCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal("Opened.json", harness.ViewModel.CurrentProfileNameText);
        Assert.Equal("Opened", harness.Workspace.Snapshot.CurrentDraft.ProfileName);

        harness.FilmProfileFiles.ExportSucceeds = true;
        harness.FilmProfileFiles.ExportFileName = "Opened.json";
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        Assert.Same(selectedFile, harness.FilmProfileFiles.LastSaveTarget);
        harness.FilmProfileFiles.ExportFileName = "另存 5207.json";
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync("SaveAs");
        Assert.Null(harness.FilmProfileFiles.LastSaveTarget);
        await harness.FlushAsync();
        Assert.Equal("另存 5207.json", harness.ViewModel.CurrentProfileNameText);
        Assert.Equal("另存 5207", harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
        var saved = harness.Workspace.Snapshot.CurrentDraft;

        harness.FilmProfileFiles.ExportSucceeds = false;
        harness.FilmProfileFiles.ExportFileName = "Canceled save.json";
        await harness.ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync("SaveAs");
        await harness.FlushAsync();
        Assert.Equal("另存 5207.json", harness.ViewModel.CurrentProfileNameText);
        Assert.Equal(saved.ProfileName, harness.Workspace.Snapshot.CurrentDraft.ProfileName);
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);

        harness.FilmProfileFiles.ImportResult = new(true, null, null);
        await harness.ViewModel.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal("另存 5207.json", harness.ViewModel.CurrentProfileNameText);
        Assert.False(harness.ViewModel.HasPendingFilmProfileImportResult);
        await harness.ViewModel.NewFilmProfileCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Null(harness.ViewModel.FilmProfileFileName);
        Assert.Equal("ScanDebug_Runtime_FilmProfileUntitled".GetLocalized(), harness.ViewModel.CurrentProfileNameText);
    }

    private sealed class StatusFilmProfileFiles : IScanFilmProfileFileCoordinator
    {
        private ScanFilmProfileFileCoordinator? _jsonFiles;

        public void UseJsonGateway(IScanFilmProfileFileGateway gateway)
            => _jsonFiles = new ScanFilmProfileFileCoordinator(gateway, new ScanFilmProfileDocumentService());

        public Task<ScanFilmProfileFileWriteResult> SaveIncompleteAsync(
            ScanFilmProfileEditState state, CancellationToken ct, ScanFilmProfileFileWriter? target = null)
            => _jsonFiles?.SaveIncompleteAsync(state, ct, target) ?? Task.FromResult(new ScanFilmProfileFileWriteResult(true));

        public ScanFilmProfileFileWriter? LastSaveTarget { get; private set; }
        public bool ExportSucceeds { get; set; }
        public Task? ExportGate { get; set; }
        public string? ExportFileName { get; set; }
        public ScanFilmParameterProfileSet? ExportedProfile { get; private set; }
        public ScanFilmParameterProfileSet? ImportedProfile { get; set; }
        public ScanFilmProfileFileImportResult? ImportResult { get; set; }
        public Task<ScanFilmProfileFileImportResult>? PendingImport { get; set; }

        public async Task<ScanFilmProfileFileExportResult> ExportAsync(ScanFilmParameterProfileSet profileSet, CancellationToken ct, ScanFilmProfileFileWriter? target = null)
        {
            LastSaveTarget = target;
            if (_jsonFiles is not null)
                return await _jsonFiles.ExportAsync(profileSet, ct, target);
            var fileName = ExportFileName ?? ScanFilmProfileFileName.CreateSuggestedName(profileSet.ProfileName) + ".json";
            ExportedProfile = profileSet with { ProfileName = ScanFilmProfileFileName.FromFileName(fileName)! };
            if (ExportGate is { } gate)
                await gate.WaitAsync(ct);
            return new ScanFilmProfileFileExportResult(!ExportSucceeds, ExportSucceeds ? ExportedProfile : null, ExportSucceeds ? fileName : null, target);
        }

        public Task<ScanFilmProfileFileImportResult> ImportAsync(CancellationToken ct)
            => _jsonFiles?.ImportAsync(ct) ?? PendingImport ?? Task.FromResult(ImportResult ?? new ScanFilmProfileFileImportResult(false, ImportedProfile, null));
    }

    private sealed class StatusDebugOutputMirror : IPrismLogger
    {
        public void Log(PrismLogLevel level, string source, string message, Exception? exception = null, string? runId = null) { }
    }

    private sealed class StatusSessionCoordinator : IScanDebugSessionCoordinator
    {
        private readonly IScanSessionService? _connectedSession;
        private readonly Exception? _failureAfterAction;
        private readonly bool _useConnectedSession;

        public StatusSessionCoordinator(
            IScanSessionService? connectedSession = null,
            Exception? failureAfterAction = null,
            bool useConnectedSession = false)
        {
            _connectedSession = connectedSession;
            _failureAfterAction = failureAfterAction;
            _useConnectedSession = useConnectedSession;
            Snapshot = connectedSession is null
                ? ScannerDeviceSessionSnapshot.Disconnected(DateTimeOffset.UnixEpoch)
                : new ScannerDeviceSessionSnapshot(
                    ScannerSessionState.Connected,
                    null,
                    null,
                    null,
                    ScannerReconnectPromptState.None,
                    DateTimeOffset.UnixEpoch);
        }

        public event EventHandler<ScannerDeviceSessionSnapshot>? SnapshotChanged;

        public int SnapshotSubscriberCount => SnapshotChanged?.GetInvocationList().Length ?? 0;

        public ScannerDeviceSessionSnapshot Snapshot { get; private set; }

        public bool HasConnectedSession => _connectedSession is not null;

        public IScanSessionService? ConnectedSession => _connectedSession;

        public bool IsConnectBlockedByUsbDebug() => false;

        public ScanOperationResult? ConnectResult { get; init; }

        public Task<ScanOperationResult> ConnectAsync(CancellationToken ct)
        {
            if (ConnectResult is null)
                return Task.FromException<ScanOperationResult>(new NotSupportedException());
            PublishSnapshot(new ScannerDeviceSessionSnapshot(ScannerSessionState.Connected, null, null, null,
                ScannerReconnectPromptState.None, DateTimeOffset.UtcNow));
            return Task.FromResult(ConnectResult);
        }

        public Task<ScanOperationResult> DisconnectAsync(CancellationToken ct)
            => Task.FromException<ScanOperationResult>(new NotSupportedException());

        public Task<ScanOperationResult> SetWarmUpAsync(bool enabled, CancellationToken ct)
        {
            WarmUpRequests.Add(enabled);
            return _connectedSession is null
                ? Task.FromResult(new ScanOperationResult(false, "Scanner not connected."))
                : _connectedSession.SetWarmUpEnabledAsync(enabled, ct);
        }

        public List<bool> WarmUpRequests { get; } = [];

        public ScanOperationResult GlobalStopResult { get; set; } = new(false, "Global stop not configured.");

        public int StopAllMotionCallCount { get; private set; }

        public Task<ScanOperationResult> StopAllMotionAsync(CancellationToken ct)
        {
            StopAllMotionCallCount++;
            return Task.FromResult(GlobalStopResult);
        }

        public int RunConnectedSessionStateCallCount { get; private set; }

        public int UseConnectedSessionCallCount { get; private set; }

        public Func<Task>? BeforeCallbackAdmission { get; init; }

        public async Task<TResult> UseConnectedSessionAsync<TResult>(Func<IScanSessionService, CancellationToken, Task<TResult>> action, CancellationToken ct)
        {
            if (!_useConnectedSession || _connectedSession is null)
                throw new NotSupportedException();

            UseConnectedSessionCallCount++;
            if (BeforeCallbackAdmission is not null)
                await BeforeCallbackAdmission();
            var result = await action(_connectedSession, ct);
            if (_failureAfterAction is not null)
                throw _failureAfterAction;

            return result;
        }

        public async Task<TResult> RunConnectedSessionStateAsync<TResult>(ScannerSessionState state, Func<IScanSessionService, CancellationToken, Task<TResult>> action, CancellationToken ct, bool waitForAvailability = true)
        {
            if (_connectedSession is null)
                throw new NotSupportedException();

            RunConnectedSessionStateCallCount++;
            if (BeforeCallbackAdmission is not null)
                await BeforeCallbackAdmission();
            var result = await action(_connectedSession, ct);
            if (_failureAfterAction is not null)
                throw _failureAfterAction;

            return result;
        }

        public void PublishSnapshot(ScannerDeviceSessionSnapshot snapshot)
        {
            Snapshot = snapshot;
            SnapshotChanged?.Invoke(this, snapshot);
        }

        public void NotifySnapshotChanged()
            => PublishSnapshot(Snapshot);
    }

    private sealed class StatusSession : IScanSessionService
    {
        private readonly bool _isConnected;
        private readonly Func<int, CancellationToken, ScanRowsAvailableHandler?, Task<ScanStartResult>>? _startScan;
        private readonly IReadOnlyList<ScanMotorState>? _motionStates;
        private readonly Func<CancellationToken, Task<IReadOnlyList<ScanMotorState>>>? _motionStateReader;
        private readonly FocusMotionProbe? _focusMotion;

        public StatusSession(
            bool isConnected = false,
            Func<int, CancellationToken, ScanRowsAvailableHandler?, Task<ScanStartResult>>? startScan = null,
            IReadOnlyList<ScanMotorState>? motionStates = null,
            FocusMotionProbe? focusMotion = null,
            Func<CancellationToken, Task<IReadOnlyList<ScanMotorState>>>? motionStateReader = null)
        {
            _isConnected = isConnected;
            _startScan = startScan;
            _motionStates = motionStates;
            _focusMotion = focusMotion;
            _motionStateReader = motionStateReader;
        }

        public event EventHandler? TargetsChanged;
        public event Action<ScanMotorState>? MotionEventReceived;

        public ScanTargetState Targets { get; } = new(false, null, null);

        public bool IsConnected => _isConnected;

        public int SingleTransferMaxRows => ScanDebugConstants.CalibrationSampleRows;

        public CancellationToken ConnectionToken => _focusMotion?.ConnectionToken ?? CancellationToken.None;

        public int SetMotorEnabledCallCount { get; private set; }

        public int ApplyMotorConfigCallCount { get; private set; }

        public int MotionStateCallCount { get; private set; }

        public Exception? MoveAndWaitFailure { get; init; }

        public int? MoveAndWaitFailureOnCall { get; init; }

        public List<(byte MotorId, bool Enabled)> SetMotorEnabledRequests { get; } = [];

        public List<(byte MotorId, bool Direction, uint Steps, uint IntervalNs)> MoveAndWaitRequests { get; } = [];

        public List<(byte MotorId, bool TokenCanBeCanceled)> StopMotorRequests { get; } = [];

        public List<bool> WarmUpEnabledRequests { get; } = [];

        public void RefreshTargets()
            => TargetsChanged?.Invoke(this, EventArgs.Empty);

        public Task<ScanOperationResult> ConnectAsync(CancellationToken ct)
            => Task.FromException<ScanOperationResult>(new NotSupportedException());

        public Task DisconnectAsync()
            => Task.FromException(new NotSupportedException());

        public Task<ScanIlluminationState> GetIlluminationStateAsync(CancellationToken ct)
            => Task.FromException<ScanIlluminationState>(new NotSupportedException());

        public Task SetIlluminationLevelsAsync(ushort led1Level, ushort led2Level, ushort led3Level, ushort led4Level, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task SetSteadyIlluminationAsync(byte steadyMask, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task ConfigureExposureLightingAsync(byte syncMask, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task SetSyncPulseClocksAsync(uint led1PulseClock, uint led2PulseClock, uint led3PulseClock, uint led4PulseClock, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task<IReadOnlyList<ScanMotorState>> GetMotionStateAsync(CancellationToken ct)
        {
            MotionStateCallCount++;
            return _motionStateReader is not null
                ? _motionStateReader(ct)
                : _motionStates is null
                    ? Task.FromException<IReadOnlyList<ScanMotorState>>(new NotSupportedException())
                    : Task.FromResult(_motionStates);
        }

        public Task SetMotorEnabledAsync(byte motorId, bool enabled, CancellationToken ct)
        {
            SetMotorEnabledCallCount++;
            SetMotorEnabledRequests.Add((motorId, enabled));
            return Task.FromException(new NotSupportedException());
        }

        public async Task MoveMotorStepsAsync(byte motorId, bool direction, uint steps, uint intervalNs, CancellationToken ct)
        {
            if (_focusMotion is null)
                throw new NotSupportedException();

            _focusMotion.ManualMoveRequests.Add((motorId, direction, steps, intervalNs, ct.CanBeCanceled));
            if (_focusMotion.BlockFirstManualMove && _focusMotion.ManualMoveRequests.Count == 1)
            {
                _focusMotion.FirstManualMoveEntered.TrySetResult(null);
                await _focusMotion.ReleaseFirstManualMove.Task;
            }
        }

        public Task PrepareMotorOnExposureSyncAsync(byte motorId, bool direction, uint steps, uint intervalNs, CancellationToken ct)
            => Task.FromException(new NotSupportedException());

        public Task<ScanMotorState> WaitForMotorMotionCompleteAsync(byte motorId, uint steps, uint intervalNs, CancellationToken ct)
        {
            if (_focusMotion is null)
                return Task.FromException<ScanMotorState>(new NotSupportedException());

            _focusMotion.WaitRequests.Add((motorId, ct.CanBeCanceled));
            return Task.FromResult(new ScanMotorState(motorId, true, false, false, 0, intervalNs, 0));
        }

        public async Task<ScanMotorState> MoveMotorStepsAndWaitForCompletionAsync(byte motorId, bool direction, uint steps, uint intervalNs, CancellationToken ct)
        {
            MoveAndWaitRequests.Add((motorId, direction, steps, intervalNs));
            if (MoveAndWaitFailure is not null
                && (MoveAndWaitFailureOnCall is null || MoveAndWaitFailureOnCall == MoveAndWaitRequests.Count))
                throw MoveAndWaitFailure;

            if (_focusMotion is not null)
            {
                _focusMotion.MappingMoveRequests.Add((motorId, direction, ct.CanBeCanceled));
                if (_focusMotion.BlockMappingForwardCompletion && _focusMotion.MappingMoveRequests.Count == 1)
                {
                    _focusMotion.MappingForwardCompleted.TrySetResult(null);
                    await _focusMotion.ReleaseMappingForwardCompletion.Task;
                }
            }

            return new ScanMotorState(motorId, true, false, false, 0, intervalNs, 0);
        }

        public Task StopMotorAsync(byte motorId, CancellationToken ct)
        {
            StopMotorRequests.Add((motorId, ct.CanBeCanceled));
            if (_focusMotion?.StopFailureMotorId == motorId)
            {
                if (_focusMotion.PendingStop is not null)
                {
                    _focusMotion.StopMotorEntered.TrySetResult(null);
                    return _focusMotion.PendingStop.Task;
                }

                return Task.FromException(new IOException("injected stop failure"));
            }

            return Task.CompletedTask;
        }

        public Task ApplyMotorConfigAsync(byte motorId, CancellationToken ct)
        {
            ApplyMotorConfigCallCount++;
            return Task.FromException(new NotSupportedException());
        }

        public Task<ScanOperationResult> SetWarmUpEnabledAsync(bool enabled, CancellationToken ct)
        {
            WarmUpEnabledRequests.Add(enabled);
            return Task.FromResult(new ScanOperationResult(true, enabled ? "Warm-up enabled." : "Warm-up disabled."));
        }

        public Task<ScanStartResult> StartScanAsync(int rows, CancellationToken ct, Action<string>? onStatus = null, Action<string>? onDiagnostic = null, Action<int, int>? onProgress = null, ScanRowsAvailableHandler? onRowsAvailable = null, uint? expectedLineTimeUs = null)
        {
            if (_focusMotion is not null)
            {
                _focusMotion.ScanRequests.Add((rows, ct.CanBeCanceled));
                return Task.FromResult(new ScanStartResult(false, "injected focus scan failure", null));
            }

            return _startScan?.Invoke(rows, ct, onRowsAvailable)
                ?? Task.FromException<ScanStartResult>(new NotSupportedException());
        }

        public Task<ScanStartResult> StartSegmentedScanAsync(int totalRows, CancellationToken ct, Action<string>? onStatus = null, Action<string>? onDiagnostic = null, Action<int, int>? onProgress = null, ScanRowsAvailableHandler? onRowsAvailable = null, uint? expectedLineTimeUs = null)
            => StartScanAsync(totalRows, ct, onStatus, onDiagnostic, onProgress, onRowsAvailable, expectedLineTimeUs);

        public Task<ScanStopResult> StopScanAsync(CancellationToken ct)
            => Task.FromException<ScanStopResult>(new NotSupportedException());

        public Task<ScanControlFrame> SendControlCommandAndWaitAckAsync(byte[] command, byte expectedCommand, int totalTimeoutMs, CancellationToken ct, bool ignoreForeignCommands = true)
            => Task.FromException<ScanControlFrame>(new NotSupportedException());

        public void Dispose()
        {
            _ = MotionEventReceived;
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FocusMotionProbe
    {
        public FocusMotionProbe(CancellationToken connectionToken = default)
        {
            ConnectionToken = connectionToken;
        }

        public CancellationToken ConnectionToken { get; }

        public bool BlockFirstManualMove { get; init; }

        public bool BlockMappingForwardCompletion { get; init; }

        public byte? StopFailureMotorId { get; init; }

        public TaskCompletionSource<object?>? PendingStop { get; init; }

        public TaskCompletionSource<object?> StopMotorEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<object?> FirstManualMoveEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<object?> ReleaseFirstManualMove { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<object?> MappingForwardCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<object?> ReleaseMappingForwardCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<(byte MotorId, bool Direction, uint Steps, uint IntervalNs, bool TokenCanBeCanceled)> ManualMoveRequests { get; } = [];

        public List<(byte MotorId, bool TokenCanBeCanceled)> WaitRequests { get; } = [];

        public List<(byte MotorId, bool Direction, bool TokenCanBeCanceled)> MappingMoveRequests { get; } = [];

        public List<(int Rows, bool TokenCanBeCanceled)> ScanRequests { get; } = [];
    }
}
