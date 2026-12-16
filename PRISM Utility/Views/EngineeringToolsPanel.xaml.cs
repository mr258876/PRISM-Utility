using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.ViewModels;

namespace PRISM_Utility.Views;

public sealed partial class EngineeringToolsPanel : UserControl
{
    public ScanDebugViewModel ViewModel { get; } = App.GetService<ScanDebugViewModel>();
    public ScanViewModel Scan { get; } = App.GetService<ScanViewModel>();
    private IReadOnlyList<string> LedNumbers { get; } = ["1", "2", "3", "4"];
    private string ClockHelp => "ScanDebug_IlluminationPulseClockHardwareHint.Text".GetLocalized();
    private readonly IAsyncRelayCommand[] _operations;
    private bool _settingMode;

    public EngineeringToolsPanel()
    {
        InitializeComponent();
        _operations = [
            ViewModel.TestLeftFocusMappingCommand, ViewModel.TestRightFocusMappingCommand,
            ViewModel.TestIlluminationSteadyCommand, ViewModel.TestIlluminationAcquisitionSyncCommand,
            ViewModel.TestIlluminationOffCommand, ViewModel.RefreshIlluminationCommand,
            ViewModel.ApplyIlluminationCommand
        ];
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        foreach (var command in _operations)
            command.PropertyChanged += OnCommandChanged;
        ViewModel.TestIlluminationSteadyCommand.CanExecuteChanged += OnTestAvailabilityChanged;
        OnTestAvailabilityChanged(null, EventArgs.Empty);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        foreach (var command in _operations)
            command.PropertyChanged -= OnCommandChanged;
        ViewModel.TestIlluminationSteadyCommand.CanExecuteChanged -= OnTestAvailabilityChanged;
    }

    private void OnTestAvailabilityChanged(object? sender, EventArgs e)
    {
        var unavailable = !ViewModel.IsApplyingIllumination && !ViewModel.TestIlluminationSteadyCommand.CanExecute(null);
        UnavailableReason.Visibility = unavailable ? Visibility.Visible : Visibility.Collapsed;
        if (unavailable)
            IlluminationFeedback.Visibility = Visibility.Collapsed;
    }

    // The global task bar reports progress. Keep the final status beside the action
    // that produced it, even when an operation completes synchronously.
    private void OnCommandChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(IAsyncRelayCommand.ExecutionTask)
            || sender is not IAsyncRelayCommand { IsRunning: false } command) return;
        if (command == ViewModel.TestLeftFocusMappingCommand || command == ViewModel.TestRightFocusMappingCommand)
            SetFeedback(MotorFeedback, ViewModel.FocusMappingStatusText);
        else if (command == ViewModel.ApplyIlluminationCommand)
            SetFeedback(RawFeedback, RawResult());
        else if (command == ViewModel.RefreshIlluminationCommand)
            SetFeedback(RawFeedback, ViewModel.StatusText);
        else
            SetFeedback(IlluminationFeedback, ViewModel.StatusText);
    }

    private void FillFromSnapshot_Click(object sender, RoutedEventArgs e)
    {
        _settingMode = true;
        try
        {
            if (ViewModel.TryFillRawFromSnapshot())
                SetFeedback(RawFeedback, string.Empty);
        }
        finally { _settingMode = false; }
    }

    private void CopyRaw_Click(object sender, RoutedEventArgs e)
    {
        // WinUI raises Click before executing the bound command.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded) return;
            SetFeedback(RawFeedback, ViewModel.RawIlluminationValidationIssues.Count != 0
                ? RawResult()
                : ViewModel.HasUnpublishedWorkbenchInput
                    ? ViewModel.CurrentFilmProfileValidationIssueDisplays.FirstOrDefault()?.Message ?? ViewModel.FilmProfileSaveHintText
                    : "Engineering_Copied".GetLocalized());
        });
    }

    private string RawResult()
    {
        // Keep the precise field path in the diagnostic log, while the inline
        // message already names the LED and field in the current language.
        var status = ViewModel.StatusText;
        var issue = ViewModel.RawIlluminationValidationIssues.FirstOrDefault();
        if (issue?.Code != ScanIlluminationValidationCode.InvalidNumericInput) return status;
        var prefix = $"{issue.FieldPath}: ";
        return status.StartsWith(prefix, StringComparison.Ordinal) ? status[prefix.Length..] : status;
    }

    private static void SetFeedback(TextBlock target, string text)
    {
        target.Text = text;
        target.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool HardwareIdle(bool workbenchBusy, bool scanning, bool exporting)
        => !workbenchBusy && !scanning && !exporting;

    private bool CanCopyToDraft(bool hasPendingScanInput, bool profileBusy)
        => !hasPendingScanInput && !profileBusy;

    private string FieldName(string led, string resourceKey) => $"{led} · {resourceKey.GetLocalized()}";

    private Visibility SnapshotVisibility(bool connected, ScanIlluminationState? state)
        => connected && state is not null ? Visibility.Visible : Visibility.Collapsed;

    private int ModeIndex(bool steady, bool sync) => steady ? 1 : sync ? 2 : 0;

    private string DeviceMode(bool steady, bool sync)
        => ViewModel.IlluminationWorkModeOptions[ModeIndex(steady, sync)];

    // The two device masks are mutually exclusive for each LED. Present one selector
    // so an overlapping steady/sync combination cannot be entered.
    private void RawMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingMode || sender is not ComboBox { SelectedIndex: >= 0 } combo) return;
        var steady = combo.SelectedIndex == 1;
        var sync = combo.SelectedIndex == 2;
        _settingMode = true;
        try
        {
            switch (combo.Tag)
            {
                case "1": (ViewModel.IsRawLed1SteadyEnabled, ViewModel.IsRawLed1SyncEnabled) = (steady, sync); break;
                case "2": (ViewModel.IsRawLed2SteadyEnabled, ViewModel.IsRawLed2SyncEnabled) = (steady, sync); break;
                case "3": (ViewModel.IsRawLed3SteadyEnabled, ViewModel.IsRawLed3SyncEnabled) = (steady, sync); break;
                case "4": (ViewModel.IsRawLed4SteadyEnabled, ViewModel.IsRawLed4SyncEnabled) = (steady, sync); break;
            }
        }
        finally { _settingMode = false; }
    }

    private void MotorRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 660;
        Grid.SetRow(MotorActions, narrow ? 1 : 0);
        Grid.SetColumn(MotorActions, narrow ? 0 : 1);
        Grid.SetColumnSpan(MotorActions, narrow ? 2 : 1);
    }

    private void OpenMotorSettings_Click(object sender, RoutedEventArgs e)
        => App.GetService<INavigationService>().NavigateTo(AppRoute.Settings, "motors");
}
