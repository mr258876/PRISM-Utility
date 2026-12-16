using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.WinUI.Controls;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using PRISM_Utility.Contracts.ViewModels;
using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Models;
using PRISM_Utility.ViewModels;
using Windows.UI;
using Windows.Foundation;
using Windows.Graphics.DirectX;

namespace PRISM_Utility.Views;

public sealed partial class ScanDebugPage : Page, IPageViewModelHost<ScanDebugViewModel>
{
    private readonly IPrismLogger _logger = App.GetService<IPrismLogger>();
    private const double AxisMarginLeft = 48;
    private const double AxisMarginTop = 28;
    private const double AxisMarginRight = 16;
    private const double AxisMarginBottom = 36;
    private static readonly float[] ZoomLevels = { 0.001f, 0.0025f, 0.005f, 0.01f, 0.025f, 0.05f, 0.1f, 0.125f, 0.2f, 0.25f, 0.5f, 0.75f, 1f, 2f, 3f, 4f, 6f, 8f, 12f, 16f, 20f };
    private const string RoiSelectionBwActive = "BW Active";
    private const string RoiSelectionBwShield = "BW Shield";
    private const string RoiSelectionFocusOverall = "Focus Overall";
    private const string RoiSelectionFocusLeft = "Focus Left";
    private const string RoiSelectionFocusRight = "Focus Right";
    private bool _updatingZoomScaleComboBox;
    private bool _pendingInitialFitZoom;
    private int _lastPreviewImageWidth = -1;
    private int _lastPreviewImageHeight = -1;
    private CanvasBitmap? _previewBitmap;
    private int _previewBitmapVersion = -1;
    private int _previewBitmapWidth = -1;
    private int _previewBitmapHeight = -1;
    private bool _isPanning;
    private uint _activePanPointerId;
    private Point _panStartPoint;
    private double _panStartHorizontalOffset;
    private double _panStartVerticalOffset;
    private bool _isRoiDragging;
    private bool _isColumnSampleDrag;
    private bool _isRoiMoveMode;
    private uint _activeRoiPointerId;
    private int _roiDragStartX;
    private ScanColumnRange _roiOriginalRange = new(0, 0);
    private int _roiDragImageWidth;
    private int _roiDragFrameVersion = -1;
    private string _roiDragSelection = string.Empty;
    private string _roiDragCalibrationChannel = string.Empty;
    private bool _roiDragHasAppliedRange;
    private bool _areViewModelEventsSubscribed;
    private bool _isPageActive;
    private ScanFilmProfileEditRequest? _pendingScanProfileEdit;
    private int _activationEpoch;
    private object? _pageActivationOwner;
    private readonly ScanDebugDialogLifetime _dialogLifetime = ScanDebugDialogLifetime.ForCurrentThread;
    private bool _isUpdatingCurrentCalibrationIlluminationEditor;
    private bool _isSynchronizingWorkbenchSection;
    private int _activeWorkbenchSectionIndex = 1;
    private static readonly int[] WorkbenchTaskSectionIndices = [1, 2, 3, 5];
    private bool _isNarrowPreviewOpen;
    private bool? _previewCollapsedOverride;
    private readonly string _openPreviewActionLabel;
    private readonly string _hidePreviewActionLabel;
    private double _workbenchPreviewEditorRatio = 0.38;
    private int _workbenchFocusHandoffVersion;
    private int _issueTargetFocusRequestVersion;
    private EventHandler<object>? _issueTargetLayoutHandler;
    private EventHandler<ScrollViewerViewChangedEventArgs>? _issueTargetViewChangedHandler;
    private Control? _issueTargetFocusControl;
    private ScrollViewer? _issueTargetViewport;
    private DependencyObject? _issueTargetExpectedFocus;
    private bool _issueTargetBringIntoViewRequested;
    private bool _isUpdatingCalibrationChannelSelection;
    private bool _calibrationChannelSelectionPending;
#if PRISM_VISUAL_QA
    private int _visualQaPreviewScrollPressedCount;
    private int _visualQaPreviewScrollMovedCount;
    private int _visualQaPreviewCanvasPressedCount;
    private int _visualQaPreviewCanvasMovedCount;
    private int _visualQaPreviewCanvasReleasedCount;
    private string _visualQaLastPointer = string.Empty;
    private string _visualQaLastPan = string.Empty;
#endif

    public ScanDebugViewModel ViewModel
    {
        get;
    }

    public ScanDebugPage()
    {
        var totalStopwatch = Stopwatch.StartNew();
        var stepStopwatch = Stopwatch.StartNew();
        ViewModel = App.GetService<ScanDebugViewModel>();
        NavigationTimingLogger.Write($"ScanDebugPage.ctor GetService<ScanDebugViewModel>={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Tuning XAML construction started");
#endif
        InitializeComponent();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Tuning XAML construction completed");
#endif
        _openPreviewActionLabel = "ScanDebug_PreviewOpenAction".GetLocalized();
        _hidePreviewActionLabel = "ScanDebug_PreviewHideAction".GetLocalized();
        StabilizePreviewToggleWidth();
        // ButtonBase may handle pointer events before the page sees them.
        foreach (var button in new[] { ManualFocusNegativeButton, ManualFocusPositiveButton })
        {
            button.AddHandler(PointerPressedEvent, new PointerEventHandler(ManualFocusButton_PointerPressed), true);
            button.AddHandler(PointerReleasedEvent, new PointerEventHandler(ManualFocusButton_PointerReleased), true);
            button.AddHandler(PointerCanceledEvent, new PointerEventHandler(ManualFocusButton_PointerReleased), true);
            button.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(ManualFocusButton_PointerReleased), true);
        }
        InitializeCalibrationChannelSelector();
        ComposeWorkspaceHeader();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Tuning layout composition started");
#endif
        ComposePrototypeWorkbench();
        SetActiveWorkbenchSection(_activeWorkbenchSectionIndex);
        UpdateRawSignalMode();
        InitializeCurrentCalibrationIlluminationEditor();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Tuning layout composition completed");
#endif
        NavigationTimingLogger.Write($"ScanDebugPage.ctor InitializeComponent={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        totalStopwatch.Stop();
        NavigationTimingLogger.Write($"ScanDebugPage.ctor total={totalStopwatch.Elapsed.TotalMilliseconds:0.0} ms");
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _pendingScanProfileEdit = e.Parameter as ScanFilmProfileEditRequest;
        if (e.Parameter is "Exposure")
        {
            SetActiveWorkbenchSection(1);
        }
    }

    private void ComposeWorkspaceHeader()
    {
        // Keep image tools beside their canvas; the task rail stays compact.
        var zoomPanel = PreviewZoomStepPanel;
        zoomPanel.Children.Remove(ZoomOutButton);
        zoomPanel.Children.Remove(ZoomInButton);
        PreviewToolbar.Children.Remove(zoomPanel);
        PreviewToolbar.Children.Insert(PreviewToolbar.Children.IndexOf(ZoomScaleComboBox), ZoomOutButton);
        PreviewToolbar.Children.Insert(PreviewToolbar.Children.IndexOf(ZoomScaleComboBox) + 1, ZoomInButton);
    }

    private void BwReviewCandidateButton_Click(object sender, RoutedEventArgs e)
    {
        OpenCandidateReview();
    }

    private int _selectedMotorAxis = 1;

    private void SelectMotorAxis(int axis)
    {
        _selectedMotorAxis = axis;
        var editors = new[] { Motor1DetailsExpander, Motor2DetailsExpander, Motor3DetailsExpander };
        var apply = new[] { Motor1ApplyConfigButton, Motor2ApplyConfigButton, Motor3ApplyConfigButton };
        var moves = new[] { Motor1MoveButton, Motor2MoveButton, Motor3MoveButton };
        MotorAxisSelectorBar.SelectedItem = MotorAxisSelectorBar.Items[axis - 1];
        for (var index = 0; index < editors.Length; index++)
        {
            var selected = index + 1 == axis;
            editors[index].Visibility = apply[index].Visibility = moves[index].Visibility = ToVisibility(selected);
        }
        UpdateMotorAxisLabels();
    }

    private void UpdateMotorAxisLabels()
    {
        if (SelectedMotorLabel is null)
            return;

        var roles = new[] { ViewModel.Motor1RoleText, ViewModel.Motor2RoleText, ViewModel.Motor3RoleText };
        var selectors = new[] { PrototypeMotor1Select, PrototypeMotor2Select, PrototypeMotor3Select };
        for (var index = 0; index < selectors.Length; index++)
        {
            var name = $"Scan_Runtime_MotorOption{index + 1}".GetLocalizedOrFallback($"Motor {index + 1} (M{index + 1})");
            var label = string.IsNullOrWhiteSpace(roles[index]) ? name : $"{name} · {roles[index]}";
            AutomationProperties.SetName(selectors[index], label);
            ToolTipService.SetToolTip(selectors[index], label);
            if (_selectedMotorAxis == index + 1)
                SelectedMotorLabel.Text = roles[index];
        }

        if (_activeWorkbenchSectionIndex == 5 && !_isSynchronizingWorkbenchSection)
            UpdateWorkbenchPreviewLayout();
    }

