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
    private enum SettingsSection { Connection, Motors, Lights, Geometry, Transfer, Output, Application, About }
    private SettingsSection _section;
    private readonly Dictionary<SettingsSection, double> _sectionOffsets = [];
    private bool _isSynchronizingSection;
    private bool _isLeaveDialogOpen;
    private bool _allowNavigationAfterSave;
    private bool _isActive;
    private bool _isNarrow;
    private bool _focusClockOnLoad;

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
        var target = parameter as string;
        var section = target switch
        {
            SettingsViewModel.DeviceChannelsNavigationParameter or "lights" => SettingsSection.Lights,
            "motors" or "motion" => SettingsSection.Motors,
            "geometry" => SettingsSection.Geometry,
            "usb" or "transfer" or "advanced" => SettingsSection.Transfer,
            "application" or "app" => SettingsSection.Application,
            "about" => SettingsSection.About,
            "output" => SettingsSection.Output,
            "connection" or "clock" => SettingsSection.Connection,
            _ => _section
        };
        var changed = section != _section;
        if (changed) SetSection(section);
        if (target == "clock")
        {
            _focusClockOnLoad = true;
            QueueClockInputFocus();
        }
        return changed || target == "clock";
    }

    private void SettingsCategoryList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_isSynchronizingSection || SettingsCategoryList.SelectedItem is not ListViewItem { Tag: string tag }) return;
        if (Enum.TryParse<SettingsSection>(tag, out var section)) SetSection(section);
    }

    private void SetSection(SettingsSection section)
    {
        if (SettingsScrollViewer is null) return;
        _focusClockOnLoad = false;
        _sectionOffsets[_section] = SettingsScrollViewer.VerticalOffset;
        _section = section;
        _isSynchronizingSection = true;
        try
        {
            SettingsCategoryList.SelectedItem = SettingsCategoryList.Items.OfType<ListViewItem>().First(item => Equals(item.Tag, section.ToString()));
        }
        finally { _isSynchronizingSection = false; }
        ConnectionSettingsPanel.Visibility = section == SettingsSection.Connection ? Visibility.Visible : Visibility.Collapsed;
        MotorSettingsPanel.Visibility = section == SettingsSection.Motors ? Visibility.Visible : Visibility.Collapsed;
        LightSettingsPanel.Visibility = section == SettingsSection.Lights ? Visibility.Visible : Visibility.Collapsed;
        GeometrySettingsPanel.Visibility = section == SettingsSection.Geometry ? Visibility.Visible : Visibility.Collapsed;
        TransferSettingsPanel.Visibility = section == SettingsSection.Transfer ? Visibility.Visible : Visibility.Collapsed;
        OutputSettingsPanel.Visibility = section == SettingsSection.Output ? Visibility.Visible : Visibility.Collapsed;
        ApplicationSettingsPanel.Visibility = section == SettingsSection.Application ? Visibility.Visible : Visibility.Collapsed;
        AboutSettingsPanel.Visibility = section == SettingsSection.About ? Visibility.Visible : Visibility.Collapsed;
        UpdateDeviceEditingState();
        if (IsLoaded)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsLoaded || _section != section) return;
                UpdateLayout();
                SettingsScrollViewer.ChangeView(null, _sectionOffsets.GetValueOrDefault(section), null, true);
            });
    }

    private void SettingsRoot_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var narrow = args.NewSize.Width < 760;
        if (_isNarrow == narrow) return;
        _isNarrow = narrow;
        SettingsCategoryColumn.Width = narrow ? new GridLength(0) : new GridLength(180);
        Grid.SetColumnSpan(SettingsCategoryList, narrow ? 2 : 1);
        Grid.SetRowSpan(SettingsCategoryList, narrow ? 1 : 3);
        SettingsCategoryList.Margin = new Thickness(0, 0, 0, narrow ? 14 : 0);
        Grid.SetColumn(SettingsSectionHeading, narrow ? 0 : 1);
        Grid.SetColumnSpan(SettingsSectionHeading, narrow ? 2 : 1);
        Grid.SetColumn(SettingsScrollViewer, narrow ? 0 : 1);
        Grid.SetColumnSpan(SettingsScrollViewer, narrow ? 2 : 1);
        SettingsCategoryList.ItemsPanel = (ItemsPanelTemplate)Resources[narrow ? "SettingsCategoryHorizontalPanel" : "SettingsCategoryVerticalPanel"];
        SettingsCategoryList.MaxHeight = narrow ? 64 : double.PositiveInfinity;
        ScrollViewer.SetHorizontalScrollBarVisibility(SettingsCategoryList, narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(SettingsCategoryList, narrow ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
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
        QueueClockInputFocus();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.Start(this);
#endif
    }

    private void QueueClockInputFocus()
    {
        if (!_focusClockOnLoad || !IsLoaded) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_focusClockOnLoad || !IsLoaded || _section != SettingsSection.Connection) return;
            _focusClockOnLoad = false;
            UpdateLayout();
            SettingsSystemClockTextBox.StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = false,
                VerticalAlignmentRatio = 0.5
            });
            if (SettingsSystemClockTextBox.Focus(FocusState.Programmatic))
                SettingsSystemClockTextBox.SelectAll();
        });
    }

    private void OnSettingsStateChanged(object? sender, PropertyChangedEventArgs args) => UpdateDeviceEditingState();

    private void UpdateDeviceEditingState()
    {
        // The calibration prompt belongs to the current shell, which a language change replaces.
        ViewModel.IsLanguageChangeBlocked = Workbench.IsAutoCalibrating || Workbench.IsCalibrationRepositoryOperationRunning;
        var editable = ViewModel.IsDeviceSettingsLoaded && !IsHardwareOperationRunning;
        MotorSettingsPanel.IsEnabled = LightSettingsPanel.IsEnabled = GeometrySettingsPanel.IsEnabled = editable;
        ConnectionClockPanel.IsEnabled = !IsHardwareOperationRunning;
        TransferSettingsPanel.IsEnabled = !IsHardwareOperationRunning;
        DeviceSaveBar.IsEnabled = editable;
        DeviceSaveBar.Visibility = _section is SettingsSection.Motors or SettingsSection.Lights or SettingsSection.Geometry
            || ViewModel.HasDeviceSettingsChanges ? Visibility.Visible : Visibility.Collapsed;
        SettingsBusyInfo.IsOpen = IsHardwareOperationRunning && (_section is SettingsSection.Connection or SettingsSection.Motors
            or SettingsSection.Lights or SettingsSection.Geometry or SettingsSection.Transfer);
    }

    protected override async void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        if (_allowNavigationAfterSave || !ViewModel.HasDeviceSettingsChanges) return;
        e.Cancel = true;
        if (_isLeaveDialogOpen) return;
        var mode = e.NavigationMode;
        var destinationType = e.SourcePageType;
        var parameter = e.Parameter;
        var clearNavigation = Frame.Tag is true;
        try
        {
            if (!await ConfirmDeviceSettingsLeaveAsync()) return;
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
            DeviceSettingsGroup.Lights => SettingsSection.Lights,
            DeviceSettingsGroup.Geometry => SettingsSection.Geometry,
            _ => SettingsSection.Motors
        };
        if (section != _section) SetSection(section);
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
    internal bool VisualQaLeaveDialogOpen => _isLeaveDialogOpen;

    internal void SelectVisualQaSection(string? section)
    {
        if (section is null) return;
        if (section is "clock" or "clockDraft")
        {
            TryNavigateWithinSettings("clock");
            if (section == "clockDraft")
                SettingsSystemClockTextBox.Text = "100";
            return;
        }
        var requested = section switch
        {
            "Connection" => SettingsSection.Connection,
            "Motors" => SettingsSection.Motors,
            "Lights" => SettingsSection.Lights,
            "Geometry" => SettingsSection.Geometry,
            "Transfer" => SettingsSection.Transfer,
            "Output" => SettingsSection.Output,
            "Application" => SettingsSection.Application,
            "About" => SettingsSection.About,
            _ => throw new InvalidOperationException($"Unsupported settings visual QA section '{section}'.")
        };
        SetSection(requested);
    }
#endif

    private async void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _isActive = false;
        _focusClockOnLoad = false;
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
