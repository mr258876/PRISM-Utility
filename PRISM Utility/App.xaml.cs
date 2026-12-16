using System.Diagnostics;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using PRISM_Utility.Activation;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;
using PRISM_Utility.Services;
using PRISM_Utility.ViewModels;
using PRISM_Utility.Views;

namespace PRISM_Utility;

// To learn more about WinUI 3, see https://docs.microsoft.com/windows/apps/winui/winui3/.
public partial class App : Application
{
    private static readonly TimeSpan MirrorShutdownTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SettingsShutdownTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ViewModelShutdownTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ScannerShutdownTimeout = TimeSpan.FromSeconds(10);
    private readonly IPrismLogger _logger;
    private readonly IScannerDeviceSessionManager _scannerDeviceSessionManager;
    private readonly SettingsSaveCoordinator _settingsSaveCoordinator;
    private readonly object _viewModelGate = new();
    private readonly List<WeakReference<ScanViewModel>> _createdScanViewModels = [];
    private ScanDebugViewModel? _createdScanDebugViewModel;
    private int _windowShutdownStarted;
    private bool _allowWindowClose;
#if PRISM_VISUAL_QA
    internal static bool IsShuttingDown => Current is App app && Volatile.Read(ref app._windowShutdownStarted) != 0;
#endif

    // The .NET Generic Host provides dependency injection, configuration, logging, and other services.
    // https://docs.microsoft.com/dotnet/core/extensions/generic-host
    // https://docs.microsoft.com/dotnet/core/extensions/dependency-injection
    // https://docs.microsoft.com/dotnet/core/extensions/configuration
    // https://docs.microsoft.com/dotnet/core/extensions/logging
    public IHost Host
    {
        get;
    }

    public static T GetService<T>()
        where T : class
    {
        var app = (App)Current;
        if (app.Host.Services.GetService(typeof(T)) is not T service)
        {
            throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
        }

        app.TrackResolvedViewModel(service);
        return service;
    }

    public static bool TryGetCreatedScanDebugViewModel(out ScanDebugViewModel? viewModel)
    {
        viewModel = null;
        if (Current is not App app)
            return false;

        lock (app._viewModelGate)
        {
            viewModel = app._createdScanDebugViewModel;
            return viewModel is not null;
        }
    }

    private void TrackResolvedViewModel(object service)
    {
        lock (_viewModelGate)
        {
            switch (service)
            {
                case ScanViewModel scanViewModel:
                    _createdScanViewModels.RemoveAll(reference => !reference.TryGetTarget(out _));
                    if (!_createdScanViewModels.Any(reference => reference.TryGetTarget(out var existing)
                        && ReferenceEquals(existing, scanViewModel)))
                        _createdScanViewModels.Add(new WeakReference<ScanViewModel>(scanViewModel));
                    break;
                case ScanDebugViewModel scanDebugViewModel:
                    _createdScanDebugViewModel = scanDebugViewModel;
                    break;
            }
        }
    }

    private static WindowEx? _mainWindow;

    public static WindowEx MainWindow => _mainWindow ??= new MainWindow();

    public static UIElement? AppTitlebar
    {
        get; set;
    }