    private void PairedField_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Control field)
            return;
        var header = field switch
        {
            TextBox textBox => textBox.Header as string,
            ComboBox comboBox => comboBox.Header as string,
            _ => null
        };
        if (header is not null)
        {
            field.Tag = header;
            if (string.IsNullOrEmpty(AutomationProperties.GetName(field)))
                AutomationProperties.SetName(field, header);
        }
        else if (field.Tag is not string)
            return;

        if (field is TextBox text)
        {
            text.Header = null;
            text.HeaderTemplate = null;
        }
        else if (field is ComboBox combo)
        {
            combo.Header = null;
            combo.HeaderTemplate = null;
        }
    }

    private void AlignMotionUnitHeaders()
    {
        foreach (var unit in new[] { Motor1MoveUnitComboBox, Motor1SpeedUnitComboBox,
            Motor2MoveUnitComboBox, Motor2SpeedUnitComboBox, Motor3MoveUnitComboBox, Motor3SpeedUnitComboBox })
        {
            if (unit.Header is not string localizedHeader)
                continue;

            unit.Tag = localizedHeader;
            AutomationProperties.SetName(unit, localizedHeader);
            unit.Header = null;
        }
    }

    private void InitializeCalibrationChannelSelector()
    {
        foreach (var channel in ViewModel.CalibrationChannelItems)
        {
            var role = channel.Role;
            var icon = new FontIcon { FontSize = 12 };
            icon.SetBinding(FontIcon.GlyphProperty, new Binding { Source = channel, Path = new PropertyPath(nameof(channel.StatusIconGlyph)) });
            var item = new SelectorBarItem { Text = role switch { "Red" => "R", "Green" => "G", "Blue" => "B", "White" => "W", _ => "IR" }, Icon = icon, Tag = role };
            item.SetBinding(AutomationProperties.NameProperty, new Binding { Source = channel, Path = new PropertyPath(nameof(channel.AccessibilityText)) });
            item.SetBinding(ToolTipService.ToolTipProperty, new Binding { Source = channel, Path = new PropertyPath(nameof(channel.AccessibilityText)) });
            AutomationProperties.SetAutomationId(item, $"CalibrationChannel_{role}");
            CalibrationChannelSelectorBar.Items.Add(item);
        }
        SynchronizeCalibrationChannelSelectors();
    }

    private void SynchronizeCalibrationChannelSelectors()
    {
        _isUpdatingCalibrationChannelSelection = true;
        try
        {
            CalibrationChannelFallbackComboBox.SelectedItem = ViewModel.SelectedCalibrationChannelItem;
            CalibrationChannelSelectorBar.SelectedItem = CalibrationChannelSelectorBar.Items.FirstOrDefault(item =>
                string.Equals(item.Tag as string, ViewModel.SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _isUpdatingCalibrationChannelSelection = false;
        }
    }

    private async void CalibrationChannelFallbackComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CalibrationChannelFallbackComboBox.SelectedItem is ScanDebugCalibrationChannelItemViewModel channel)
            await SelectCalibrationChannelAsync(channel.Role);
    }

    private async void CalibrationChannelSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string nextChannel)
            await SelectCalibrationChannelAsync(nextChannel);
    }

    private async Task SelectCalibrationChannelAsync(string nextChannel)
    {
        if (!_isPageActive || _isUpdatingCalibrationChannelSelection
            || string.Equals(nextChannel, ViewModel.SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
            return;

        SynchronizeCalibrationChannelSelectors();
        if (_calibrationChannelSelectionPending)
            return;

        _calibrationChannelSelectionPending = true;
        var activationEpoch = _activationEpoch;
        try
        {
            await ViewModel.TrySelectCalibrationChannelAsync(nextChannel);
        }
        finally
        {
            _calibrationChannelSelectionPending = false;
            if (IsCurrentActivation(activationEpoch))
            {
                SynchronizeCalibrationChannelSelectors();
            }
        }
    }

    private void WorkbenchTaskSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_isSynchronizingWorkbenchSection || !IsWorkbenchSectionUiReady())
            return;

        SelectWorkbenchTask(GetWorkbenchSectionSelectorIndex(sender, sender.SelectedItem));
    }

    private void WorkbenchTaskComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSynchronizingWorkbenchSection || !IsWorkbenchSectionUiReady())
            return;

        SelectWorkbenchTask(WorkbenchTaskComboBox.SelectedIndex);
    }

    private void SelectWorkbenchTask(int taskIndex)
    {
        if ((uint)taskIndex >= WorkbenchTaskSectionIndices.Length)
            return;

        if (ScanDebugRootGrid.ActualWidth < ScanWorkbenchPreviewLayout.ReviewDockThreshold)
            FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
        SetActiveWorkbenchSection(WorkbenchTaskSectionIndices[taskIndex]);
    }

    private void OpenBlackWhiteTaskButton_Click(object sender, RoutedEventArgs e)
    {
        CloseCandidateReview(returnFocus: false);
        if (ScanDebugRootGrid.ActualWidth < ScanWorkbenchPreviewLayout.ReviewDockThreshold)
            FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
        SetActiveWorkbenchSection(2);
        EnqueueForCurrentActivation(() => GetActiveWorkbenchTaskButton().Focus(FocusState.Programmatic));
    }

    private void OpenDevicePropertiesButton_Click(object sender, RoutedEventArgs e)
        => App.GetService<INavigationService>().NavigateTo(AppRoute.Settings, "clock");

    private void OpenPrototypeScanPlan_Click(object sender, RoutedEventArgs e)
        => App.GetService<INavigationService>().NavigateTo(AppRoute.Scan, ScanFilmProfileIssueEditorTarget.Rows);

    private void RunScannerConnectionButton_Click(object sender, RoutedEventArgs e)
        => OpenScannerConnectionFlyout(sender as FrameworkElement);

    private static void OpenScannerConnectionFlyout(FrameworkElement? origin)
    {
        if (App.MainWindow.Content is ShellPage shellPage)
            shellPage.ShowScannerConnectionFlyout(origin);
    }

    private async void SaveAndOpenScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanSaveFilmProfileForScan)
        {
            ViewModel.ValidateFilmProfileCommand.Execute(null);
            ShowFilmProfileReview();
            return;
        }

        var activationEpoch = _activationEpoch;
        var isSaved = await ViewModel.EnsureSavedFilmProfileForScanAsync();
        if (IsCurrentActivation(activationEpoch) && isSaved)
            App.GetService<INavigationService>().NavigateTo(AppRoute.Scan, ScanViewModel.UseSavedFilmProfileNavigationParameter);
    }

    private void ShowFilmProfileReview()
    {
        WorkbenchDataExportFlyout.Hide();
        if (App.MainWindow.Content is ShellPage shell)
        {
            FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
            shell.ShowProfileReview();
            return;
        }

        FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Visible;
        FilmProfileLifecycleDetailsScrollViewer.ChangeView(null, 0, null);
        UpdateWorkbenchPreviewLayout();
    }

    private void CloseFilmProfileReview()
    {
        FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
        UpdateWorkbenchPreviewLayout();
    }

    private void CloseValidationReviewButton_Click(object sender, RoutedEventArgs e)
    {
        CloseFilmProfileReview();
        WorkbenchValidationButton.Focus(FocusState.Programmatic);
    }

    private void RawSignalModeSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (RawSignalProfileScrollViewer is not null && PreviewScrollViewer is not null)
            UpdateRawSignalMode();
    }

    private void UpdateRawSignalMode()
    {
        var isProfile = ReferenceEquals(RawSignalModeSelector.SelectedItem, RawSignalProfileModeItem);
        CancelPreviewVisualInteraction();
        if (isProfile)
        {
            ViewModel.IsRoiEditModeEnabled = false;
            ViewModel.IsColumnSampleEditModeEnabled = false;
            ViewModel.IsObservationSelectionEnabled = false;
        }
        RawSignalProfileScrollViewer.Visibility = ToVisibility(isProfile);
        PreviewScrollViewer.Visibility = Visibility.Visible;
        LineProfileImageRow.Height = new GridLength(1, GridUnitType.Star);
        LineProfileChartRow.Height = isProfile ? new GridLength(3, GridUnitType.Star) : new GridLength(0);
        UpdatePreviewEmptyStateVisibility();
        UpdateRawSignalResultSurface();
        DrawRoiOverlays();
    }

    private void UpdateRawSignalResultSurface()
    {
        var result = ViewModel.ObservationRawSignalResult;
        var hasResult = result is not null;
        RawSignalResultDetails.Visibility = ToVisibility(hasResult);
        RawSignalCanvasControl.Invalidate();
    }

    private void RawSignalProfileScrollViewer_SizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        if (RawSignalProfileGrid is null || RawSignalCanvasControl is null)
            return;

        // Let the outer scroll viewer accommodate expanded details without clipping the plot.
        RawSignalProfileGrid.MinHeight = e.NewSize.Height;
        RawSignalCanvasControl.Invalidate();
    }

    private void UpdateWorkbenchReviewEntry()
    {
        var hasPendingReview = ViewModel.FilmProfileImportResultReviewVisibility == Visibility.Visible;
        if (hasPendingReview)
            ShowFilmProfileReview();
    }

    private void FocusAdcRoiEditor()
    {
        CloseCandidateReview(returnFocus: false);
        ViewModel.CancelPendingCurrentFilmProfileIssueNavigation();
        SetActiveWorkbenchSection(2);
        BeginIssueTargetFocus(2, ChannelCalibrationScrollViewer, AdcRoiStartTextBox,
            ViewModel.SelectedCalibrationChannel);
    }

    private bool HasPendingReferenceEdit(Visibility visibility) => visibility == Visibility.Visible;

    private void ExposureDetails_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        var other = sender == OpticalReferenceDetails ? ChannelPresetDetails : OpticalReferenceDetails;
        other.IsExpanded = false;
        // Keep the controls in reach when opening the last row in a short editor.
        EnqueueForCurrentActivation(() =>
        {
            if (!sender.IsLoaded || !sender.IsExpanded || _activeWorkbenchSectionIndex != 1) return;
            ExposureScrollViewer.UpdateLayout();
            sender.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
        });
    }

    private void OpticalReferenceDetails_Collapsed(Expander sender, ExpanderCollapsedEventArgs args)
    {
        if (!sender.IsExpanded) ViewModel.IsColumnSampleEditModeEnabled = false;
    }

    private void BwManageChannelProfilesButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CancelPendingCurrentFilmProfileIssueNavigation();
        SetActiveWorkbenchSection(1);
        ChannelPresetDetails.IsExpanded = true;
        BeginIssueTargetFocus(1, ExposureScrollViewer, CalibrationCopySourceComboBox,
            ViewModel.SelectedCalibrationChannel);
    }

    private void CalibrationGuideNextButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CalibrationGuideActionEnabled)
            NavigateCalibrationGuideStep(ViewModel.CalibrationGuideStep, sender as FrameworkElement);
    }

    private void NavigateCalibrationGuideStep(ScanDebugCalibrationGuideStep step, FrameworkElement? origin = null)
    {
        switch (step)
        {
            case ScanDebugCalibrationGuideStep.ConnectDevice:
                OpenScannerConnectionFlyout(origin);
                break;
            case ScanDebugCalibrationGuideStep.PrepareDeviceClock:
                OpenDevicePropertiesButton_Click(this, new RoutedEventArgs());
                break;
            case ScanDebugCalibrationGuideStep.PrepareChannelParameters:
                if (!string.IsNullOrWhiteSpace(ViewModel.ChannelClockValidationMessage))
                    NavigateCalibrationGuideStep(ScanDebugCalibrationGuideStep.PrepareDeviceClock, origin);
                else
                    FocusChannelExposure();
                break;
            case ScanDebugCalibrationGuideStep.ReviewAdcRoi:
                FocusAdcRoiEditor();
                break;
            case ScanDebugCalibrationGuideStep.ShowCalibrationActions:
                ShowGuidedCalibrationActions(origin);
                break;
            case ScanDebugCalibrationGuideStep.ReviewCandidate:
                if (ViewModel.PendingCalibrationCandidateReviewVisibility == Visibility.Visible)
                {
                    SetActiveWorkbenchSection(2);
                    OpenCandidateReview();
                }
                else
                    ShowGuidedCalibrationActions(origin);
                break;
            case ScanDebugCalibrationGuideStep.SaveConfiguration:
                if (SaveConfigurationFileButton.IsEnabled)
                {
                    if (App.MainWindow.Content is ShellPage shellPage)
                        shellPage.FocusWorkbenchSaveAction();
                    break;
                }
                goto case ScanDebugCalibrationGuideStep.ReviewConfiguration;
            case ScanDebugCalibrationGuideStep.ReviewConfiguration:
                if (ViewModel.ValidateFilmProfileCommand.CanExecute(null))
                    ViewModel.ValidateFilmProfileCommand.Execute(null);
                ShowFilmProfileReview();
                EnqueueForCurrentActivation(() =>
                {
                    ViewModel.FilmProfileOperationIsOpen = false;
                    WorkbenchValidationButton.Focus(FocusState.Programmatic);
                });
                break;
        }
    }

    private void ShowGuidedCalibrationActions(FrameworkElement? origin = null)
    {
        if (!ViewModel.IsConnected)
        {
            OpenScannerConnectionFlyout(origin);
            return;
        }

        CloseCandidateReview(returnFocus: false);

        SetActiveWorkbenchSection(2);
        var action = CalibrationModeComboBox.SelectedIndex switch
        {
            1 => BwAutoBlackButton,
            2 => BwAutoWhiteButton,
            _ => AutoCalibrateButton
        };
        BeginIssueTargetFocus(2, ChannelCalibrationScrollViewer,
            action.IsEnabled ? action : CalibrationModeComboBox, ViewModel.SelectedCalibrationChannel);
    }

    private void FocusChannelExposure()
    {
        ViewModel.CancelPendingCurrentFilmProfileIssueNavigation();

        SetActiveWorkbenchSection(1);
        BeginIssueTargetFocus(1, ExposureScrollViewer,
            ViewModel.IsWhiteCalibrationChannel ? WhiteLightSourceComboBox : ExposureMicrosecondsTextBox,
            ViewModel.SelectedCalibrationChannel);
    }

    private static bool IsControlFullyVisible(Control target, FrameworkElement viewport)
    {
        if (!target.IsLoaded || !viewport.IsLoaded || !IsVisibleInTree(target)
            || !double.IsFinite(target.ActualHeight) || target.ActualHeight <= 0
            || !double.IsFinite(target.ActualWidth) || target.ActualWidth <= 0
            || !double.IsFinite(viewport.ActualHeight) || viewport.ActualHeight <= 0
            || !double.IsFinite(viewport.ActualWidth) || viewport.ActualWidth <= 0)
            return false;

        var topLeft = target.TransformToVisual(viewport).TransformPoint(new Point(0, 0));
        return double.IsFinite(topLeft.X) && double.IsFinite(topLeft.Y)
            && topLeft.X >= 0 && topLeft.Y >= 0
            && topLeft.X + target.ActualWidth <= viewport.ActualWidth
            && topLeft.Y + target.ActualHeight <= viewport.ActualHeight;
    }

    private void ScanDebugRootGrid_SizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        if (!IsWorkbenchSectionUiReady())
            return;

        EnqueueForCurrentActivation(UpdateWorkbenchPreviewLayout);
    }

    private void UpdateWorkbenchPreviewLayout()
        => UpdateWorkbenchPreviewLayout(ScanDebugRootGrid.ActualWidth);

    private static double MeasureNaturalWidth(FrameworkElement element)
    {
        var visibility = element.Visibility;
        element.Visibility = Visibility.Visible;
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = element.DesiredSize.Width;
        element.Visibility = visibility;
        return width;
    }

    private void StabilizePreviewToggleWidth()
    {
        var content = PreviewToggleButton.Content;
        var minimumWidth = PreviewToggleButton.MinWidth;
        PreviewToggleButton.MinWidth = 0;
        PreviewToggleButton.Content = _openPreviewActionLabel;
        var openWidth = MeasureNaturalWidth(PreviewToggleButton);
        PreviewToggleButton.Content = _hidePreviewActionLabel;
        var hideWidth = MeasureNaturalWidth(PreviewToggleButton);
        PreviewToggleButton.MinWidth = Math.Max(minimumWidth, Math.Ceiling(Math.Max(openWidth, hideWidth)));
        PreviewToggleButton.Content = content;
    }

    private void UpdateWorkbenchPreviewLayout(double availableWidth)
    {
        if (!IsWorkbenchSectionUiReady())
            return;

        if (!double.IsFinite(availableWidth) || availableWidth < 0)
            availableWidth = 0;

        ScanDebugRootGrid.RowSpacing = 0;
        var spacing = (double)Resources["ScanDebugInlineSpacing"];
        UpdateConfigurationHandoffPresentation();
        WorkbenchWorkspaceHeader.Visibility = Visibility.Visible;
        FilmProfileLifecycleHeader.Visibility = Visibility.Collapsed;
        WorkbenchRunBar.Visibility = Visibility.Collapsed;
        UpdatePreviewActionVisibility();

        var hasImage = HasValidPreviewFrame();
        var reviewVisible = FilmProfileLifecycleDetailsScrollViewer.Visibility == Visibility.Visible;
        var layout = ScanWorkbenchPreviewLayout.Calculate(new ScanWorkbenchPreviewLayoutInput(
            availableWidth, hasImage, _isNarrowPreviewOpen,
            _workbenchPreviewEditorRatio,
            IsPreviewCollapsed: _previewCollapsedOverride ?? false, IsReviewOpen: reviewVisible));
        UpdatePrototypeSamplingPlacement(layout.IsPreviewVisible, layout.IsReviewFullWidth);
        WorkbenchValidationReviewColumn.Width = new GridLength(layout.ReviewWidth + layout.ReviewGapWidth);
        FilmProfileLifecycleDetailsScrollViewer.Width = layout.ReviewWidth;
        FilmProfileLifecycleDetailsScrollViewer.Margin = new Thickness(layout.ReviewGapWidth, 0, 0, 0);
        var previewActionLabel = layout.IsPreviewVisible ? _hidePreviewActionLabel : _openPreviewActionLabel;
        PreviewToggleButton.Content = previewActionLabel;
        AutomationProperties.SetName(PreviewToggleButton, previewActionLabel);
        ToolTipService.SetToolTip(PreviewToggleButton, previewActionLabel);
        var toolbarWidth = MeasureNaturalWidth(WorkspacePreviewToolbar);
        var taskSelectorWidth = MeasureNaturalWidth(WorkbenchTaskSelectorBar);
        var motion = _activeWorkbenchSectionIndex == 5;
        PrototypeChannelHeaderHost.Visibility = ToVisibility(!motion);
        PrototypeMotorHeaderHost.Visibility = ToVisibility(motion);
        var contextSpace = availableWidth - taskSelectorWidth - toolbarWidth - spacing * 3;
        double contextWidth;
        if (motion)
        {
            // Give the axis buttons priority over the optional motor role in narrow windows.
            contextWidth = MeasureNaturalWidth(MotorAxisSelectorBar) + PrototypeMotorHeaderHost.Padding.Left + PrototypeMotorHeaderHost.Padding.Right;
            var roleWidth = MeasureNaturalWidth(SelectedMotorLabel);
            var showRole = contextSpace >= contextWidth + roleWidth;
            SelectedMotorLabel.Visibility = ToVisibility(showRole);
            if (showRole)
                contextWidth += roleWidth;
        }
        else
        {
            var channelTabsWidth = MeasureNaturalWidth(CalibrationChannelSelectorBar) + 8;
            var channelTabsFit = contextSpace >= channelTabsWidth;
            CalibrationChannelSelectorBar.Visibility = ToVisibility(channelTabsFit);
            CalibrationChannelFallbackComboBox.Visibility = ToVisibility(!channelTabsFit);
            contextWidth = channelTabsFit ? channelTabsWidth : CalibrationChannelFallbackComboBox.MaxWidth;
        }
        var taskNavigationWidth = Math.Max(0, availableWidth - toolbarWidth - contextWidth - spacing * 3);
        var isTaskSelectorBarAvailable = taskNavigationWidth >= taskSelectorWidth;
        var focusedElement = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        var focusReplacement = FindWorkbenchFocusReplacement(focusedElement, layout, isTaskSelectorBarAvailable);
        var focusHandoffVersion = ++_workbenchFocusHandoffVersion;
        var activationEpoch = _activationEpoch;
        if (!layout.IsPreviewVisible)
        {
            WorkbenchDataExportFlyout.Hide();
            PreviewToolsFlyout.Hide();
            CancelPreviewVisualInteraction();
        }
        if (WorkbenchEditorColumnContent.Visibility == Visibility.Visible && !layout.IsEditorVisible && _activeWorkbenchSectionIndex == 3)
            CancelManualFocusInteraction();

        WorkbenchTaskSelectorBar.Visibility = ToVisibility(isTaskSelectorBarAvailable);
        WorkbenchTaskComboBox.Visibility = ToVisibility(!isTaskSelectorBarAvailable);
        WorkbenchTaskComboBox.MaxWidth = Math.Max(WorkbenchTaskComboBox.MinWidth, taskNavigationWidth);
        RawSignalModeSelector.Visibility = ToVisibility(layout.IsPreviewVisible);
        PreviewToolbar.Visibility = ToVisibility(layout.IsPreviewVisible);
        var previewSelectorWidth = MeasureNaturalWidth(RawSignalModeSelector);
        var wrapPreviewTools = layout.PreviewWidth < previewSelectorWidth + MeasureNaturalWidth(PreviewToolbar) + spacing;
        Grid.SetRow(PreviewToolbar, wrapPreviewTools ? 1 : 0);
        Grid.SetColumn(PreviewToolbar, wrapPreviewTools ? 0 : 1);
        Grid.SetColumnSpan(PreviewToolbar, wrapPreviewTools ? 2 : 1);
        PreviewToolbar.MaxWidth = Math.Max(0, layout.PreviewWidth - (wrapPreviewTools ? 0 : previewSelectorWidth + spacing));
        PreviewHeaderGrid.Visibility = ToVisibility(layout.IsPreviewVisible);
        WorkbenchEditorColumn.Width = new GridLength(layout.EditorWidth);
        WorkbenchPreviewSeparatorColumn.Width = new GridLength(layout.SeparatorWidth);
        WorkbenchPreviewColumn.Width = new GridLength(layout.PreviewWidth);
        WorkbenchEditorRow.Height = new GridLength(1, GridUnitType.Star);
        WorkbenchEditorColumnContent.Visibility = ToVisibility(layout.IsEditorVisible);
        WorkbenchPreviewColumnContent.Visibility = ToVisibility(layout.IsPreviewVisible);
        BackToEditorButton.Visibility = ToVisibility(layout.IsBackToEditorButtonVisible);
        PreviewSplitter.Visibility = ToVisibility(layout.IsSplitterVisible);
        PreviewSplitter.IsTabStop = layout.IsSplitterVisible;
        WorkbenchPreviewColumnContent.VerticalAlignment = VerticalAlignment.Stretch;
        if (focusReplacement is not null)
            _ = DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsCurrentActivation(activationEpoch) || focusHandoffVersion != _workbenchFocusHandoffVersion || XamlRoot is not { } currentRoot
                    || !IsVisibleInTree(focusReplacement) || !focusReplacement.IsEnabled)
                    return;

                var currentFocus = FocusManager.GetFocusedElement(currentRoot) as DependencyObject;
                if (currentFocus is Control { IsTabStop: true } control
                    && !ReferenceEquals(currentFocus, focusedElement) && IsVisibleInTree(control))
                    return;

                _ = focusReplacement.Focus(FocusState.Programmatic);
            });
    }

    private Control? FindWorkbenchFocusReplacement(DependencyObject? focusedElement,
        ScanWorkbenchPreviewLayoutResult layout, bool isTaskSelectorBarAvailable)
    {
        if (focusedElement is null)
            return null;
        if (layout.IsReviewFullWidth
            && (IsFocusedWithin(focusedElement, WorkbenchEditorColumnContent)
                || IsFocusedWithin(focusedElement, WorkbenchPreviewColumnContent)
                || IsFocusedWithin(focusedElement, PreviewSplitter)))
        {
            var reviewFocusTarget = ViewModel.HasPendingFilmProfileImportResult
                ? DiscardStagedFilmProfileImportButton : CloseValidationReviewButton;
            return IsVisibleInTree(reviewFocusTarget) && reviewFocusTarget.IsEnabled
                ? reviewFocusTarget : ConfigurationFileMenuButton;
        }
        if (WorkbenchTaskSelectorBar.Visibility == Visibility.Visible && !isTaskSelectorBarAvailable
            && IsFocusedWithin(focusedElement, WorkbenchTaskSelectorBar))
            return WorkbenchTaskComboBox;
        if (WorkbenchTaskComboBox.Visibility == Visibility.Visible && isTaskSelectorBarAvailable
            && IsFocusedWithin(focusedElement, WorkbenchTaskComboBox))
            return GetActiveWorkbenchTaskButton();
        if (WorkbenchEditorColumnContent.Visibility == Visibility.Visible && !layout.IsEditorVisible
            && IsFocusedWithin(focusedElement, WorkbenchEditorColumnContent))
            return layout.IsBackToEditorButtonVisible ? BackToEditorButton : PreviewToggleButton;
        if (WorkbenchPreviewColumnContent.Visibility == Visibility.Visible && !layout.IsPreviewVisible
            && IsFocusedWithin(focusedElement, WorkbenchPreviewColumnContent))
            return PreviewToggleButton;
        if (!layout.IsPreviewVisible
            && (IsFocusedWithin(focusedElement, RawSignalModeSelector) || IsFocusedWithin(focusedElement, PreviewToolbar)))
            return PreviewToggleButton;
        if (BackToEditorButton.Visibility == Visibility.Visible && !layout.IsBackToEditorButtonVisible
            && IsFocusedWithin(focusedElement, BackToEditorButton))
            return PreviewToggleButton;
        if (PreviewSplitter.Visibility == Visibility.Visible && !layout.IsSplitterVisible
            && IsFocusedWithin(focusedElement, PreviewSplitter))
            return PreviewToggleButton;
        return null;
    }

    private void ChannelCalibrationContentWidthHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ChannelCalibrationTaskStack is { } taskStack)
            taskStack.Width = Math.Max(0, Math.Min(taskStack.MaxWidth, e.NewSize.Width));
    }

    private static bool IsFocusedWithin(DependencyObject focusedElement, DependencyObject ancestor)
    {
        for (DependencyObject? current = focusedElement; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }

        return false;
    }

    private static bool IsVisibleInTree(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: Visibility.Collapsed })
                return false;
        }

        return true;
    }

    private Control GetActiveWorkbenchTaskButton()
        => WorkbenchTaskComboBox.Visibility == Visibility.Visible
            ? WorkbenchTaskComboBox : WorkbenchTaskSelectorBar.SelectedItem ?? (Control)WorkbenchTaskSelectorBar;

    private bool HasValidPreviewFrame()
        => ViewModel.ObservationFrame is { Width: > 0, Height: > 0 };

    private Visibility RunContextVisibility(string? text)
        => ToVisibility(!string.IsNullOrWhiteSpace(text));

    private Visibility ValidationIssuesVisibility(int count)
        => ToVisibility(count > 0);

    private static Visibility ToVisibility(bool isVisible)
        => isVisible ? Visibility.Visible : Visibility.Collapsed;

    private void PreviewToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (ScanDebugRootGrid.ActualWidth < ScanWorkbenchPreviewLayout.ReviewDockThreshold)
            FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
        if (WorkbenchPreviewColumnContent.Visibility == Visibility.Visible)
            HidePreviewButton_Click(sender, e);
        else
            OpenPreviewButton_Click(sender, e);
    }

    private void OpenPreviewButton_Click(object sender, RoutedEventArgs e)
    {
        _previewCollapsedOverride = false;
        _isNarrowPreviewOpen = true;
        UpdateWorkbenchPreviewLayout();
        EnqueueForCurrentActivation(() => PreviewToggleButton.Focus(FocusState.Programmatic));
    }

    private void HidePreviewButton_Click(object sender, RoutedEventArgs e)
    {
        _previewCollapsedOverride = true;
        _isNarrowPreviewOpen = false;
        UpdateWorkbenchPreviewLayout();
        EnqueueForCurrentActivation(() => PreviewToggleButton.Focus(FocusState.Programmatic));
    }

    private void BackToEditorButton_Click(object sender, RoutedEventArgs e)
    {
        _isNarrowPreviewOpen = false;
        UpdateWorkbenchPreviewLayout();
        var taskButton = GetActiveWorkbenchTaskButton();
        EnqueueForCurrentActivation(() => taskButton.Focus(FocusState.Programmatic));
    }

    private void PreviewSplitter_DragDelta(object sender, DragDeltaEventArgs e)
        => ResizeWidePreviewSplit(-e.HorizontalChange);

    private void PreviewSplitter_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Left && e.Key != Windows.System.VirtualKey.Right)
            return;

        var delta = e.Key == Windows.System.VirtualKey.Left
            ? -ScanWorkbenchPreviewLayout.KeyboardResizeDelta
            : ScanWorkbenchPreviewLayout.KeyboardResizeDelta;
        ResizeWidePreviewSplit(-delta);
        e.Handled = true;
    }

    private void ResizeWidePreviewSplit(double editorDelta)
    {
        if (PreviewSplitter.Visibility != Visibility.Visible)
            return;

        var split = ScanWorkbenchPreviewLayout.ResizeWideImageSplit(new ScanWorkbenchPreviewResizeInput(
            ScanDebugRootGrid.ActualWidth - WorkbenchValidationReviewColumn.ActualWidth,
            _workbenchPreviewEditorRatio, editorDelta,
            HasImage: HasValidPreviewFrame()));
        _workbenchPreviewEditorRatio = split.EditorRatio;
        UpdateWorkbenchPreviewLayout();
    }

    private bool IsWorkbenchSectionUiReady()
        => WorkbenchTaskSelectorBar is not null
            && WorkbenchTaskComboBox is not null
            && WorkbenchEditorColumn is not null
            && WorkbenchEditorColumnContent is not null
            && WorkbenchPreviewSeparatorColumn is not null
            && WorkbenchPreviewColumn is not null
            && WorkbenchEditorRow is not null
            && WorkbenchPreviewColumnContent is not null
            && WorkbenchIdentityGrid is not null
            && WorkbenchTitleTextBlock is not null
            && WorkbenchProfileSummaryGrid is not null
            && SamplingTaskButton is not null
            && FocusTaskButton is not null
            && MotionTaskButton is not null
            && PreviewToggleButton is not null
            && BackToEditorButton is not null
            && PreviewSplitter is not null
            && ChannelCalibrationSection is not null
            && LiveCalibrationSection is not null
            && MotionTaskSection is not null;

    private int GetWorkbenchSectionSelectorIndex(SelectorBar selectorBar, SelectorBarItem? selectedItem)
    {
        for (var index = 0; index < selectorBar.Items.Count; index++)
        {
            if (ReferenceEquals(selectorBar.Items[index], selectedItem))
                return index;
        }

        return -1;
    }

    private void ResetPreviewInteractionForTask(int index)
    {
        CancelPreviewVisualInteraction();
        ViewModel.SetPreviewRoiOwner(index switch
        {
            2 => ScanRoiOperationOwner.AdcCalibration,
            3 => ScanRoiOperationOwner.AutoFocus,
            _ => null
        });
    }

    private void SetActiveWorkbenchSection(int index)
    {
        if (!WorkbenchTaskSectionIndices.Contains(index))
        {
            SynchronizeWorkbenchSectionSelectors(_activeWorkbenchSectionIndex);
            return;
        }

        if (_activeWorkbenchSectionIndex != index)
            CancelIssueTargetFocus();
        if (index != 2)
        {
            CloseCandidateReview(returnFocus: false);
            ViewModel.CancelPendingCalibrationChannelSelection();
        }

        if (_activeWorkbenchSectionIndex != index)
        {
            if (_activeWorkbenchSectionIndex == 3)
                CancelManualFocusInteraction();
            ResetPreviewInteractionForTask(index);
        }

        _activeWorkbenchSectionIndex = index;
        _isNarrowPreviewOpen = false;
        _isSynchronizingWorkbenchSection = true;
        try
        {
            ExposureTaskSection.Visibility = ToVisibility(index == 1);
            ChannelCalibrationSection.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            LiveCalibrationSection.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
            MotionTaskSection.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;
            if (index == 2 && string.IsNullOrWhiteSpace(ViewModel.SelectedCalibrationChannel))
                _ = ViewModel.TrySelectCalibrationChannelAsync(ViewModel.CalibrationChannelOptions[0]);
            if (index == 5)
            {
                using (ViewModel.BeginMotionInputBindingInitialization())
                {
                    FindName("MotionContent");
                }
                SelectMotorAxis(_selectedMotorAxis);
                EnqueueForCurrentActivation(AlignMotionUnitHeaders);
            }
            SynchronizeWorkbenchSectionSelectors(index);
            UpdateWorkbenchPreviewLayout();

        }
        finally
        {
            _isSynchronizingWorkbenchSection = false;
        }
    }

    private void SynchronizeWorkbenchSectionSelectors(int index)
    {
        var selectedTaskIndex = Array.IndexOf(WorkbenchTaskSectionIndices, index);
        if (selectedTaskIndex < 0)
            return;
        var selectedTask = WorkbenchTaskSelectorBar.Items[selectedTaskIndex];
        if (!ReferenceEquals(WorkbenchTaskSelectorBar.SelectedItem, selectedTask))
            WorkbenchTaskSelectorBar.SelectedItem = selectedTask;
        if (WorkbenchTaskComboBox.SelectedIndex != selectedTaskIndex)
            WorkbenchTaskComboBox.SelectedIndex = selectedTaskIndex;
    }

    private void InitializeCurrentCalibrationIlluminationEditor()
    {
        CurrentCalibrationIlluminationWorkModeComboBox.ItemsSource = ViewModel.CurrentCalibrationIlluminationWorkModeOptions;
        RefreshCurrentCalibrationIlluminationEditor();
    }

    private async void WhiteLightSourceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WhiteLightSourceComboBox.SelectedItem is WhiteLightSourceOption option)
            await ViewModel.ChangeWhiteLightSourceAsync(option.Source);
    }

    private void RefreshCurrentCalibrationIlluminationEditor()
    {
        _isUpdatingCurrentCalibrationIlluminationEditor = true;
        try
        {
            var isEnabled = ViewModel.HasCurrentCalibrationIlluminationChannel;
            CurrentCalibrationIlluminationLevelTextBox.IsEnabled = isEnabled;
            CurrentCalibrationIlluminationPulseClockTextBox.IsEnabled = isEnabled;
            CurrentCalibrationIlluminationWorkModeComboBox.IsEnabled = isEnabled;
            SetTextBoxText(CurrentCalibrationIlluminationLevelTextBox, ViewModel.CurrentCalibrationIlluminationLevel);
            SetTextBoxText(CurrentCalibrationIlluminationPulseClockTextBox, ViewModel.CurrentCalibrationIlluminationPulseClock);
            CurrentCalibrationIlluminationWorkModeComboBox.SelectedItem = ViewModel.CurrentCalibrationIlluminationWorkMode;
        }
        finally
        {
            _isUpdatingCurrentCalibrationIlluminationEditor = false;
        }
    }

    private static void SetTextBoxText(TextBox textBox, string value)
    {
        if (!string.Equals(textBox.Text, value, StringComparison.Ordinal))
            textBox.Text = value;
    }

    private void CurrentCalibrationIlluminationLevelTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isUpdatingCurrentCalibrationIlluminationEditor)
            ViewModel.CurrentCalibrationIlluminationLevel = CurrentCalibrationIlluminationLevelTextBox.Text;
    }

    private void CurrentCalibrationIlluminationPulseClockTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isUpdatingCurrentCalibrationIlluminationEditor)
            ViewModel.CurrentCalibrationIlluminationPulseClock = CurrentCalibrationIlluminationPulseClockTextBox.Text;
    }

    private void CurrentCalibrationIlluminationWorkModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUpdatingCurrentCalibrationIlluminationEditor && CurrentCalibrationIlluminationWorkModeComboBox.SelectedItem is string workMode)
            ViewModel.CurrentCalibrationIlluminationWorkMode = workMode;
    }

    private void PreviewToolsFlyout_Opening(object sender, object e)
    {
        ConfigureLocalFlyoutBounds(PreviewToolsFlyout, PreviewToolsScrollViewer, PreviewToolsContent, 380);
        if (PreviewToolsSelectorBar.SelectedItem is not { IsEnabled: true })
            PreviewToolsSelectorBar.SelectedItem = PreviewDisplayToolsButton;
    }

    private void PreviewToolsSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is not { } selected || ObservationCompareContent is null)
            return;

        PreviewDisplayToolsContent.Visibility = ToVisibility(selected == PreviewDisplayToolsButton);
        OverlayToolsContent.Visibility = ToVisibility(selected == OverlayToolsButton);
        ObservationSelectionContent.Visibility = ToVisibility(selected == ObservationSelectionButton);
        ObservationCompareContent.Visibility = ToVisibility(selected == ObservationCompareButton);
        PreviewToolsScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void ObservationDragButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { IsChecked: true })
            PreviewToolsFlyout.Hide();
    }

    private void ObservationCopyRangeButton_Click(object sender, RoutedEventArgs e)
        => PreviewToolsFlyout.Hide();

    private void WorkbenchDataExportFlyout_Opening(object sender, object e)
        => ConfigureLocalFlyoutBounds(WorkbenchDataExportFlyout, WorkbenchDataExportScrollViewer, WorkbenchDataExportContent, 340);

    private void ConfigureLocalFlyoutBounds(Flyout flyout, ScrollViewer scrollViewer, FrameworkElement content, double targetFlyoutWidth)
    {
        const double edgePadding = 24;
        var rootSize = XamlRoot?.Size ?? new Size(targetFlyoutWidth, 520);
        var width = Math.Max(0, Math.Min(targetFlyoutWidth, rootSize.Width - edgePadding));
        var height = Math.Max(0, rootSize.Height - edgePadding);

        var boundedPresenterStyle = new Style(typeof(FlyoutPresenter))
        {
            BasedOn = (Style)Resources["ScanDebugLocalFlyoutPresenterBaseStyle"]
        };
        boundedPresenterStyle.Setters.Add(new Setter(FrameworkElement.WidthProperty, width));
        boundedPresenterStyle.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, width));
        boundedPresenterStyle.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, height));
        flyout.FlyoutPresenterStyle = boundedPresenterStyle;

        // The presenter can already exist on the first Opening callback. Reserve
        // its 12-DIP padding and one-DIP border so the tabs keep a stable width.
        scrollViewer.Width = Math.Max(0, width - 26);
        scrollViewer.MaxHeight = Math.Max(0, height - 26);
        content.ClearValue(FrameworkElement.WidthProperty);
        content.ClearValue(FrameworkElement.MaxWidthProperty);
    }

    private async void OnLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
