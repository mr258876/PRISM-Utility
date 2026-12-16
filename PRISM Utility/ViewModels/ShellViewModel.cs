using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.Views;

using Windows.UI;

namespace PRISM_Utility.ViewModels;

public partial class ShellViewModel : ObservableRecipient
{
    private readonly IScannerAccessCoordinator _scannerAccessCoordinator;
    private readonly IUiDispatcher _dispatcher;
    private bool _isScannerStatusRegistered;

    [ObservableProperty]
    public partial bool IsBackEnabled { get; set; }

    [ObservableProperty]
    public partial object? Selected { get; set; }

    [ObservableProperty]
    public partial string HeaderText { get; set; }

    [ObservableProperty]
    public partial string ScannerStatusText { get; set; }

    [ObservableProperty]
    public partial string ScannerStatusShortText { get; set; }

    [ObservableProperty]
    public partial Brush ScannerStatusDotBrush { get; set; }

    [ObservableProperty]
    public partial string ScannerStatusBadgeGlyph { get; set; }

    [ObservableProperty]
    public partial Brush ScannerStatusBadgeForegroundBrush { get; set; }

    public INavigationService NavigationService
    {
        get;
    }

    public INavigationViewService NavigationViewService
    {
        get;
    }

    public string ScannerConnectionFlyoutTitle => "Shell_ScannerConnectionFlyoutTitle".GetLocalizedOrFallback("Device connection");

    public string ScannerConnectionFlyoutDescription => "Shell_ScannerConnectionFlyoutDescription".GetLocalizedOrFallback("Connect or disconnect the PRISM scanner from the shared navigation entry.");

    public string ScannerConnectionUnavailableText => "Shell_ScannerConnectionUnavailable".GetLocalizedOrFallback("Raw scanner diagnostics owns the scanner. Release it before using the shared scanner connection.");

    public Visibility ScannerConnectionUnavailableVisibility => _scannerAccessCoordinator.Snapshot.ActiveMode == ScannerAccessMode.UsbDebugRaw
        ? Visibility.Visible
        : Visibility.Collapsed;

    public ShellViewModel(
        INavigationService navigationService,
        INavigationViewService navigationViewService,
        IScannerAccessCoordinator scannerAccessCoordinator,
        IUiDispatcher dispatcher,
        ScanDebugViewModel tuning,
        ScanViewModel scan,
        IScanFilmProfileWorkspace profileWorkspace)
    {
        NavigationService = navigationService;
        NavigationService.Navigated += OnNavigated;
        NavigationViewService = navigationViewService;
        _scannerAccessCoordinator = scannerAccessCoordinator;
        _dispatcher = dispatcher;

        ScannerStatusText = string.Empty;
        ScannerStatusShortText = string.Empty;
        HeaderText = string.Empty;
        ScannerStatusDotBrush = BuildStatusBrush("TextFillColorTertiaryBrush", Colors.Gray);
        ScannerStatusBadgeGlyph = ScannerStatusGlyphs.Offline;
        ScannerStatusBadgeForegroundBrush = BuildBadgeForegroundBrush(Colors.Black);

        InitializeWorkbench(tuning, scan, profileWorkspace);
        RegisterScannerStatus();
        UpdateScannerStatus(_scannerAccessCoordinator.Snapshot);
    }

    public void UnregisterNavigation()
    {
        NavigationService.Navigated -= OnNavigated;
        UnregisterScannerStatus();
        UnregisterWorkbench();
    }

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        IsBackEnabled = NavigationService.CanGoBack;
        _isSettingsWorkspace = e.SourcePageType == typeof(SettingsPage);
        OnPropertyChanged(nameof(ProfileBarVisibility));

        if (e.SourcePageType == typeof(SettingsPage))
        {
            Selected = NavigationViewService.SettingsItem;
            HeaderText = GetNavigationViewItemHeader(Selected);
            NotifyScannerConnectionCommandStates();
            return;
        }

        var selectedItem = NavigationViewService.GetSelectedItem(e.SourcePageType);
        if (selectedItem != null)
        {
            Selected = selectedItem;
            HeaderText = GetNavigationViewItemHeader(selectedItem);
        }