    public App()
    {
#if PRISM_VISUAL_QA
        // Persist startup failures for the isolated native rendering check.
        // Observing the exception does not mark it handled or change shutdown.
        UnhandledException += (_, args) => PrismVisualQaCaptureService.RecordDiagnostic(
            $"Xaml.UnhandledException: {args.Message}", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) => PrismVisualQaCaptureService.RecordDiagnostic(
            "AppDomain.UnhandledException", args.ExceptionObject as Exception);
        PrismVisualQaCaptureService.RecordDiagnostic("App construction started");
#endif
        Host = Microsoft.Extensions.Hosting.Host.
        CreateDefaultBuilder().
        UseContentRoot(AppContext.BaseDirectory).
        ConfigureServices((context, services) =>
        {
            // Default Activation Handler
            services.AddTransient<ActivationHandler<LaunchActivatedEventArgs>, DefaultActivationHandler>();

            // Other Activation Handlers

            // Services
            services.AddSingleton<ILocalSettingsService, LocalSettingsService>();
            services.AddSingleton<IPrismLogSettingsService, PrismLogSettingsService>();
            services.AddSingleton<IPrismLogService>(provider => new PrismLogService(
                provider.GetRequiredService<IPrismLogSettingsService>(),
                provider.GetRequiredService<IOptions<LocalSettingsOptions>>().Value.ApplicationDataFolder));
            services.AddSingleton<IPrismLogger>(provider => provider.GetRequiredService<IPrismLogService>());
            services.AddSingleton<IScanTransferSettingsService, ScanTransferSettingsService>();
            services.AddSingleton<IScanDeviceSettingsService, ScanDeviceSettingsService>();
            services.AddSingleton<IScanColorManagementSettingsService, ScanColorManagementSettingsService>();
            services.AddSingleton<IScanDngGeometrySettingsService, ScanDngGeometrySettingsService>();
            services.AddSingleton<SettingsSaveCoordinator>();
            services.AddSingleton<IScanCalibrationProfileStorage, LocalSettingsScanCalibrationProfileStorage>();
            services.AddSingleton<IScanCalibrationProfileRepository, ScanCalibrationProfileRepository>();
            services.AddSingleton<IScanFilmProfileFileGateway, ScanFilmProfileFileGateway>();
            services.AddSingleton<IScanFilmProfileDocumentService, ScanFilmProfileDocumentService>();
            services.AddSingleton<IScanFilmProfileFileCoordinator, ScanFilmProfileFileCoordinator>();
            services.AddSingleton<IScanFilmProfileWorkspace, ScanFilmProfileWorkspace>();
            services.AddSingleton<ILanguageSelectorService, LanguageSelectorService>();
            services.AddSingleton<IThemeSelectorService, ThemeSelectorService>();
            services.AddSingleton<IUsbService, UsbService>();
            services.AddSingleton<IUsbUsageCoordinator, UsbUsageCoordinator>();
            services.AddSingleton<IScanSessionServiceFactory, ScanSessionServiceFactory>();
            services.AddSingleton<IScannerDeviceSessionManager, ScannerDeviceSessionManager>();
            services.AddTransient<INavigationViewService, NavigationViewService>();

            services.AddSingleton<IActivationService, ActivationService>();
            services.AddSingleton<IPageService, PageService>();
            services.AddSingleton<INavigationService, NavigationService>();
            services.AddSingleton<IUiDispatcher, UiDispatcherService>();
            services.AddTransient<IScanProtocolService, ScanProtocolService>();
            services.AddTransient<IScanImageDecoder, ScanImageDecoder>();
            services.AddTransient<IScanPreviewPresenter, ScanPreviewPresenter>();
            services.AddTransient<IScanCompositeImageProcessor, ScanCompositeImageProcessor>();
            services.AddTransient<IScanChannelAlignmentService, ScanChannelAlignmentService>();
            services.AddTransient<IScanWorkflowService, ScanWorkflowService>();
            services.AddTransient<IScanIlluminationService, ScanIlluminationService>();
            services.AddTransient<IScanChannelImageService, ScanChannelImageService>();
            services.AddTransient<IScanOutputLocationService, ScanOutputLocationService>();
            services.AddTransient<IScanParameterService, ScanParameterService>();
            services.AddTransient<IScanAutoCalibrationService, ScanAutoCalibrationService>();
            services.AddTransient<IScanAutoFocusService, ScanAutoFocusService>();
            services.AddTransient<IScanSessionService, ScanSessionService>();
            services.AddSingleton<IScanWorkflowSessionCoordinator, ScanWorkflowSessionCoordinator>();
            services.AddSingleton<IScanDebugSessionCoordinator, ScanDebugSessionCoordinator>();
            services.AddSingleton<IScannerAccessCoordinator, ScannerAccessCoordinator>();
            services.AddTransient<IDngWriterService, DngWriterService>();

            // Core Services
            services.AddSingleton<IFileService, FileService>();
            services.AddSingleton<IAtomicFileWriter, AtomicFileWriter>();

            // Views and ViewModels
            services.AddTransient<SettingsViewModel>();
            services.AddTransient<SettingsPage>();
            services.AddTransient<LogViewModel>();
            services.AddTransient<LogPage>();
            services.AddSingleton<ScanViewModel>(provider =>
            {
                var viewModel = ActivatorUtilities.CreateInstance<ScanViewModel>(provider);
                TrackResolvedViewModel(viewModel);
                return viewModel;
            });
            services.AddTransient<ScanPage>();
            services.AddTransient<ResultsPage>();
            services.AddSingleton<ScanDebugViewModel>(provider =>
            {
                var viewModel = ActivatorUtilities.CreateInstance<ScanDebugViewModel>(provider);
                TrackResolvedViewModel(viewModel);
                return viewModel;
            });
            services.AddTransient<ScanDebugPage>();
            services.AddTransient<MainViewModel>();
            services.AddTransient<MainPage>();
            services.AddTransient<ShellPage>();
            services.AddTransient<ShellViewModel>();

            // Configuration
            services.Configure<LocalSettingsOptions>(context.Configuration.GetSection(nameof(LocalSettingsOptions)));
        }).
        Build();

        _logger = Host.Services.GetRequiredService<IPrismLogger>();
        NavigationTimingLogger.Logger = _logger;
        ResourceExtensions.Logger = _logger;
        _scannerDeviceSessionManager = Host.Services.GetRequiredService<IScannerDeviceSessionManager>();
        _settingsSaveCoordinator = Host.Services.GetRequiredService<SettingsSaveCoordinator>();
        InitializeComponent();

        UnhandledException += App_UnhandledException;
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("App construction completed");
#endif
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        UnhandledExceptionReporter.Report(
            e.Exception,
            _logger,
            message => Debug.WriteLine(message),
            message => Trace.WriteLine(message));
    }