#if PRISM_VISUAL_QA
        if (App.IsShuttingDown)
            return;
#endif
        if (_isPageActive)
            return;

        _isPageActive = true;
        var activationEpoch = ++_activationEpoch;
        var pageOwner = ViewModel.ReservePageActivation();
        var totalStopwatch = Stopwatch.StartNew();
        var stepStopwatch = Stopwatch.StartNew();
#if PRISM_VISUAL_QA
        try
        {
            await PrismVisualQaCaptureService.DrainActiveAsync();
        }
        catch (Exception ex)
        {
            Debugger.Log(0, "VisualQaCapture", $"Page load capture drain failed: {ex}\n");
        }
#endif
        if (!IsCurrentActivation(activationEpoch) || !ViewModel.IsCurrentPageOwner(pageOwner))
            return;

        SubscribeViewModelEvents();
        _workbenchNavigationReady.TrySetResult(null);
        UpdateWorkbenchReviewEntry();
        NavigationTimingLogger.Write($"ScanDebugPage.Loaded SubscribeViewModelEvents={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        if (!ViewModel.AttachRuntimeBindingsForPage(pageOwner))
            return;
        _pageActivationOwner = pageOwner;
        ResetPreviewInteractionForTask(_activeWorkbenchSectionIndex);
        NavigationTimingLogger.Write($"ScanDebugPage.Loaded AttachRuntimeBindings={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        App.MainWindow.Activated -= MainWindow_Activated;
        App.MainWindow.Activated += MainWindow_Activated;

        stepStopwatch.Restart();
        await ViewModel.RefreshDeviceSettingsBindingsAsync();
        if (!IsCurrentActivation(activationEpoch) || !ViewModel.IsCurrentPageOwner(pageOwner))
            return;

        NavigationTimingLogger.Write($"ScanDebugPage.Loaded RefreshDeviceSettingsBindingsAsync={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        if (_pendingScanProfileEdit is { } editRequest)
        {
            _pendingScanProfileEdit = null;
            await ViewModel.EditLoadedScanProfileAsync(editRequest);
            if (!IsCurrentActivation(activationEpoch) || !ViewModel.IsCurrentPageOwner(pageOwner))
                return;
        }

        stepStopwatch.Restart();
        InitializeZoomScaleComboBox();
        StabilizePreviewToggleWidth();
        NavigationTimingLogger.Write($"ScanDebugPage.Loaded InitializeZoomScaleComboBox={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        RefreshPreviewLayout();
        NavigationTimingLogger.Write($"ScanDebugPage.Loaded RefreshPreviewLayout={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

#if PRISM_VISUAL_QA
        PrismVisualQaPendingCalibrationHook.ApplyPageState(this, SetActiveWorkbenchSection);
#endif

        totalStopwatch.Stop();
        NavigationTimingLogger.Write($"ScanDebugPage.Loaded total={totalStopwatch.Elapsed.TotalMilliseconds:0.0} ms");
    }

    private async void OnUnloaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        _isCancelingTrialRowsEdit = false;
        if (!_isPageActive)
            return;

        if (_pageActivationOwner is { } owner && ViewModel.IsCurrentPageOwner(owner))
        {
            CancelManualFocusInteraction();
            ViewModel.SetPreviewRoiOwner(null);
        }
        _isPageActive = false;
        RetireWorkbenchNavigationReady();
        CloseCandidateReview(returnFocus: false);
        var unloadEpoch = ++_activationEpoch;

        CancelIssueTargetFocus();
        ViewModel.CancelPendingCalibrationChannelSelection();
        var pageOwner = _pageActivationOwner;
        ViewModel.InvalidatePageActivation(pageOwner);
        _dialogLifetime.Retire(this, unloadEpoch - 1);
        var totalStopwatch = Stopwatch.StartNew();
        var stepStopwatch = Stopwatch.StartNew();
        App.MainWindow.Activated -= MainWindow_Activated;
        CancelPreviewVisualInteraction();
#if PRISM_VISUAL_QA
        try
        {
            await PrismVisualQaCaptureService.StopAsync(this);
        }
        catch (Exception ex)
        {
            Debugger.Log(0, "VisualQaCapture", $"Page unload capture drain failed: {ex}\n");
        }
#endif
        if (_isPageActive || unloadEpoch != _activationEpoch)
            return;

        UnsubscribeViewModelEvents();
        NavigationTimingLogger.Write($"ScanDebugPage.Unloaded UnsubscribeViewModelEvents={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        if (pageOwner is not null)
            await ViewModel.DeactivateForPageAsync(pageOwner);
        NavigationTimingLogger.Write($"ScanDebugPage.Unloaded DeactivateAsync={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        if (_isPageActive || unloadEpoch != _activationEpoch)
            return;

        _pageActivationOwner = null;
        stepStopwatch.Restart();
        DisposePreviewBitmap();
        NavigationTimingLogger.Write($"ScanDebugPage.Unloaded DisposePreviewBitmap={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        totalStopwatch.Stop();
        NavigationTimingLogger.Write($"ScanDebugPage.Unloaded total={totalStopwatch.Elapsed.TotalMilliseconds:0.0} ms");
    }

    private bool IsCurrentActivation(int activationEpoch)
    {
#if PRISM_VISUAL_QA
        return !App.IsShuttingDown && _isPageActive && activationEpoch == _activationEpoch;
#else
        return _isPageActive && activationEpoch == _activationEpoch;
#endif
    }

    private void EnqueueForCurrentActivation(Action action)
    {
        var activationEpoch = _activationEpoch;
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            if (IsCurrentActivation(activationEpoch))
                action();
        });
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            CancelManualFocusInteraction();
            CancelPreviewVisualInteraction();
        }
    }

    private void SubscribeViewModelEvents()
    {
        if (_areViewModelEventsSubscribed)
            return;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.RoiIssueNavigationRequested += OnRoiIssueNavigationRequested;
        ViewModel.CurrentFilmProfileIssueNavigationRequested += OnCurrentFilmProfileIssueNavigationRequested;
        _areViewModelEventsSubscribed = true;
    }

    private void UnsubscribeViewModelEvents()
    {
        if (!_areViewModelEventsSubscribed)
            return;

        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.RoiIssueNavigationRequested -= OnRoiIssueNavigationRequested;
        ViewModel.CurrentFilmProfileIssueNavigationRequested -= OnCurrentFilmProfileIssueNavigationRequested;
        _areViewModelEventsSubscribed = false;
    }

    private void OnFilmProfileValidationReviewRequested(object? sender, EventArgs e)
        => EnqueueForCurrentActivation(ShowFilmProfileReview);

    private void OnCurrentFilmProfileIssueNavigationRequested(ScanFilmProfileIssueNavigationRequest request)
    {
        if (App.MainWindow.Content is ShellPage
            && request.EditorTarget == ScanFilmProfileIssueEditorTarget.ChannelParameters
            && ViewModel.CurrentFilmProfileValidationIssues.Any(issue => issue.FieldPath == request.FieldPath
                && FilmProfileValidationTextPresenter.IsSystemClockInputIssue(issue)))
            return;

        if (!TryResolveCurrentFilmProfileNavigationTarget(request, out var sectionIndex, out var scroller, out var target))
            return;

        FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;

        CloseCandidateReview(returnFocus: false);
        _isNarrowPreviewOpen = false;
        SetActiveWorkbenchSection(sectionIndex);
        BeginIssueTargetFocus(sectionIndex, scroller, target, request.ChannelRole, requireCurrentProfileValidation: true);
    }

    private bool IsCurrentFilmProfileNavigationStillValid()
        => _areViewModelEventsSubscribed
            && IsLoaded
            && ViewModel.FilmProfileImportResultReviewVisibility != Visibility.Visible;

    private void BeginIssueTargetFocus(int sectionIndex, ScrollViewer scroller, Control target,
        string? channelRole = null,
        bool requireCurrentProfileValidation = false)
    {
        CancelIssueTargetFocus();
        var requestVersion = _issueTargetFocusRequestVersion;
        var activationEpoch = _activationEpoch;
        _issueTargetExpectedFocus = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        _issueTargetLayoutHandler = (_, _) => TryCompleteIssueTargetFocus(requestVersion, activationEpoch,
            sectionIndex, channelRole, scroller, requireCurrentProfileValidation);
        _issueTargetFocusControl = target;
        target.LayoutUpdated += _issueTargetLayoutHandler;
        _issueTargetViewport = scroller;
        _issueTargetViewChangedHandler = (_, _) => TryCompleteIssueTargetFocus(requestVersion, activationEpoch,
            sectionIndex, channelRole, scroller, requireCurrentProfileValidation);
        _issueTargetViewport.ViewChanged += _issueTargetViewChangedHandler;
        EnqueueForCurrentActivation(() => TryCompleteIssueTargetFocus(requestVersion, activationEpoch,
            sectionIndex, channelRole, scroller, requireCurrentProfileValidation));
    }

    private void TryCompleteIssueTargetFocus(int requestVersion, int activationEpoch, int sectionIndex,
        string? channelRole, ScrollViewer scroller,
        bool requireCurrentProfileValidation)
    {
        if (requestVersion != _issueTargetFocusRequestVersion)
            return;

        if (!IsCurrentActivation(activationEpoch) || !IsLoaded || sectionIndex != _activeWorkbenchSectionIndex
            || sectionIndex == 2 && ChannelCalibrationScrollViewer.Visibility != Visibility.Visible
            || requireCurrentProfileValidation && !IsCurrentFilmProfileNavigationStillValid()
            || channelRole is not null && !string.Equals(channelRole, ViewModel.SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
        {
            CancelIssueTargetFocus();
            return;
        }

        var target = _issueTargetFocusControl;
        if (XamlRoot is not { } root)
            return;
        var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
        if (focused is not null && !ReferenceEquals(focused, _issueTargetExpectedFocus)
            && !ReferenceEquals(focused, target) && IsVisibleInTree(focused))
        {
            CancelIssueTargetFocus();
            return;
        }

        if (target is null || !target.IsLoaded || !IsVisibleInTree(target)
            || target.ActualWidth <= 0 || target.ActualHeight <= 0)
            return;
        var viewport = scroller;
        if (!IsControlFullyVisible(target, viewport))
        {
            // Center the editor in its actual viewport before transferring focus.
            var targetTop = target.TransformToVisual(viewport).TransformPoint(default).Y;
            var viewportHeight = viewport.ViewportHeight > 0 ? viewport.ViewportHeight : viewport.ActualHeight;
            if (double.IsFinite(targetTop) && viewportHeight > 0)
            {
                var offset = Math.Clamp(viewport.VerticalOffset + targetTop
                    - Math.Max(0, (viewportHeight - target.ActualHeight) / 2), 0, viewport.ScrollableHeight);
                if (Math.Abs(offset - viewport.VerticalOffset) > 0.5)
                    viewport.ChangeView(null, offset, null, true);
            }
            if (!_issueTargetBringIntoViewRequested)
            {
                _issueTargetBringIntoViewRequested = true;
                target.StartBringIntoView(new BringIntoViewOptions
                {
                    AnimationDesired = false,
                    VerticalAlignmentRatio = 0.5
                });
            }
            return;
        }

        if (!target.Focus(FocusState.Programmatic)
            || !ReferenceEquals(FocusManager.GetFocusedElement(root), target))
            return;

        if (target is TextBox textBox)
            textBox.SelectAll();
        CancelIssueTargetFocus();
    }

    private void CancelIssueTargetFocus()
    {
        _issueTargetFocusRequestVersion++;
        if (_issueTargetFocusControl is not null && _issueTargetLayoutHandler is not null)
            _issueTargetFocusControl.LayoutUpdated -= _issueTargetLayoutHandler;
        if (_issueTargetViewport is not null && _issueTargetViewChangedHandler is not null)
            _issueTargetViewport.ViewChanged -= _issueTargetViewChangedHandler;
        _issueTargetFocusControl = null;
        _issueTargetLayoutHandler = null;
        _issueTargetViewport = null;
        _issueTargetViewChangedHandler = null;
        _issueTargetExpectedFocus = null;
        _issueTargetBringIntoViewRequested = false;
    }

    private bool TryResolveCurrentFilmProfileNavigationTarget(ScanFilmProfileIssueNavigationRequest request, out int sectionIndex, out ScrollViewer scroller, out Control target)
    {
        sectionIndex = 2;
        scroller = ChannelCalibrationScrollViewer;
        if (request.EditorTarget is ScanFilmProfileIssueEditorTarget.Illumination
            or ScanFilmProfileIssueEditorTarget.ChannelStatus or ScanFilmProfileIssueEditorTarget.ChannelParameters)
        {
            sectionIndex = 1;
            scroller = ExposureScrollViewer;
        }
        Control? targetCandidate = request.EditorTarget switch
        {
            ScanFilmProfileIssueEditorTarget.Illumination => CurrentCalibrationIlluminationLevelTextBox,
            ScanFilmProfileIssueEditorTarget.ChannelStatus => ExposureMicrosecondsTextBox,
            ScanFilmProfileIssueEditorTarget.ChannelParameters => ResolveChannelParameterIssueTarget(request.FieldPath),
            ScanFilmProfileIssueEditorTarget.ChannelRoiSettings => AdcRoiStartTextBox,
            _ => null!
        };

        target = targetCandidate!;
        return target is not null;
    }

    private Control ResolveChannelParameterIssueTarget(string fieldPath)
    {
        var issue = ViewModel.CurrentFilmProfileValidationIssueDisplays
            .FirstOrDefault(display => string.Equals(display.FieldPath, fieldPath, StringComparison.Ordinal))?.Issue;
        var isAdc2 = issue?.MessageArguments.ElementAtOrDefault(1) == "ADC2";
        return issue?.MessageKey switch
        {
            "FilmProfile.Validation.AdcOffsetInputInvalid" or "FilmProfile.Validation.AdcOffsetInputMissing" => isAdc2 ? Adc2OffsetTextBox : Adc1OffsetTextBox,
            "FilmProfile.Validation.AdcGainInputInvalid" or "FilmProfile.Validation.AdcGainInputMissing" => isAdc2 ? Adc2GainTextBox : Adc1GainTextBox,
            _ => ExposureMicrosecondsTextBox
        };
    }

    private void OnRoiIssueNavigationRequested(ScanRoiIssueNavigationRequest request)
    {
        if (!TryResolveRoiNavigationTarget(request, out var sectionIndex, out var scroller, out var target))
            return;

        CloseCandidateReview(returnFocus: false);
        SetActiveWorkbenchSection(sectionIndex);
        if (request.Target == ScanRoiEditorTarget.ImageReferenceColumn)
            OpticalReferenceDetails.IsExpanded = true;
        BeginIssueTargetFocus(sectionIndex, scroller, target,
            sectionIndex == 2 ? ViewModel.SelectedCalibrationChannel : null);
    }

    private bool TryResolveRoiNavigationTarget(ScanRoiIssueNavigationRequest request, out int sectionIndex, out ScrollViewer scroller, out Control target)
    {
        sectionIndex = -1;
        scroller = null!;
        target = null!;

        switch (request.Target)
        {
            case ScanRoiEditorTarget.AdcEffective:
            case ScanRoiEditorTarget.AdcShield:
                sectionIndex = 2;
                scroller = ChannelCalibrationScrollViewer;
                target = request.Target == ScanRoiEditorTarget.AdcShield ? AdcShieldRoiStartTextBox : AdcRoiStartTextBox;
                return true;
            case ScanRoiEditorTarget.FocusOverall:
            case ScanRoiEditorTarget.FocusLeft:
            case ScanRoiEditorTarget.FocusRight:
                sectionIndex = 3;
                scroller = LiveCalibrationScrollViewer;
                target = FocusRoiStartTextBox;
                return true;
            case ScanRoiEditorTarget.ImageReferenceColumn:
                sectionIndex = 1;
                scroller = ExposureScrollViewer;
                target = ReferenceColumnSampleStartTextBox;
                return true;
            default:
                return false;
        }
    }

    private void PreviewCanvasControl_CreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
    {
        sender.Invalidate();
    }

    private void RawSignalCanvasControl_CreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
        => sender.Invalidate();

    private const int HistogramMinimumHeight = 220;

    private Visibility RawStatusVisibility(string status, string hint, bool canSelect)
        => canSelect && status == hint ? Visibility.Collapsed : Visibility.Visible;

    private void RawSignalCanvasControl_SizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        if (RawHistogramAxisHint is not null)
            RawHistogramAxisHint.Visibility = ToVisibility(e.NewSize.Height >= HistogramMinimumHeight);
        RawSignalCanvasControl.Invalidate();
    }

    private void RawSignalCanvasControl_ActualThemeChanged(FrameworkElement sender, object args)
        => RawSignalCanvasControl.Invalidate();

    private void RawSignalCanvasControl_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var result = ViewModel.ObservationRawSignalResult;
        if (result is null || RawSignalProfileScrollViewer.Visibility != Visibility.Visible)
            return;

        var width = (float)sender.ActualWidth;
        var height = (float)sender.ActualHeight;
        const float plotLeft = 62;
        const float plotTop = 16;
        const float plotRightInset = 16;
        const float plotBottomInset = 28;
        const float plotGap = 24;
        var plotRight = width - plotRightInset;
        var plotWidth = plotRight - plotLeft;
        var showHistogram = height >= HistogramMinimumHeight;
        var availableHeight = height - plotTop - plotBottomInset - (showHistogram ? plotGap : 0);
        if (plotWidth < 1 || availableHeight < 1)
            return;

        var profileBottom = plotTop + availableHeight * (showHistogram ? 2f / 3f : 1f);
        var histogramTop = profileBottom + plotGap;
        var histogramBottom = height - plotBottomInset;
        var profileColor = ((SolidColorBrush)RawSignalProfileSwatch.Foreground).Color;
        var histogramColor = ((SolidColorBrush)RawSignalHistogramSwatch.Foreground).Color;
        var axisColor = ((SolidColorBrush)RawSignalAxisSwatch.Foreground).Color;
        var gridColor = ((SolidColorBrush)RawSignalGridSwatch.Foreground).Color;
        var drawing = args.DrawingSession;

        drawing.DrawLine(plotLeft, plotTop, plotRight, plotTop, gridColor);
        drawing.DrawLine(plotLeft, profileBottom, plotRight, profileBottom, axisColor);
        drawing.DrawLine(plotLeft, plotTop, plotLeft, profileBottom, axisColor);
        drawing.DrawText("65535", 0, plotTop, axisColor);
        drawing.DrawText("0", 24, profileBottom - 16, axisColor);

        var profile = result.Profile;
        if (profile.Count > 0)
        {
            var columnSpan = Math.Max(1, profile[^1].Column - profile[0].Column);
            var buckets = ScanRawSignalAnalyzer.ReduceProfile(profile, Math.Min(profile.Count, Math.Max(1, (int)plotWidth)));
            if (buckets.Count == profile.Count)
            {
                ScanRawProfileSample? previous = null;
                foreach (var bucket in buckets)
                {
                    var current = bucket.Minimum;
                    var x = plotLeft + (current.Column - profile[0].Column) * plotWidth / columnSpan;
                    var y = profileBottom - current.Value * (profileBottom - plotTop) / ushort.MaxValue;
                    if (previous is { } last)
                    {
                        var previousX = plotLeft + (last.Column - profile[0].Column) * plotWidth / columnSpan;
                        var previousY = profileBottom - last.Value * (profileBottom - plotTop) / ushort.MaxValue;
                        drawing.DrawLine(previousX, previousY, x, y, profileColor, 2);
                    }
                    else
                    {
                        drawing.FillCircle(x, y, 2, profileColor);
                    }
                    previous = current;
                }
            }
            else
            {
                foreach (var bucket in buckets)
                {
                    var column = bucket.Minimum.Column / 2.0 + bucket.Maximum.Column / 2.0;
                    var x = plotLeft + (float)((column - profile[0].Column) * plotWidth / columnSpan);
                    var minimumY = profileBottom - bucket.Minimum.Value * (profileBottom - plotTop) / ushort.MaxValue;
                    var maximumY = profileBottom - bucket.Maximum.Value * (profileBottom - plotTop) / ushort.MaxValue;
                    if (bucket.Minimum.Value == bucket.Maximum.Value)
                        drawing.FillCircle(x, minimumY, 1, profileColor);
                    else
                        drawing.DrawLine(x, minimumY, x, maximumY, profileColor, 2);
                }
            }

            drawing.DrawText(profile[0].Column.ToString(), plotLeft, profileBottom + 4, axisColor);
            drawing.DrawText(profile[^1].Column.ToString(), plotRight - 40, profileBottom + 4, axisColor);
        }

        // A short viewport prioritizes the line profile; do not overlap two sets of axes.
        if (!showHistogram)
            return;

        drawing.DrawLine(plotLeft, histogramBottom, plotRight, histogramBottom, axisColor);
        drawing.DrawLine(plotLeft, histogramTop, plotLeft, histogramBottom, axisColor);
        var maximumCount = result.Histogram.Max();
        if (maximumCount > 0)
        {
            var barWidth = plotWidth / result.Histogram.Count;
            for (var bin = 0; bin < result.Histogram.Count; bin++)
            {
                var count = result.Histogram[bin];
                if (count == 0)
                    continue;

                var barHeight = (float)(count / (double)maximumCount * (histogramBottom - histogramTop));
                drawing.FillRectangle(plotLeft + bin * barWidth, histogramBottom - barHeight,
                    barWidth, barHeight, histogramColor);
            }
        }

        drawing.DrawText("0", plotLeft, histogramBottom + 4, axisColor);
        drawing.DrawText(ushort.MaxValue.ToString(), plotRight - 40, histogramBottom + 4, axisColor);
    }

    private void PreviewCanvasControl_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var frame = ViewModel.ObservationFrame;
        if (frame is null || !EnsurePreviewBitmap(sender, frame))
            return;

        if (ViewModel.IsObservationInverted)
        {
            using var effect = new Microsoft.Graphics.Canvas.Effects.InvertEffect { Source = _previewBitmap };
            args.DrawingSession.DrawImage(effect);
        }
        else
            args.DrawingSession.DrawImage(_previewBitmap);
    }

    private ScanPreviewFrame? _previewBitmapFrame;

    private bool EnsurePreviewBitmap(CanvasControl resourceCreator, ScanPreviewFrame frame)
    {
        if (frame.PixelFormat != ScanPreviewPixelFormat.Bgra8 || frame.Width <= 0 || frame.Height <= 0)
            return false;

        if (_previewBitmap is not null
            && ReferenceEquals(_previewBitmapFrame, frame)
            && _previewBitmapVersion == frame.Version
            && _previewBitmapWidth == frame.Width
            && _previewBitmapHeight == frame.Height)
        {
            return true;
        }

        DisposePreviewBitmap();
        var pixels = GetCanvasPixels(frame);
        _previewBitmap = CanvasBitmap.CreateFromBytes(resourceCreator, pixels, frame.Width, frame.Height, DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Premultiplied);
        _previewBitmapFrame = frame;
        _previewBitmapVersion = frame.Version;
        _previewBitmapWidth = frame.Width;
        _previewBitmapHeight = frame.Height;
        return true;
    }

    private static byte[] GetCanvasPixels(ScanPreviewFrame frame)
    {
        var rowBytes = frame.Width * 4;
        if (frame.StrideBytes == rowBytes)
            return frame.Pixels;

        var pixels = new byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++)
            Buffer.BlockCopy(frame.Pixels, y * frame.StrideBytes, pixels, y * rowBytes, rowBytes);

        return pixels;
    }

    private void DisposePreviewBitmap()
    {
        _previewBitmap?.Dispose();
        _previewBitmap = null;
        _previewBitmapFrame = null;
        _previewBitmapVersion = -1;
        _previewBitmapWidth = -1;
        _previewBitmapHeight = -1;
    }

    private async void OnCalibrationPromptRequested(object? sender, ScanCalibrationPromptRequest e)
    {
        try
        {
            await ShowPageDialogAsync(() => new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = e.Prompt.Title,
                Content = e.Prompt.Content,
                PrimaryButtonText = e.Prompt.PrimaryButtonText,
                CloseButtonText = e.Prompt.CloseButtonText,
                DefaultButton = ContentDialogButton.Primary
            }, e.HostCancellationToken,
                result => e.CompletionSource.TrySetResult(result == ContentDialogResult.Primary),
                () => e.CompletionSource.TrySetResult(false),
                ex => e.CompletionSource.TrySetException(ex));
        }
        catch (Exception ex)
        {
            e.CompletionSource.TrySetException(ex);
        }
    }

    private async void OnFilmProfileDiscardConfirmationRequested(object? sender, ScanFilmProfileDiscardConfirmationRequest e)
    {
        try
        {
            await ShowPageDialogAsync(() => new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = e.TitleResourceKey.GetLocalized(),
                Content = e.MessageResourceKey.GetLocalized(),
                PrimaryButtonText = e.PrimaryButtonResourceKey.GetLocalized(),
                CloseButtonText = e.CloseButtonResourceKey.GetLocalized(),
                DefaultButton = ContentDialogButton.Close
            }, e.HostCancellationToken,
                result => e.CompletionSource.TrySetResult(result == ContentDialogResult.Primary),
                () => e.CompletionSource.TrySetResult(false),
                ex => e.CompletionSource.TrySetException(ex));
        }
        catch (Exception ex)
        {
            e.CompletionSource.TrySetException(ex);
        }
    }

    private async void OnNoticeRequested(object? sender, ScanNoticeRequest e)
    {
        try
        {
            Action completeOnPageRetirement = () => e.CompletionSource.TrySetResult();
            await ShowPageDialogAsync(() => new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = e.Title,
                Content = e.Content,
                CloseButtonText = e.CloseButtonText,
                DefaultButton = ContentDialogButton.Close
            }, e.HostCancellationToken,
                _ => e.CompletionSource.TrySetResult(),
                () =>
                {
                    if (e.HostCancellationToken.IsCancellationRequested)
                        e.CompletionSource.TrySetCanceled(e.HostCancellationToken);
                    else
                        completeOnPageRetirement();
                },
                ex => e.CompletionSource.TrySetException(ex));
        }
        catch (Exception ex)
        {
            e.CompletionSource.TrySetException(ex);
        }
    }

    private Task ShowPageDialogAsync(
        Func<ContentDialog> createDialog,
        CancellationToken hostCancellationToken,
        Action<ContentDialogResult> complete,
        Action retire,
        Action<Exception> fault)
    {
        var activationEpoch = _activationEpoch;
        var pageOwner = _pageActivationOwner;
        if (pageOwner is null || !IsCurrentActivation(activationEpoch)
            || !ViewModel.IsCurrentPageOwner(pageOwner) || hostCancellationToken.IsCancellationRequested)
        {
            retire();
            return Task.CompletedTask;
        }

        var dialog = createDialog();
        var dispatcher = DispatcherQueue;
        var lease = _dialogLifetime.TryAcquire(this, activationEpoch, showStarted =>
        {
            retire();
            if (!showStarted)
                return;

            try
            {
                if (!dispatcher.TryEnqueue(() =>
                {
                    try
                    {
                        dialog.Hide();
                    }
                    catch (Exception ex)
                    {
                        _logger.TryLog(PrismLogLevel.Warning, "ScanDebug.Dialog", "Dialog hide failed.", ex);
                    }
                }))
                {
                    _logger.TryLog(PrismLogLevel.Warning, "ScanDebug.Dialog", "Dialog hide dispatch was rejected.");
                }
            }
            catch (Exception ex)
            {
                _logger.TryLog(PrismLogLevel.Warning, "ScanDebug.Dialog", "Dialog hide dispatch failed.", ex);
            }
        });
        if (lease is null)
        {
            retire();
            return Task.CompletedTask;
        }

        return lease.RunAsync(hostCancellationToken,
            () => IsCurrentActivation(activationEpoch)
                && ReferenceEquals(_pageActivationOwner, pageOwner)
                && ViewModel.IsCurrentPageOwner(pageOwner),
            async () => await dialog.ShowAsync(), complete, fault);
    }

    private void WorkbenchFeedbackFlyout_Closed(object sender, object args)
    {
        // The final acknowledgment removes the flyout's anchor from the header.
        if (ViewModel.OperationNotices.Count == 0)
            EnqueueForCurrentActivation(() => PreviewToggleButton.Focus(FocusState.Programmatic));
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScanDebugViewModel.ObservationFrame)
            or nameof(ScanDebugViewModel.IsObservationLive)
            or nameof(ScanDebugViewModel.IsWaterfallEnabled)
            or nameof(ScanDebugViewModel.IsWaterfallCompressedEnabled))
            ViewModel.NotifyRawSignalSelectionChanged();
        if (e.PropertyName is nameof(ScanDebugViewModel.RawSignalDisplayRowInput)
            or nameof(ScanDebugViewModel.RawSignalPositionText)
            or nameof(ScanDebugViewModel.CanSelectRawSignalRowFromPreview))
            EnqueueForCurrentActivation(DrawRoiOverlays);
        if (e.PropertyName is nameof(ScanDebugViewModel.SysClockMhz)
            or nameof(ScanDebugViewModel.ChannelClockValidationMessage)
            or nameof(ScanDebugViewModel.ChannelParameterValidationMessage)
            or nameof(ScanDebugViewModel.DeviceClockDisplay)
            or nameof(ScanDebugViewModel.ClockDraftStatusText))
            ViewModel.NotifyCompactClockPresentation();
        if (e.PropertyName is nameof(ScanDebugViewModel.Motor1RoleText)
            or nameof(ScanDebugViewModel.Motor2RoleText)
            or nameof(ScanDebugViewModel.Motor3RoleText))
            EnqueueForCurrentActivation(UpdateMotorAxisLabels);

        if (e.PropertyName is nameof(ScanDebugViewModel.RunPresentationText)
            or nameof(ScanDebugViewModel.WorkbenchDeviceStatusText)
            or nameof(ScanDebugViewModel.WorkbenchParameterStatusText)
            or nameof(ScanDebugViewModel.WorkbenchCalibrationStatusText)
            or nameof(ScanDebugViewModel.IsConnected)
            or nameof(ScanDebugViewModel.IsConnecting)
            or nameof(ScanDebugViewModel.IsRunning)
            or nameof(ScanDebugViewModel.RunContextText)
            or nameof(ScanDebugViewModel.OperationFeedbackActionText)
            or nameof(ScanDebugViewModel.WorkbenchValidationActionText)
            or nameof(ScanDebugViewModel.CanSaveFilmProfileForScan)
            or nameof(ScanDebugViewModel.FilmProfileSaveHintText)
            or nameof(ScanDebugViewModel.CurrentProfileNameText)
            or nameof(ScanDebugViewModel.ProfileSaveStateText))
            EnqueueForCurrentActivation(UpdateWorkbenchPreviewLayout);

        if (e.PropertyName == nameof(ScanDebugViewModel.OperationFeedbackActionText))
            EnqueueForCurrentActivation(() =>
            {
                if (ViewModel.OperationNotices.Count == 0)
                    WorkbenchFeedbackButton.Flyout.Hide();
            });

        if (e.PropertyName == nameof(ScanDebugViewModel.TrialRows))
            EnqueueForCurrentActivation(SynchronizeTrialRowsEditor);

        if (e.PropertyName == nameof(ScanDebugViewModel.PendingCalibrationCandidateReviewVisibility)
            && ViewModel.PendingCalibrationCandidateReviewVisibility != Visibility.Visible)
            EnqueueForCurrentActivation(() =>
            {
                if (ViewModel.PendingCalibrationCandidateReviewVisibility != Visibility.Visible)
                    CloseCandidateReview(returnFocus: true);
            });

        if (e.PropertyName == nameof(ScanDebugViewModel.FilmProfileImportResultReviewVisibility))
            EnqueueForCurrentActivation(UpdateWorkbenchReviewEntry);

        if (e.PropertyName == nameof(ScanDebugViewModel.SelectedCalibrationChannel))
        {
            SynchronizeCalibrationChannelSelectors();
            CloseCandidateReview(returnFocus: false);

            CancelIssueTargetFocus();
        }

        if (e.PropertyName == nameof(ScanDebugViewModel.IsObservationInverted))
            EnqueueForCurrentActivation(() => PreviewCanvasControl.Invalidate());

        if (e.PropertyName == nameof(ScanDebugViewModel.IsObservationSelectionEnabled)
            || e.PropertyName == nameof(ScanDebugViewModel.ObservationStartInput)
            || e.PropertyName == nameof(ScanDebugViewModel.ObservationEndInput))
            EnqueueForCurrentActivation(DrawRoiOverlays);

        if (e.PropertyName == nameof(ScanDebugViewModel.IsObservationSnapshotVisible))
            EnqueueForCurrentActivation(() =>
            {
                CancelPreviewVisualInteraction();
                DrawRoiOverlays();
            });

        if (e.PropertyName == nameof(ScanDebugViewModel.ObservationFrame))
            EnqueueForCurrentActivation(() =>
            {
                RefreshPreviewLayout();
                PreviewCanvasControl.Invalidate();
            });

        if (e.PropertyName == nameof(ScanDebugViewModel.ObservationRawSignalResult))
            EnqueueForCurrentActivation(UpdateRawSignalResultSurface);

        if (e.PropertyName == nameof(ScanDebugViewModel.RoiOverlayVersion)
            || e.PropertyName == nameof(ScanDebugViewModel.SelectedRoiSelection)
            || e.PropertyName == nameof(ScanDebugViewModel.IsRoiEditModeEnabled)
            || e.PropertyName == nameof(ScanDebugViewModel.IsImageReferenceOverlayVisible)
            || e.PropertyName == nameof(ScanDebugViewModel.ColumnSampleOverlayVersion)
            || e.PropertyName == nameof(ScanDebugViewModel.IsColumnSampleEditModeEnabled))
        {
            EnqueueForCurrentActivation(DrawRoiOverlays);
        }

        if (e.PropertyName == nameof(ScanDebugViewModel.CurrentCalibrationIlluminationChannel)
            || e.PropertyName == nameof(ScanDebugViewModel.HasCurrentCalibrationIlluminationChannel)
            || e.PropertyName == nameof(ScanDebugViewModel.CurrentCalibrationIlluminationLevel)
            || e.PropertyName == nameof(ScanDebugViewModel.CurrentCalibrationIlluminationPulseClock)
            || e.PropertyName == nameof(ScanDebugViewModel.CurrentCalibrationIlluminationWorkMode))
        {
            EnqueueForCurrentActivation(RefreshCurrentCalibrationIlluminationEditor);
        }
    }

    private void RefreshPreviewLayout()
    {
        UpdateWorkbenchPreviewLayout();
        UpdatePreviewEmptyStateVisibility();
        var frame = ViewModel.ObservationFrame;
        if (frame is null || frame.Width <= 0 || frame.Height <= 0)
        {
            PreviewCanvasControl.Width = 0;
            PreviewCanvasControl.Height = 0;
            PreviewCanvas.Width = 0;
            PreviewCanvas.Height = 0;
            RefreshPreviewContentScaleDimensions();
            RoiCanvas.Children.Clear();
            AxisCanvas.Children.Clear();
            SetDefaultCursorText();
            DisposePreviewBitmap();
            _pendingInitialFitZoom = false;
            _lastPreviewImageWidth = -1;
            _lastPreviewImageHeight = -1;
            UpdateZoomScaleComboBoxSelection();
            return;
        }

        var imageWidth = frame.Width;
        var imageHeight = frame.Height;
        var imageChanged = imageWidth != _lastPreviewImageWidth || imageHeight != _lastPreviewImageHeight;
        if (imageChanged)
        {
            _lastPreviewImageWidth = imageWidth;
            _lastPreviewImageHeight = imageHeight;
            _pendingInitialFitZoom = _isPreviewFitMode;
        }

        PreviewCanvasControl.Width = imageWidth;
        PreviewCanvasControl.Height = imageHeight;
        Canvas.SetLeft(PreviewCanvasControl, AxisMarginLeft);
        Canvas.SetTop(PreviewCanvasControl, AxisMarginTop);

        PreviewCanvas.Width = AxisMarginLeft + imageWidth + AxisMarginRight;
        PreviewCanvas.Height = AxisMarginTop + imageHeight + AxisMarginBottom;
        AxisCanvas.Width = PreviewCanvas.Width;
        AxisCanvas.Height = PreviewCanvas.Height;
        RoiCanvas.Width = PreviewCanvas.Width;
        RoiCanvas.Height = PreviewCanvas.Height;
        RefreshPreviewContentScaleDimensions();

        DrawAxes(imageWidth, imageHeight);
        DrawRoiOverlays();
        UpdateZoomScaleComboBoxSelection();

        if (_pendingInitialFitZoom)
            EnqueueForCurrentActivation(ApplyInitialFitZoom);
    }

    private void UpdatePreviewActionVisibility()
    {
        var hasImage = HasValidPreviewFrame();
        FreezeObservationButton.Visibility = ToVisibility(hasImage);
        ObservationCompareButton.IsEnabled = hasImage || ViewModel.HasObservationBaseline;
        if (PreviewToolsSelectorBar.SelectedItem is { IsEnabled: false })
            PreviewToolsSelectorBar.SelectedItem = PreviewDisplayToolsButton;
        foreach (var tool in new Control[] { FitPreviewButton, ActualSizePreviewButton, ZoomOutButton, ZoomInButton, ZoomScaleComboBox })
        {
            tool.Visibility = ToVisibility(hasImage);
            tool.IsEnabled = hasImage;
        }
        UpdatePrecisePreviewZoomControls();
    }

    private void UpdatePreviewEmptyStateVisibility()
    {
        UpdatePreviewActionVisibility();
        var hasPreviewFrame = ViewModel.ObservationFrame is { Width: > 0, Height: > 0 };
        CursorReadoutBorder.Visibility = ToVisibility(hasPreviewFrame
            && !ReferenceEquals(RawSignalModeSelector.SelectedItem, RawSignalProfileModeItem));
        PreviewEmptyStateGrid.Visibility = ToVisibility(!hasPreviewFrame);
    }

    private void PreviewScrollViewer_SizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        if (_isPreviewFitMode && !_isChangingPreviewContentScale && HasValidPreviewFrame())
        {
            _pendingInitialFitZoom = true;
            ApplyInitialFitZoom();
        }
    }

    private void ApplyInitialFitZoom()
    {
        if (!_pendingInitialFitZoom || !_isPreviewFitMode)
            return;

#if PRISM_VISUAL_QA
        if (string.Equals(Environment.GetEnvironmentVariable("PRISM_VISUAL_QA_SKIP_INITIAL_FIT"), "1", StringComparison.Ordinal))
        {
            _pendingInitialFitZoom = false;
            UpdateZoomScaleComboBoxSelection();
            return;
        }
#endif

        var viewportWidth = PreviewScrollViewer.ViewportWidth;
        var viewportHeight = PreviewScrollViewer.ViewportHeight;
        var contentWidth = PreviewCanvas.Width;
        var contentHeight = PreviewCanvas.Height;
        if (viewportWidth <= 1 || viewportHeight <= 1 || contentWidth <= 0 || contentHeight <= 0)
            return;

        var fitZoom = Math.Min(viewportWidth / contentWidth, viewportHeight / contentHeight);
        var targetZoom = Math.Clamp((float)fitZoom, MinimumPreviewZoom, MaximumPreviewZoom);

        var offsetX = Math.Max((contentWidth * targetZoom - viewportWidth) / 2.0, 0);
        var offsetY = Math.Max((contentHeight * targetZoom - viewportHeight) / 2.0, 0);

        SetPreviewContentScale(targetZoom);
        _pendingInitialFitZoom = false;
        RememberPreviewFitZoom(targetZoom);
        _ = PreviewScrollViewer.ChangeView(offsetX, offsetY, targetZoom / _previewContentScale, true);
        UpdateZoomScaleComboBoxSelection();
    }

    private void PreviewScrollViewer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel.ObservationFrame is null)
            return;

        var wheelDelta = e.GetCurrentPoint(PreviewScrollViewer).Properties.MouseWheelDelta;
        if (wheelDelta == 0)
            return;

        var anchor = e.GetCurrentPoint(PreviewScrollViewer).Position;
        StepZoom(wheelDelta > 0, anchor);
        e.Handled = true;
    }

    private void PreviewScrollViewer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
