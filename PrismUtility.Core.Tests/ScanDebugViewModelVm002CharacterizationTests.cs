using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "VM002")]
[Trait("Category", "ScanDebugViewModel")]
[Trait("Category", "Projection")]
public sealed class ScanDebugViewModelVm002CharacterizationTests
{
    [Fact]
    public void Vm002_ScanDebugViewModel_SourceOnly_PublicBindingAndCommandSurfaceStaysEnumerated()
    {
        var xaml = ReadHostSource("PRISM Utility", "Views", "ScanDebugPage.xaml");
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var codeBehind = FilmProfileContractSource.ReadScanDebugPageCodeBehindSource();
        var shellViewModel = ReadHostSource("PRISM Utility", "ViewModels", "ShellViewModel.cs");

        Assert.Contains("NavigationCacheMode=\"Enabled\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"{x:Bind ViewModel.CurrentDiagnosticText, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("public event EventHandler<ScanCalibrationPromptRequest>? CalibrationPromptRequested;", viewModel, StringComparison.Ordinal);
        Assert.Contains("public event EventHandler<ScanNoticeRequest>? NoticeRequested;", viewModel, StringComparison.Ordinal);
        Assert.Contains("public event EventHandler? CalibrationSectionRequested;", viewModel, StringComparison.Ordinal);

        foreach (var binding in new[]
        {
            "Text=\"{x:Bind ViewModel.WorkbenchDeviceStatusText, Mode=OneWay}\"",
            "Text=\"{x:Bind ViewModel.RunContextText, Mode=OneWay}\"",
            "ItemsSource=\"{x:Bind ViewModel.OperationNotices, Mode=OneWay}\"",
            "Command=\"{Binding AcknowledgeCommand}\"",
            "Content=\"{x:Bind ViewModel.OperationFeedbackActionText, Mode=OneWay}\"",
            "Visibility=\"{x:Bind RunContextVisibility(ViewModel.OperationFeedbackActionText), Mode=OneWay}\"",
            "Text=\"{x:Bind ViewModel.ObservationFooterText, Mode=OneWay}\"",
            "Visibility=\"{x:Bind ViewModel.ObservationFooterVisibility, Mode=OneWay}\"",
            "Command=\"{x:Bind ViewModel.StartScanCommand}\"",
            "Command=\"{x:Bind ViewModel.StopScanCommand}\"",
            "Command=\"{x:Bind ViewModel.ExportDngCommand}\"",
            "ItemsSource=\"{x:Bind ViewModel.RowOptions, Mode=OneWay}\"",
            "Text=\"{x:Bind ViewModel.TrialRows, Mode=OneWay}\"",
            "SelectedItem=\"{x:Bind ViewModel.TrialRows, Mode=OneWay}\"",
            "SelectionChangedTrigger=\"Committed\"",
            "SelectionChanged=\"TrialRowsComboBox_SelectionChanged\"",
            "DropDownClosed=\"TrialRowsComboBox_DropDownClosed\"",
            "PreviewKeyDown=\"TrialRowsComboBox_PreviewKeyDown\"",
            "Loaded=\"TrialRowsComboBox_Loaded\"",
            "TextSubmitted=\"TrialRowsComboBox_TextSubmitted\"",
            "IsOn=\"{x:Bind ViewModel.IsWaterfallEnabled, Mode=TwoWay}\"",
            "ItemsSource=\"{x:Bind ViewModel.DngExportModeOptions, Mode=OneWay}\"",
            "SelectedItem=\"{x:Bind ViewModel.SelectedDebugDngExportMode, Mode=TwoWay}\"",
            "ItemsSource=\"{x:Bind ViewModel.CalibrationChannelItems}\"",
            "SelectedItem=\"{x:Bind ViewModel.SelectedCalibrationChannelItem, Mode=OneWay}\"",
            "SelectionChanged=\"CalibrationChannelFallbackComboBox_SelectionChanged\"",
            "Command=\"{x:Bind ViewModel.SaveChannelProfileCommand}\"",
            "Command=\"{x:Bind ViewModel.ClearChannelProfileCommand}\"",
            "Command=\"{x:Bind ViewModel.ApplyParametersCommand}\"",
            "Command=\"{x:Bind ViewModel.AutoBlackAdjustCommand}\"",
            "Command=\"{x:Bind ViewModel.AutoWhiteAdjustCommand}\"",
            "Command=\"{x:Bind ViewModel.AutoCalibrateCommand}\"",
            "Command=\"{x:Bind ViewModel.NewFilmProfileCommand}\"",
            "Command=\"{x:Bind ViewModel.LoadFilmProfileJsonCommand}\"",
            "Command=\"{x:Bind ViewModel.ValidateFilmProfileCommand}\"",
            "Command=\"{x:Bind ViewModel.SaveFilmProfileJsonCommand}\"",
            "Command=\"{x:Bind ViewModel.ApplyStagedFilmProfileImportCommand}\"",
            "Command=\"{x:Bind ViewModel.DiscardStagedFilmProfileImportCommand}\"",
            "IsEnabled=\"{x:Bind ViewModel.CanRunAutoFocusAction, Mode=OneWay}\"",
            "Click=\"AutoFocusButton_Click\"",
            "Command=\"{x:Bind ViewModel.RefreshMotionCommand}\"",
            "Command=\"{x:Bind ViewModel.ToggleWorkbenchMotorCommand}\"",
            "Command=\"{x:Bind ViewModel.MoveMotorCommand}\"",
            "Command=\"{x:Bind ViewModel.StopMotorCommand}\"",
            "Command=\"{x:Bind ViewModel.ApplyMotorConfigCommand}\"",
            "IsChecked=\"{x:Bind ViewModel.IsRoiEditModeEnabled, Mode=TwoWay}\"",
            "ItemsSource=\"{x:Bind ViewModel.AdcRoiSelectionOptions, Mode=OneWay}\"",
            "ItemsSource=\"{x:Bind ViewModel.FocusRoiSelectionOptions, Mode=OneWay}\"",
            "SelectedItem=\"{x:Bind ViewModel.SelectedAdcRoiSelection, Mode=TwoWay}\"",
            "SelectedItem=\"{x:Bind ViewModel.SelectedFocusRoiSelection, Mode=TwoWay}\"",
            "Text=\"{x:Bind ViewModel.AdcActiveStartInput, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"",
            "Text=\"{x:Bind ViewModel.AdcActiveEndInput, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"",
            "Text=\"{x:Bind ViewModel.AdcShieldStartInput, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"",
            "Text=\"{x:Bind ViewModel.AdcShieldEndInput, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"",
            "Text=\"{x:Bind ViewModel.WorkbenchAdcRangeStatusText, Mode=OneWay}\"",
            "Command=\"{x:Bind ViewModel.ApplyWorkbenchAdcRangesCommand}\"",
            "Command=\"{x:Bind ViewModel.ResetWorkbenchAdcRangesCommand}\"",
            "Command=\"{x:Bind ViewModel.ReloadWorkbenchAdcRangesCommand}\"",
            "Text=\"{x:Bind ViewModel.FocusRoiStartInput, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"",
            "Text=\"{x:Bind ViewModel.FocusRoiEndInput, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"",
            "Text=\"{x:Bind ViewModel.FocusRoiInputStatusText, Mode=OneWay}\"",
            "Command=\"{x:Bind ViewModel.ApplyFocusRoiInputsCommand}\"",
            "Command=\"{x:Bind ViewModel.ResetFocusRoiCommand}\"",
            "Command=\"{x:Bind ViewModel.ReloadFocusRoiInputsCommand}\"",
            "Content=\"{x:Bind ViewModel.PendingFocusRoiText, Mode=OneWay}\""
        })
        {
            Assert.Contains(binding, xaml, StringComparison.Ordinal);
        }
        var settings = ReadHostSource("PRISM Utility", "Views", "SettingsPage.xaml");
        var engineering = ReadHostSource("PRISM Utility", "Views", "EngineeringToolsPanel.xaml");
        Assert.Contains("<local:EngineeringToolsPanel ", settings, StringComparison.Ordinal);
        foreach (var command in new[] { "RefreshIlluminationCommand", "ApplyIlluminationCommand",
            "TestIlluminationOffCommand", "TestIlluminationSteadyCommand", "TestIlluminationAcquisitionSyncCommand" })
        {
            Assert.Contains($"Command=\"{{x:Bind ViewModel.{command}}}\"", engineering, StringComparison.Ordinal);
            Assert.DoesNotContain($"ViewModel.{command}", xaml, StringComparison.Ordinal);
        }
        Assert.Contains("ViewModel.HasPendingEngineeringIllumination", engineering, StringComparison.Ordinal);
        var scan = ReadHostSource("PRISM Utility", "Views", "ScanPage.xaml");
        Assert.Contains("Command=\"{x:Bind Workbench.ApplyDeviceClockCommand}\"", settings, StringComparison.Ordinal);
        Assert.Contains("IsOn=\"{x:Bind ViewModel.IsPreviewEnabled, Mode=TwoWay}\"", scan, StringComparison.Ordinal);
        var tuningDocument = System.Xml.Linq.XDocument.Parse(xaml);
        var elementName = System.Xml.Linq.XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        foreach (var editorName in new[] { "AdcRoiEditorCard", "FocusRoiEditorCard" })
        {
            var editor = tuningDocument.Descendants().Single(element => (string?)element.Attribute(elementName) == editorName).ToString();
            Assert.DoesNotContain("ViewModel.RoiStartInput", editor, StringComparison.Ordinal);
            Assert.DoesNotContain("ViewModel.RoiEndInput", editor, StringComparison.Ordinal);
            Assert.DoesNotContain("ViewModel.RoiInputStatusText", editor, StringComparison.Ordinal);
            Assert.DoesNotContain("ViewModel.SelectedRoiSelection", editor, StringComparison.Ordinal);
            Assert.DoesNotContain("ViewModel.ApplySelectedRoiInputsCommand", editor, StringComparison.Ordinal);
            Assert.DoesNotContain("ViewModel.ResetSelectedRoiCommand", editor, StringComparison.Ordinal);
        }
        foreach (var (owner, command) in new[] { ("Adc", "ResetWorkbenchAdcRangesCommand"), ("Focus", "ResetFocusRoiCommand") })
        {
            var card = tuningDocument.Descendants().Single(element => (string?)element.Attribute(elementName) == owner + "RoiEditorCard");
            Assert.Single(card.Descendants(), element => (string?)element.Attribute("Command") == $"{{x:Bind ViewModel.{command}}}");
        }
        Assert.DoesNotContain("Text=\"{x:Bind ViewModel.StatusText, Mode=OneWay}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"{x:Bind ViewModel.TrialRows, Mode=TwoWay", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectedItem=\"{x:Bind ViewModel.TrialRows, Mode=TwoWay", xaml, StringComparison.Ordinal);
        var rowSelection = ExtractMemberBodyAtDeclaration(codeBehind, "private void TrialRowsComboBox_SelectionChanged(");
        var rowSubmission = ExtractMemberBodyAtDeclaration(codeBehind, "private void TrialRowsComboBox_TextSubmitted(");
        var rowCancel = ExtractMemberBodyAtDeclaration(codeBehind, "private void TrialRowsComboBox_PreviewKeyDown(");
        Assert.Contains("e.AddedItems.FirstOrDefault() is string rows", rowSelection, StringComparison.Ordinal);
        Assert.Contains("args.Handled = true;", rowSubmission, StringComparison.Ordinal);
        Assert.Contains("!_isCancelingTrialRowsEdit", rowSubmission, StringComparison.Ordinal);
        Assert.Contains("SynchronizeTrialRowsEditor();", rowCancel, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.TrialRows =", rowCancel, StringComparison.Ordinal);

        var channelSelectionHandler = ExtractMemberBodyAtDeclaration(codeBehind, "private async Task SelectCalibrationChannelAsync(");
        var channelSelectionPreflight = ExtractMemberBodyAtDeclaration(viewModel, "public async Task<bool> TrySelectCalibrationChannelAsync(");
        Assert.DoesNotContain("SelectedItem=\"{x:Bind ViewModel.SelectedCalibrationChannel, Mode=TwoWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("SynchronizeCalibrationChannelSelectors();", channelSelectionHandler, StringComparison.Ordinal);
        Assert.Contains("await ViewModel.TrySelectCalibrationChannelAsync(nextChannel);", channelSelectionHandler, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.SelectedCalibrationChannel = nextChannel", channelSelectionHandler, StringComparison.Ordinal);
        Assert.Contains("if (_manualReferenceHasLocalEdit)", channelSelectionPreflight, StringComparison.Ordinal);
        Assert.Contains("if (!await RequestFilmProfileImportConfirmationAsync(", channelSelectionPreflight, StringComparison.Ordinal);
        Assert.Contains("SelectedCalibrationChannel = channelRole;", channelSelectionPreflight, StringComparison.Ordinal);

        FilmProfileSourceContractTests.AssertCurrentRuntimeGatedCommandInventory(xaml, codeBehind, viewModel);

        foreach (var declaration in new[]
        {
            "private async Task ExportDng(CancellationToken cancellationToken)",
            "private async Task ConnectDevices()",
            "private async Task DisconnectDevices()",
            "private async Task ApplyDeviceClock()",
            "private async Task ApplyParameters()",
            "private Task AutoBlackAdjust()",
            "private Task AutoWhiteAdjust()",
            "private Task AutoCalibrate()",
            "private async Task SaveChannelProfile()",
            "private async Task ClearChannelProfile()",
            "private async Task SaveFilmProfileJson(string? mode)",
            "private async Task LoadFilmProfileJson()",
            "private async Task ApplyStagedFilmProfileImport()",
            "private void DiscardStagedFilmProfileImport()",
            "private void ResetSelectedRoi()",
            "private void ApplySelectedRoiInputs()",
            "private void ResetAllRois()",
            "private async Task AutoFocus()",
            "private async Task StartScan()",
            "private async Task StopScan()",
            "public void AttachRuntimeBindings()",
            "public async Task DeactivateAsync()",
            "public async Task CleanupAsync()"
        })
        {
            Assert.Contains(declaration, viewModel, StringComparison.Ordinal);
        }

        Assert.Contains("ScanDebugViewModel viewModel => viewModel.ConnectDevicesCommand", shellViewModel, StringComparison.Ordinal);
        Assert.Contains("ScanDebugViewModel viewModel => viewModel.DisconnectDevicesCommand", shellViewModel, StringComparison.Ordinal);
    }

    [Fact]
    public void Vm002_RunFeedback_PreservesUnacknowledgedFailuresAndMovesDiagnosticsOffObservationFooter()
    {
        var source = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var report = ExtractMemberBodyAtDeclaration(source, "private void ReportOperationFailure(");
        var acknowledge = ExtractMemberBodyAtDeclaration(source, "private void AcknowledgeOperationNotice(");
        var diagnostic = ExtractMemberBodyAtDeclaration(source, "partial void OnStatusTextChanged(");
        var preview = ExtractMemberBodyAtDeclaration(source, "private void NotifyPreviewStatePropertiesChanged()");
        var run = source[source.IndexOf("public string RunPresentationText =>", StringComparison.Ordinal)
            ..source.IndexOf("public string ObservationFooterText =>", StringComparison.Ordinal)];

        Assert.Contains("LatestRuntimeOperationNotice is { } notice", run, StringComparison.Ordinal);
        Assert.Contains("? notice.Message", run, StringComparison.Ordinal);
        Assert.Contains("notice => !string.Equals(notice.Target, \"FilmProfile\", StringComparison.Ordinal)", source, StringComparison.Ordinal);
        Assert.Contains("var hasNotice = LatestRuntimeOperationNotice is not null;", run, StringComparison.Ordinal);
        Assert.Contains("RunActivityText", run, StringComparison.Ordinal);
        Assert.Contains("CanStartScan()", run, StringComparison.Ordinal);
        Assert.Contains("BuildStartDisabledReason()", run, StringComparison.Ordinal);
        Assert.Contains("DeviceStateText", run, StringComparison.Ordinal);
        Assert.DoesNotContain("StatusText", run, StringComparison.Ordinal);
        Assert.Contains("_operationNotices.Add(new ScanDebugOperationNotice", report, StringComparison.Ordinal);
        Assert.Contains("_operationNotices.Remove(notice);", acknowledge, StringComparison.Ordinal);
        Assert.Contains("OnPropertyChanged(nameof(RunPresentationText));", report, StringComparison.Ordinal);
        Assert.Contains("OnPropertyChanged(nameof(RunPresentationText));", acknowledge, StringComparison.Ordinal);
        Assert.Contains("OnPropertyChanged(nameof(CurrentDiagnosticText));", diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("OnPropertyChanged(nameof(RunPresentationText));", diagnostic, StringComparison.Ordinal);
        Assert.Contains("PreviewFrame is { Width: > 0, Height: > 0 }", source, StringComparison.Ordinal);
        Assert.Contains("OnPropertyChanged(nameof(ObservationFooterText));", preview, StringComparison.Ordinal);
        Assert.Contains("OnPropertyChanged(nameof(ObservationFooterVisibility));", preview, StringComparison.Ordinal);
    }

    [Fact]
    public void Vm002_ScanDebugViewModel_SourceOnly_PreviewRoiAndCalibrationStateTransitionsStayInViewModel()
    {
        var source = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var applyFrame = ExtractMemberBodyAtDeclaration(source, "private void ApplyScanFrame(");
        var singleScan = ExtractMemberBodyAtDeclaration(source, "private async Task RunSingleScanAsync(");
        var workflowScan = ExtractMemberBodyAtDeclaration(source, "private async Task<bool> RunWorkflowScanAsync(");
        var calibration = ExtractMemberBodyAtDeclaration(source, "private async Task RunAutoCalibrationAsync(");
        var calibrationSnapshotProjection = ExtractMemberBodyAtDeclaration(source, "private void ApplyCalibrationSnapshotProjection(");
        var calibrationProfileProjection = ExtractMemberBodyAtDeclaration(source, "private void ApplyCalibrationProfileProjection(");
        var selectedRoiUpdate = ExtractMemberBodyAtDeclaration(source, "public void UpdateSelectedRoiRange(");
        var roiStatus = ExtractMemberBodyAtDeclaration(source, "private void RefreshRoiStatus()");
        var overlays = ExtractMemberBodyAtDeclaration(source, "public IReadOnlyList<(string Key, string Label, ScanColumnRange Range, bool IsSelected)> GetPreviewRoiOverlays(");
        var sample = ExtractMemberBodyAtDeclaration(source, "public bool TryGetPreviewSample16(");

        Assert.Contains("_lineBuffer = imageBytes;", applyFrame, StringComparison.Ordinal);
        Assert.Contains("_previewRows = rows;", applyFrame, StringComparison.Ordinal);
        Assert.Contains("_hasValidScanBuffer = true;", applyFrame, StringComparison.Ordinal);
        Assert.Contains("NotifySampleOutputChanged();", applyFrame, StringComparison.Ordinal);
        Assert.Contains("ClearPreview();", applyFrame, StringComparison.Ordinal);
        Assert.Contains("RenderPreview(rows)", applyFrame, StringComparison.Ordinal);
        Assert.Contains("BeginStreamingScanPreview(rows)", singleScan, StringComparison.Ordinal);
        Assert.Contains("QueueStreamingPreviewFrame", singleScan, StringComparison.Ordinal);
        Assert.Contains("ApplyScanFrame(result.ImageBytes, rows", singleScan, StringComparison.Ordinal);
        Assert.Contains("_workflow.ExecuteAsync", workflowScan, StringComparison.Ordinal);
        Assert.Contains("QueueStreamingWorkflowPreviewFrame", workflowScan, StringComparison.Ordinal);
        Assert.Contains("_lastWorkflowResult = result;", workflowScan, StringComparison.Ordinal);
        Assert.Contains("ApplyScanFrame(", workflowScan, StringComparison.Ordinal);

        Assert.Contains("IsAutoCalibrating = true;", calibration, StringComparison.Ordinal);
        Assert.Contains("_sessionCoordinator.RunConnectedSessionStateAsync", calibration, StringComparison.Ordinal);
        Assert.Contains("ScanAdcCalibrationRoi.TryCreate(_roiSettings, GetRoiEditingWidth())", calibration, StringComparison.Ordinal);
        Assert.DoesNotContain("_roiSettings.Normalize()", calibration, StringComparison.Ordinal);
        Assert.Contains("RequestCalibrationPromptAsync", calibration, StringComparison.Ordinal);
        Assert.Contains("var originalSnapshot = await _parameters.LoadAsync(session, token);", calibration, StringComparison.Ordinal);
        Assert.Contains("originalIllumination = await _illumination.GetStateAsync(session, token);", calibration, StringComparison.Ordinal);
        Assert.Contains("await RestoreCalibrationStateAsync(session, originalSnapshot, originalIllumination);", calibration, StringComparison.Ordinal);
        Assert.Contains("var published = PendingCalibrationResult.Create(", calibration, StringComparison.Ordinal);
        Assert.Contains(".InvalidateIfStale(CreateCalibrationCandidateContext());", calibration, StringComparison.Ordinal);
        Assert.Contains("if (published.State == PendingCalibrationResultState.Pending)", calibration, StringComparison.Ordinal);
        Assert.Contains("StatusText = successMessage;", calibration, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyCalibrationSnapshotProjection(captured.originalSnapshot);", calibration, StringComparison.Ordinal);
        Assert.Contains("ShowCalibrationFrame(imageBytes, rows, phase, frameParameters)", calibration, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveSelectedCalibrationProfileAsync", calibration, StringComparison.Ordinal);
        Assert.Contains("IsAutoCalibrating = false;", calibration, StringComparison.Ordinal);
        Assert.Contains("_isSynchronizingFilmProfileWorkspace = true", calibrationSnapshotProjection, StringComparison.Ordinal);
        Assert.Contains("ScanTimingMath.ExposureTicksToMicroseconds", calibrationSnapshotProjection, StringComparison.Ordinal);
        Assert.Contains("ExposureMicroseconds = exposureMicroseconds;", calibrationSnapshotProjection, StringComparison.Ordinal);
        Assert.Contains("SysClockMhz = (snapshot.SysClockKhz / 1000m)", calibrationSnapshotProjection, StringComparison.Ordinal);
        Assert.Contains("RefreshFilmProfileWorkspaceProjection();", calibrationSnapshotProjection, StringComparison.Ordinal);
        Assert.Contains("ApplyCalibrationSnapshotProjection(profile.Parameters);", calibrationProfileProjection, StringComparison.Ordinal);
        Assert.Contains("_roiSettings = profile.RoiSettings;", calibrationProfileProjection, StringComparison.Ordinal);
        Assert.Contains("RefreshRoiStatus();", calibrationProfileProjection, StringComparison.Ordinal);
        Assert.Contains("RefreshColumnSampleStatus();", calibrationProfileProjection, StringComparison.Ordinal);

        Assert.Contains("_imageDecoder.TryGetSample16(_lineBuffer, _previewRows, x, y, out sample)", sample, StringComparison.Ordinal);
        Assert.Contains("var clamped = _roiSettings.Clamp(imageWidth);", overlays, StringComparison.Ordinal);
        Assert.Contains(".Where(overlay => IsRoiOverlayVisible(overlay.Key))", overlays, StringComparison.Ordinal);
        Assert.Contains("var requestedRange = new ScanColumnRange(start, endInclusive);", selectedRoiUpdate, StringComparison.Ordinal);
        Assert.Contains("TryBuildRoiEditCandidate(requestedRange, imageWidth", selectedRoiUpdate, StringComparison.Ordinal);
        Assert.DoesNotContain(".Clamp(imageWidth)", selectedRoiUpdate, StringComparison.Ordinal);
        Assert.DoesNotContain("NormalizeCurrentRoiSettings();", selectedRoiUpdate, StringComparison.Ordinal);
        Assert.Contains("RefreshRoiStatus();", selectedRoiUpdate, StringComparison.Ordinal);
        Assert.Contains("SynchronizeFilmProfileDraftFromInputs();", selectedRoiUpdate, StringComparison.Ordinal);
        Assert.Contains("EnsureRoiEditModeAvailability();", roiStatus, StringComparison.Ordinal);
        Assert.Contains("EnsureColumnSampleEditModeAvailability();", roiStatus, StringComparison.Ordinal);
        Assert.Contains("RoiOverlayVersion++;", roiStatus, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo22Vm002_PreviewOnlyTogglesStaySessionOnlyAndWaterfallVisibilityIsDerived()
    {
        var xaml = ReadHostSource("PRISM Utility", "Views", "ScanDebugPage.xaml");
        var source = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var waterfallChanged = ExtractMemberBodyAtDeclaration(source, "partial void OnIsWaterfallEnabledChanged(bool value)");
        var gammaChanged = ExtractMemberBodyAtDeclaration(source, "partial void OnIsGammaCorrectionEnabledChanged(bool value)");
        var previewGammaChanged = ExtractMemberBodyAtDeclaration(source, "partial void OnPreviewGammaChanged(string value)");

        Assert.Contains("public Visibility WaterfallPreviewOptionsVisibility => IsWaterfallEnabled ? Visibility.Visible : Visibility.Collapsed;", source, StringComparison.Ordinal);
        Assert.Contains("OnPropertyChanged(nameof(WaterfallPreviewOptionsVisibility));", waterfallChanged, StringComparison.Ordinal);
        Assert.Contains("IsOn=\"{x:Bind ViewModel.IsWaterfallEnabled, Mode=TwoWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("IsOn=\"{x:Bind ViewModel.IsGammaCorrectionEnabled, Mode=TwoWay}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{x:Bind ViewModel.PreviewGamma, Mode=TwoWay}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("SynchronizeFilmProfileDraftFromInputs", waterfallChanged, StringComparison.Ordinal);
        Assert.DoesNotContain("SynchronizeFilmProfileDraftFromInputs", gammaChanged, StringComparison.Ordinal);
        Assert.DoesNotContain("SynchronizeFilmProfileDraftFromInputs", previewGammaChanged, StringComparison.Ordinal);
        Assert.DoesNotContain("ScanRecipeOutputGamma", waterfallChanged + gammaChanged + previewGammaChanged, StringComparison.Ordinal);
        Assert.Contains("ScanRecipeOutputGamma", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Vm002_ScanDebugViewModel_Projection_SourceOnly_FilmProfileImportExportCaptureStateStaysInViewModel()
    {
        var source = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var constructor = ExtractMemberBodyAtDeclaration(source, "public ScanDebugViewModel(");
        var externalSnapshot = ExtractMemberBodyAtDeclaration(source, "private void ApplyExternalFilmProfileWorkspaceSnapshot(");
        var save = ExtractMemberBodyAtDeclaration(source, "private async Task SaveFilmProfileJson(string? mode)");
        var load = ExtractMemberBodyAtDeclaration(source, "private async Task LoadFilmProfileJson()");
        var apply = ExtractMemberBodyAtDeclaration(source, "private async Task ApplyStagedFilmProfileImport()");
        var discard = ExtractMemberBodyAtDeclaration(source, "private void DiscardStagedFilmProfileImport()");
        var synchronize = ExtractMemberBodyAtDeclaration(source, "private bool SynchronizeFilmProfileDraftFromInputs(");
        var projection = ExtractMemberBodyAtDeclaration(source, "private void RefreshFilmProfileWorkspaceProjection()");
        var applyDraft = ExtractMemberBodyAtDeclaration(source, "private void ApplyDraftToFields(");
        var refreshBindings = ExtractMemberBodyAtDeclaration(source, "public async Task RefreshDeviceSettingsBindingsAsync()");

        Assert.Contains("_filmProfileWorkspace = filmProfileWorkspace;", constructor, StringComparison.Ordinal);
        Assert.Contains("_filmProfileFiles = filmProfileFiles;", constructor, StringComparison.Ordinal);
        Assert.Contains("_isSynchronizingFilmProfileWorkspace = true;", constructor, StringComparison.Ordinal);
        Assert.Contains("RefreshFilmProfileWorkspaceProjection();", constructor, StringComparison.Ordinal);
        Assert.Contains("await EnsureDeviceSettingsInitializedAsync();", refreshBindings, StringComparison.Ordinal);
        Assert.Contains("await _filmProfileWorkspace.InitializeAsync(_terminalCleanupCts.Token);", refreshBindings, StringComparison.Ordinal);

        Assert.Contains("ReferenceEquals(snapshot.CurrentDraft, _lastProjectedFilmProfileDraft)", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(snapshot.ImportResult, _lastProjectedFilmProfileImportResult)", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("HasStagedFilmProfileImport = snapshot.StagedImport is not null;", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("ApplyDraftToFields(snapshot.CurrentDraft);", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("var validation = _filmProfileWorkspace.BuildExportDocument().Document.Validation;", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("snapshot.CurrentDraft.ChannelProfiles.Count == 0 && string.IsNullOrWhiteSpace(SysClockMhz)", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("TryBuildCurrentFilmProfileDraft(out _, out validation);", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("SetCurrentFilmProfileValidation(validation);", externalSnapshot, StringComparison.Ordinal);
        Assert.Contains("SetStagedFilmProfileImportValidation(snapshot.ImportResult.Validation);", externalSnapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("SetFilmProfileValidation(", source, StringComparison.Ordinal);
        Assert.Contains("CurrentFilmProfileValidationIssues", source, StringComparison.Ordinal);
        Assert.Contains("CurrentFilmProfileValidationSummary", source, StringComparison.Ordinal);
        Assert.Contains("IsCurrentFilmProfileValidationValid", source, StringComparison.Ordinal);
        Assert.Contains("StagedFilmProfileImportValidationIssues", source, StringComparison.Ordinal);
        Assert.Contains("StagedFilmProfileImportValidationSummary", source, StringComparison.Ordinal);
        Assert.Contains("IsStagedFilmProfileImportValid", source, StringComparison.Ordinal);
        Assert.Contains("CanApplyStagedFilmProfileImport", source, StringComparison.Ordinal);

        Assert.Contains("SynchronizeFilmProfileDraftFromInputs", save, StringComparison.Ordinal);
        Assert.Contains("_filmProfileWorkspace.BuildExportDocument", save, StringComparison.Ordinal);
        Assert.Contains("_filmProfileFiles.ExportAsync", save, StringComparison.Ordinal);
        Assert.Contains("_filmProfileWorkspace.MarkExported", save, StringComparison.Ordinal);
        Assert.Contains("RefreshFilmProfileWorkspaceProjection();", save, StringComparison.Ordinal);
        Assert.Contains("_filmProfileFiles.ImportAsync(_terminalCleanupCts.Token)", load, StringComparison.Ordinal);
        Assert.Contains("_filmProfileWorkspace.StageImport", load, StringComparison.Ordinal);
        Assert.Contains("SetFilmProfileImportError", load, StringComparison.Ordinal);
        Assert.DoesNotContain("SetCurrentFilmProfileValidation", load, StringComparison.Ordinal);
        Assert.Contains("RefreshFilmProfileWorkspaceProjection();", load, StringComparison.Ordinal);
        Assert.Contains("_filmProfileWorkspace.ApplyStagedImportAsync", apply, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplyDraftToFields", apply, StringComparison.Ordinal);
        Assert.DoesNotContain("HasStagedFilmProfileImport = false;", apply, StringComparison.Ordinal);
        Assert.Contains("_filmProfileWorkspace.DiscardStagedImport();", discard, StringComparison.Ordinal);
        Assert.Contains("SetFilmProfileImportNone();", discard, StringComparison.Ordinal);

        Assert.Contains("TryBuildCurrentFilmProfileDraft", synchronize, StringComparison.Ordinal);
        Assert.Contains("_filmProfileWorkspace.SetCurrentDraft(draft);", synchronize, StringComparison.Ordinal);
        Assert.Contains("_hasInvalidFilmProfileInput = true;", synchronize, StringComparison.Ordinal);
        Assert.Contains("HasUnsavedWorkbenchEdits", projection, StringComparison.Ordinal);
        Assert.Contains("ApplyProfileAcquisitionSettings(_selectedFilmAcquisitionSettings);", applyDraft, StringComparison.Ordinal);
        Assert.Contains("ApplyScanRecipeSettings(draft.ScanRecipeSettings);", applyDraft, StringComparison.Ordinal);
        Assert.Contains("ApplyCalibrationSnapshotProjection(profile.Parameters);", applyDraft, StringComparison.Ordinal);
    }

    [Fact]
    public void Prototype_GlobalPromptHostSurvivesPageNavigationAndHasOneSubscriptionOwner()
    {
        var shell = ReadHostSource("PRISM Utility", "Views", "ShellPage.Workbench.cs");
        var page = ReadHostSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        foreach (var (eventName, handler) in new[]
        {
            ("CalibrationPromptRequested", "OnShellCalibrationPromptRequested"),
            ("FilmProfileDiscardConfirmationRequested", "OnShellDiscardConfirmationRequested"),
            ("NoticeRequested", "OnShellNoticeRequested"),
            ("FilmProfileValidationReviewRequested", "OnShellValidationRequested")
        })
        {
            Assert.Contains($"ViewModel.Tuning.{eventName} += {handler};", shell, StringComparison.Ordinal);
            Assert.Contains($"ViewModel.Tuning.{eventName} -= {handler};", shell, StringComparison.Ordinal);
            Assert.DoesNotContain($"ViewModel.{eventName} +=", page, StringComparison.Ordinal);
        }
        Assert.Contains("ViewModel.Tuning.AttachRuntimeBindings();", shell, StringComparison.Ordinal);
        Assert.Contains("ShellPrompt.Visibility = Visibility.Visible", shell, StringComparison.Ordinal);
        Assert.Contains("request.HostCancellationToken, _shellLifetime.Token", shell, StringComparison.Ordinal);
        Assert.Contains("request.CompletionSource.TrySetResult(false)", shell, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo2Baseline_CalibrationPromptCompletionAndPageSubscription_AreSymmetric()
    {
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var page = ReadHostSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var request = ExtractMemberBodyAtDeclaration(viewModel, "private async Task<bool> RequestCalibrationPromptAsync(");
        var subscribe = ExtractMemberBodyAtDeclaration(page, "private void SubscribeViewModelEvents()");
        var unsubscribe = ExtractMemberBodyAtDeclaration(page, "private void UnsubscribeViewModelEvents()");
        var handler = ExtractMemberBodyAtDeclaration(page, "private async void OnCalibrationPromptRequested(");

        Assert.Contains("new ScanCalibrationPromptRequest(prompt) { HostCancellationToken = promptLifetime.Token }", request, StringComparison.Ordinal);
        Assert.Contains("var handler = CalibrationPromptRequested;", request, StringComparison.Ordinal);
        Assert.Contains("if (handler is null)", request, StringComparison.Ordinal);
        Assert.Contains("return false;", request, StringComparison.Ordinal);
        Assert.Contains("request.HostCancellationToken.Register(() => request.CompletionSource.TrySetResult(false))", request, StringComparison.Ordinal);
        Assert.Contains("handler(this, request);", request, StringComparison.Ordinal);
        Assert.Contains("await request.CompletionSource.Task;", request, StringComparison.Ordinal);
        Assert.Contains("request.HostCancellationToken.ThrowIfCancellationRequested();", request, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.CalibrationPromptRequested += OnCalibrationPromptRequested;", subscribe, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.CalibrationPromptRequested -= OnCalibrationPromptRequested;", unsubscribe, StringComparison.Ordinal);
        Assert.Contains("e.HostCancellationToken", handler, StringComparison.Ordinal);
        Assert.Contains("result => e.CompletionSource.TrySetResult(result == ContentDialogResult.Primary)", handler, StringComparison.Ordinal);
        Assert.Contains("() => e.CompletionSource.TrySetResult(false)", handler, StringComparison.Ordinal);
        Assert.Contains("e.CompletionSource.TrySetException(ex);", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void Todo2_FilmProfileDiscardConfirmation_HasDedicatedSymmetricCompletionSurface()
    {
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var page = ReadHostSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var subscribe = ExtractMemberBodyAtDeclaration(page, "private void SubscribeViewModelEvents()");
        var unsubscribe = ExtractMemberBodyAtDeclaration(page, "private void UnsubscribeViewModelEvents()");
        var handler = ExtractMemberBodyAtDeclaration(page, "private async void OnFilmProfileDiscardConfirmationRequested(");

        Assert.Contains("public sealed class ScanFilmProfileDiscardConfirmationRequest", viewModel, StringComparison.Ordinal);
        Assert.Contains("TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)", viewModel, StringComparison.Ordinal);
        Assert.Contains("public event EventHandler<ScanFilmProfileDiscardConfirmationRequest>? FilmProfileDiscardConfirmationRequested;", viewModel, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.FilmProfileDiscardConfirmationRequested += OnFilmProfileDiscardConfirmationRequested;", subscribe, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.FilmProfileDiscardConfirmationRequested -= OnFilmProfileDiscardConfirmationRequested;", unsubscribe, StringComparison.Ordinal);
        Assert.Contains("e.HostCancellationToken", handler, StringComparison.Ordinal);
        Assert.Contains("result => e.CompletionSource.TrySetResult(result == ContentDialogResult.Primary)", handler, StringComparison.Ordinal);
        Assert.Contains("() => e.CompletionSource.TrySetResult(false)", handler, StringComparison.Ordinal);
        Assert.Contains("e.CompletionSource.TrySetException(ex);", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void Vm002_ScanDebugViewModel_SourceOnly_LifecycleDialogsSessionAndWorkflowBoundariesStayInventoried()
    {
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.cs");
        var page = ReadHostSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var app = ReadHostSource("PRISM Utility", "App.xaml.cs");
        var loaded = ExtractMemberBodyAtDeclaration(page, "private async void OnLoaded(");
        var unloaded = ExtractMemberBodyAtDeclaration(page, "private async void OnUnloaded(");
        var subscribe = ExtractMemberBodyAtDeclaration(page, "private void SubscribeViewModelEvents()");
        var unsubscribe = ExtractMemberBodyAtDeclaration(page, "private void UnsubscribeViewModelEvents()");
        var promptDialog = ExtractMemberBodyAtDeclaration(page, "private async void OnCalibrationPromptRequested(");
        var noticeDialog = ExtractMemberBodyAtDeclaration(page, "private async void OnNoticeRequested(");
        var attach = ExtractMemberBodyAtDeclaration(viewModel, "public void AttachRuntimeBindings()");
        var detach = ExtractMemberBodyAtDeclaration(viewModel, "private void DetachRuntimeBindings()");
        var deactivate = ExtractMemberBodyAtDeclaration(viewModel, "public async Task DeactivateAsync()");
        var connect = ExtractMemberBodyAtDeclaration(viewModel, "private async Task ConnectDevices()");
        var disconnect = ExtractMemberBodyAtDeclaration(viewModel, "private async Task DisconnectDevices()");
        var start = ExtractMemberBodyAtDeclaration(viewModel, "private async Task StartScan()");
        var stop = ExtractMemberBodyAtDeclaration(viewModel, "private async Task StopScan()");
        var workflow = ExtractMemberBodyAtDeclaration(viewModel, "private async Task<bool> RunWorkflowScanAsync(");
        var promptRequest = ExtractMemberBodyAtDeclaration(viewModel, "private async Task<bool> RequestCalibrationPromptAsync(");
        var noticeRequest = ExtractMemberBodyAtDeclaration(viewModel, "private async Task RequestNoticeAsync(");

        Assert.Contains("SubscribeViewModelEvents();", loaded, StringComparison.Ordinal);
        Assert.Contains("ViewModel.AttachRuntimeBindingsForPage(pageOwner)", loaded, StringComparison.Ordinal);
        Assert.Contains("await ViewModel.RefreshDeviceSettingsBindingsAsync();", loaded, StringComparison.Ordinal);
        Assert.Contains("UnsubscribeViewModelEvents();", unloaded, StringComparison.Ordinal);
        Assert.Contains("DisposePreviewBitmap();", unloaded, StringComparison.Ordinal);
        Assert.Contains("await ViewModel.DeactivateForPageAsync(pageOwner);", unloaded, StringComparison.Ordinal);
        Assert.Contains("if (_areViewModelEventsSubscribed)", subscribe, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged += OnViewModelPropertyChanged;", subscribe, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.CalibrationPromptRequested += OnCalibrationPromptRequested;", subscribe, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.NoticeRequested += OnNoticeRequested;", subscribe, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged -= OnViewModelPropertyChanged;", unsubscribe, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.CalibrationPromptRequested -= OnCalibrationPromptRequested;", unsubscribe, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.NoticeRequested -= OnNoticeRequested;", unsubscribe, StringComparison.Ordinal);
        Assert.Contains("new ContentDialog", promptDialog, StringComparison.Ordinal);
        Assert.Contains("result => e.CompletionSource.TrySetResult(result == ContentDialogResult.Primary)", promptDialog, StringComparison.Ordinal);
        Assert.Contains("() => e.CompletionSource.TrySetResult(false)", promptDialog, StringComparison.Ordinal);
        Assert.Contains("new ContentDialog", noticeDialog, StringComparison.Ordinal);
        Assert.Contains("_ => e.CompletionSource.TrySetResult()", noticeDialog, StringComparison.Ordinal);
        Assert.Contains("() => e.CompletionSource.TrySetResult()", noticeDialog, StringComparison.Ordinal);

        Assert.Contains("SubscribeFilmProfileWorkspace();", attach, StringComparison.Ordinal);
        Assert.Contains("if (_areRuntimeBindingsAttached)", attach, StringComparison.Ordinal);
        Assert.Contains("_session.TargetsChanged += OnSessionTargetsChanged;", attach, StringComparison.Ordinal);
        Assert.Contains("_transferSettings.BulkInReadModeChanged += OnTransferSettingsChanged;", attach, StringComparison.Ordinal);
        Assert.Contains("_session.TargetsChanged -= OnSessionTargetsChanged;", detach, StringComparison.Ordinal);
        Assert.Contains("_transferSettings.BulkInReadModeChanged -= OnTransferSettingsChanged;", detach, StringComparison.Ordinal);
        Assert.Contains("DetachRuntimeBindings();", deactivate, StringComparison.Ordinal);
        Assert.Contains("UnsubscribeFilmProfileWorkspace();", deactivate, StringComparison.Ordinal);
        Assert.Contains("ClearPreview();", deactivate, StringComparison.Ordinal);
        Assert.Contains("IsScanReadProgressVisible = false;", deactivate, StringComparison.Ordinal);

        Assert.Contains("_sessionCoordinator.IsConnectBlockedByUsbDebug()", connect, StringComparison.Ordinal);
        Assert.Contains("RequestNoticeAsync", connect, StringComparison.Ordinal);
        Assert.Contains("_sessionCoordinator.ConnectAsync(CancellationToken.None)", connect, StringComparison.Ordinal);
        Assert.Contains("SwitchToConnectedSession();", connect, StringComparison.Ordinal);
        Assert.Contains("_parameters.LoadAsync(_session, _session.ConnectionToken)", connect, StringComparison.Ordinal);
        Assert.Contains("_scanCts?.Cancel();", disconnect, StringComparison.Ordinal);
        Assert.Contains("_sessionCoordinator.DisconnectAsync(CancellationToken.None)", disconnect, StringComparison.Ordinal);
        Assert.Contains("SwitchToDiscoverySession();", disconnect, StringComparison.Ordinal);
        Assert.Contains("_scanCts = CancellationTokenSource.CreateLinkedTokenSource(producer.CancellationToken);", start, StringComparison.Ordinal);
        Assert.Contains("IsRunning = true;", start, StringComparison.Ordinal);
        Assert.Contains("RunWorkflowScanAsync", start, StringComparison.Ordinal);
        Assert.Contains("RunContinuousScanLoopAsync", start, StringComparison.Ordinal);
        Assert.Contains("RunSingleScanAsync", start, StringComparison.Ordinal);
        Assert.Contains("IsRunning = false;", start, StringComparison.Ordinal);
        Assert.Contains("_scanCts?.Cancel();", stop, StringComparison.Ordinal);
        Assert.Contains("session.StopScanAsync(CancellationToken.None)", stop, StringComparison.Ordinal);
        Assert.Contains("_workflow.ExecuteAsync", workflow, StringComparison.Ordinal);
        Assert.Contains("onDiagnostic: null", workflow, StringComparison.Ordinal);
        Assert.Contains("var handler = CalibrationPromptRequested;", promptRequest, StringComparison.Ordinal);
        Assert.Contains("return false;", promptRequest, StringComparison.Ordinal);
        Assert.Contains("handler(this, request);", promptRequest, StringComparison.Ordinal);
        Assert.Contains("request.HostCancellationToken.Register(() => request.CompletionSource.TrySetResult(false))", promptRequest, StringComparison.Ordinal);
        Assert.Contains("await request.CompletionSource.Task;", promptRequest, StringComparison.Ordinal);
        Assert.Contains("var handler = NoticeRequested;", noticeRequest, StringComparison.Ordinal);
        Assert.Contains("if (handler is null)", noticeRequest, StringComparison.Ordinal);
        Assert.Contains("request.HostCancellationToken.Register(() => request.CompletionSource.TrySetCanceled(request.HostCancellationToken))", noticeRequest, StringComparison.Ordinal);
        Assert.Contains("handler(this, request);", noticeRequest, StringComparison.Ordinal);
        Assert.Contains("await request.CompletionSource.Task;", noticeRequest, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<ScanDebugViewModel>(provider =>", app, StringComparison.Ordinal);
        Assert.Contains("services.AddTransient<ScanDebugPage>()", app, StringComparison.Ordinal);
    }

    [Fact]
    public void ScanDebugOwnership_DoesNotIntroduceDuplicatePresentersOrWorkspaces()
    {
        var productionSources = EnumerateProductionSources().ToArray();
        var app = ReadHostSource("PRISM Utility", "App.xaml.cs");
        foreach (var forbidden in new[]
        {
            "IScanDebugPreviewPresenter",
            "ScanDebugPreviewPresenter",
            "IScanDebugPreviewWorkspace",
            "ScanDebugPreviewWorkspace",
            "IScanDebugRoiWorkspace",
            "ScanDebugRoiWorkspace",
            "IScanDebugRoiPresenter",
            "ScanDebugRoiPresenter",
            "IScanDebugCalibrationWorkspace",
            "ScanDebugCalibrationWorkspace",
            "IScanDebugCalibrationPresenter",
            "ScanDebugCalibrationPresenter",
            "IScanDebugProfileProjectionWorkspace",
            "ScanDebugProfileProjectionWorkspace",
            "IScanDebugProfilePresenter",
            "ScanDebugProfilePresenter",
            "ScanDebugViewModelPreviewPart",
            "ScanDebugViewModelRoiPart",
            "ScanDebugViewModelCalibrationPart",
            "ScanDebugViewModelProfilePart"
        })
        {
            Assert.DoesNotContain(productionSources, source => source.Content.Contains(forbidden, StringComparison.Ordinal));
            Assert.DoesNotContain(forbidden, app, StringComparison.Ordinal);
        }

        Assert.Contains("services.AddSingleton<ScanDebugViewModel>(provider =>", app, StringComparison.Ordinal);
        Assert.DoesNotContain("IScanDebugPreviewPresenter", app, StringComparison.Ordinal);
        Assert.DoesNotContain("IScanDebugRoiWorkspace", app, StringComparison.Ordinal);
        Assert.DoesNotContain("IScanDebugCalibrationWorkspace", app, StringComparison.Ordinal);
    }

    private static IEnumerable<(string Path, string Content)> EnumerateProductionSources()
    {
        foreach (var root in new[] { "PRISM Utility", "PRISM Utility.Core" })
        {
            var fullRoot = Path.Combine(FindHostSoftwareRoot(), root);
            foreach (var file in Directory.EnumerateFiles(fullRoot, "*.cs", SearchOption.AllDirectories))
                yield return (file, File.ReadAllText(file));
        }
    }

    private static string ReadHostSource(params string[] path)
        => File.ReadAllText(Path.Combine(FindHostSoftwareRoot(), Path.Combine(path)));

    private static string ExtractMemberBodyAtDeclaration(string source, string declaration)
    {
        var declarationIndex = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(declarationIndex >= 0, $"Could not find declaration: {declaration}");

        var bodyStart = source.IndexOf('{', declarationIndex);
        Assert.True(bodyStart >= 0, $"Could not find body for declaration: {declaration}");
        return ExtractBodyFromOpeningBrace(source, bodyStart, declaration);
    }

    private static string ExtractBodyFromOpeningBrace(string source, int bodyStart, string context)
    {
        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[bodyStart..(index + 1)];
        }

        throw new InvalidOperationException($"Could not extract body for: {context}");
    }

    private static string FindHostSoftwareRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "PRISM Utility")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate Host Software source root.");
    }

}