    protected async override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Launch started");
#endif

        await App.GetService<ILanguageSelectorService>().InitializeAsync();
        await App.GetService<ILanguageSelectorService>().ApplyLanguageAsync();
#if PRISM_VISUAL_QA
        PrismVisualQaPendingCalibrationHook.ApplyLanguageOverride();
#endif
        await App.GetService<IPrismLogSettingsService>().InitializeAsync();

        MainWindow.AppWindow.Closing -= MainWindow_Closing;
        MainWindow.AppWindow.Closing += MainWindow_Closing;
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Shell activation started");
#endif
        await App.GetService<IActivationService>().ActivateAsync(args);
#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.RecordDiagnostic("Shell activation completed");
#endif
    }

    private async void MainWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowWindowClose)
            return;

        args.Cancel = true;
        if (Interlocked.Exchange(ref _windowShutdownStarted, 1) != 0)
            return;

#if PRISM_VISUAL_QA
        PrismVisualQaCaptureService.BeginShutdown();
#endif
        try
        {
            await Task.Yield();
            if (MainWindow.Content is ShellPage shell && !await shell.ConfirmWindowCloseAsync())
            {
#if PRISM_VISUAL_QA
                PrismVisualQaCaptureService.CancelShutdown();
#endif
                Interlocked.Exchange(ref _windowShutdownStarted, 0);
                return;
            }
            await ShutdownAsync();
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "App.Shutdown", "Window shutdown failed.", ex);
#if PRISM_VISUAL_QA
            PrismVisualQaCaptureService.CancelShutdown();
#endif
            Interlocked.Exchange(ref _windowShutdownStarted, 0);
            return;
        }

        _allowWindowClose = true;
        MainWindow.Close();
    }

    private async Task ShutdownAsync()
    {
#if PRISM_VISUAL_QA
        try
        {
            await PrismVisualQaCaptureService.DrainActiveAsync();
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "App.Shutdown", "Visual QA capture drain failed.", ex);
            throw;
        }