#if PRISM_VISUAL_QA
        _visualQaPreviewScrollPressedCount++;
#endif
        if (ViewModel.ObservationFrame is null)
            return;

        PreviewCanvasControl_PointerPressed(PreviewCanvasControl, e);
        if (e.Handled)
            return;

        var point = e.GetCurrentPoint(PreviewScrollViewer);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed)
            return;

        _isPanning = true;
        _activePanPointerId = point.PointerId;
        _panStartPoint = point.Position;
        _panStartHorizontalOffset = PreviewScrollViewer.HorizontalOffset;
        _panStartVerticalOffset = PreviewScrollViewer.VerticalOffset;
#if PRISM_VISUAL_QA
        _visualQaLastPan = $"pressed pointer={point.PointerId} x={point.Position.X:0.###} y={point.Position.Y:0.###} h={_panStartHorizontalOffset:0.###} v={_panStartVerticalOffset:0.###}";
#endif
        PreviewScrollViewer.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void PreviewScrollViewer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
#if PRISM_VISUAL_QA
        _visualQaPreviewScrollMovedCount++;
#endif
        if (_isRoiDragging)
        {
            PreviewCanvasControl_PointerMoved(PreviewCanvasControl, e);
            e.Handled = true;
            return;
        }

        if (!_isPanning)
            return;

        var point = e.GetCurrentPoint(PreviewScrollViewer);
        if (point.PointerId != _activePanPointerId)
        {
#if PRISM_VISUAL_QA
            _visualQaLastPan = $"move-mismatch pointer={point.PointerId} active={_activePanPointerId} x={point.Position.X:0.###} y={point.Position.Y:0.###}";
#endif
            return;
        }

        var deltaX = point.Position.X - _panStartPoint.X;
        var deltaY = point.Position.Y - _panStartPoint.Y;
        var newHorizontalOffset = Math.Max(0, _panStartHorizontalOffset - deltaX);
        var newVerticalOffset = Math.Max(0, _panStartVerticalOffset - deltaY);

        var changeViewAccepted = PreviewScrollViewer.ChangeView(newHorizontalOffset, newVerticalOffset, null, true);
