#if PRISM_VISUAL_QA
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Models;

namespace PRISM_Utility.Views;

public sealed partial class ScanDebugPage
{
    private bool _visualQaDirtyRowsRoundTripPassed;
    private double? _visualQaRequestedRootWidth;
    private double? _visualQaRequestedRootHeight;
    private string? _visualQaConfigurationMenuCapturePath;
    private string? _visualQaScannerConnectionCapturePath;

    internal async Task ApplyWorkbenchVisualQaAsync(string? scenario, double? rootWidth, double? rootHeight, string? theme)
    {
        if (ViewModel.IsConnected)
            throw new InvalidOperationException("Workbench visual QA requires an offline session.");

        // The preview toolbar is collapsed in the initial narrow layout. Its
        // controls still exist in the namescope, but need not have visual peers.
        var shell = (ShellPage)App.MainWindow.Content;
        shell.CloseVisualQaReview();
        if (scenario != "toolbarAcknowledge")
            WorkbenchFeedbackButton.Flyout.Hide();
        GetVisualQaProfilePickerFlyout()?.Hide();
        WorkbenchDataExportFlyout.Hide();
        if (scenario is not ("overlays" or "range" or "compare"))
            PreviewToolsFlyout.Hide();
        if (scenario?.StartsWith("fluent", StringComparison.Ordinal) == true)
        {
            ConfigurationFileFlyout.Hide();
            FilmProfileWorkflowFlyout.Hide();
            GetVisualQaScannerConnectionFlyout()?.Hide();
        }
        if (Enum.TryParse<ElementTheme>(theme, true, out var requestedTheme)
            && App.MainWindow.Content is FrameworkElement content)
            content.RequestedTheme = requestedTheme;

        if (rootWidth is > 0 && rootHeight is > 0)
        {
            _visualQaRequestedRootWidth = rootWidth;
            _visualQaRequestedRootHeight = rootHeight;
            await ResizeWorkbenchVisualQaRootAsync(rootWidth.Value, rootHeight.Value);
        }

        FrameworkElement? alignmentTarget = null;
        switch (scenario)
        {
            case "fluentIncomplete":
                GetWorkbenchVisualQaWorkspace().RestoreEditingDraft(ScanFilmProfileDraft.CreateDefault());
                ViewModel.PreviewFrame = null;
                ViewModel.PendingCalibrationResult = null;
                FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
                _isNarrowPreviewOpen = false;
                _previewCollapsedOverride = false;
                SelectWorkbenchTask(0);
                break;
            case "fluentStatusFixture":
                // Synthetic editor data only: no repository save, file handoff, or device command.
                // Valid parameters with only one configured reference pair exercise the distinction
                // between parameter validity, reference coverage, and offline device readiness.
                var parameters = new ScanParameterSnapshot(1200, -4, 21, 3, 22, 52000);
                var profiles = new[] { "Red", "Green", "Blue", "White" }.ToDictionary(
                    role => role,
                    role => new ScanChannelCalibrationProfile(parameters, ScanCalibrationRoiSettings.CreateDefault(),
                        role == "Red" ? (ushort)512 : null, role == "Red" ? (ushort)60120 : null));
                var acquisition = ScanFilmAcquisitionSettings.CreateDefault() with
                {
                    TargetLinePitchMicrometers = 5,
                    AcquisitionChannelAssignment = new("Red", "Green", "Blue", "White", false, false, false, false)
                };
                GetWorkbenchVisualQaWorkspace().RestoreEditingDraft(new ScanFilmProfileDraft(
                    "Fluent QA · Partial references", DateTimeOffset.UtcNow, profiles, "Red", acquisition, null));
                ViewModel.PreviewFrame = null;
                ViewModel.PendingCalibrationResult = null;
                ViewModel.ValidateFilmProfileCommand.Execute(null);
                await Task.Delay(100);
                shell.CloseVisualQaReview();
                FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
                _isNarrowPreviewOpen = false;
                _previewCollapsedOverride = false;
                SelectWorkbenchTask(0);
                break;
            case "fluentSampling":
                SelectWorkbenchTask(0);
                OpticalReferenceDetails.IsExpanded = false;
                ChannelPresetDetails.IsExpanded = false;
                break;
            case "fluentReferences":
                SelectWorkbenchTask(0);
                // Let the real expansion handler close the presets, as it would for a click.
                OpticalReferenceDetails.IsExpanded = true;
                break;
            case "trialHardwareOverrides":
                VerifyTrialHardwareOverrides();
                break;
            case "fluentBlackWhite": SelectWorkbenchTask(1); break;
            case "fluentFocus": SelectWorkbenchTask(2); break;
            case "fluentMotion": SelectWorkbenchTask(3); break;
            case "fluentConfigurationMenu":
                shell.ShowProfilePicker();
                break;
            case "fluentValidation":
                shell.ValidateVisualQaProfile();
                break;
            case "fluentPreview":
                FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
                OpenPreviewButton_Click(this, new RoutedEventArgs());
                break;
            case "fluentConnection":
                var connectionAction = FindVisualQaElement(this, "PreviewConnectionAction") as Button
                    ?? throw new InvalidOperationException("The empty preview has no connection action.");
                if (!connectionAction.IsEnabled || !IsVisibleInTree(connectionAction))
                    throw new InvalidOperationException("The empty-preview connection action is not available.");
                // Exercise the button's actual Click wiring; this opens connection details only.
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(connectionAction)
                    ?? new ButtonAutomationPeer(connectionAction);
                if (peer.GetPattern(PatternInterface.Invoke) is not IInvokeProvider invoke)
                    throw new InvalidOperationException("The connection action does not expose Invoke.");
                invoke.Invoke();
                break;
            case "dirtyRowsRoundTrip":
                var startupWorkspace = GetWorkbenchVisualQaWorkspace();
                var planRows = ViewModel.SelectedRows;
                if (ViewModel.HasUnsavedProfileChanges || startupWorkspace.Snapshot.IsDirty || ViewModel.TrialRows != "128")
                    throw new InvalidOperationException("Trial rows QA requires an untouched startup draft.");
                ViewModel.TrialRows = "333";
                if (ViewModel.TrialRows != "333" || ViewModel.SelectedRows != planRows
                    || ViewModel.HasUnsavedProfileChanges || startupWorkspace.Snapshot.IsDirty)
                    throw new InvalidOperationException("Changing trial rows must leave the formal scan plan and its clean state intact.");
                ViewModel.TrialRows = "128";
                _visualQaDirtyRowsRoundTripPassed = true;
                SelectWorkbenchTask(0);
                break;
            case "returnToExposure":
                if (WorkbenchTaskSelectorBar.Visibility == Visibility.Visible)
                    WorkbenchTaskSelectorBar.SelectedItem = SamplingTaskButton;
                else
                    WorkbenchTaskComboBox.SelectedIndex = 0;
                break;
            case "manageChannelLibrary":
                if (!IsVisibleInTree(ChannelPresetDetails))
                    throw new InvalidOperationException("Open Exposure before expanding channel presets.");
                ChannelPresetDetails.IsExpanded = true;
                break;
            case "rowsPreset":
                SelectWorkbenchTask(0);
                ViewModel.TrialRows = "128";
                break;
            case "exposureRange":
                ViewModel.SysClockMhz = "100";
                ViewModel.ExposureMicroseconds = "1000";
                FocusChannelExposure();
                break;
            case "toolbarValidate":
                shell.ValidateVisualQaProfile();
                break;
            case "toolbarNotice":
                typeof(ViewModels.ScanDebugViewModel).GetMethod("ReportOperationFailure",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(ViewModel, ["Offline visual QA", "Offline visual QA: sample operation failed."]);
                break;
            case "toolbarFeedback":
                if (!IsVisibleInTree(WorkbenchFeedbackButton))
                    throw new InvalidOperationException("The pending notice button is unavailable.");
                WorkbenchFeedbackButton.Flyout.ShowAt(WorkbenchFeedbackButton);
                break;
            case "toolbarAcknowledge":
                // Invoke the acknowledgment command from the rendered feedback list.
                var feedbackContent = (FrameworkElement)((Flyout)WorkbenchFeedbackButton.Flyout).Content;
                if (FindVisualQaElement(feedbackContent, "AcknowledgeOperationNoticeButton") is not Button acknowledge
                    || !acknowledge.IsEnabled || !IsVisibleInTree(acknowledge))
                    throw new InvalidOperationException("The active operation notice cannot be acknowledged.");
                var acknowledgmentPeer = FrameworkElementAutomationPeer.CreatePeerForElement(acknowledge) ?? new ButtonAutomationPeer(acknowledge);
                if (acknowledgmentPeer.GetPattern(PatternInterface.Invoke) is not IInvokeProvider acknowledgment)
                    throw new InvalidOperationException("The notice acknowledgment does not expose Invoke.");
                acknowledgment.Invoke();
                break;
            case "previewTools":
            case "overlays":
            case "range":
            case "compare":
                if (!PreviewToolsContent.IsLoaded)
                    PreviewToolsFlyout.ShowAt(PreviewAuxiliaryToolsButton);
                PreviewToolsSelectorBar.SelectedItem = scenario switch
                {
                    "overlays" => OverlayToolsButton,
                    "range" => ObservationSelectionButton,
                    "compare" => ObservationCompareButton,
                    _ => PreviewDisplayToolsButton
                };
                break;
            case "exportTools":
                WorkbenchDataExportFlyout.ShowAt(SampleOutputButton);
                break;
            case "alignmentSampling":
                SelectWorkbenchTask(0);
                ViewModel.TrialCaptureMode = ScanDebugCaptureMode.Transport;
                alignmentTarget = TrialRowsComboBox;
                break;
            case "alignmentIllumination":
                PrismVisualQaPendingCalibrationHook.Seed(ViewModel);
                ViewModel.PendingCalibrationResult = null;
                SelectWorkbenchTask(0);
                await ViewModel.TrySelectCalibrationChannelAsync("Red");
                alignmentTarget = CurrentCalibrationIlluminationLevelTextBox;
                break;
            case "motionMillimeters":
            case "motionSteps":
                if (_activeWorkbenchSectionIndex != 5 || _selectedMotorAxis != 1
                    || !IsVisibleInTree(Motor1MoveUnitComboBox))
                    throw new InvalidOperationException("Open M1 before testing units.");
                var unit = scenario == "motionMillimeters" ? "mm" : "steps";
                Motor1MoveUnitComboBox.SelectedItem = unit;
                Motor1SpeedUnitComboBox.SelectedItem = unit;
                break;
            case "alignmentMotion1":
            case "alignmentMotion2":
            case "alignmentMotion3":
                SelectWorkbenchTask(3);
                MotorAxisSelectorBar.SelectedItem = MotorAxisSelectorBar.Items[scenario[^1] - '1'];
                alignmentTarget = scenario[^1] == '1' ? Motor1SpeedValueTextBox : scenario[^1] == '2' ? Motor2SpeedValueTextBox : Motor3SpeedValueTextBox;
                break;
            case "alignmentFocus":
                SelectWorkbenchTask(2);
                await Task.Delay(100);
                UpdateLayout();
                ((Expander)FindVisualQaElement(this, "AdvancedAutofocusExpander")!).IsExpanded = true;
                alignmentTarget = AutofocusZProbeStepsTextBox;
                break;
            case "alignmentAdc":
                FocusChannelExposure();
                await Task.Delay(100);
                UpdateLayout();
                alignmentTarget = Adc1OffsetTextBox;
                break;
            case "empty":
                FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
                ViewModel.FilmProfileOperationIsOpen = false;
                CloseCandidateReview(returnFocus: false);
                ViewModel.ClearObservationBaselineCommand.Execute(null);
                if (ViewModel.IsObservationSnapshotVisible)
                    ViewModel.ToggleObservationFreezeCommand.Execute(null);
                ViewModel.PreviewFrame = null;
                ViewModel.PendingCalibrationResult = null;
                SetActiveWorkbenchSection(1);
                RawSignalModeSelector.SelectedItem = ImagePreviewModeItem;
                break;
            case "sample":
                CloseCandidateReview(returnFocus: false);
                PrismVisualQaPendingCalibrationHook.Seed(ViewModel);
                ViewModel.PendingCalibrationResult = null;
                SetActiveWorkbenchSection(2);
                RawSignalModeSelector.SelectedItem = ImagePreviewModeItem;
                break;
            case "blackWhiteEmpty":
                CloseCandidateReview(returnFocus: false);
                ViewModel.PendingCalibrationResult = null;
                ViewModel.PreviewFrame = null;
                SetActiveWorkbenchSection(2);
                break;
            case "channelGreen":
            case "channelRed":
                var role = scenario == "channelGreen" ? "Green" : "Red";
                CalibrationChannelSelectorBar.SelectedItem = CalibrationChannelSelectorBar.Items.Single(item => Equals(item.Tag, role));
                break;
            case "channelDetails": FocusChannelExposure(); break;
            case "pending":
                CloseCandidateReview(returnFocus: false);
                PrismVisualQaPendingCalibrationHook.Seed(ViewModel);
                SetActiveWorkbenchSection(2);
                break;
            case "candidate":
                if (!IsVisibleInTree(PendingCalibrationCandidateReviewEntry)
                    || !PendingCalibrationCandidateReviewEntry.IsEnabled)
                    throw new InvalidOperationException("Pending calibration review is unavailable.");
                var reviewPeer = FrameworkElementAutomationPeer.CreatePeerForElement(PendingCalibrationCandidateReviewEntry)
                    ?? new ButtonAutomationPeer(PendingCalibrationCandidateReviewEntry);
                if (reviewPeer.GetPattern(PatternInterface.Invoke) is not IInvokeProvider reviewAction)
                    throw new InvalidOperationException("The review button has no Invoke pattern.");
                reviewAction.Invoke();
                break;
            case "return":
                CloseCandidateReview(returnFocus: true);
                break;
            case "focus": SetActiveWorkbenchSection(3); break;
            case "motion": SetActiveWorkbenchSection(5); break;
            case "sampling": SelectWorkbenchTask(0); break;
            case "preview": OpenPreviewButton_Click(this, new RoutedEventArgs()); break;
            case "previewToggle": PreviewToggleButton_Click(this, new RoutedEventArgs()); break;
            case "previewHidden": HidePreviewButton_Click(this, new RoutedEventArgs()); break;
            case "editorDraft":
                SelectWorkbenchTask(0);
                CurrentCalibrationIlluminationLevelTextBox.Text = "17";
                SelectWorkbenchTask(1);
                CalibrationModeComboBox.Focus(FocusState.Programmatic);
                ChannelCalibrationScrollViewer.ChangeView(null, 140, null, true);
                break;
            case "rawDetails":
                ((Expander)FindVisualQaElement(this, "RawSignalDetailsExpander")!).IsExpanded = true;
                break;
            case "rawInteractive":
                PrismVisualQaPendingCalibrationHook.SeedInteractiveRaw(ViewModel);
                RawSignalModeSelector.SelectedItem = RawSignalProfileModeItem;
                break;
            case "raw":
                PrismVisualQaPendingCalibrationHook.SeedRawDisplay(ViewModel);
                RawSignalModeSelector.SelectedItem = RawSignalProfileModeItem;
                break;
            case "freeze": ViewModel.ToggleObservationFreezeCommand.Execute(null); break;
            case "baseline": ViewModel.SetObservationBaselineCommand.Execute(null); break;
            case "showBaseline": ViewModel.ToggleObservationBaselineCommand.Execute(null); break;
            case "clearBaseline": ViewModel.ClearObservationBaselineCommand.Execute(null); break;
        }
        await Task.Delay(350);
        UpdateLayout();
        if (alignmentTarget is not null)
        {
            alignmentTarget.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            await Task.Delay(150);
            UpdateLayout();
        }
        // Scenario changes can alter the shell or page's measured layout after resizing.
        // A requested size is a contract, never merely the size we attempted to set.
        if (scenario is not ("toolbarValidate" or "fluentValidation")
            && _visualQaRequestedRootWidth is { } width && _visualQaRequestedRootHeight is { } height)
            await ResizeWorkbenchVisualQaRootAsync(width, height);

        if (scenario == "fluentConfigurationMenu")
        {
            if (GetVisualQaConfigurationMenuPresenter() is not { IsLoaded: true } presenter)
                throw new InvalidOperationException("The configuration menu presenter is not open.");
            // A composited FlyoutPresenter can return a zero-sized bitmap. Its content
            // is the same live panel used for the menu bounds and labels below.
            _visualQaConfigurationMenuCapturePath = await CaptureWorkbenchVisualQaPopupAsync(
                (FrameworkElement)presenter.Content, "configuration-menu");
        }
        if (scenario == "fluentConnection")
        {
            if (GetVisualQaScannerConnectionFlyout()?.Content is not FrameworkElement scannerContent
                || !scannerContent.IsLoaded)
                throw new InvalidOperationException("The scanner connection details did not open.");
            _visualQaScannerConnectionCapturePath = await CaptureWorkbenchVisualQaPopupAsync(scannerContent, "connection-details");
        }
    }

    private void VerifyTrialHardwareOverrides()
    {
        var workspace = GetWorkbenchVisualQaWorkspace();
        var wasDirty = workspace.Snapshot.IsDirty;
        if (TrialSkipIlluminationCheckBox.IsChecked != false || TrialSkipMotorCheckBox.IsChecked != false)
            throw new InvalidOperationException("Trial hardware overrides must default to off.");

        static void Toggle(CheckBox box)
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(box) ?? new CheckBoxAutomationPeer(box);
            if (!box.IsEnabled || peer.GetPattern(PatternInterface.Toggle) is not IToggleProvider toggle)
                throw new InvalidOperationException($"The trial option {box.Name} cannot be toggled.");
            toggle.Toggle();
        }

        Toggle(TrialSkipIlluminationCheckBox);
        if (!ViewModel.TrialSkipIllumination || ViewModel.TrialSkipMotor)
            throw new InvalidOperationException("The illumination checkbox must change only illumination.");
        Toggle(TrialSkipMotorCheckBox);
        if (!ViewModel.TrialSkipIllumination || !ViewModel.TrialSkipMotor || ViewModel.StartTrialSampleCommand.CanExecute(null))
            throw new InvalidOperationException("Both overrides must be independently selectable with sampling still gated offline.");
        ViewModel.TrialSkipIllumination = false;
        ViewModel.TrialSkipMotor = false;
        if (TrialSkipIlluminationCheckBox.IsChecked != false || TrialSkipMotorCheckBox.IsChecked != false
            || workspace.Snapshot.IsDirty != wasDirty)
            throw new InvalidOperationException("The checkboxes must follow the trial settings without editing the saved plan.");
    }

