using Microsoft.UI.Xaml.Controls;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.ViewModels;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanDebugCalibrationStatusTests
{
    [Theory]
    [InlineData("2.4", 2.4, false)]
    [InlineData("2.65", 2.65, true)]
    public async Task IncompleteProfile_ScanRepairsUnfinishedRecipeWithoutDiscardingPendingInputs(
        string correction, double expectedGamma, bool unrelatedInput)
    {
        var harness = await CreateProfileHarnessAsync();
        var editor = harness.ViewModel;
        UseProfileFiles(harness);
        editor.ScanRecipeOutputGamma = "unfinished";
        if (unrelatedInput) editor.SysClockMhz = "unfinished clock";
        await editor.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        editor.ScanRecipeOutputGamma = "2.8";
        await editor.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal("unfinished", editor.ScanRecipeOutputGamma);
        Assert.False(editor.HasUnsavedProfileChanges);

        var scan = ScanSavedProfileHandoffBehaviorTests.CreateScanForEditingDraft(harness.Workspace, harness.Repository, editor);
        try
        {
            await scan.SynchronizeWorkspaceDraftAsync();
            Assert.Equal("unfinished", scan.OutputGamma);
            Assert.True(scan.IsRepairingDraftOutput);
            Assert.True(scan.HasColorInputError);
            Assert.False(scan.HasUnpublishedScanInput);
            Assert.False(scan.IsConfigProfileLoaded);
            Assert.False(scan.StartScanCommand.CanExecute(null));
            scan.OutputGamma = "2e";
            Assert.True(scan.HasUnpublishedScanInput);
            scan.Deactivate();
            await scan.SynchronizeWorkspaceDraftAsync();
            Assert.Equal("2e", scan.OutputGamma);
            Assert.Equal("unfinished", editor.ScanRecipeOutputGamma);

            scan.OutputGamma = correction;
            await scan.SynchronizeWorkspaceDraftAsync();
            await harness.FlushAsync();
            Assert.False(scan.IsRepairingDraftOutput);
            Assert.False(scan.HasColorInputError);
            Assert.False(scan.HasUnpublishedScanInput);
            Assert.Null(editor.ReadPendingRecipeInputs());
            Assert.Equal(correction, editor.ScanRecipeOutputGamma);
            Assert.Equal(expectedGamma, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!.OutputGamma);
            Assert.True(editor.HasUnsavedProfileChanges);
            if (unrelatedInput)
            {
                Assert.Equal("unfinished clock", editor.SysClockMhz);
                Assert.False(scan.IsConfigProfileLoaded);
            }

            await editor.SaveFilmProfileJsonCommand.ExecuteAsync(null);
            await harness.FlushAsync();
            await editor.LoadFilmProfileJsonCommand.ExecuteAsync(null);
            await harness.FlushAsync();
            if (editor.HasStagedFilmProfileImport)
            {
                await editor.ApplyStagedFilmProfileImportCommand.ExecuteAsync(null);
                await harness.FlushAsync();
            }
            Assert.Equal(correction, editor.ScanRecipeOutputGamma);
            Assert.Null(editor.ReadPendingRecipeInputs());
            AssertProfileDidNotWriteLibrary(harness);
        }
        finally { await scan.CleanupAsync(); }
    }

    [Fact]
    public async Task IncompleteProfile_ScanCanRepairInactiveSpectralInputsWithoutChangingColorMode()
    {
        var harness = await CreateProfileHarnessAsync();
        var editor = harness.ViewModel;
        UseProfileFiles(harness);
        editor.IsScanRecipeColorManagementEnabled = false;
        editor.SelectedScanRecipeTargetWhitePointMode = nameof(ScanTargetWhitePointMode.D65);
        editor.ScanRecipeRedWavelengthNm = "unfinished";
        editor.ScanRecipeManualWhitePointColorTemperatureK = string.Empty;
        await editor.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await editor.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var scan = ScanSavedProfileHandoffBehaviorTests.CreateScanForEditingDraft(harness.Workspace, harness.Repository, editor);
        try
        {
            await scan.SynchronizeWorkspaceDraftAsync();
            Assert.False(scan.IsColorManagementEnabled);
            Assert.True(scan.IsSpectralEditingEnabled);
            Assert.True(scan.IsManualWhitePointColorTemperatureEditingEnabled);
            Assert.Equal("unfinished", scan.RedWavelengthNm);
            Assert.Empty(scan.ManualWhitePointColorTemperatureK);
            scan.RedWavelengthNm = "625";
            Assert.True(scan.HasUnpublishedScanInput);
            scan.ManualWhitePointColorTemperatureK = "5400";
            await scan.SynchronizeWorkspaceDraftAsync();
            await harness.FlushAsync();
            Assert.False(scan.IsRepairingDraftOutput);
            Assert.False(scan.IsSpectralEditingEnabled);
            var color = harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!;
            Assert.False(color.IsEnabled);
            Assert.Equal(ScanTargetWhitePointMode.D65, color.TargetWhitePointMode);
            Assert.Equal(625, color.RedWavelengthNm);
            Assert.Equal(5400, color.ManualWhitePointColorTemperatureK);
            Assert.Null(editor.ReadPendingRecipeInputs());
            AssertProfileDidNotWriteLibrary(harness);
        }
        finally { await scan.CleanupAsync(); }
    }

    [Fact]
    public async Task WindowClose_UntouchedConfigurationAndSavedIncompleteProfileNeedNoConfirmation()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        Assert.False(vm.HasUnsavedWorkbenchEdits);
        await vm.NewFilmProfileCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.False(vm.HasUnsavedWorkbenchEdits);

        vm.ExposureMicroseconds = "unfinished";
        Assert.True(vm.HasUnsavedWorkbenchEdits);
        Assert.True(vm.RequiresIncompleteProfileSave);
        UseProfileFiles(harness);
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.False(vm.HasUnsavedWorkbenchEdits);
    }

    [Fact]
    public async Task WindowClose_ManualReferencesRoundTripAndEditsDuringSaveStillRequireConfirmation()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        vm.ManualBlackLevelInput = "unfinished";
        Assert.True(vm.HasUnsavedWorkbenchEdits);
        Assert.True(vm.RequiresIncompleteProfileSave);

        var gateway = UseProfileFiles(harness, new ProfileMemoryGateway { BlockWrite = true });
        var save = vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await gateway.WriteEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.ManualBlackLevelInput = "newer text";
        gateway.ReleaseWrite.SetResult(null);
        await save;
        await harness.FlushAsync();
        Assert.True(vm.HasUnsavedWorkbenchEdits);

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.False(vm.HasUnsavedWorkbenchEdits);
    }

    [Fact]
    public async Task IncompleteProfile_SaveAndOpen_RestoresInvalidRowsAndExposureAsACleanEditingCheckpoint()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        Assert.NotNull(harness.Workspace.LastSavedDocument);
        var role = vm.SelectedCalibrationChannel;
        vm.SelectedRows = "unfinished rows";
        vm.ExposureMicroseconds = "  invalid exposure  ";
        var gateway = UseProfileFiles(harness);

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var persisted = Assert.IsType<ScanFilmProfileEditState>(new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState);
        Assert.Equal("unfinished rows", persisted.RawFields[nameof(ScanDebugViewModel.SelectedRows)]);
        Assert.Equal("  invalid exposure  ", persisted.ChannelRawFields[role][nameof(ScanDebugViewModel.ExposureMicroseconds)]);
        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
        Assert.Equal(gateway.FileName, vm.FilmProfileFileName);
        Assert.Equal("ScanDebug_ProfileStateSaved".GetLocalized(), vm.ProfileSaveStateText);
        Assert.Null(harness.Workspace.LastSavedDocument);
        Assert.False(await vm.EnsureSavedFilmProfileForScanAsync());
        Assert.Equal(0, vm.FilmProfileExportVersion);

        vm.SelectedRows = "256";
        vm.ExposureMicroseconds = "100";
        Assert.Equal("ScanDebug_ProfileStateUnsaved".GetLocalized(), vm.ProfileSaveStateText);
        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("unfinished rows", vm.SelectedRows);
        Assert.Equal("  invalid exposure  ", vm.ExposureMicroseconds);
        Assert.Equal(role, vm.SelectedCalibrationChannel);
        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
        Assert.Null(harness.Workspace.LastSavedDocument);
        Assert.Equal(gateway.FileName, vm.FilmProfileFileName);
        Assert.Equal(gateway.FileName, vm.CurrentProfileNameText);
        Assert.Equal("ScanDebug_ProfileStateSaved".GetLocalized(), vm.ProfileSaveStateText);
        Assert.True(vm.CanSaveFilmProfileFile);
        Assert.False(vm.CanSaveFilmProfileForScan);
        Assert.Equal(0, vm.FilmProfileExportVersion);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_UnnamedEmptyConfiguration_CanBeSavedAndReopenedWithoutRunnableDocument()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, null);
        var vm = harness.ViewModel;
        vm.SelectedRows = string.Empty;
        vm.ExposureMicroseconds = string.Empty;
        var gateway = UseProfileFiles(harness);

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.NotNull(gateway.SavedText);
        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.Null(harness.Workspace.LastSavedDocument);

        vm.SelectedRows = "128";
        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("Memory profile", vm.FilmProfileName);
        Assert.Equal(string.Empty, vm.SelectedRows);
        Assert.Equal(string.Empty, vm.ExposureMicroseconds);
        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.Null(harness.Workspace.LastSavedDocument);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IncompleteProfile_SaveCancelOrFailure_PreservesDirtyStateIdentityAndBaseline(bool fail)
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        vm.SelectedRows = "unsaved invalid rows";
        vm.ExposureMicroseconds = "unsaved invalid exposure";
        var before = harness.Workspace.Snapshot;
        var savedRunnable = harness.Workspace.LastSavedDocument!;
        var previousFeedback = (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility);
        var gateway = UseProfileFiles(harness, new ProfileMemoryGateway
        {
            CancelWrite = !fail,
            WriteFailure = fail ? new IOException("injected write failure") : null
        });

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("unsaved invalid rows", vm.SelectedRows);
        Assert.Equal("unsaved invalid exposure", vm.ExposureMicroseconds);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.True(vm.HasUnsavedWorkbenchEdits);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.BaselineDraft, harness.Workspace.Snapshot.BaselineDraft);
        Assert.Equal("Previously saved.json", vm.FilmProfileFileName);
        Assert.Null(gateway.SavedText);
        Assert.False(vm.IsFilmProfileOperationRunning);
        if (fail)
        {
            Assert.True(vm.FilmProfileOperationIsOpen);
            Assert.Equal(InfoBarSeverity.Error, vm.FilmProfileOperationSeverity);
        }
        else
        {
            Assert.Equal(previousFeedback, (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility));
        }
        FilmProfileRoundTripAssertions.EqualCompleteDocument(savedRunnable, harness.Workspace.LastSavedDocument!);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Theory]
    [InlineData("json syntax")]
    [InlineData("typed snapshot")]
    [InlineData("typed raw input")]
    [InlineData("missing global input")]
    public async Task IncompleteProfile_OpenDamagedOrIncompleteFile_DoesNotReplaceCurrentEditor(string damage)
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        var gateway = UseProfileFiles(harness);
        vm.SelectedRows = "unfinished";
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        var root = JObject.Parse(gateway.SavedText!);
        switch (damage)
        {
            case "typed snapshot":
                root["CurrentDraft"] = JValue.CreateNull();
                break;
            case "typed raw input":
                root["RawFields"]![nameof(ScanDebugViewModel.IsWarmUpEnabled)] = "not a boolean";
                break;
            case "missing global input":
                ((JObject)root["RawFields"]!).Remove(nameof(ScanDebugViewModel.SelectedRows));
                break;
        }
        gateway.TextToRead = damage == "json syntax" ? "{ broken profile" : root.ToString(Formatting.None);
        gateway.FileName = "Damaged.json";
        vm.SelectedRows = "my unfinished rows";
        vm.ExposureMicroseconds = "my unfinished exposure";
        var before = harness.Workspace.Snapshot;
        var fileName = vm.FilmProfileFileName;

        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("my unfinished rows", vm.SelectedRows);
        Assert.Equal("my unfinished exposure", vm.ExposureMicroseconds);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.BaselineDraft, harness.Workspace.Snapshot.BaselineDraft);
        Assert.Equal(fileName, vm.FilmProfileFileName);
        Assert.Null(harness.Workspace.LastSavedDocument);
        Assert.Equal(InfoBarSeverity.Error, vm.FilmProfileOperationSeverity);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IncompleteProfile_OpenCanceledOrReadFailure_PreservesCurrentEditor(bool fail)
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        vm.SelectedRows = "unfinished";
        var before = harness.Workspace.Snapshot;
        var previousFeedback = (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility);
        UseProfileFiles(harness, new ProfileMemoryGateway
        {
            CancelRead = !fail,
            ReadFailure = fail ? new IOException("injected read failure") : null
        });

        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("unfinished", vm.SelectedRows);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.BaselineDraft, harness.Workspace.Snapshot.BaselineDraft);
        Assert.Equal("Previously saved.json", vm.FilmProfileFileName);
        Assert.NotNull(harness.Workspace.LastSavedDocument);
        Assert.False(vm.IsFilmProfileOperationRunning);
        if (fail)
        {
            Assert.True(vm.FilmProfileOperationIsOpen);
            Assert.Equal(InfoBarSeverity.Error, vm.FilmProfileOperationSeverity);
        }
        else
        {
            Assert.Equal(previousFeedback, (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility));
        }
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_DeclinedDiscardAfterPickingFile_KeepsEditorAndFeedback()
    {
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"));
        var vm = harness.ViewModel;
        var confirmations = 0;
        vm.FilmProfileDiscardConfirmationRequested += (_, request) =>
        {
            confirmations++;
            request.CompletionSource.TrySetResult(false);
        };
        vm.AttachRuntimeBindings();
        await harness.FlushAsync();
        var gateway = UseProfileFiles(harness);
        vm.SelectedRows = "saved incomplete value";
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        vm.SelectedRows = "unfinished rows";
        await harness.FlushAsync();
        Assert.True(vm.HasUnsavedProfileChanges);
        var before = harness.Workspace.Snapshot;
        var previousFeedback = (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility);

        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.True(gateway.ReadEntered.Task.IsCompleted);
        Assert.Equal(1, confirmations);
        Assert.Equal("unfinished rows", vm.SelectedRows);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.BaselineDraft, harness.Workspace.Snapshot.BaselineDraft);
        Assert.Equal(previousFeedback, (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility));
        Assert.False(vm.IsFilmProfileOperationRunning);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_CanceledPendingOpen_PreservesLaterEditsAndExistingErrorFeedback()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        var gateway = UseProfileFiles(harness, new ProfileMemoryGateway { WriteFailure = new IOException("existing save failure") });
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        var previousFeedback = (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility);
        Assert.Equal(InfoBarSeverity.Error, previousFeedback.FilmProfileOperationSeverity);
        var before = harness.Workspace.Snapshot;
        gateway.BlockRead = true;
        gateway.CancelRead = true;

        var open = vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await gateway.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.SelectedRows = "edited while canceling picker";
        gateway.ReleaseRead.SetResult(null);
        await open;
        await harness.FlushAsync();

        Assert.Equal("edited while canceling picker", vm.SelectedRows);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.Same(before.CurrentDraft, harness.Workspace.Snapshot.CurrentDraft);
        Assert.Same(before.BaselineDraft, harness.Workspace.Snapshot.BaselineDraft);
        Assert.Equal(previousFeedback, (vm.FilmProfileOperationMessage, vm.FilmProfileOperationSeverity, vm.FilmProfileOperationIsOpen, vm.FilmProfileOperationVisibility));
        Assert.False(vm.IsFilmProfileOperationRunning);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_PendingSave_KeepsLaterRawEditsVisibleAndDirty()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        vm.SelectedRows = "rows captured for file";
        vm.ExposureMicroseconds = "exposure captured for file";
        var savedDraft = harness.Workspace.Snapshot.CurrentDraft;
        var gateway = UseProfileFiles(harness, new ProfileMemoryGateway { BlockWrite = true });

        var save = vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await gateway.WriteEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.SelectedRows = "rows edited during save";
        vm.ExposureMicroseconds = "exposure edited during save";
        gateway.ReleaseWrite.SetResult(null);
        await save;
        await harness.FlushAsync();

        var persisted = new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState!;
        Assert.Equal("rows captured for file", persisted.RawFields[nameof(ScanDebugViewModel.SelectedRows)]);
        Assert.Equal("exposure captured for file", persisted.ChannelRawFields[vm.SelectedCalibrationChannel][nameof(ScanDebugViewModel.ExposureMicroseconds)]);
        Assert.Equal("rows edited during save", vm.SelectedRows);
        Assert.Equal("exposure edited during save", vm.ExposureMicroseconds);
        Assert.Equal(savedDraft.AcquisitionSettings, harness.Workspace.Snapshot.BaselineDraft.AcquisitionSettings);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.Equal("ScanDebug_ProfileStateUnsaved".GetLocalized(), vm.ProfileSaveStateText);
        Assert.Null(harness.Workspace.LastSavedDocument);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_PendingOpen_DoesNotOverwriteRawEditsMadeWhilePickerWasOpen()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        var gateway = UseProfileFiles(harness);
        vm.SelectedRows = "not a number";
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        gateway.FileName = "Different file.json";
        gateway.BlockRead = true;
        var originalBaseline = harness.Workspace.Snapshot.BaselineDraft;

        var open = vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await gateway.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.ExposureMicroseconds = "new unfinished input during picker";
        vm.SelectedRows = "new unfinished rows during picker";
        gateway.ReleaseRead.SetResult(null);
        await open;
        await harness.FlushAsync();

        Assert.Equal("new unfinished input during picker", vm.ExposureMicroseconds);
        Assert.Equal("new unfinished rows during picker", vm.SelectedRows);
        Assert.Equal("ScanDebug_ProfileOpenSuperseded".GetLocalized(), vm.FilmProfileOperationMessage);
        Assert.True(vm.HasUnsavedProfileChanges);
        Assert.Same(originalBaseline, harness.Workspace.Snapshot.BaselineDraft);
        Assert.Equal("Memory profile.json", vm.FilmProfileFileName);
        Assert.Null(harness.Workspace.LastSavedDocument);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_TwoChannels_RoundTripsTheirSeparateUnfinishedInputs()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        var firstRole = vm.SelectedCalibrationChannel;
        var secondRole = vm.CalibrationChannelOptions.First(role => !string.Equals(role, firstRole, StringComparison.OrdinalIgnoreCase)
            && harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey(role));
        vm.ExposureMicroseconds = "first channel unfinished exposure";
        vm.Adc1Gain = string.Empty;
        await harness.SelectChannelAsync(secondRole);
        vm.ExposureMicroseconds = "second channel unfinished exposure";
        vm.Adc1Gain = "not a gain";
        var gateway = UseProfileFiles(harness);

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        var persisted = new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState!;
        Assert.Equal("first channel unfinished exposure", persisted.ChannelRawFields[firstRole][nameof(ScanDebugViewModel.ExposureMicroseconds)]);
        Assert.Equal("second channel unfinished exposure", persisted.ChannelRawFields[secondRole][nameof(ScanDebugViewModel.ExposureMicroseconds)]);
        vm.ExposureMicroseconds = "replaced second exposure";
        await harness.SelectChannelAsync(firstRole);
        vm.ExposureMicroseconds = "replaced first exposure";
        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(secondRole, vm.SelectedCalibrationChannel);
        Assert.Equal("second channel unfinished exposure", vm.ExposureMicroseconds);
        Assert.Equal("not a gain", vm.Adc1Gain);
        Assert.False(vm.HasUnsavedProfileChanges);
        await harness.SelectChannelAsync(firstRole);
        Assert.Equal("first channel unfinished exposure", vm.ExposureMicroseconds);
        Assert.Equal(string.Empty, vm.Adc1Gain);
        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.Null(harness.Workspace.LastSavedDocument);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_ScanRowsRoundTripThroughSharedSaveAndBecomeRunnableAfterCorrection()
    {
        var harness = await CreateProfileHarnessAsync();
        var tuning = harness.ViewModel;
        var gateway = UseProfileFiles(harness);
        var scan = ScanSavedProfileHandoffBehaviorTests.CreateScanForEditingDraft(harness.Workspace, harness.Repository, tuning);
        tuning.ScanEditor = scan;
        scan.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ScanViewModel.HasUnsavedScanInputs) or nameof(ScanViewModel.HasUnpublishedScanInput))
                tuning.OnScanInputsChanged();
        };
        try
        {
            await scan.SynchronizeWorkspaceDraftAsync();
            scan.SelectedRows = "12e";
            Assert.True(scan.HasUnpublishedScanInput);
            Assert.True(tuning.HasUnsavedWorkbenchEdits);
            Assert.True(tuning.SaveFilmProfileJsonCommand.CanExecute(null));
            await tuning.SaveFilmProfileJsonCommand.ExecuteAsync(null);
            await harness.FlushAsync();
            Assert.False(tuning.HasUnsavedWorkbenchEdits);
            Assert.False(scan.HasUnsavedScanInputs);
            Assert.Null(harness.Workspace.LastSavedDocument);
            Assert.False(new ScanFilmProfileDocumentService().Parse(gateway.SavedText!).CanApply);

            scan.SelectedRows = "other input";
            Assert.True(tuning.HasUnsavedWorkbenchEdits);
            await tuning.LoadFilmProfileJsonCommand.ExecuteAsync(null);
            await harness.FlushAsync();
            await scan.SynchronizeWorkspaceDraftAsync();
            Assert.Equal("12e", scan.SelectedRows);
            Assert.True(scan.HasUnpublishedScanInput);
            Assert.False(scan.HasUnsavedScanInputs);
            Assert.False(tuning.HasUnsavedWorkbenchEdits);
            Assert.False(scan.IsConfigProfileLoaded);
            Assert.False(scan.StartScanCommand.CanExecute(null));
            Assert.False(await tuning.EnsureSavedFilmProfileForScanAsync());

            var openedFile = gateway.FileName;
            gateway.FileName = "Unused picker target.json";
            scan.SelectedRows = "1024";
            await harness.FlushAsync();
            await scan.SynchronizeWorkspaceDraftAsync();
            await harness.FlushAsync();
            Assert.False(scan.HasUnpublishedScanInput);
            Assert.True(tuning.CanSaveFilmProfileForScan);
            await tuning.SaveFilmProfileJsonCommand.ExecuteAsync(null);
            await harness.FlushAsync();
            Assert.Equal(1, gateway.SavePickerCount);
            Assert.Equal(openedFile, gateway.LastWriteFileName);
            var saved = new ScanFilmProfileDocumentService().Parse(gateway.SavedText!);
            Assert.True(saved.CanApply);
            Assert.Equal(1024, saved.Document!.AcquisitionSettings!.Rows);
            Assert.Equal(1024, harness.Workspace.LastSavedDocument!.AcquisitionSettings!.Rows);
            Assert.False(tuning.HasUnsavedWorkbenchEdits);
            AssertProfileDidNotWriteLibrary(harness);
        }
        finally
        {
            tuning.ScanEditor = null;
            await scan.CleanupAsync();
        }
    }

    [Fact]
    public async Task IncompleteProfile_CorrectionSavesRunnableJsonInPlaceAndSaveAsChangesTarget()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        var gateway = UseProfileFiles(harness);
        vm.SelectedRows = "unfinished";
        Assert.True(vm.SaveFilmProfileJsonCommand.CanExecute(null));
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal(gateway.FileName, vm.CurrentProfileNameText);
        Assert.False(vm.CanSaveFilmProfileForScan);
        Assert.Equal("ScanDebug_ProfileStateSaved".GetLocalized(), vm.ProfileSaveStateText);
        Assert.False(new ScanFilmProfileDocumentService().Parse(gateway.SavedText!).CanApply);
        Assert.Null(harness.Workspace.LastSavedDocument);

        gateway.FileName = "Reopened.json";
        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal("Reopened.json", vm.FilmProfileFileName);
        Assert.Equal("Reopened", vm.FilmProfileName);
        Assert.Equal("unfinished", vm.SelectedRows);
        gateway.FileName = "Copy.json";
        vm.SelectedRows = "256";
        await harness.FlushAsync();
        Assert.True(vm.CanSaveFilmProfileForScan);
        var stateNotifications = new List<string?>();
        vm.PropertyChanged += (_, args) => stateNotifications.Add(args.PropertyName);

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(1, gateway.SavePickerCount);
        Assert.Equal("Reopened.json", gateway.LastWriteFileName);
        Assert.Equal("Reopened.json", vm.CurrentProfileNameText);
        Assert.Contains(nameof(ScanDebugViewModel.ProfileSaveStateText), stateNotifications);
        var saved = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.LastSavedDocument);
        Assert.Equal("Reopened", saved.ProfileName);
        Assert.Equal(256, saved.AcquisitionSettings!.Rows);
        Assert.Equal(1, vm.FilmProfileExportVersion);
        Assert.False(vm.HasUnsavedProfileChanges);
        Assert.False(harness.Workspace.Snapshot.IsDirty);
        var parsed = new ScanFilmProfileDocumentService().Parse(gateway.SavedText!);
        Assert.True(parsed.CanApply);
        FilmProfileRoundTripAssertions.EqualCompleteDocument(saved, parsed.Document!);

        vm.SelectedRows = "unfinished again";
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync("SaveAs");
        await harness.FlushAsync();
        Assert.Equal(2, gateway.SavePickerCount);
        Assert.Equal("Copy.json", gateway.LastWriteFileName);
        Assert.Equal("Copy.json", vm.FilmProfileFileName);
        Assert.Equal("Copy", vm.FilmProfileName);
        Assert.Null(harness.Workspace.LastSavedDocument);
        Assert.Equal(1, vm.FilmProfileExportVersion);

        gateway.FileName = "Another.json";
        vm.SelectedRows = "still unfinished";
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.Equal(2, gateway.SavePickerCount);
        Assert.Equal("Copy.json", gateway.LastWriteFileName);
        var edit = new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState!;
        Assert.Equal("still unfinished", edit.RawFields[nameof(vm.SelectedRows)]);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Theory]
    [InlineData("123", "456")]
    [InlineData("unfinished black", "65536")]
    public async Task IncompleteProfile_Open_RestoresUnappliedManualReferenceTextWithoutChangingTypedLevels(string blackText, string whiteText)
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        var role = vm.SelectedCalibrationChannel;
        var originalProfile = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles[role];
        vm.ManualBlackLevelInput = blackText;
        vm.ManualWhiteLevelInput = whiteText;
        var gateway = UseProfileFiles(harness);

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        var persisted = new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState!;
        Assert.Equal(blackText, persisted.RawFields["$ManualBlackLevelInput"]);
        Assert.Equal(whiteText, persisted.RawFields["$ManualWhiteLevelInput"]);
        Assert.Equal(originalProfile.BlackLevel, persisted.CurrentDraft.ChannelProfiles[role].BlackLevel);
        Assert.Equal(originalProfile.WhiteLevel, persisted.CurrentDraft.ChannelProfiles[role].WhiteLevel);
        vm.ManualBlackLevelInput = "321";
        vm.ManualWhiteLevelInput = "654";

        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal(blackText, vm.ManualBlackLevelInput);
        Assert.Equal(whiteText, vm.ManualWhiteLevelInput);
        Assert.Equal(originalProfile.BlackLevel, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles[role].BlackLevel);
        Assert.Equal(originalProfile.WhiteLevel, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles[role].WhiteLevel);
        Assert.Null(harness.Workspace.LastSavedDocument);
        Assert.False(vm.HasUnsavedProfileChanges);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_SavingDoesNotBlockApplyingPendingReferences()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        UseProfileFiles(harness);
        vm.ManualBlackLevelInput = "123";
        vm.ManualWhiteLevelInput = "456";
        Assert.True(vm.ApplyManualReferenceLevelsCommand.CanExecute(null));
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.False(vm.HasUnsavedWorkbenchEdits);
        Assert.True(vm.ApplyManualReferenceLevelsCommand.CanExecute(null));

        vm.ApplyManualReferenceLevelsCommand.Execute(null);
        await harness.FlushAsync();
        Assert.True(vm.HasUnsavedWorkbenchEdits);
        Assert.True(vm.CanSaveFilmProfileForScan);
        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        var saved = Assert.IsType<ScanFilmParameterProfileSet>(harness.Workspace.LastSavedDocument);
        Assert.Equal((ushort)123, saved.ChannelProfiles[vm.SelectedCalibrationChannel].BlackLevel);
        Assert.Equal((ushort)456, saved.ChannelProfiles[vm.SelectedCalibrationChannel].WhiteLevel);
        Assert.False(vm.HasUnsavedWorkbenchEdits);
        AssertProfileDidNotWriteLibrary(harness);
    }

    [Fact]
    public async Task IncompleteProfile_UnappliedRoiTextSurvivesReopeningWithoutChangingTheAppliedRange()
    {
        var harness = await CreateProfileHarnessAsync();
        var vm = harness.ViewModel;
        var role = vm.SelectedCalibrationChannel;
        var applied = harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles[role].RoiSettings;
        var gateway = UseProfileFiles(harness);
        vm.FocusRoiStartInput = "invalid column";
        Assert.True(vm.HasUnsavedWorkbenchEdits);
        Assert.True(vm.CanSaveFilmProfileFile);
        Assert.False(vm.CanSaveFilmProfileForScan);

        await vm.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();
        Assert.False(vm.HasUnsavedWorkbenchEdits);
        Assert.Null(harness.Workspace.LastSavedDocument);
        var persisted = new ScanFilmProfileEditStateService().Parse(gateway.SavedText).EditState!;
        Assert.Equal("invalid column", persisted.ChannelRawFields[role][$"PendingRoi.{vm.SelectedFocusRoiSelection}.Start"]);
        Assert.Equal(applied, persisted.CurrentDraft.ChannelProfiles[role].RoiSettings);

        vm.FocusRoiStartInput = "1350";
        await vm.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        await harness.FlushAsync();

        Assert.Equal("invalid column", vm.FocusRoiStartInput);
        Assert.Equal(applied, harness.Workspace.Snapshot.CurrentDraft.ChannelProfiles[role].RoiSettings);
        Assert.False(vm.HasUnsavedWorkbenchEdits);
        Assert.False(vm.CanSaveFilmProfileForScan);
        AssertProfileDidNotWriteLibrary(harness);
    }

    private static async Task<StatusHarness> CreateProfileHarnessAsync()
    {
        var harness = await CreateAttachedHarnessAsync(EmptyProfiles, CreateFixtureDraft("full-v6.json"),
            deviceSettings: CreateFullV6DeviceSettings());
        harness.Workspace.MarkExported(harness.Workspace.BuildExportDocument().Document.Document!);
        harness.ViewModel.FilmProfileFileName = "Previously saved.json";
        await harness.FlushAsync();
        Assert.False(harness.ViewModel.HasUnsavedProfileChanges);
        return harness;
    }

    private static void AssertProfileDidNotWriteLibrary(StatusHarness harness)
    {
        Assert.Equal(0, harness.Repository.SaveProfileCount);
        Assert.Equal(0, harness.Repository.ReplaceCount);
        Assert.Equal(0, harness.Repository.ClearProfileCount);
        Assert.Empty(harness.Repository.SavedProfileRoles);
        Assert.Empty(harness.Repository.ClearedProfileRoles);
    }

    private static ProfileMemoryGateway UseProfileFiles(StatusHarness harness, ProfileMemoryGateway? gateway = null)
    {
        gateway ??= new ProfileMemoryGateway();
        harness.FilmProfileFiles.UseJsonGateway(gateway);
        return gateway;
    }

    private sealed class ProfileMemoryGateway : IScanFilmProfileFileGateway
    {
        public string FileName { get; set; } = "Memory profile.json";
        public string? SavedText { get; private set; }
        public string? LastWriteFileName { get; private set; }
        public int SavePickerCount { get; private set; }
        public string? TextToRead { get; set; }
        public bool CancelWrite { get; set; }
        public bool CancelRead { get; set; }
        public Exception? WriteFailure { get; set; }
        public Exception? ReadFailure { get; set; }
        public bool BlockWrite { get; set; }
        public bool BlockRead { get; set; }
        public TaskCompletionSource<object?> WriteEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<object?> ReleaseWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<object?> ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<object?> ReleaseRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ScanFilmProfileFileWriteResult> WriteJsonAsync(string suggestedFileName, Func<string, string> createText)
        {
            SavePickerCount++;
            return WriteAsync(FileName, createText);
        }

        private ScanFilmProfileFileWriter Target(string name) => createText => WriteAsync(name, createText);

        private async Task<ScanFilmProfileFileWriteResult> WriteAsync(string name, Func<string, string> createText)
        {
            WriteEntered.TrySetResult(null);
            if (BlockWrite)
                await ReleaseWrite.Task;
            if (WriteFailure is not null)
                throw WriteFailure;
            if (CancelWrite)
                return new(true);
            SavedText = createText(name);
            LastWriteFileName = name;
            return new(false, name, Target(name));
        }

        public async Task<ScanFilmProfileFileReadResult> ReadJsonAsync()
        {
            ReadEntered.TrySetResult(null);
            if (BlockRead)
                await ReleaseRead.Task;
            if (ReadFailure is not null)
                throw ReadFailure;
            return CancelRead ? new(true, null) : new(false, TextToRead ?? SavedText, FileName, Target(FileName));
        }
    }
}
