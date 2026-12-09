using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.Views;

public sealed partial class ScanDebugPage
{
    private TaskCompletionSource<object?> _workbenchNavigationReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Panel? _prototypePreviewSamplingHost;
    private bool _isPrototypeMotionComposed;
    private bool _isSampleOutputOpen;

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
        _prototypePreviewSamplingHost = PrototypeSamplingBar.Parent as Panel;
        // Reuse the established hardware editors and validation targets. Their
        // bindings remain attached while the visual parent follows the task.
        MovePrototypeElement(CalibrationChannelSelectorBar, PrototypeChannelHeaderHost);
        MovePrototypeElement(CalibrationChannelFallbackComboBox, PrototypeChannelHeaderHost);
        Grid.SetRow(CalibrationChannelSelectorBar, 0);
        Grid.SetColumnSpan(CalibrationChannelSelectorBar, 1);
        Grid.SetRow(CalibrationChannelFallbackComboBox, 0);

        var whiteSource = WhiteLightSourceComboBox.Parent is FrameworkElement sourceGrid
            ? sourceGrid.Parent as FrameworkElement : null;
        if (whiteSource is not null)
            MovePrototypeElement(whiteSource, ExposureTaskStack);
        MovePrototypeElement(ChannelCalibrationIlluminationCard, ExposureTaskStack);
        MovePrototypeElement(ChannelCalibrationParametersCard, ExposureTaskStack);
        AdvancedAdcAdjustmentExpander.IsExpanded = true;
        ChannelCalibrationTaskStack.HorizontalAlignment = HorizontalAlignment.Stretch;

        if (AcquisitionPlanScrollViewer.Content is StackPanel acquisitionPlan)
        {
            DetachPrototypeElement(RunCaptureModePanel);
            acquisitionPlan.Children.Insert(0, RunCaptureModePanel);
        }

        // Sample export is a nonmodal side surface. The small display and ROI
        // tool flyouts retain their existing bounded behavior.
        SampleOutputButton.Flyout = null;
        WorkbenchDataExportFlyout.Content = null;
        WorkbenchDataExportScrollViewer.Width = double.NaN;
        WorkbenchDataExportScrollViewer.MaxHeight = double.PositiveInfinity;
        PrototypeSampleOutputContentHost.Content = WorkbenchDataExportScrollViewer;
        DetachPrototypeElement(SampleOutputButton);
        PreviewToolbar.Children.Add(SampleOutputButton);
        SampleOutputButton.Click += OpenPrototypeOutput_Click;
        MovePrototypeElement(WorkbenchFeedbackButton, WorkspacePreviewToolbar);
        FilmProfileLifecycleHeader.Visibility = Visibility.Collapsed;
        WorkbenchRunBar.Visibility = Visibility.Collapsed;
    }

    private static void DetachPrototypeElement(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel: panel.Children.Remove(element); break;
            case ContentControl content: content.Content = null; break;
            case Border border: border.Child = null; break;
        }
    }

    private static void MovePrototypeElement(FrameworkElement element, Panel target)
    {
        DetachPrototypeElement(element);
        target.Children.Add(element);
    }

    private void UpdatePrototypeSamplingPlacement(bool previewVisible, bool isPropertiesPanelOpen, bool reviewFullWidth)
    {
        if (_prototypePreviewSamplingHost is null) return;
        var target = previewVisible ? _prototypePreviewSamplingHost : WorkbenchWorkspaceGrid;
        if (!ReferenceEquals(PrototypeSamplingBar.Parent, target))
        {
            var focused = XamlRoot is { } root ? Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) as Control : null;
            var restoreFocus = focused is not null && IsFocusedWithin(focused, PrototypeSamplingBar);
            MovePrototypeElement(PrototypeSamplingBar, target);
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
            DetachPrototypeElement(stops[index]);
            Grid.SetRow(stops[index], 0);
            Grid.SetColumn(stops[index], 0);
            hosts[index].Content = stops[index];
        }
        DetachPrototypeElement(MotorActionGrid);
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

    private void TrialRowsComboBox_TextSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
    {
        args.Handled = true;
        ViewModel.TrialRows = args.Text.Trim();
        TrialRowsComboBox.Text = ViewModel.TrialRows;
    }

    private void TrialRowsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is string rows)
            ViewModel.TrialRows = rows;
    }
}
