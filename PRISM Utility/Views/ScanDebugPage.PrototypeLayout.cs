using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.Views;

public sealed partial class ScanDebugPage
{
    private TaskCompletionSource<object?> _workbenchNavigationReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Panel? _prototypePreviewSamplingHost;
    private bool _isSynchronizingTrialRows;
    private bool _isCancelingTrialRowsEdit;

    internal Task WaitForWorkbenchNavigationReadyAsync(CancellationToken cancellationToken)
        => _workbenchNavigationReady.Task.WaitAsync(cancellationToken);

    private void RetireWorkbenchNavigationReady()
    {
        WorkbenchDataExportFlyout.Hide();
        PreviewToolsFlyout.Hide();
        var retiring = _workbenchNavigationReady;
        _workbenchNavigationReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        retiring.TrySetCanceled();
    }

    private void ComposePrototypeWorkbench()
    {
        _prototypePreviewSamplingHost = (Panel)WorkbenchPreviewColumnContent.Child;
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

    private void UpdatePrototypeSamplingPlacement(bool previewVisible, bool reviewFullWidth)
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
            if (restoreFocus && !reviewFullWidth)
                EnqueueForCurrentActivation(() => focused!.Focus(FocusState.Programmatic));
        }
        Grid.SetRow(PrototypeSamplingBar, previewVisible ? 1 : 3);
        PrototypeSamplingBar.Visibility = ToVisibility(!reviewFullWidth);
    }

    private void MotorAxisSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_activeWorkbenchSectionIndex != 5 || MotionContent is null || _isSynchronizingWorkbenchSection)
            return;

        if (sender.SelectedItem is not { Tag: string id } || !int.TryParse(id, out var axis) || axis is < 1 or > 3)
        {
            sender.SelectedItem = sender.Items[_selectedMotorAxis - 1];
            return;
        }
        if (axis == _selectedMotorAxis)
            return;

        SelectMotorAxis(axis);
        MotionScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void CalibrationModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AutoCalibrateButton is null || BwAutoBlackButton is null || BwAutoWhiteButton is null) return;
        var mode = CalibrationModeComboBox.SelectedIndex;
        AutoCalibrateButton.Visibility = ToVisibility(mode == 0);
        BwAutoBlackButton.Visibility = ToVisibility(mode == 1);
        BwAutoWhiteButton.Visibility = ToVisibility(mode == 2);
    }

    private void AdcRangeInput_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string selection })
        {
            ViewModel.SelectedAdcRoiSelection = selection;
            ViewModel.SelectedRoiSelection = selection;
        }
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