#if PRISM_VISUAL_QA
        _visualQaLastPan = $"moved pointer={point.PointerId} dx={deltaX:0.###} dy={deltaY:0.###} newH={newHorizontalOffset:0.###} newV={newVerticalOffset:0.###} accepted={changeViewAccepted}";
#endif
        e.Handled = true;
    }

    private void PreviewScrollViewer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_isRoiDragging)
        {
            PreviewCanvasControl_PointerReleased(PreviewCanvasControl, e);
            return;
        }

        if (!_isPanning)
            return;

        var point = e.GetCurrentPoint(PreviewScrollViewer);
        if (point.PointerId != _activePanPointerId)
            return;

        EndPanning(e);
        e.Handled = true;
    }

    private void PreviewScrollViewer_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_isRoiDragging)
        {
            PreviewCanvasControl_PointerCanceled(PreviewCanvasControl, e);
            return;
        }

        if (!_isPanning)
            return;

        var point = e.GetCurrentPoint(PreviewScrollViewer);
        if (point.PointerId != _activePanPointerId)
            return;

        EndPanning(e);
        e.Handled = true;
    }

    private void PreviewScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        ObservePreviewZoomViewChange(e);
        DrawLineProfileOverlay();
    }

    private void ZoomInButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        => StepZoom(true, new Point(PreviewScrollViewer.ViewportWidth / 2, PreviewScrollViewer.ViewportHeight / 2));

    private void ZoomOutButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        => StepZoom(false, new Point(PreviewScrollViewer.ViewportWidth / 2, PreviewScrollViewer.ViewportHeight / 2));

    private void ZoomScaleComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingZoomScaleComboBox || ZoomScaleComboBox.SelectedIndex < 0)
            return;

        var selectedZoom = ZoomLevels[ZoomScaleComboBox.SelectedIndex];
        ApplyZoom(selectedZoom, new Point(PreviewScrollViewer.ViewportWidth / 2, PreviewScrollViewer.ViewportHeight / 2));
    }

    private void StepZoom(bool zoomIn, Point anchorInViewport)
    {
        var oldZoom = ActualPreviewZoom;
        float? nextZoom = null;

        if (zoomIn)
        {
            foreach (var level in ZoomLevels)
            {
                if (level > oldZoom + PreviewZoomEpsilon)
                {
                    nextZoom = level;
                    break;
                }
            }
        }
        else
        {
            for (var i = ZoomLevels.Length - 1; i >= 0; i--)
            {
                var level = ZoomLevels[i];
                if (level < oldZoom - PreviewZoomEpsilon)
                {
                    nextZoom = level;
                    break;
                }
            }
        }

        if (nextZoom is null)
            return;

        ApplyZoom(nextZoom.Value, anchorInViewport);
    }

    private void ApplyZoom(float targetZoom, Point anchorInViewport)
    {
        MarkPreviewZoomAsManual();
        var oldZoom = ActualPreviewZoom;
        var newZoom = Math.Clamp(targetZoom, MinimumPreviewZoom, MaximumPreviewZoom);
        if (Math.Abs(newZoom - oldZoom) < PreviewZoomEpsilon)
        {
            UpdateZoomScaleComboBoxSelection();
            return;
        }

        var contentX = (PreviewScrollViewer.HorizontalOffset + anchorInViewport.X) / oldZoom;
        var contentY = (PreviewScrollViewer.VerticalOffset + anchorInViewport.Y) / oldZoom;

        var newHorizontalOffset = (contentX * newZoom) - anchorInViewport.X;
        var newVerticalOffset = (contentY * newZoom) - anchorInViewport.Y;

        SetPreviewContentScale(newZoom);
        _ = PreviewScrollViewer.ChangeView(newHorizontalOffset, newVerticalOffset, newZoom / _previewContentScale, true);
        UpdateZoomScaleComboBoxSelection();
    }

    private void InitializeZoomScaleComboBox()
    {
        if (ZoomScaleComboBox.Items.Count > 0)
            return;

        foreach (var zoom in ZoomLevels)
            ZoomScaleComboBox.Items.Add(FormatZoomLabel(zoom));

        UpdateZoomScaleComboBoxSelection();
    }

    private void UpdateZoomScaleComboBoxSelection()
        => UpdatePrecisePreviewZoomControls();

    private static string FormatZoomLabel(float zoom)
        => $"{zoom * 100:0.###}%";

    private void EndPanning(PointerRoutedEventArgs e)
    {
        ClearPanState();
        PreviewScrollViewer.ReleasePointerCapture(e.Pointer);
    }

    private bool _isObservationDrag;

    private void PreviewCanvasControl_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (TryBeginLineProfileSelection(e)) return;