#endif

        if (MainWindow.Content is Control content)
            content.IsEnabled = false;

        try
        {
            await CleanupCreatedViewModelsAsync();
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "App.Shutdown", "View model shutdown failed.", ex);
        }

        using var settingsShutdownTimeout = new CancellationTokenSource(SettingsShutdownTimeout);
        try
        {
            _settingsSaveCoordinator.CancelPendingOperations();
            await _settingsSaveCoordinator.WhenIdleAsync().WaitAsync(settingsShutdownTimeout.Token);
        }
        catch (OperationCanceledException) when (settingsShutdownTimeout.IsCancellationRequested)
        {
            _logger.TryLog(PrismLogLevel.Warning, "App.Shutdown", "Settings persistence shutdown flush timed out.");
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "App.Shutdown", "Settings persistence shutdown failed.", ex);
        }

        using var scannerShutdownTimeout = new CancellationTokenSource(ScannerShutdownTimeout);
        try
        {
            var result = await _scannerDeviceSessionManager.ShutdownAsync(scannerShutdownTimeout.Token).WaitAsync(scannerShutdownTimeout.Token);
            if (!result.Success)
                _logger.TryLog(PrismLogLevel.Warning, "App.Shutdown", $"Scanner shutdown cleanup incomplete: {result.Message}");
        }
        catch (OperationCanceledException) when (scannerShutdownTimeout.IsCancellationRequested)
        {
            _logger.TryLog(PrismLogLevel.Warning, "App.Shutdown", "Scanner shutdown cleanup timed out.");
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "App.Shutdown", "Scanner shutdown cleanup failed.", ex);
        }

        try
        {
            _settingsSaveCoordinator.Dispose();
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "App.Shutdown", "Settings persistence disposal failed.", ex);
        }

        using var mirrorShutdownTimeout = new CancellationTokenSource(MirrorShutdownTimeout);
        try
        {
            await GetService<IPrismLogService>().ShutdownAsync(mirrorShutdownTimeout.Token);
        }
        catch (OperationCanceledException) when (mirrorShutdownTimeout.IsCancellationRequested)
        {
            Debugger.Log(0, "PrismLog", "Timed out waiting for log shutdown.\n");
        }
        catch (Exception ex)
        {
            Debugger.Log(0, "PrismLog", $"Log shutdown failed: {ex}\n");
        }
    }

    private async Task CleanupCreatedViewModelsAsync()
    {
        WeakReference<ScanViewModel>[] scanViewModels;
        ScanDebugViewModel? scanDebugViewModel;
        lock (_viewModelGate)
        {
            scanViewModels = _createdScanViewModels.ToArray();
            scanDebugViewModel = _createdScanDebugViewModel;
            _createdScanViewModels.Clear();
            _createdScanDebugViewModel = null;
        }

        var cleanupTasks = new List<Task>();
        foreach (var reference in scanViewModels)
        {
            if (reference.TryGetTarget(out var scanViewModel))
                cleanupTasks.Add(CleanupViewModelAsync(scanViewModel.CleanupAsync, nameof(ScanViewModel)));
        }

        if (scanDebugViewModel is not null)
            cleanupTasks.Add(CleanupViewModelAsync(scanDebugViewModel.CleanupAsync, nameof(ScanDebugViewModel)));

        try
        {
            await Task.WhenAll(cleanupTasks).WaitAsync(ViewModelShutdownTimeout);
        }
        catch (TimeoutException)
        {
            _logger.TryLog(PrismLogLevel.Warning, "App.Shutdown", "View model shutdown cleanup timed out.");
        }
    }

    private async Task CleanupViewModelAsync(Func<Task> cleanup, string viewModelName)
    {
        try
        {
            await cleanup();
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "App.Shutdown", $"{viewModelName} shutdown cleanup failed.", ex);
        }
    }
}
