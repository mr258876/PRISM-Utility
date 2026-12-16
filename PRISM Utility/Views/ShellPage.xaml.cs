using System;
using System.ComponentModel;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.ViewModels;

using Windows.System;

using static CommunityToolkit.WinUI.DependencyObjectExtensions;

namespace PRISM_Utility.Views;

public sealed partial class ShellPage : Page
{
    private const string ScannerStatusRunningGlyph = "\uE768";
    private static readonly string[] ScannerStatusRunningBadgeGlyphs =
    {
        "\uE846",
        "\uE847",
        "\uE84E",
        "\uE84F"
    };

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _scannerStatusBadgeTimer;
    private int _scannerStatusBadgeFrameIndex;
    private XamlRoot? _titleBarRoot;
#if PRISM_VISUAL_QA
    internal string GetVisualQaContentMargin() => PageContentHost.Margin.ToString();
#endif

    public ShellViewModel ViewModel
    {
        get;
    }

    public ShellPage(ShellViewModel viewModel)
    {
        ViewModel = viewModel;
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Shell XAML construction started");
#endif
        InitializeComponent();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Shell XAML construction completed");
#endif

        ViewModel.NavigationService.Frame = NavigationFrame;
        ViewModel.NavigationViewService.Initialize(NavigationViewControl);
        NavigationViewControl.DisplayModeChanged += (navigation, _) => AlignNavigationBackButton(navigation);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        RefreshScannerStatusBadgeIcon();
        InitializeWorkbenchHost();

        // TODO: Set the title bar icon by updating /Assets/WindowIcon.ico.
        // A custom title bar is required for full window theme and Mica support.
        // https://docs.microsoft.com/windows/apps/develop/title-bar?tabs=winui3#full-customization
        App.MainWindow.ExtendsContentIntoTitleBar = true;
        App.MainWindow.SetTitleBar(AppTitleBar);
        if (AppWindowTitleBar.IsCustomizationSupported())
            App.MainWindow.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        App.MainWindow.Activated += MainWindow_Activated;
        Unloaded += OnUnloaded;
        AppTitleBarText.Text = "AppDisplayName".GetLocalized();
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Shell host construction completed");
#endif
    }