#if PRISM_VISUAL_QA
        _visualQaPreviewCanvasPressedCount++;
#endif
        if ((!ViewModel.CanMutateRoiFromPreview && !ViewModel.CanMutateColumnSampleFromPreview && !ViewModel.CanMutateObservationFromPreview) || ViewModel.ObservationFrame is null)
            return;

        var point = e.GetCurrentPoint(PreviewCanvasControl);
#if PRISM_VISUAL_QA
        _visualQaLastPointer = $"pressed x={point.Position.X:0.###} y={point.Position.Y:0.###} left={point.Properties.IsLeftButtonPressed}";
#endif
        if (!point.Properties.IsLeftButtonPressed)
            return;

        if (point.Position.X < 0 || point.Position.Y < 0 || point.Position.X >= ViewModel.ObservationFrame.Width || point.Position.Y >= ViewModel.ObservationFrame.Height)
            return;

        var x = Math.Clamp((int)Math.Floor(point.Position.X), 0, Math.Max(ViewModel.ObservationFrame.Width - 1, 0));
        _isRoiDragging = true;
        _isObservationDrag = ViewModel.CanMutateObservationFromPreview;
        _isColumnSampleDrag = !_isObservationDrag && ViewModel.CanMutateColumnSampleFromPreview;
        _activeRoiPointerId = point.PointerId;
        _roiDragStartX = x;
        _roiDragImageWidth = ViewModel.ObservationFrame.Width;
        _roiDragFrameVersion = ViewModel.ObservationFrame.Version;
        _roiDragSelection = ViewModel.SelectedRoiSelection;
        _roiDragCalibrationChannel = ViewModel.SelectedCalibrationChannel;
        _roiDragHasAppliedRange = false;
        var hasRange = _isObservationDrag
            ? ViewModel.TryGetObservationRange(ViewModel.ObservationFrame.Width, out _roiOriginalRange)
            : _isColumnSampleDrag
            ? ViewModel.TryGetColumnSampleRange(ViewModel.ObservationFrame.Width, out _roiOriginalRange)
            : ViewModel.TryGetSelectedRoiRange(ViewModel.ObservationFrame.Width, out _roiOriginalRange);
        _isRoiMoveMode = hasRange && x >= _roiOriginalRange.Start && x <= _roiOriginalRange.EndInclusive;
        PreviewCanvasControl.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void PreviewCanvasControl_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (TryMoveLineProfileSelection(e)) return;