        NotifyScannerConnectionCommandStates();
    }

    private void RegisterScannerStatus()
    {
        if (_isScannerStatusRegistered)
            return;

        _scannerAccessCoordinator.SnapshotChanged += OnScannerAccessSnapshotChanged;
        _isScannerStatusRegistered = true;
    }

    private void UnregisterScannerStatus()
    {
        if (!_isScannerStatusRegistered)
            return;

        _scannerAccessCoordinator.SnapshotChanged -= OnScannerAccessSnapshotChanged;
        _isScannerStatusRegistered = false;
    }

    private void OnScannerAccessSnapshotChanged(object? sender, ScannerAccessSnapshot snapshot)
        => _dispatcher.TryEnqueue(() => UpdateScannerStatus(snapshot));

    private void UpdateScannerStatus(ScannerAccessSnapshot accessSnapshot)
    {
        var snapshot = accessSnapshot.ScannerSession;
        var targets = accessSnapshot.Targets;
        var status = BuildScannerStatus(snapshot, targets);
        ScannerStatusText = status.Text;
        ScannerStatusShortText = status.ShortText;
        ScannerStatusDotBrush = status.Brush;
        ScannerStatusBadgeGlyph = status.BadgeGlyph;
        ScannerStatusBadgeForegroundBrush = status.BadgeForegroundBrush;
        NotifyScannerConnectionCommandStates();
    }

    private object? ActivePageViewModel => NavigationService.Frame?.GetPageViewModel();

    // Device commands remain available from settings and results. Prefer the owning
    // workflow so a page change never switches the lifetime of a connected session.
    private object ScannerCommandViewModel => _scannerAccessCoordinator.Snapshot.ActiveMode switch
    {
        ScannerAccessMode.ScanWorkflow => Scan,
        ScannerAccessMode.ScanDebug => Tuning,
        _ => ActivePageViewModel is ScanViewModel ? Scan : Tuning
    };

    private IRelayCommand? GetActiveConnectCommand()
        => ScannerCommandViewModel switch
        {
            ScanViewModel viewModel => viewModel.ConnectDevicesCommand,
            ScanDebugViewModel viewModel => viewModel.ConnectDevicesCommand,
            _ => null
        };

    private IRelayCommand? GetActiveDisconnectCommand()
        => ScannerCommandViewModel switch
        {
            ScanViewModel viewModel => viewModel.DisconnectDevicesCommand,
            ScanDebugViewModel viewModel => viewModel.DisconnectDevicesCommand,
            _ => null
        };

    private ScannerAccessMode ActivePageAccessMode => ScannerCommandViewModel switch
    {
        ScanViewModel => ScannerAccessMode.ScanWorkflow,
        ScanDebugViewModel => ScannerAccessMode.ScanDebug,
        _ => ScannerAccessMode.None
    };

    private bool CanConnectScanner()
    {
        var activeMode = ActivePageAccessMode;
        if (activeMode != ScannerAccessMode.None)
            return GetActiveConnectCommand()?.CanExecute(null) == true && _scannerAccessCoordinator.CanActivate(activeMode);

        return CanConnectSharedScanner();
    }

    private bool CanDisconnectScanner()
    {
        var activeMode = ActivePageAccessMode;
        if (activeMode != ScannerAccessMode.None)
            return GetActiveDisconnectCommand()?.CanExecute(null) == true && _scannerAccessCoordinator.CanDeactivate(activeMode);

        return CanDisconnectSharedScanner();
    }

    [RelayCommand(CanExecute = nameof(CanConnectScanner))]
    private async Task ConnectScanner()
    {
        var activeMode = ActivePageAccessMode;
        if (activeMode != ScannerAccessMode.None && !_scannerAccessCoordinator.CanActivate(activeMode))
            return;

        if (await ExecuteActiveScannerCommandAsync(GetActiveConnectCommand()))
            return;

        if (activeMode != ScannerAccessMode.None)
            return;

        await _scannerAccessCoordinator.ActivateAsync(ScannerAccessMode.ScanWorkflow, CancellationToken.None);
    }

    [RelayCommand(CanExecute = nameof(CanDisconnectScanner))]
    private async Task DisconnectScanner()
    {
        var activeMode = ActivePageAccessMode;
        if (activeMode != ScannerAccessMode.None && !_scannerAccessCoordinator.CanDeactivate(activeMode))
            return;

        if (await ExecuteActiveScannerCommandAsync(GetActiveDisconnectCommand()))
            return;

        if (activeMode != ScannerAccessMode.None)
            return;

        await _scannerAccessCoordinator.DeactivateAsync(ScannerAccessMode.ScanWorkflow, CancellationToken.None);
    }

    private bool CanConnectSharedScanner()
        => GetActiveConnectCommand() is null && _scannerAccessCoordinator.CanActivate(ScannerAccessMode.ScanWorkflow);

    private bool CanDisconnectSharedScanner()
        => GetActiveDisconnectCommand() is null
           && _scannerAccessCoordinator.CanDeactivate(ScannerAccessMode.ScanWorkflow);

    [RelayCommand]
    private void NavigateToDeviceConfiguration()
        => NavigationService.NavigateTo(AppRoute.Settings, SettingsViewModel.DeviceChannelsNavigationParameter);

    private static string GetNavigationViewItemHeader(object? item)
        => item is ContentControl contentControl
            ? contentControl.Content?.ToString() ?? string.Empty
            : string.Empty;

    private static async Task<bool> ExecuteActiveScannerCommandAsync(IRelayCommand? command)
    {
        if (command?.CanExecute(null) != true)
            return false;

        if (command is IAsyncRelayCommand asyncCommand)
        {
            await asyncCommand.ExecuteAsync(null);
            return true;
        }

        command.Execute(null);
        return true;
    }

    private void NotifyScannerConnectionCommandStates()
    {
        ConnectScannerCommand.NotifyCanExecuteChanged();
        DisconnectScannerCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ScannerConnectionUnavailableVisibility));
    }

    private static ScannerShellStatus BuildScannerStatus(ScannerDeviceSessionSnapshot snapshot, ScanTargetState targets)
        => snapshot.State switch
        {
            ScannerSessionState.Running => new(
                "Shell_ScannerStatus_Running".GetLocalizedOrFallback("Scanner connected and running."),
                "Shell_ScannerStatusShort_Running".GetLocalizedOrFallback("Running"),
                BuildStatusBrush("SystemAccentColor", Colors.DodgerBlue),
                ScannerStatusGlyphs.Running,
                BuildBadgeForegroundBrush(Colors.White)),
            ScannerSessionState.Connected => new(
                "Shell_ScannerStatus_Connected".GetLocalizedOrFallback("Scanner connected and ready."),
                "Shell_ScannerStatusShort_Connected".GetLocalizedOrFallback("Connected"),
                BuildStatusBrush("SystemFillColorSuccessBrush", Colors.ForestGreen),
                ScannerStatusGlyphs.Connected,
                BuildBadgeForegroundBrush(Colors.White)),
            ScannerSessionState.Connecting => new(
                "Shell_ScannerStatus_Connecting".GetLocalizedOrFallback("Scanner detected. Connecting..."),
                "Shell_ScannerStatusShort_Connecting".GetLocalizedOrFallback("Connecting"),
                BuildStatusBrush("SystemFillColorCautionBrush", Colors.Goldenrod),
                ScannerStatusGlyphs.Connecting,
                BuildBadgeForegroundBrush(Colors.Black)),
            ScannerSessionState.ReconnectPrompt => new(
                "Shell_ScannerStatus_ReconnectPrompt".GetLocalizedOrFallback("Scanner reconnect required. Confirm reconnect to continue."),
                "Shell_ScannerStatusShort_ReconnectPrompt".GetLocalizedOrFallback("Reconnect"),
                BuildStatusBrush("SystemFillColorCautionBrush", Colors.DarkOrange),
                ScannerStatusGlyphs.ReconnectPrompt,
                BuildBadgeForegroundBrush(Colors.Black)),
            ScannerSessionState.Faulted => new(
                string.IsNullOrWhiteSpace(snapshot.Fault?.Message)
                    ? "Shell_ScannerStatus_Faulted".GetLocalizedOrFallback("Scanner faulted. Reconnect the scanner to recover.")
                    : "Shell_ScannerStatus_FaultedWithMessage".GetLocalizedFormatOrFallback("Scanner faulted: {0}", snapshot.Fault.Message),
                "Shell_ScannerStatusShort_Faulted".GetLocalizedOrFallback("Faulted"),
                BuildStatusBrush("SystemFillColorCriticalBrush", Colors.IndianRed),
                ScannerStatusGlyphs.Faulted,
                BuildBadgeForegroundBrush(Colors.White)),
            _ when targets.IsDevicesPresent => new(
                "Shell_ScannerStatus_Detected".GetLocalizedOrFallback("Scanner detected. Not connected."),
                "Shell_ScannerStatusShort_Detected".GetLocalizedOrFallback("Detected"),
                BuildStatusBrush("SystemFillColorCautionBrush", Colors.Goldenrod),
                ScannerStatusGlyphs.Detected,
                BuildBadgeForegroundBrush(Colors.Black)),
            _ => new(
                "Shell_ScannerStatus_NotDetected".GetLocalizedOrFallback("Scanner not detected. Connect the scanner USB devices."),
                "Shell_ScannerStatusShort_Offline".GetLocalizedOrFallback("Offline"),
                BuildStatusBrush("TextFillColorTertiaryBrush", Colors.Gray),
                ScannerStatusGlyphs.Offline,
                BuildBadgeForegroundBrush(Colors.Black))
        };

    private static Brush BuildStatusBrush(string resourceKey, Color fallbackColor)
        => Application.Current?.Resources.TryGetValue(resourceKey, out var resource) == true && resource is Brush brush
            ? brush
            : new SolidColorBrush(fallbackColor);

    private static Brush BuildBadgeForegroundBrush(Color color) => new SolidColorBrush(color);

    private static class ScannerStatusGlyphs
    {
        public const string Running = "\uE768";
        public const string Connected = "\uE73E";
        public const string Connecting = "\uE895";
        public const string ReconnectPrompt = "\uE72C";
        public const string Faulted = "\uE814";
        public const string Detected = "\uE9AE";
        public const string Offline = "\uE711";
    }

    private sealed record ScannerShellStatus(string Text, string ShortText, Brush Brush, string BadgeGlyph, Brush BadgeForegroundBrush);
}
