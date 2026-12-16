using System.ComponentModel;
using PRISM_Utility.Core.Contracts.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Media;
using PRISM_Utility.Contracts.ViewModels;
using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.ViewModels;

namespace PRISM_Utility.Views;

public sealed partial class SettingsPage : Page, IPageViewModelHost<SettingsViewModel>
{
    private readonly IPrismLogger _logger = App.GetService<IPrismLogger>();
    private enum SettingsSection { Connection, Motors, Channels, Application, Engineering }
    private SettingsSection _section;
    private readonly Dictionary<SettingsSection, double> _sectionOffsets = [];
    private bool _isLeaveDialogOpen;
    private bool _allowNavigationAfterSave;
    private bool _isActive;
    private FrameworkElement? _pendingSectionTarget;

    public SettingsViewModel ViewModel { get; }
    public ScanDebugViewModel Workbench { get; }
    public ScanViewModel Scan { get; }
    private bool IsHardwareOperationRunning => Workbench.HasActiveWorkbenchOperation || Scan.IsRunning || Scan.IsOutputOperationRunning;

    public SettingsPage()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        Workbench = App.GetService<ScanDebugViewModel>();
        Scan = App.GetService<ScanViewModel>();
        ViewModel.ConfirmDeviceSettingsLeaveAsync = ConfirmDeviceSettingsLeaveAsync;
        InitializeComponent();
        SetSection(SettingsSection.Connection);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        TryNavigateWithinSettings(e.Parameter);
    }

    internal bool TryNavigateWithinSettings(object? parameter)
    {
        // Existing workspace shortcuts still point to individual controls within the tabs.
        (SettingsSection Section, FrameworkElement? Target) route = parameter switch
        {
            "clock" => (SettingsSection.Connection, SettingsSystemClockTextBox),
            "connection" or "overview" => (SettingsSection.Connection, ConnectionSettingsPanel),
            "usb" or "transfer" or "advanced" => (SettingsSection.Connection, TransferSettingsPanel),
            "motors" or "motion" => (SettingsSection.Motors, null),
            SettingsViewModel.DeviceChannelsNavigationParameter or "lights" => (SettingsSection.Channels, LightSettingsPanel),
            "geometry" => (SettingsSection.Channels, GeometrySettingsPanel),
            "channels" => (SettingsSection.Channels, null),
            "application" or "app" => (SettingsSection.Application, ApplicationSettingsPanel),
            "output" => (SettingsSection.Application, OutputSettingsPanel),
            "about" => (SettingsSection.Application, AboutSettingsPanel),
            "engineering" => (SettingsSection.Engineering, null),
            _ => (_section, null)
        };
        if (route.Section == _section && route.Target is null) return false;
        _ = ShowSectionAsync(route.Section, route.Target);
        return true;
    }

    private async void SettingsCategoryList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (SettingsCategoryList.SelectedItem is null)
        {
            if (IsLoaded) SelectCurrentTab();
            return;
        }
        if (SettingsCategoryList.SelectedItem is not ListViewItem { Tag: string tag }
            || !Enum.TryParse<SettingsSection>(tag, out var section) || section == _section)
            return;

        // Keep the highlighted tab and the editor together while the leave dialog is open.
        if (_section == SettingsSection.Engineering && Workbench.HasPendingEngineeringIllumination)
            SelectCurrentTab();
        await ShowSectionAsync(section);
    }

    private void SelectCurrentTab()
    {
        var tag = _section.ToString();
        var tab = SettingsCategoryList.Items.OfType<ListViewItem>().Single(item => item.Tag as string == tag);
        SettingsCategoryList.SelectedItem = tab;
        if (IsLoaded) SettingsCategoryList.ScrollIntoView(tab);
    }

    private async Task<bool> ShowSectionAsync(SettingsSection section, FrameworkElement? target = null)
    {
        if (_section == SettingsSection.Engineering && section != _section)
        {
            try
            {
                if (!await ConfirmEngineeringLeaveAsync() || !_isActive || _section != SettingsSection.Engineering)
                    return false;
            }
            catch (Exception error)
            {
                _logger.TryLog(PrismLogLevel.Error, "Settings", "Unable to leave engineering settings.", error);
                return false;
            }
        }

        if (section != _section) SetSection(section);
        _pendingSectionTarget = target;
        QueueSectionScroll();
        return true;
    }

    private void SetSection(SettingsSection section)
    {
        if (IsLoaded) _sectionOffsets[_section] = SettingsScrollViewer.VerticalOffset;
        _section = section;
        SelectCurrentTab();
        ConnectionGroup.Visibility = section == SettingsSection.Connection ? Visibility.Visible : Visibility.Collapsed;
        MotorSettingsPanel.Visibility = section == SettingsSection.Motors ? Visibility.Visible : Visibility.Collapsed;
        ChannelsGroup.Visibility = section == SettingsSection.Channels ? Visibility.Visible : Visibility.Collapsed;
        ApplicationGroup.Visibility = section == SettingsSection.Application ? Visibility.Visible : Visibility.Collapsed;
        EngineeringSettingsPanel.Visibility = section == SettingsSection.Engineering ? Visibility.Visible : Visibility.Collapsed;
        UpdateDeviceEditingState();
    }

    private void MotorAssignments_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var grid = (CommunityToolkit.WinUI.Controls.UniformGrid)sender;
        var count = grid.Children.Count;
        grid.Columns = args.NewSize.Width >= count * 176 + (count - 1) * grid.ColumnSpacing ? count : 1;
    }

    private void LedMappingGrid_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        const double minimumFieldWidth = 180;
        var grid = (CommunityToolkit.WinUI.Controls.UniformGrid)sender;
        grid.Columns = args.NewSize.Width >= 4 * minimumFieldWidth + 3 * grid.ColumnSpacing ? 4 : 2;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_isActive) return;
        _isActive = true;
        ViewModel.PropertyChanged += OnSettingsStateChanged;
        Workbench.PropertyChanged += OnSettingsStateChanged;
        Scan.PropertyChanged += OnSettingsStateChanged;
        if (App.MainWindow.Content is ShellPage shell)
        {
            SettingsConnectButton.Command = shell.ViewModel.ConnectScannerCommand;
            SettingsDisconnectButton.Command = shell.ViewModel.DisconnectScannerCommand;
        }
        UpdateDeviceEditingState();
        QueueSectionScroll();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.Start(this);