#if PRISM_VISUAL_QA
        _visualQaPreviewCanvasMovedCount++;
#endif
        var bitmap = ViewModel.ObservationFrame;
        if (bitmap is null)
            return;

        var point = e.GetCurrentPoint(PreviewCanvasControl).Position;
#if PRISM_VISUAL_QA
        _visualQaLastPointer = $"moved x={point.X:0.###} y={point.Y:0.###} dragging={_isRoiDragging}";
#endif
        var x = (int)Math.Floor(point.X);
        var y = (int)Math.Floor(point.Y);

        if (x < 0 || y < 0 || x >= bitmap.Width || y >= bitmap.Height)
        {
            SetDefaultCursorText();
            return;
        }

        CursorPositionTextBlock.Text = "ScanDebug_Runtime_CursorPosition".GetLocalizedFormat(x, y);
        if (ViewModel.TryGetPreviewSample16(x, y, out var sample16))
            CursorIntensityTextBlock.Text = "ScanDebug_Runtime_CursorIntensity".GetLocalizedFormat(sample16);
        else
            CursorIntensityTextBlock.Text = "ScanDebug_Runtime_CursorIntensityDefault".GetLocalized();

        if (!_isRoiDragging)
            return;

        if (_isObservationDrag ? !ViewModel.CanMutateObservationFromPreview
            : _isColumnSampleDrag ? !ViewModel.CanMutateColumnSampleFromPreview : !ViewModel.CanMutateRoiFromPreview)
        {
            EndRoiDrag(e);
            return;
        }

        if (!IsRoiDragTargetCurrent(bitmap))
        {
            EndRoiDrag(e);
            return;
        }

        var currentPoint = e.GetCurrentPoint(PreviewCanvasControl);
        if (currentPoint.PointerId != _activeRoiPointerId)
            return;

        if (_isRoiMoveMode)
            ApplyRoiMoveDragToX(x, bitmap.Width);
        else
            ApplyRoiDragRangeIfChanged(new ScanColumnRange(_roiDragStartX, x), bitmap.Width);

        e.Handled = true;
    }

    private void PreviewCanvasControl_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (TryEndLineProfileSelection(e)) return;
#if PRISM_VISUAL_QA
        _visualQaPreviewCanvasReleasedCount++;