    private async Task<string> CaptureWorkbenchVisualQaPopupAsync(FrameworkElement target, string name)
    {
        var directory = Environment.GetEnvironmentVariable("PRISM_VISUAL_QA_REQUEST_DIRECTORY")
            ?? throw new InvalidOperationException("Visual QA capture requires an isolated request directory.");
        var path = Path.Combine(Path.GetFullPath(directory), $"{Guid.NewGuid():N}-{name}.png");
        var renderTarget = new RenderTargetBitmap();
        await renderTarget.RenderAsync(target);
        if (renderTarget.PixelWidth == 0 || renderTarget.PixelHeight == 0)
            throw new InvalidOperationException($"Empty {name} capture ({target.ActualWidth} x {target.ActualHeight}).");
        var pixels = await renderTarget.GetPixelsAsync();
        using (File.Create(path)) { }
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            (uint)renderTarget.PixelWidth, (uint)renderTarget.PixelHeight, 96, 96, pixels.ToArray());
        await encoder.FlushAsync();
        return path;
    }

    private async Task ResizeWorkbenchVisualQaRootAsync(double width, double height)
    {
        await WaitForWorkbenchVisualQaLayoutAsync();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var widthError = width - ScanDebugRootGrid.ActualWidth;
            var heightError = height - ScanDebugRootGrid.ActualHeight;
            if (Math.Abs(widthError) <= 0.5 && Math.Abs(heightError) <= 0.5)
                return;

            var size = App.MainWindow.AppWindow.Size;
            var scale = XamlRoot.RasterizationScale;
            App.MainWindow.AppWindow.Resize(new SizeInt32(
                size.Width + (int)Math.Round(widthError * scale),
                size.Height + (int)Math.Round(heightError * scale)));
            await WaitForWorkbenchVisualQaLayoutAsync();
        }

        if (Math.Abs(width - ScanDebugRootGrid.ActualWidth) <= 0.5
            && Math.Abs(height - ScanDebugRootGrid.ActualHeight) <= 0.5)
            return;

        var finalSize = App.MainWindow.AppWindow.Size;
        throw new InvalidOperationException(
            $"Visual QA root size did not converge: requested {width}x{height}, "
            + $"actual {ScanDebugRootGrid.ActualWidth}x{ScanDebugRootGrid.ActualHeight}, "
            + $"window pixels {finalSize.Width}x{finalSize.Height}, scale {XamlRoot.RasterizationScale}, "
            + $"window minimum DIP {App.MainWindow.MinWidth}x{App.MainWindow.MinHeight}.");
    }

    private async Task WaitForWorkbenchVisualQaLayoutAsync()
    {
        // Wait for both the native window and XAML layout to settle. The first page
        // measurement can precede shell margins and the NavigationView display mode.
        (double Width, double Height, int WindowWidth, int WindowHeight)? previous = null;
        var stableSamples = 0;
        for (var sample = 0; sample < 16; sample++)
        {
            await Task.Delay(75);
            UpdateLayout();
            var size = App.MainWindow.AppWindow.Size;
            var current = (ScanDebugRootGrid.ActualWidth, ScanDebugRootGrid.ActualHeight, size.Width, size.Height);
            if (current.Item1 > 0 && current.Item2 > 0 && previous == current)
            {
                if (++stableSamples >= 3)
                    return;
            }
            else
            {
                stableSamples = 0;
            }
            previous = current;
        }
        throw new InvalidOperationException("Visual QA could not obtain a stable native window and page layout.");
    }

    internal object GetWorkbenchVisualQaState()
    {
        var observationMode = FindVisualQaElement(this, "ObservationModeText") as TextBlock;
        var windowRoot = (FrameworkElement)App.MainWindow.Content;
        var rootOrigin = ScanDebugRootGrid.TransformToVisual(windowRoot).TransformPoint(default);
        var windowScreenBounds = GetVisualQaScreenBounds(windowRoot);
        var menuPresenter = GetVisualQaConfigurationMenuPresenter();
        string[] names = ["RunStatusPanel", "RunStatusTextPanel", "RunRecoveryActionsPanel", "FilmProfileLifecycleHeader", "FilmProfileLifecycleActionsPanel", "WorkbenchWorkspaceHeader", "WorkspacePreviewToolbar", "PreviewToggleButton", "PreviewToolbar", "RawSignalModeSelector", "ConfigurationFileMenuButton", "SaveConfigurationFileButton", "WorkbenchValidationButton",
            "PreviewToolsContent", "PreviewToolsSelectorBar", "PreviewDisplayToolsContent", "OverlayToolsContent",
            "ObservationSelectionContent", "ObservationCompareContent", "ObservationDragButton",
            "WorkbenchDataExportContent", "WorkbenchDataExportScrollViewer", "SampleOutputButton", "OperationFeedbackButton", "FreezeObservationButton", "ZoomScaleComboBox", "PreviewAuxiliaryToolsButton", "FilmProfileLifecycleDetailsScrollViewer", "ScanDebugRootGrid", "WorkbenchRunBar", "StartScanButton", "StopScanButton", "StopAllMotorsButton",
            "WorkbenchPreviewColumnContent", "PreviewScrollViewer", "ObservationSelectionContent",
            "ChannelCalibrationRail", "CalibrationCandidateReviewPanel", "CandidateReturnToParametersButton",
            "PendingCalibrationAcceptDeviceOnlyButton", "PendingCalibrationAcceptAndSaveButton",
            "PendingCalibrationCancelButton", "CalibrationChannelFallbackComboBox",
            "AutoCalibrationActions", "PendingCalibrationCandidateReviewEntry",
            "RawSignalReadout", "RawSignalStatisticsText", "RawSignalCanvasControl",
            "CalibrationChannelSelectorBar", "ChannelCalibrationSection", "ChannelCalibrationScrollViewer",
            "WorkbenchTaskSelectorBar", "WorkbenchTaskComboBox"];
        string[] alignmentNames = ["WorkbenchProfileSummaryGrid", "CurrentProfileFileNameText", "ProfileSaveStateText", "WorkbenchTitleTextBlock", "RunPresentationText", "RunContextText", "RunScannerConnectionButton", "WorkbenchParameterSurface", "CurrentCalibrationIlluminationLevelTextBox", "CurrentCalibrationIlluminationPulseClockTextBox", "AutofocusZProbeStepsTextBox", "AutofocusMotorIntervalUsTextBox", "Adc1OffsetTextBox", "Adc1GainTextBox", "Motor1MoveValueTextBox", "Motor1MoveUnitComboBox", "Motor1SpeedValueTextBox", "Motor1SpeedUnitComboBox", "Motor2MoveValueTextBox", "Motor2MoveUnitComboBox", "Motor2SpeedValueTextBox", "Motor2SpeedUnitComboBox", "Motor3MoveValueTextBox", "Motor3MoveUnitComboBox", "Motor3SpeedValueTextBox", "Motor3SpeedUnitComboBox"];
        string[] improvementNames = ["SaveAndOpenScanButton",
            "FilmProfileSaveHintTextBlock",
            "ChannelPresetDetails", "ChannelCalibrationLibraryCard",
            "CalibrationCopySourceComboBox", "FilmProfileWorkflowGuide",
            "FilmProfileWorkflowTitle", "FilmProfileWorkflowNextButton", "WorkbenchCalibrationStatusButton",
            "SaveCurrentConfigurationButton", "PreviewConnectionAction",
            "PreviewStartSamplingAction", "RunActionPanel", "CurrentFilmProfileValidationInspector",
            "CloseValidationReviewButton", "PreviewEmptyStateGrid", "PrototypeSamplingBar", "TrialRowsComboBox",
            "StartTrialSampleButton", "TrialTargetComboBox", "TrialSkipIlluminationCheckBox", "TrialSkipMotorCheckBox",
            "SelectedMotorLabel", "ExposureMicrosecondsTextBox",
            "PrototypeAxisStatusPanel", "PrototypeMotor1Select", "PrototypeMotor2Select", "PrototypeMotor3Select",
            "ExposureTaskSection", "ExposureScrollViewer", "CalibrationModeComboBox",
            "MotorAxisSelectorBar", "PrototypeMotorHeaderHost", "PrototypeChannelHeaderHost",
            "AdcRoiTargetComboBox", "AdcRoiEditToggleButton", "FocusRoiTargetComboBox", "FocusRoiEditToggleButton",
            "AutofocusSummaryText", "ChannelCalibrationPrimaryActions", "AutofocusPresetComboBox",
            "AdcRoiEditorCard", "AutoCalibrationActions", "OpticalAdcGrid", "OpticalReferenceDetails", "ManualReferenceLevelsCard"];
        var popupRoots = VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Select(popup => popup.Child).ToArray();
        var elements = names.Concat(alignmentNames).Concat(improvementNames).Concat(alignmentNames.Select(name => "FieldHeader_" + name)).Distinct().Select(name =>
        {
            var target = FindName(name) as FrameworkElement ?? FindVisualQaElement(this, name)
                ?? popupRoots.Select(root => FindVisualQaElement(root, name)).FirstOrDefault(element => element is not null);
            if (target is null) return new { name, present = false, visible = false, x = 0d, y = 0d, width = 0d, height = 0d };
            Windows.Foundation.Point point = default;
            if (target.IsLoaded)
            {
                if (popupRoots.Any(root => IsFocusedWithin(target, root)))
                {
                    var screen = GetVisualQaScreenBounds(target);
                    point = new Windows.Foundation.Point((screen.X - windowScreenBounds.X) / XamlRoot.RasterizationScale - rootOrigin.X,
                        (screen.Y - windowScreenBounds.Y) / XamlRoot.RasterizationScale - rootOrigin.Y);
                }
                else
                    point = target.TransformToVisual(ScanDebugRootGrid).TransformPoint(default);
            }
            return new { name, present = true, visible = target.IsLoaded && IsVisibleInTree(target), x = point.X, y = point.Y, width = target.ActualWidth, height = target.ActualHeight };
        }).ToArray();
        return new
        {
            windowRootWidth = windowRoot.ActualWidth, windowRootHeight = windowRoot.ActualHeight,
            shellControls = ((ShellPage)windowRoot).GetWorkbenchVisualQaControls(),
            windowWidthPixels = App.MainWindow.AppWindow.Size.Width,
            windowHeightPixels = App.MainWindow.AppWindow.Size.Height,
            windowMinWidth = App.MainWindow.MinWidth, windowMinHeight = App.MainWindow.MinHeight,
            requestedRootWidth = _visualQaRequestedRootWidth, requestedRootHeight = _visualQaRequestedRootHeight,
            windowScreenWidthPixels = windowScreenBounds.Width, windowScreenHeightPixels = windowScreenBounds.Height,
            rootOriginX = rootOrigin.X, rootOriginY = rootOrigin.Y,
            validationActionText = ViewModel.WorkbenchValidationActionText,
            parameterStatusText = ViewModel.WorkbenchParameterStatusText,
            parameterDetailText = ViewModel.WorkbenchParameterDetailText,
            calibrationStatusText = ViewModel.WorkbenchCalibrationStatusText,
            calibrationDetailText = ViewModel.WorkbenchCalibrationDetailText,
            deviceStatusText = ViewModel.WorkbenchDeviceStatusText,
            offlineGuidanceVisible = ViewModel.WorkbenchOfflineGuidanceVisibility == Visibility.Visible,
            selectedChannelCount = ViewModel.WorkbenchSelectedChannelCount,
            configuredReferenceCount = ViewModel.WorkbenchConfiguredReferenceCount,
            isConnected = ViewModel.IsConnected,
            canStartSampling = ViewModel.StartTrialSampleCommand.CanExecute(null),
            motorStatusText = ViewModel.Motor1DisplayStatusText,
            autofocusStatusText = ViewModel.AutofocusDisplayStatusText,
            profileDraftSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(GetWorkbenchVisualQaWorkspace().Snapshot.CurrentDraft))),
            scannerConnectionOpen = GetVisualQaScannerConnectionFlyout()?.Content is FrameworkElement scannerContent
                && scannerContent.IsLoaded && IsVisibleInTree(scannerContent),
            previewPanelWidth = WorkbenchPreviewColumnContent.ActualWidth,
            sampleOutputSource = ViewModel.SampleOutputSourceText,
            exportDisabledReason = ViewModel.ExportDngDisabledReasonText,
            baselineReadout = ViewModel.ObservationBaselineReadoutText,
            editorPanelWidth = WorkbenchEditorColumnContent.ActualWidth,
            previewToolsOpen = PreviewToolsContent.IsLoaded && IsVisibleInTree(PreviewToolsContent),
            exportToolsOpen = WorkbenchDataExportContent.IsLoaded && IsVisibleInTree(WorkbenchDataExportContent),
            feedbackOpen = ((Flyout)WorkbenchFeedbackButton.Flyout).Content is FrameworkElement feedbackContent
                && feedbackContent.IsLoaded && IsVisibleInTree(feedbackContent),
            configurationMenuCapturePath = _visualQaConfigurationMenuCapturePath,
            scannerConnectionCapturePath = _visualQaScannerConnectionCapturePath,
            configurationMenuWidth = menuPresenter?.ActualWidth ?? 0,
            configurationMenuHeight = menuPresenter?.ActualHeight ?? 0,
            configurationMenuItems = (GetVisualQaProfilePickerFlyout()?.Content as Panel)?.Children.OfType<Button>().Select(item =>
            {
                // Popup and page visual roots differ. UI Automation supplies physical screen
                // bounds for placement; TransformToVisual is valid only inside the presenter.
                var screenBounds = item.IsLoaded ? GetVisualQaScreenBounds(item) : default;
                var localPoint = item.IsLoaded && menuPresenter is not null
                    ? item.TransformToVisual(menuPresenter).TransformPoint(default) : default;
                return new
                {
                    text = item.Content?.ToString(), enabled = item.IsEnabled, visible = item.IsLoaded && IsVisibleInTree(item),
                    x = (screenBounds.X - windowScreenBounds.X) / XamlRoot.RasterizationScale,
                    y = (screenBounds.Y - windowScreenBounds.Y) / XamlRoot.RasterizationScale,
                    width = screenBounds.Width / XamlRoot.RasterizationScale,
                    height = screenBounds.Height / XamlRoot.RasterizationScale,
                    localX = localPoint.X, localY = localPoint.Y,
                    localWidth = item.ActualWidth, localHeight = item.ActualHeight
                };
            }).ToArray(),
            validationStateText = ViewModel.CurrentFilmProfileValidationStateText,
            validationIssueCount = ViewModel.CurrentFilmProfileValidationIssues.Count,
            operationNoticeCount = ViewModel.OperationNotices.Count,
            operationFeedbackActionText = ViewModel.OperationFeedbackActionText,
            rootWidth = ScanDebugRootGrid.ActualWidth, rootHeight = ScanDebugRootGrid.ActualHeight,
            scale = XamlRoot.RasterizationScale, theme = ActualTheme.ToString(),
            candidateReviewOpen = _isCandidateReviewOpen, selectedChannel = ViewModel.SelectedCalibrationChannel,
            roiTarget = ViewModel.SelectedRoiSelection, focusTarget = ViewModel.SelectedFocusRoiSelection,
            adcTarget = ViewModel.SelectedAdcRoiSelection, roiEdit = ViewModel.IsRoiEditModeEnabled,
            rawReadout = ViewModel.ObservationRawReadoutText,
            previewVisible = WorkbenchPreviewColumnContent.Visibility == Visibility.Visible,
            previewToggleActionText = PreviewToggleButton.Content?.ToString(),
            previewCollapsedOverride = _previewCollapsedOverride,
            narrowPreviewOpen = _isNarrowPreviewOpen,
            captureMode = ViewModel.SelectedCaptureMode.ToString(),
            runContextVisibility = RunContextVisibility(ViewModel.RunContextText).ToString(),
            profileFileName = ViewModel.FilmProfileFileName,
            profileDisplayName = ViewModel.CurrentProfileNameText,
            hasProfileNameEditor = FindName("ProfileNameTextBox") is not null, activeSection = _activeWorkbenchSectionIndex,
            channelOptions = CalibrationChannelSelectorBar.Items.Select(item => new { role = item.Tag, item.Text, item.IsSelected }).ToArray(),
            hasPageBackground = ScanDebugRootGrid.ReadLocalValue(Panel.BackgroundProperty) != DependencyProperty.UnsetValue,
            shellContentMargin = (App.MainWindow.Content as ShellPage)?.GetVisualQaContentMargin(),
            illuminationDraft = ViewModel.CurrentCalibrationIlluminationLevel,
            editorScrollOffset = ChannelCalibrationScrollViewer.VerticalOffset,
            focusedControl = (FocusManager.GetFocusedElement(XamlRoot) as FrameworkElement)?.Name,
            selectedRows = ViewModel.SelectedRows,
            selectedMotorAxis = _selectedMotorAxis,
            motorSelector = MotorAxisSelectorBar.SelectedItem?.Tag,
            selectedMotorControls = _activeWorkbenchSectionIndex == 5
                ? new[] { Motor1DetailsExpander, Motor2DetailsExpander, Motor3DetailsExpander }
                    .Select(editor => editor.Visibility == Visibility.Visible).ToArray()
                : null,
            motorDistance = Motor1MoveValueTextBox?.Text, motorSpeed = Motor1SpeedValueTextBox?.Text,
            motorDistanceUnit = Motor1MoveUnitComboBox?.SelectedItem, motorSpeedUnit = Motor1SpeedUnitComboBox?.SelectedItem,
            motorRequestPreview = ViewModel.Motor1MovePreviewText,
            selectedMotorLabel = SelectedMotorLabel?.Text,
            trialRows = ViewModel.TrialRows,
            trialRowsEditorText = TrialRowsComboBox.Text,
            trialRowsEditorSelection = TrialRowsComboBox.SelectedItem,
            trialRowsEditorMatches = !string.IsNullOrWhiteSpace(TrialRowsComboBox.Text)
                && string.Equals(ViewModel.TrialRows, TrialRowsComboBox.Text, StringComparison.Ordinal),
            referenceExpanded = OpticalReferenceDetails.IsExpanded,
            channelPresetExpanded = ChannelPresetDetails.IsExpanded,
            copySourceInView = ChannelPresetDetails.IsExpanded
                && IsControlFullyVisible(CalibrationCopySourceComboBox, ExposureScrollViewer),
            exposureViewportHeight = ExposureScrollViewer.ViewportHeight,
            exposureExtentHeight = ExposureScrollViewer.ExtentHeight,
            exposureScrollableHeight = ExposureScrollViewer.ScrollableHeight,
            exposureScrollOffset = ExposureScrollViewer.VerticalOffset,
            issueFocusPending = _issueTargetFocusControl?.Name,
            issueBringRequested = _issueTargetBringIntoViewRequested,
            canSaveProfile = ViewModel.CanSaveFilmProfileFile,
            canSaveForScan = ViewModel.CanSaveFilmProfileForScan,
            hasUnsavedProfileChanges = ViewModel.HasUnsavedProfileChanges,
            workspaceIsDirty = GetWorkbenchVisualQaWorkspace().Snapshot.IsDirty,
            workspaceChannelCount = GetWorkbenchVisualQaWorkspace().Snapshot.CurrentDraft.ChannelProfiles.Count,
            dirtyRowsRoundTripPassed = _visualQaDirtyRowsRoundTripPassed,
            workflowGuideStep = ViewModel.WorkflowGuideStep.ToString(),
            workflowGuideTitle = ViewModel.WorkflowGuideTitle,
            workflowGuideDetail = ViewModel.WorkflowGuideDetail,
            workflowGuideActionText = ViewModel.WorkflowGuideActionText,
            workflowGuideActionEnabled = ViewModel.WorkflowGuideActionEnabled,
            saveHint = ViewModel.FilmProfileSaveHintText,
            deviceClock = ViewModel.DeviceClockDisplay,
            clockDraftStatus = ViewModel.ClockDraftStatusText,
            exposureRange = ViewModel.ExposureInputRangeText,
            ViewModel.HasObservationSample, ViewModel.HasObservationBaseline, ViewModel.IsObservationSnapshotVisible,
            visibleObservationLabel = observationMode is { IsLoaded: true } && IsVisibleInTree(observationMode) ? observationMode.Text : null,
            footerVisibility = ViewModel.ObservationFooterVisibility.ToString(),
            elements
        };
    }

    private IScanFilmProfileWorkspace GetWorkbenchVisualQaWorkspace()
        => (IScanFilmProfileWorkspace)typeof(ViewModels.ScanDebugViewModel).GetField("_filmProfileWorkspace",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(ViewModel)!;

    private static Flyout? GetVisualQaScannerConnectionFlyout()
        => (App.MainWindow.Content as ShellPage)?.FindName("ScannerConnectionFlyout") as Flyout;

    private static Flyout? GetVisualQaProfilePickerFlyout()
        => ((App.MainWindow.Content as ShellPage)?.FindName("ProfilePicker") as DropDownButton)?.Flyout as Flyout;

    internal FlyoutPresenter? GetPreviewVisualQaPopup(string target)
        => FindVisualQaPresenter(target switch
        {
            "PreviewToolsPopup" => PreviewToolsFlyout,
            "DataExportPopup" => WorkbenchDataExportFlyout,
            "PendingNoticesPopup" => WorkbenchFeedbackButton.Flyout as Flyout,
            _ => null
        });

    private static FlyoutPresenter? GetVisualQaConfigurationMenuPresenter()
        => FindVisualQaPresenter(GetVisualQaProfilePickerFlyout());

    private static FlyoutPresenter? FindVisualQaPresenter(Flyout? flyout)
    {
        DependencyObject? element = flyout?.Content as FrameworkElement;
        while (element is not null && element is not FlyoutPresenter)
            element = VisualTreeHelper.GetParent(element);
        return element as FlyoutPresenter;
    }

    private static Windows.Foundation.Rect GetVisualQaScreenBounds(FrameworkElement element)
        => (FrameworkElementAutomationPeer.CreatePeerForElement(element)
            ?? new FrameworkElementAutomationPeer(element)).GetBoundingRectangle();

    private static FrameworkElement? FindVisualQaElement(DependencyObject root, string id)
    {
        if (root is FrameworkElement element && (element.Name == id || AutomationProperties.GetAutomationId(element) == id))
            return element;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (FindVisualQaElement(VisualTreeHelper.GetChild(root, index), id) is { } found)
                return found;
        return null;
    }
}

public sealed partial class ShellPage
{
    internal void CloseVisualQaReview() => CloseSidePanel();
    internal void ValidateVisualQaProfile() => ValidateProfile_Click(ValidateProfileButton, new RoutedEventArgs());

    internal object GetWorkbenchVisualQaControls()
    {
        FrameworkElement[] targets = [ScannerConnectionButton, ProfilePicker, ProfileChangesButton, ValidateProfileButton,
            SaveProfileButton, SaveProfileAsButton, SidePanel, IssuesContent];
        return targets.Select(target =>
        {
            var bounds = target.TransformToVisual(this).TransformBounds(
                new Windows.Foundation.Rect(0, 0, target.ActualWidth, target.ActualHeight));
            var visible = target.IsLoaded;
            for (DependencyObject? parent = target; visible && parent is not null; parent = VisualTreeHelper.GetParent(parent))
                visible = parent is not UIElement { Visibility: Visibility.Collapsed };
            return new { name = target.Name, visible, x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height,
                text = (target as ContentControl)?.Content?.ToString() };
        }).ToArray();
    }
}
#endif