#endif
    }

    private void QueueSectionScroll()
    {
        if (!IsLoaded) return;
        var section = _section;
        var target = _pendingSectionTarget;
        _pendingSectionTarget = null;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || section != _section) return;
            UpdateLayout();
            if (target is null)
            {
                SettingsScrollViewer.ChangeView(null, _sectionOffsets.GetValueOrDefault(section), null, true);
                return;
            }
            target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
            if (target == SettingsSystemClockTextBox && SettingsSystemClockTextBox.Focus(FocusState.Programmatic))
                SettingsSystemClockTextBox.SelectAll();
        });
    }

    private void OnSettingsStateChanged(object? sender, PropertyChangedEventArgs args) => UpdateDeviceEditingState();

    private Visibility WarningVisibility(string message)
        => string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;

    private void UpdateDeviceEditingState()
    {
        // The calibration prompt belongs to the current shell, which a language change replaces.
        ViewModel.IsLanguageChangeBlocked = Workbench.IsAutoCalibrating || Workbench.IsCalibrationRepositoryOperationRunning;
        var editable = ViewModel.IsDeviceSettingsLoaded && !IsHardwareOperationRunning;
        MotorSettingsPanel.IsEnabled = LightSettingsPanel.IsEnabled = GeometrySettingsPanel.IsEnabled = editable;
        ConnectionClockPanel.IsEnabled = !IsHardwareOperationRunning;
        TransferSettingsPanel.IsEnabled = !IsHardwareOperationRunning;
        DeviceSaveBar.IsEnabled = editable;
        DeviceSaveBar.Visibility = _section is SettingsSection.Motors or SettingsSection.Channels
            || ViewModel.HasDeviceSettingsChanges ? Visibility.Visible : Visibility.Collapsed;
        SettingsBusyInfo.IsOpen = IsHardwareOperationRunning && (_section is SettingsSection.Connection or SettingsSection.Motors
            or SettingsSection.Channels);
    }

    protected override async void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        if (_allowNavigationAfterSave) return;
        var checkIllumination = _section == SettingsSection.Engineering && Workbench.HasPendingEngineeringIllumination;
        if (!checkIllumination && !ViewModel.HasDeviceSettingsChanges) return;
        e.Cancel = true;
        if (_isLeaveDialogOpen) return;
        var mode = e.NavigationMode;
        var destinationType = e.SourcePageType;
        var parameter = e.Parameter;
        var clearNavigation = Frame.Tag is true;
        try
        {
            if (!await ConfirmDeviceSettingsLeaveAsync()) return;
            if (checkIllumination && !await ConfirmEngineeringLeaveAsync()) return;
            if (!IsLoaded || !ReferenceEquals(Frame?.Content, this)) return;
            _allowNavigationAfterSave = true;
            var navigation = App.GetService<INavigationService>();
            if (mode == NavigationMode.Back) navigation.GoBack();
            else if (mode == NavigationMode.Forward) Frame.GoForward();
            else
            {
                var pages = App.GetService<IPageService>();
                var route = Enum.GetValues<AppRoute>().First(route => pages.GetPageType(route) == destinationType);
                navigation.NavigateTo(route, parameter, clearNavigation);
            }
        }
        catch (Exception error) { _logger.TryLog(PrismLogLevel.Error, "Settings", "Unable to leave device settings.", error); }
        finally { _allowNavigationAfterSave = false; }
    }

    private async Task<bool> ConfirmDeviceSettingsLeaveAsync()
    {
        if (!ViewModel.HasDeviceSettingsChanges) return true;
        if (_isLeaveDialogOpen) return false;
        if (IsHardwareOperationRunning)
        {
            SettingsBusyInfo.IsOpen = true;
            return false;
        }
        _isLeaveDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
                Title = "Settings_DeviceLeaveTitle".GetLocalized(), Content = "Settings_DeviceLeaveMessage".GetLocalized(),
                PrimaryButtonText = "Settings_DeviceSaveAndLeave".GetLocalized(), SecondaryButtonText = "Settings_DeviceDiscardAndLeave".GetLocalized(),
                CloseButtonText = "Settings_DeviceKeepEditing".GetLocalized(), DefaultButton = ContentDialogButton.Primary
            };
            var result = App.MainWindow.Content is ShellPage shell ? await shell.ShowDecisionAsync(dialog) : await dialog.ShowAsync();
            if (result == ContentDialogResult.None) return false;
            if (ViewModel.SaveDeviceSettingsCommand.ExecutionTask is { } saving) await saving;
            if (result == ContentDialogResult.Primary)
                await SaveCurrentSettingsAsync();
            else ViewModel.RevertDeviceSettingsCommand.Execute(null);
            return !ViewModel.HasDeviceSettingsChanges;
        }
        finally { _isLeaveDialogOpen = false; }
    }

    internal async Task SaveCurrentSettingsAsync()
    {
        if (IsHardwareOperationRunning || !ViewModel.CanSaveDeviceSettings) return;

        await ViewModel.SaveDeviceSettingsCommand.ExecuteAsync(null);
        if (!IsLoaded) return;
        if (ViewModel.DeviceSettingsValidationIssue is not { } issue)
        {
            if (ViewModel.HasDeviceSettingsChanges && ViewModel.HasSettingsPersistenceError)
                SettingsPersistenceErrorBar.StartBringIntoView();
            return;
        }

        var section = issue.Group switch
        {
            DeviceSettingsGroup.Lights or DeviceSettingsGroup.Geometry => SettingsSection.Channels,
            _ => SettingsSection.Motors
        };
        if (section != _section && !await ShowSectionAsync(section)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || _section != section || ViewModel.DeviceSettingsValidationIssue != issue) return;
            UpdateLayout();
            FrameworkElement? scope = this;
            if (issue.MotorIndex is { } motor)
            {
                var row = MotorMechanicsFields.ContainerFromIndex(motor);
                if (row is null || VisualTreeHelper.GetChildrenCount(row) == 0) return;
                scope = VisualTreeHelper.GetChild(row, 0) as FrameworkElement;
            }
            if (scope?.FindName("Field" + issue.Field) is not Control field) return;
            field.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
            if (field.Focus(FocusState.Programmatic) && field is TextBox text) text.SelectAll();
        });
    }

    private async void SaveDeviceSettings_Click(object sender, RoutedEventArgs args) => await SaveCurrentSettingsAsync();

    private void SettingRow_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is not Grid row || row.Children.Count < 2 || row.Children[1] is not FrameworkElement control) return;
        var stacked = args.NewSize.Width < 560;
        Grid.SetColumn(control, stacked ? 0 : 1); Grid.SetRow(control, stacked ? 1 : 0);
        control.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        row.ColumnSpacing = stacked ? 0 : 24; row.RowSpacing = stacked ? 12 : 0;
    }

    private void ThemeSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { SelectedValue: ElementTheme theme } && ViewModel.ElementTheme != theme)
            ViewModel.SwitchThemeCommand.Execute(theme);
    }

    private Visibility TextVisibility(string? text) =>
        string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;

