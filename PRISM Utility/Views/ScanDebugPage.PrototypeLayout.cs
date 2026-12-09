using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.Views;

public sealed partial class ScanDebugPage
{
    private TaskCompletionSource<object?> _workbenchNavigationReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Panel? _prototypePreviewSamplingHost;
    private bool _isPrototypeMotionComposed;
    private bool _isSampleOutputOpen;
    private bool _isSynchronizingTrialRows;
    private bool _isCancelingTrialRowsEdit;

    internal Task WaitForWorkbenchNavigationReadyAsync(CancellationToken cancellationToken)
        => _workbenchNavigationReady.Task.WaitAsync(cancellationToken);

    private void RetireWorkbenchNavigationReady()
    {
        var retiring = _workbenchNavigationReady;
        _workbenchNavigationReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        retiring.TrySetCanceled();
    }

    private void ComposePrototypeWorkbench()
    {
        _prototypePreviewSamplingHost = (Panel)WorkbenchPreviewColumnContent.Child;
        // Reuse the established hardware editors and validation targets. Their
        // bindings remain attached while the visual parent follows the task.
        // Before Loaded, FrameworkElement.Parent can be null even though the
        // XAML owner still holds the element. Remove through its actual collection.
        MovePrototypeElement(CalibrationChannelSelectorBar, ChannelCalibrationIdentityHeader, PrototypeChannelHeaderHost);
        MovePrototypeElement(CalibrationChannelFallbackComboBox, ChannelCalibrationIdentityHeader, PrototypeChannelHeaderHost);
        Grid.SetRow(CalibrationChannelSelectorBar, 0);
        Grid.SetColumnSpan(CalibrationChannelSelectorBar, 1);
        Grid.SetRow(CalibrationChannelFallbackComboBox, 0);

        MovePrototypeElement(WhiteSourceEditor, ChannelCalibrationIdentityHeader, ExposureTaskStack);
        MovePrototypeElement(ChannelCalibrationIlluminationCard, ChannelCalibrationTaskStack, ExposureTaskStack);
        MovePrototypeElement(ChannelCalibrationParametersCard, ChannelCalibrationDetailsGrid, ExposureTaskStack);
        AdvancedAdcAdjustmentExpander.IsExpanded = true;
        ChannelCalibrationTaskStack.HorizontalAlignment = HorizontalAlignment.Stretch;

        if (AcquisitionPlanScrollViewer.Content is StackPanel acquisitionPlan)
        {
            DetachPrototypeElement(RunCaptureModePanel, WorkbenchRunContentGrid);
            acquisitionPlan.Children.Insert(0, RunCaptureModePanel);
        }

        // Sample export is a nonmodal side surface. The small display and ROI
        // tool flyouts retain their existing bounded behavior.
        SampleOutputButton.Flyout = null;
        WorkbenchDataExportFlyout.Content = null;
        WorkbenchDataExportScrollViewer.Width = double.NaN;
        WorkbenchDataExportScrollViewer.MaxHeight = double.PositiveInfinity;
        PrototypeSampleOutputContentHost.Content = WorkbenchDataExportScrollViewer;
        DetachPrototypeElement(SampleOutputButton, (Panel)((Flyout)PreviewAuxiliaryToolsButton.Flyout).Content);
        PreviewToolbar.Children.Add(SampleOutputButton);
        SampleOutputButton.Click += OpenPrototypeOutput_Click;
        MovePrototypeElement(WorkbenchFeedbackButton, RunRecoveryActionsPanel, WorkspacePreviewToolbar);
        FilmProfileLifecycleHeader.Visibility = Visibility.Collapsed;
        WorkbenchRunBar.Visibility = Visibility.Collapsed;
    }

    private static void DetachPrototypeElement(FrameworkElement element, Panel owner)
    {
        if (!owner.Children.Contains(element))
            throw new InvalidOperationException($"Cannot move {element.Name}: {owner.Name} does not own it.");
        owner.Children.Remove(element);
    }

    private static void MovePrototypeElement(FrameworkElement element, Panel owner, Panel target)
    {
        DetachPrototypeElement(element, owner);
        target.Children.Add(element);
    }