    private void OnLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        TitleBarHelper.UpdateTitleBar(RequestedTheme);
        _titleBarRoot = XamlRoot;
        _titleBarRoot.Changed += OnTitleBarRootChanged;
        UpdateTitleBarLayout(_titleBarRoot);
        AlignNavigationBackButton(NavigationViewControl);

        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu));
        KeyboardAccelerators.Add(BuildKeyboardAccelerator(VirtualKey.GoBack));
    }

    private void OnTitleBarRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
        => UpdateTitleBarLayout(sender);

    private void UpdateTitleBarLayout(XamlRoot root)
    {
        var titleBar = App.MainWindow.AppWindow.TitleBar;
        if (titleBar.Height <= 0)
            return;

        // Native caption metrics are in client pixels, while XAML layout uses DIPs.
        var scale = root.RasterizationScale;
        TitleBarRow.Height = new GridLength(titleBar.Height / scale);
        TitleBarLayout.Padding = new Thickness(18 + titleBar.LeftInset / scale, 0, 6 + titleBar.RightInset / scale, 0);
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        App.AppTitlebar = AppTitleBarText as UIElement;
    }

    private static void AlignNavigationBackButton(NavigationView navigation)
    {
        // WinUI sizes the native Back button for the compact pane even when the pane is expanded.
        if (navigation.FindDescendant<Button>(b => b.Name == "NavigationViewBackButton") is not { } back)
            return;

        var width = navigation.DisplayMode == NavigationViewDisplayMode.Expanded
            ? navigation.OpenPaneLength : navigation.CompactPaneLength;
        back.Width = width - back.Margin.Left - back.Margin.Right;
    }

    private NavigationViewBackButtonVisible BackButtonVisibility(bool canGoBack)
        => canGoBack ? NavigationViewBackButtonVisible.Visible : NavigationViewBackButtonVisible.Collapsed;

    internal void ShowScannerConnectionFlyout(FrameworkElement? anchor = null)
        => ScannerConnectionFlyout.ShowAt(anchor ?? ScannerConnectionButton);

    private void DeviceConfigurationButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.NavigationService.NavigateTo(PRISM_Utility.Contracts.Navigation.AppRoute.Settings, "connection");
        ScannerConnectionFlyout.Hide();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.ScannerStatusBadgeGlyph))
        {
            RefreshScannerStatusBadgeIcon();
        }
    }

    private void RefreshScannerStatusBadgeIcon()
    {
        if (ViewModel.ScannerStatusBadgeGlyph == ScannerStatusRunningGlyph)
        {
            StartScannerStatusBadgeAnimation();
            return;
        }

        StopScannerStatusBadgeAnimation();
        SetScannerStatusBadgeGlyph(ViewModel.ScannerStatusBadgeGlyph);
    }

    private void StartScannerStatusBadgeAnimation()
    {
        _scannerStatusBadgeTimer ??= DispatcherQueue.CreateTimer();
        _scannerStatusBadgeTimer.Interval = TimeSpan.FromMilliseconds(300);
        _scannerStatusBadgeTimer.Tick -= OnScannerStatusBadgeTimerTick;
        _scannerStatusBadgeTimer.Tick += OnScannerStatusBadgeTimerTick;

        if (_scannerStatusBadgeTimer.IsRunning)
        {
            return;
        }

        _scannerStatusBadgeFrameIndex = 0;
        SetScannerStatusBadgeGlyph(ScannerStatusRunningBadgeGlyphs[_scannerStatusBadgeFrameIndex]);
        _scannerStatusBadgeTimer.Start();
    }

    private void StopScannerStatusBadgeAnimation()
    {
        if (_scannerStatusBadgeTimer is null)
        {
            return;
        }

        _scannerStatusBadgeTimer.Stop();
        _scannerStatusBadgeTimer.Tick -= OnScannerStatusBadgeTimerTick;
        _scannerStatusBadgeFrameIndex = 0;
    }

    private void OnScannerStatusBadgeTimerTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        _scannerStatusBadgeFrameIndex = (_scannerStatusBadgeFrameIndex + 1) % ScannerStatusRunningBadgeGlyphs.Length;
        SetScannerStatusBadgeGlyph(ScannerStatusRunningBadgeGlyphs[_scannerStatusBadgeFrameIndex]);
    }

    private void SetScannerStatusBadgeGlyph(string glyph)
    {
        ScannerStatusBadge.IconSource = new FontIconSource
        {
            FontFamily = GetSymbolThemeFontFamily(),
            Glyph = glyph
        };
    }

    private static FontFamily GetSymbolThemeFontFamily()
        => Application.Current?.Resources.TryGetValue("SymbolThemeFontFamily", out var resource) == true && resource is FontFamily fontFamily
            ? fontFamily
            : new FontFamily("Segoe Fluent Icons");

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        StopScannerStatusBadgeAnimation();
        UnregisterWorkbenchHost();
        if (_titleBarRoot is not null)
        {
            _titleBarRoot.Changed -= OnTitleBarRootChanged;
            _titleBarRoot = null;
        }
        App.MainWindow.Activated -= MainWindow_Activated;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.NavigationViewService.UnregisterEvents();
        ViewModel.UnregisterNavigation();
        Unloaded -= OnUnloaded;
    }

    private static KeyboardAccelerator BuildKeyboardAccelerator(VirtualKey key, VirtualKeyModifiers? modifiers = null)
    {
        var keyboardAccelerator = new KeyboardAccelerator() { Key = key };

        if (modifiers.HasValue)
        {
            keyboardAccelerator.Modifiers = modifiers.Value;
        }

        keyboardAccelerator.Invoked += OnKeyboardAcceleratorInvoked;

        return keyboardAccelerator;
    }

    private static void OnKeyboardAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = App.GetService<INavigationService>().GoBack();
    }
}