#if PRISM_VISUAL_QA
    internal string VisualQaSection => _section.ToString();
    internal string? VisualQaMenuLabel => (SettingsCategoryList.SelectedItem as ListViewItem)?.Content is StackPanel row
        ? row.Children.OfType<TextBlock>().Single().Text : null;
    internal bool VisualQaLeaveDialogOpen => _isLeaveDialogOpen;

    internal void SelectVisualQaSection(string? section)
    {
        if (section is null) return;
        if (section == "engineeringRaw" && _section == SettingsSection.Engineering)
        {
            var raw = (Expander)EngineeringTools.FindName("RawIlluminationExpander");
            raw.IsExpanded = true;
            return;
        }
        if (section is "clock" or "clockDraft")
        {
            TryNavigateWithinSettings("clock");
            if (section == "clockDraft")
                SettingsSystemClockTextBox.Text = "100";
            return;
        }
        if (section is "Connection" or "Motors" or "Channels" or "Application" or "Engineering"
            or "Lights" or "Geometry" or "Transfer" or "Output" or "About")
            TryNavigateWithinSettings(section.ToLowerInvariant());
        else
            throw new InvalidOperationException($"Unsupported settings visual QA section '{section}'.");
    }
#endif

    private async void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _isActive = false;
        _pendingSectionTarget = null;
        ViewModel.PropertyChanged -= OnSettingsStateChanged;
        Workbench.PropertyChanged -= OnSettingsStateChanged;
        Scan.PropertyChanged -= OnSettingsStateChanged;
        ViewModel.ConfirmDeviceSettingsLeaveAsync = null;
#if PRISM_VISUAL_QA
        await PrismVisualQaCaptureService.StopAsync(this);
#endif
        try { await ViewModel.TeardownSettingsPersistenceAsync(); }
        catch (OperationCanceledException) { _logger.TryLog(PrismLogLevel.Warning, "Settings.Persistence", "Settings persistence unload flush timed out."); }
    }
}