    private void UpdatePrototypeSamplingPlacement(bool previewVisible, bool isPropertiesPanelOpen, bool reviewFullWidth)
    {
        if (_prototypePreviewSamplingHost is null) return;
        var target = previewVisible ? _prototypePreviewSamplingHost : WorkbenchWorkspaceGrid;
        var owner = _prototypePreviewSamplingHost.Children.Contains(PrototypeSamplingBar)
            ? _prototypePreviewSamplingHost : WorkbenchWorkspaceGrid;
        if (!ReferenceEquals(owner, target))
        {
            var focused = XamlRoot is { } root ? Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) as Control : null;
            var restoreFocus = focused is not null && IsFocusedWithin(focused, PrototypeSamplingBar);
            MovePrototypeElement(PrototypeSamplingBar, owner, target);
            if (restoreFocus && !isPropertiesPanelOpen && !reviewFullWidth)
                EnqueueForCurrentActivation(() => focused!.Focus(FocusState.Programmatic));
        }
        Grid.SetRow(PrototypeSamplingBar, previewVisible ? 1 : 3);
        PrototypeSamplingBar.Visibility = ToVisibility(!isPropertiesPanelOpen && !reviewFullWidth);
    }

    private void ComposePrototypeMotionStatus()
    {
        if (_isPrototypeMotionComposed || PrototypeAxisStatusPanel is null)
            return;
        _isPrototypeMotionComposed = true;
        var stops = new[] { Motor1StopButton, Motor2StopButton, Motor3StopButton };
        var hosts = new[] { PrototypeMotor1StopHost, PrototypeMotor2StopHost, PrototypeMotor3StopHost };
        for (var index = 0; index < stops.Length; index++)
        {
            DetachPrototypeElement(stops[index], MotorActionGrid);
            Grid.SetRow(stops[index], 0);
            Grid.SetColumn(stops[index], 0);
            hosts[index].Content = stops[index];
        }
        DetachPrototypeElement(MotorActionGrid, MotionTaskSection);
        MotionContent.Children.Insert(MotionContent.Children.IndexOf(PrototypeAxisStatusPanel), MotorActionGrid);
        Grid.SetRow(MotorActionGrid, 0);
        SynchronizePrototypeMotorSelection();
    }

    private void SynchronizePrototypeMotorSelection()
    {
        if (PrototypeMotor1Select is null) return;
        PrototypeMotor1Select.IsChecked = MotorAxisComboBox.SelectedIndex == 0;
        PrototypeMotor2Select.IsChecked = MotorAxisComboBox.SelectedIndex == 1;
        PrototypeMotor3Select.IsChecked = MotorAxisComboBox.SelectedIndex == 2;
    }

    private void PrototypeMotorSelect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string id } && int.TryParse(id, out var axis))
            MotorAxisComboBox.SelectedIndex = axis - 1;
        SynchronizePrototypeMotorSelection();
    }

    private void OpenPrototypeScanPlan_Click(object sender, RoutedEventArgs e)
    {
        _isAuxiliaryPanelOpen = true;
        _inspectionOpenOverride = false;
        SetActiveWorkbenchSection(1);
    }

    private void OpenPrototypeOutput_Click(object sender, RoutedEventArgs e)
    {
        _isSampleOutputOpen = true;
        FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Collapsed;
        PrototypeSampleOutputPane.Visibility = Visibility.Visible;
        UpdateWorkbenchPreviewLayout();
    }

    private void ClosePrototypeOutput_Click(object sender, RoutedEventArgs e)
    {
        _isSampleOutputOpen = false;
        PrototypeSampleOutputPane.Visibility = Visibility.Collapsed;
        UpdateWorkbenchPreviewLayout();
        SampleOutputButton.Focus(FocusState.Programmatic);
    }

    private void TrialRowsComboBox_Loaded(object sender, RoutedEventArgs e)
        => SynchronizeTrialRowsEditor();

    private void SynchronizeTrialRowsEditor()
    {
        _isSynchronizingTrialRows = true;
        try
        {
            TrialRowsComboBox.SelectedItem = ViewModel.TrialRows;
            TrialRowsComboBox.Text = ViewModel.TrialRows;
        }
        finally
        {
            _isSynchronizingTrialRows = false;
        }
    }

    private void TrialRowsComboBox_TextSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
    {
        args.Handled = true;
        if (!_isCancelingTrialRowsEdit)
            ViewModel.TrialRows = args.Text.Trim();
        SynchronizeTrialRowsEditor();
    }

    private void TrialRowsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isSynchronizingTrialRows && !_isCancelingTrialRowsEdit
            && e.AddedItems.FirstOrDefault() is string rows)
            ViewModel.TrialRows = rows;
    }

    private void TrialRowsComboBox_DropDownClosed(object sender, object e)
        => SynchronizeTrialRowsEditor();

    private void TrialRowsComboBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape) return;
        _isCancelingTrialRowsEdit = true;
        SynchronizeTrialRowsEditor();
        EnqueueForCurrentActivation(() =>
        {
            SynchronizeTrialRowsEditor();
            _isCancelingTrialRowsEdit = false;
        });
    }
}