#endif
        if (!_isRoiDragging)
            return;

        var point = e.GetCurrentPoint(PreviewCanvasControl);
        if (point.PointerId != _activeRoiPointerId)
            return;

        var bitmap = ViewModel.ObservationFrame;
        if (bitmap is not null)
        {
            var x = (int)Math.Floor(point.Position.X);
            if (x >= 0 && point.Position.Y >= 0 && x < bitmap.Width && point.Position.Y < bitmap.Height && IsRoiDragTargetCurrent(bitmap))
            {
                if (_isRoiMoveMode)
                    ApplyRoiMoveDragToX(x, bitmap.Width);
                else
                    PreviewCanvasControl_PointerMoved(PreviewCanvasControl, e);
            }
        }

        EndRoiDrag(e);
        e.Handled = true;
    }

    private void PreviewCanvasControl_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (TryEndLineProfileSelection(e)) return;
        if (!_isRoiDragging)
            return;

        var point = e.GetCurrentPoint(PreviewCanvasControl);
        if (point.PointerId != _activeRoiPointerId)
            return;

        EndRoiDrag(e);
        e.Handled = true;
    }

    private void PreviewCanvasControl_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        EndRoiDragOrPanForPointer(e);
    }

    private void PreviewScrollViewer_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        EndRoiDragOrPanForPointer(e);
    }

    private void PreviewCanvasControl_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        SetDefaultCursorText();
    }

    private void EndRoiDrag(PointerRoutedEventArgs e)
    {
        ClearRoiDragState();
        PreviewCanvasControl.ReleasePointerCapture(e.Pointer);
    }

    private void CancelPreviewVisualInteraction()
    {
        CancelLineProfileSelection();
        ClearRoiDragState();
        ClearPanState();
        PreviewCanvasControl.ReleasePointerCaptures();
        PreviewScrollViewer.ReleasePointerCaptures();
    }

    private void ClearRoiDragState()
    {
        _isRoiDragging = false;
        _isColumnSampleDrag = false;
        _isObservationDrag = false;
        _isRoiMoveMode = false;
        _activeRoiPointerId = 0;
        _roiDragStartX = 0;
        _roiOriginalRange = new ScanColumnRange(0, 0);
        _roiDragImageWidth = 0;
        _roiDragFrameVersion = -1;
        _roiDragSelection = string.Empty;
        _roiDragCalibrationChannel = string.Empty;
        _roiDragHasAppliedRange = false;
    }

    private void ClearPanState()
    {
        _isPanning = false;
        _activePanPointerId = 0;
        _panStartPoint = default;
        _panStartHorizontalOffset = 0;
        _panStartVerticalOffset = 0;
    }

    private void ApplyRoiMoveDragToX(int x, int imageWidth)
    {
        var range = ScanRoiDragMath.CalculateMovedRange(_roiOriginalRange, x - _roiDragStartX, imageWidth);
        ApplyRoiDragRangeIfChanged(range, imageWidth);
    }

    private void ApplyRoiDragRangeIfChanged(ScanColumnRange range, int imageWidth)
    {
        if (_roiDragHasAppliedRange)
        {
            ScanColumnRange currentRange;
            var currentRangeValid = _isObservationDrag
                ? ViewModel.TryGetObservationRange(imageWidth, out currentRange)
                : _isColumnSampleDrag
                ? ViewModel.TryGetColumnSampleRange(imageWidth, out currentRange)
                : ViewModel.TryGetSelectedRoiRange(imageWidth, out currentRange);
            if (currentRangeValid && currentRange == range)
                return;
        }

        _roiDragHasAppliedRange = true;
        if (_isObservationDrag)
            ViewModel.UpdateObservationRange(range.Start, range.EndInclusive, imageWidth);
        else if (_isColumnSampleDrag)
            ViewModel.UpdateColumnSampleRange(range.Start, range.EndInclusive, imageWidth);
        else
            ViewModel.UpdateSelectedRoiRange(range.Start, range.EndInclusive, imageWidth);
    }

    private bool IsRoiDragTargetCurrent(ScanPreviewFrame bitmap)
        => bitmap.Width == _roiDragImageWidth
            && bitmap.Version == _roiDragFrameVersion
            && string.Equals(ViewModel.SelectedCalibrationChannel, _roiDragCalibrationChannel, StringComparison.Ordinal)
            && (_isObservationDrag || _isColumnSampleDrag || string.Equals(ViewModel.SelectedRoiSelection, _roiDragSelection, StringComparison.Ordinal));

    private void EndRoiDragOrPanForPointer(PointerRoutedEventArgs e)
    {
        if (TryEndLineProfileSelection(e)) return;
        var point = e.GetCurrentPoint(PreviewCanvasControl).PointerId;
        if (_isRoiDragging && point == _activeRoiPointerId)
        {
            EndRoiDrag(e);
            e.Handled = true;
            return;
        }

        if (_isPanning && point == _activePanPointerId)
        {
            EndPanning(e);
            e.Handled = true;
        }
    }

    private void PendingFocusRoi_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.PendingFocusRoiSelection is not { } pending)
            return;

        ViewModel.SelectedFocusRoiSelection = pending;
        BeginIssueTargetFocus(3, LiveCalibrationScrollViewer, FocusRoiStartTextBox,
            ViewModel.SelectedCalibrationChannel);
    }

    private void AutoFocusButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (ViewModel.CanRunAutoFocusAction)
            ViewModel.AutoFocusCommand.Execute(null);
    }

    private uint? _manualFocusPointerId;

    // Starting the operation disables new jogs. Keep the pressed button enabled
    // until release so WinUI does not drop its own pointer capture mid-hold.
    private bool ManualFocusButtonEnabled(bool canStart) => canStart || _manualFocusPointerId.HasValue;

    private void ManualFocusButton_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Button button || !_isPageActive || _activeWorkbenchSectionIndex != 3
            || _manualFocusPointerId.HasValue || !ViewModel.CanStartManualFocusAction)
            return;
        var point = e.GetCurrentPoint(button);
        if (!point.Properties.IsLeftButtonPressed || !point.Properties.IsPrimary)
            return;
        if (button.PointerCaptures?.Any(pointer => pointer.PointerId == point.PointerId) != true
            && !button.CapturePointer(e.Pointer))
            return;

        _manualFocusPointerId = point.PointerId;
        ViewModel.BeginManualFocusHold(ReferenceEquals(button, ManualFocusPositiveButton));
        e.Handled = true;
    }

    private void ManualFocusButton_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_manualFocusPointerId != e.Pointer.PointerId)
            return;
        _manualFocusPointerId = null;
        ViewModel.EndManualFocusHold();
        ((Button)sender).ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void CancelManualFocusInteraction()
    {
        _manualFocusPointerId = null;
        ViewModel.EndManualFocusHold(abortCurrent: true);
        ManualFocusNegativeButton.ReleasePointerCaptures();
        ManualFocusPositiveButton.ReleasePointerCaptures();
    }

    private void ManualFocusButton_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (Windows.System.VirtualKey.Space or Windows.System.VirtualKey.Enter))
            return;
        e.Handled = true;
        if (!e.KeyStatus.WasKeyDown && _isPageActive && _activeWorkbenchSectionIndex == 3
            && !_manualFocusPointerId.HasValue && ViewModel.CanStartManualFocusAction)
            ViewModel.BeginManualFocusHold(ReferenceEquals(sender, ManualFocusPositiveButton), singleStep: true);
    }

    private void DrawRoiOverlays()
    {
        RoiCanvas.Children.Clear();

        var bitmap = ViewModel.ObservationFrame;
        if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0 || ViewModel.IsObservationSnapshotVisible)
            return;

        if (ViewModel.IsObservationSelectionEnabled && ViewModel.TryGetObservationRange(bitmap.Width, out var observationRange))
        {
            var selection = new Rectangle
            {
                Width = observationRange.Width, Height = bitmap.Height,
                Stroke = RawSignalHistogramSwatch.Foreground, StrokeThickness = 2
            };
            Canvas.SetLeft(selection, AxisMarginLeft + observationRange.Start);
            Canvas.SetTop(selection, AxisMarginTop);
            RoiCanvas.Children.Add(selection);
        }

        var labels = new List<(TextBlock Element, double AnchorX, bool IsSelected, bool IsBottomAnchored)>();

        foreach (var overlay in ViewModel.GetPreviewRoiOverlays(bitmap.Width))
        {
            var stroke = new SolidColorBrush(GetRoiColor(overlay.Key, overlay.IsSelected));
            var fill = new SolidColorBrush(GetRoiFillColor(overlay.Key, overlay.IsSelected));
            var rectangle = new Rectangle
            {
                Width = overlay.Range.Width,
                Height = bitmap.Height,
                Stroke = stroke,
                Fill = fill,
                StrokeThickness = overlay.IsSelected ? 2.5 : 1,
                RadiusX = 2,
                RadiusY = 2
            };

            Canvas.SetLeft(rectangle, AxisMarginLeft + overlay.Range.Start);
            Canvas.SetTop(rectangle, AxisMarginTop);
            RoiCanvas.Children.Add(rectangle);

            if (!overlay.IsSelected && !ViewModel.IsAllRoiLabelsVisible)
                continue;

            var label = new TextBlock
            {
                Text = overlay.Label,
                Foreground = new SolidColorBrush(GetRoiColor(overlay.Key, true)),
                FontSize = overlay.IsSelected ? 13 : 11,
                FontWeight = overlay.IsSelected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            labels.Add((label, overlay.Range.Start, overlay.IsSelected, false));
        }

        if (ViewModel.IsImageReferenceOverlayVisible && ViewModel.TryGetColumnSampleRange(bitmap.Width, out var sampleRange))
        {
            var strokeColor = ViewModel.IsColumnSampleEditModeEnabled ? Colors.Gold : Colors.Khaki;
            var rectangle = new Rectangle
            {
                Width = sampleRange.Width,
                Height = bitmap.Height,
                Stroke = new SolidColorBrush(strokeColor),
                Fill = new SolidColorBrush(Color.FromArgb(ViewModel.IsColumnSampleEditModeEnabled ? (byte)44 : (byte)0, strokeColor.R, strokeColor.G, strokeColor.B)),
                StrokeThickness = ViewModel.IsColumnSampleEditModeEnabled ? 2.5 : 1.5,
                Opacity = ViewModel.IsColumnSampleEditModeEnabled ? 1 : 0.45,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                RadiusX = 2,
                RadiusY = 2
            };

            Canvas.SetLeft(rectangle, AxisMarginLeft + sampleRange.Start);
            Canvas.SetTop(rectangle, AxisMarginTop);
            RoiCanvas.Children.Add(rectangle);

            if (ViewModel.IsColumnSampleEditModeEnabled || ViewModel.IsAllRoiLabelsVisible)
            {
                var label = new TextBlock
                {
                    Text = "ScanDebug_Runtime_ImageReferenceOverlayLabel".GetLocalized(),
                    Foreground = new SolidColorBrush(strokeColor),
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                labels.Add((label, sampleRange.Start, false, true));
            }
        }

        var layoutInputs = labels
            .Select((label, index) => new ScanRoiOverlayLabelLayoutInput(
                index,
                label.AnchorX,
                label.Element.DesiredSize.Width,
                label.Element.DesiredSize.Height,
                label.IsSelected,
                label.IsBottomAnchored))
            .ToArray();

        foreach (var placement in ScanRoiOverlayLabelLayout.Arrange(bitmap.Width, bitmap.Height, layoutInputs))
        {
            var label = labels[placement.Index].Element;
            Canvas.SetLeft(label, AxisMarginLeft + placement.X);
            Canvas.SetTop(label, AxisMarginTop + placement.Y);
            RoiCanvas.Children.Add(label);
        }
        DrawLineProfileOverlay();
    }

    private static Color GetRoiColor(string key, bool isSelected)
    {
        var color = key switch
        {
            RoiSelectionBwActive => Colors.DodgerBlue,
            RoiSelectionBwShield => Colors.DarkOrange,
            RoiSelectionFocusOverall => Colors.MediumPurple,
            RoiSelectionFocusLeft => Colors.LimeGreen,
            RoiSelectionFocusRight => Colors.HotPink,
            _ => Colors.Gray
        };

        return isSelected ? color : Color.FromArgb(110, color.R, color.G, color.B);
    }

    private static Color GetRoiFillColor(string key, bool isSelected)
    {
        var baseColor = GetRoiColor(key, isSelected);
        return Color.FromArgb(isSelected ? (byte)36 : (byte)0, baseColor.R, baseColor.G, baseColor.B);
    }

    private void SetDefaultCursorText()
    {
        CursorPositionTextBlock.Text = "ScanDebug_Runtime_CursorPositionDefault".GetLocalized();
        CursorIntensityTextBlock.Text = "ScanDebug_Runtime_CursorIntensityDefault".GetLocalized();
    }

    private void DrawAxes(int imageWidth, int imageHeight)
    {
        AxisCanvas.Children.Clear();

        var axisBrush = new SolidColorBrush(Colors.Gray);
        var textBrush = new SolidColorBrush(Colors.DarkGray);
        var originX = AxisMarginLeft;
        var originY = AxisMarginTop;
        var xEnd = originX + imageWidth;
        var yEnd = originY + imageHeight;

        AxisCanvas.Children.Add(new Line
        {
            X1 = originX,
            Y1 = originY,
            X2 = xEnd,
            Y2 = originY,
            Stroke = axisBrush,
            StrokeThickness = 1
        });

        AxisCanvas.Children.Add(new Line
        {
            X1 = originX,
            Y1 = originY,
            X2 = originX,
            Y2 = yEnd,
            Stroke = axisBrush,
            StrokeThickness = 1
        });

        var xStep = GetTickStep(imageWidth);
        for (var x = 0; x <= imageWidth; x += xStep)
        {
            var tickX = originX + x;
            AxisCanvas.Children.Add(new Line
            {
                X1 = tickX,
                Y1 = originY - 4,
                X2 = tickX,
                Y2 = originY,
                Stroke = axisBrush,
                StrokeThickness = 1
            });

            var label = new TextBlock { Text = x.ToString(), Foreground = textBrush, FontSize = 11 };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, tickX - (label.DesiredSize.Width / 2));
            Canvas.SetTop(label, 4);
            AxisCanvas.Children.Add(label);
        }

        var yStep = GetTickStep(imageHeight);
        for (var y = yStep; y <= imageHeight; y += yStep)
        {
            var tickY = originY + y;
            AxisCanvas.Children.Add(new Line
            {
                X1 = originX - 4,
                Y1 = tickY,
                X2 = originX,
                Y2 = tickY,
                Stroke = axisBrush,
                StrokeThickness = 1
            });

            var label = new TextBlock { Text = y.ToString(), Foreground = textBrush, FontSize = 11 };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, Math.Max(0, originX - 8 - label.DesiredSize.Width));
            Canvas.SetTop(label, tickY - (label.DesiredSize.Height / 2));
            AxisCanvas.Children.Add(label);
        }
    }

    private static int GetTickStep(int span)
    {
        if (span <= 0)
            return 1;

        var rough = Math.Max(1.0, span / 12.0);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var normalized = rough / magnitude;

        var nice = normalized switch
        {
            <= 1 => 1,
            <= 2 => 2,
            <= 5 => 5,
            _ => 10
        };

        return (int)(nice * magnitude);
    }

#if PRISM_VISUAL_QA
    internal object GetVisualQaPointerDiagnostics()
        => new
        {
            _visualQaPreviewScrollPressedCount,
            _visualQaPreviewScrollMovedCount,
            _visualQaPreviewCanvasPressedCount,
            _visualQaPreviewCanvasMovedCount,
            _visualQaPreviewCanvasReleasedCount,
            _visualQaLastPointer,
            _visualQaLastPan,
            _isRoiDragging,
            _isPanning
        };
#endif
}

public sealed class FilmProfileValidationIssueTemplateSelector : DataTemplateSelector
{
    public DataTemplate? NavigableTemplate { get; set; }

    public DataTemplate? PassiveTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item)
        => SelectFilmProfileValidationIssueTemplate(item);

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
        => SelectFilmProfileValidationIssueTemplate(item);

    private DataTemplate? SelectFilmProfileValidationIssueTemplate(object item)
        => CanNavigateFilmProfileValidationIssue(item) ? NavigableTemplate : PassiveTemplate;

    private static bool CanNavigateFilmProfileValidationIssue(object item)
        => item is ScanFilmProfileValidationIssueDisplay { CanNavigate: true };
}
