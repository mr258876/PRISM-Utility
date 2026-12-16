#if PRISM_VISUAL_QA
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PRISM_Utility.Views;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace PRISM_Utility;

internal static partial class PrismVisualQaCaptureService
{
    internal const string RequestDirectoryName = "PRISM_Utility_VisualQaCaptureRequests";
    internal const string ReadyFileName = "ready.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static Page? _page;
    private static DispatcherTimer? _timer;
    private static Task? _processingTask;
    private static bool _stopping;
    private static bool _shutdownRequested;

    internal static void RecordDiagnostic(string stage, Exception? exception = null)
    {
        try
        {
            var directory = GetRequestDirectory();
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "native-diagnostics.log"),
                $"{DateTimeOffset.UtcNow:O} {stage}{Environment.NewLine}{exception}{Environment.NewLine}");
        }
        catch (Exception diagnosticFailure)
        {
            Debug.WriteLine($"Visual QA diagnostic could not be written: {diagnosticFailure.Message}");
        }
    }

    internal static void BeginShutdown() => _shutdownRequested = true;

    internal static void CancelShutdown() => _shutdownRequested = false;

    internal static void Start(Page page)
    {
        if (_shutdownRequested || _stopping || _processingTask is { IsCompleted: false })
            return;

        _page = page;
        _stopping = false;
        Directory.CreateDirectory(GetRequestDirectory());
        WriteReadyFile(page);

        _timer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick -= ProcessRequests;
        _timer.Tick += ProcessRequests;
        _timer.Start();
    }

    internal static Task DrainActiveAsync()
        => _page is { } page ? StopAsync(page) : Task.CompletedTask;

    internal static async Task StopAsync(Page page)
    {
        if (!ReferenceEquals(_page, page))
            return;

        _stopping = true;

        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= ProcessRequests;
        }

        var processingTask = _processingTask;
        try
        {
            if (processingTask is not null)
                await processingTask;
        }
        finally
        {
            if ((processingTask is null || processingTask.IsCompleted)
                && ReferenceEquals(_page, page)
                && ReferenceEquals(_processingTask, processingTask)
                && _stopping)
            {
                _page = null;
                _timer = null;
                _processingTask = null;
                _stopping = false;
            }
        }
    }

    private static async void ProcessRequests(object? sender, object e)
    {
        if (_shutdownRequested)
            return;

        if (_stopping)
            return;

        if (_processingTask is { IsCompleted: false })
            return;

        var page = _page;
        if (page is null)
            return;

        _processingTask = ProcessRequestsAsync(page);
        try
        {
            await _processingTask;
        }
        catch (Exception ex)
        {
            Debugger.Log(0, "VisualQaCapture", $"Capture request processing failed: {ex}\n");
        }
    }

    private static async Task ProcessRequestsAsync(Page page)
    {
        foreach (var requestPath in Directory.GetFiles(GetRequestDirectory(), "*.request.json"))
        {
            if (_shutdownRequested)
                break;

            if (_stopping)
                break;

            var resultPath = Path.ChangeExtension(requestPath, ".result.json");
            if (File.Exists(resultPath))
                continue;

            try
            {
                var request = JsonSerializer.Deserialize<CaptureRequest>(await File.ReadAllTextAsync(requestPath), JsonOptions)
                    ?? throw new InvalidOperationException("Capture request was empty.");
                var result = await ProcessRequestAsync(page, request);
                await WriteResultAsync(resultPath, result);
            }
            catch (Exception ex)
            {
                RecordDiagnostic("capture-request-failed", ex);
                await WriteResultAsync(resultPath, CaptureResult.Failed(Path.GetFileNameWithoutExtension(requestPath), ex.Message));
            }
        }
    }

    internal static async Task ResizePageContentAsync(FrameworkElement content, double width, double height)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Task.Delay(150);
            content.UpdateLayout();
            var widthError = width - content.ActualWidth;
            var heightError = height - content.ActualHeight;
            if (Math.Abs(widthError) <= 0.5 && Math.Abs(heightError) <= 0.5)
                return;
            // Small, high-DPI displays can cap the native window before the page reaches
            // its wide breakpoint. Keep the requested content size and compact only the QA shell.
            if (attempt == 5 && widthError > 0.5 && App.MainWindow.Content is ShellPage shell
                && !ReferenceEquals(content, shell)
                && shell.FindName("NavigationViewControl") is NavigationView { IsPaneOpen: true } navigation)
            {
                navigation.IsPaneOpen = false;
                continue;
            }
            var size = App.MainWindow.AppWindow.Size;
            var scale = content.XamlRoot.RasterizationScale;
            App.MainWindow.AppWindow.Resize(new SizeInt32(size.Width + (int)Math.Round(widthError * scale),
                size.Height + (int)Math.Round(heightError * scale)));
        }
        throw new InvalidOperationException($"Native page content size did not converge: requested {width}x{height}; actual {content.ActualWidth}x{content.ActualHeight}.");
    }

    private static async Task<object> ProcessRequestAsync(Page pageRoot, CaptureRequest request)
    {
        if (request.Kind == "controlBounds")
            return StateResult.Succeeded(request.Id, new { bounds = GetTargetGeometry(pageRoot, request.TargetAutomationId) }, DateTimeOffset.UtcNow);
        if (request.Kind == "coldNavigation")
        {
            RequireOfflineIsolatedPage();
            return await RenderCaptureAsync(pageRoot, request, (ShellPage)App.MainWindow.Content, false);
        }
        if (request.Kind == "workspaceCanvas")
        {
            RequireOfflineIsolatedPage();
            var shell = (ShellPage)App.MainWindow.Content;
            var previousTheme = shell.RequestedTheme;
            try
            {
                shell.RequestedTheme = Enum.Parse<ElementTheme>(request.Theme!);
                return await CaptureAsync(pageRoot, request);
            }
            finally { shell.RequestedTheme = previousTheme; }
        }
        if (request.Kind == "navigationHistory" && pageRoot is ScanPage or ResultsPage)
        {
            RequireOfflineIsolatedPage();
            return await ExerciseNavigationHistoryAsync(pageRoot, request);
        }
        if (pageRoot is ResultsPage or SettingsPage)
        {
            RequireOfflineIsolatedPage();
            if (pageRoot is ResultsPage results && string.Equals(request.Kind, "results", StringComparison.OrdinalIgnoreCase))
            {
                var history = await results.ApplyHistoryVisualQaAsync(request.Scenario, request.RootWidth, request.RootHeight, request.Theme);
                return StateResult.Succeeded(request.Id, history, DateTimeOffset.UtcNow);
            }
            if (string.Equals(request.Kind, "state", StringComparison.OrdinalIgnoreCase))
            {
                if (Enum.TryParse<ElementTheme>(request.Theme, true, out var theme)
                    && App.MainWindow.Content is FrameworkElement shell)
                    shell.RequestedTheme = theme;
                if (pageRoot is SettingsPage settings)
                {
                    if (request.RootWidth is > 0 && App.MainWindow.Content is FrameworkElement windowRoot)
                        await ResizePageContentAsync(windowRoot, request.RootWidth.Value, windowRoot.ActualHeight);
                    var tab = request.Scenario == "engineeringEntry" ? "Engineering" : request.Scenario;
                    if (tab is "Connection" or "Motors" or "Channels" or "Application" or "Engineering")
                    {
                        // Drive the real selection handler, including when leaving engineering.
                        var tabs = (ListView)settings.FindName("SettingsCategoryList");
                        var item = tabs.Items.OfType<ListViewItem>().Single(i => i.Tag as string == tab);
                        if (!item.IsEnabled || !item.IsLoaded || !IsTargetVisible(item) || item.ActualWidth <= 0)
                            throw new InvalidOperationException($"Settings tab '{tab}' is unavailable.");
                        tabs.SelectedItem = item;
                        await WaitForNavigationAsync(() => settings.VisualQaSection == tab && item.IsSelected,
                            $"Settings tab '{tab}' did not activate.");
                    }
                    else
                        settings.SelectVisualQaSection(request.Scenario);
                }
                pageRoot.UpdateLayout();
                await Task.Delay(250);
                return StateResult.Succeeded(request.Id, BuildOfflinePageState(pageRoot, request.TargetAutomationId), DateTimeOffset.UtcNow);
            }
            if (!string.Equals(request.Kind, "capture", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unsupported {pageRoot.GetType().Name} visual QA request '{request.Kind}'.");
            return await CaptureAsync(pageRoot, request);
        }

        if (pageRoot is ScanPage scanPage)
        {
            if (string.Equals(request.Kind, "scan", StringComparison.OrdinalIgnoreCase))
            {
                await scanPage.ApplyScanVisualQaAsync(request.Scenario, request.RootWidth, request.RootHeight, request.Theme);
                return StateResult.Succeeded(request.Id, scanPage.GetScanVisualQaState(), DateTimeOffset.UtcNow);
            }
            if (string.Equals(request.Kind, "state", StringComparison.OrdinalIgnoreCase))
                return StateResult.Succeeded(request.Id, scanPage.GetScanVisualQaState(), DateTimeOffset.UtcNow);
            if (!string.Equals(request.Kind, "capture", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unsupported ScanPage visual QA request '{request.Kind}'.");
            return await CaptureAsync(scanPage, request);
        }

        var page = (ScanDebugPage)pageRoot;
        if (string.Equals(request.Kind, "workbench", StringComparison.OrdinalIgnoreCase))
        {
            await page.ApplyWorkbenchVisualQaAsync(request.Scenario, request.RootWidth, request.RootHeight, request.Theme);
            return StateResult.Succeeded(request.Id, page.GetWorkbenchVisualQaState(), DateTimeOffset.UtcNow);
        }
        if (string.Equals(request.Kind, "openFlyout", StringComparison.OrdinalIgnoreCase))
        {
            OpenFlyout(page, request.TargetAutomationId);
            await Task.Delay(350);
            return StateResult.Succeeded(request.Id, BuildState(page, request.TargetAutomationId), DateTimeOffset.UtcNow);
        }

        if (string.Equals(request.Kind, "selectFocusLeft", StringComparison.OrdinalIgnoreCase))
        {
            page.ViewModel.SelectedRoiSelection = "Focus Left";
            await Task.Delay(150);
            return StateResult.Succeeded(request.Id, new { page.ViewModel.SelectedRoiSelection }, DateTimeOffset.UtcNow);
        }

        if (string.Equals(request.Kind, "dragPreviewColumnSample", StringComparison.OrdinalIgnoreCase))
        {
            var previewWidth = page.ViewModel.PreviewFrame?.Width ?? 0;
            page.ViewModel.UpdateColumnSampleRange(42, 86, previewWidth);
            await Task.Delay(150);
            return StateResult.Succeeded(request.Id, BuildState(page, request.TargetAutomationId), DateTimeOffset.UtcNow);
        }

        if (string.Equals(request.Kind, "capturePreviewFrame", StringComparison.OrdinalIgnoreCase))
            return await CapturePreviewFrameAsync(page, request);

        if (string.Equals(request.Kind, "geometry", StringComparison.OrdinalIgnoreCase))
        {
            page.UpdateLayout();
            return StateResult.Succeeded(request.Id, BuildGeometry(page), DateTimeOffset.UtcNow);
        }

        if (string.Equals(request.Kind, "state", StringComparison.OrdinalIgnoreCase))
        {
            BringTargetIntoView(page, request.TargetAutomationId);
            await Task.Delay(250);
            return StateResult.Succeeded(request.Id, BuildState(page, request.TargetAutomationId), DateTimeOffset.UtcNow);
        }

        return await CaptureAsync(page, request);
    }

    private static void RequireOfflineIsolatedPage()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PRISM_VISUAL_QA_REQUEST_DIRECTORY"))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LocalSettingsOptions__ApplicationDataFolder")))
            throw new InvalidOperationException("Page visual QA requires isolated requests and application settings.");
        if (App.GetService<Core.Contracts.Services.IScannerDeviceSessionManager>().TryGetConnectedSession() is not null)
            throw new InvalidOperationException("Page visual QA requires a disconnected scanner session.");
    }

    private static object BuildOfflinePageState(Page page, string? targetAutomationId)
    {
        var shell = App.MainWindow.Content as FrameworkElement;
        return new
        {
            page = page.GetType().Name,
            targetGeometry = GetTargetGeometry(page, targetAutomationId),
            focusedControl = (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(page.XamlRoot) as FrameworkElement)?.Name,
            clockDraftText = (page as SettingsPage)?.Workbench.SysClockMhz,
            clockStatus = (page as SettingsPage)?.Workbench.ClockDraftStatusText,
            deviceClock = (page as SettingsPage)?.Workbench.DeviceClockDisplay,
            isLoaded = page.IsLoaded,
            rootWidth = page.ActualWidth,
            rootHeight = page.ActualHeight,
            windowRootWidth = shell?.ActualWidth ?? 0,
            windowRootHeight = shell?.ActualHeight ?? 0,
            theme = page.ActualTheme.ToString(),
            actualSessionConnected = App.GetService<Core.Contracts.Services.IScannerDeviceSessionManager>().TryGetConnectedSession() is not null,
            capturedResultCount = page is ResultsPage results ? results.ViewModel.CapturedResults.Count : (int?)null,
            isDeviceSettingsLoaded = page is SettingsPage settings ? settings.ViewModel.IsDeviceSettingsLoaded : (bool?)null,
            hasDeviceSettingsChanges = page is SettingsPage editor ? editor.ViewModel.HasDeviceSettingsChanges : (bool?)null,
            settingsSection = page is SettingsPage settingsPage ? settingsPage.VisualQaSection : null,
            settingsMenuLabel = (page as SettingsPage)?.VisualQaMenuLabel,
            settingsSelectedTab = ((page.FindName("SettingsCategoryList") as ListView)?.SelectedItem as ListViewItem)?.Tag as string,
            settingsTabBounds = page is SettingsPage ? GetTargetGeometry(page, "SettingsCategoryList") : null,
            settingsPaneBounds = page is SettingsPage ? GetTargetGeometry(page, "SettingsScrollViewer") : null
        };
    }

    private static void OpenFlyout(ScanDebugPage page, string? targetAutomationId)
    {
        var target = FindByAutomationId(page, targetAutomationId)
            ?? throw new InvalidOperationException($"Missing flyout target AutomationId '{targetAutomationId}'.");
        if (target is not Button button || button.Flyout is null)
            throw new InvalidOperationException($"Target '{targetAutomationId}' is not a Button with a Flyout.");

        button.Flyout.ShowAt(button);
    }

    private static void BringTargetIntoView(ScanDebugPage page, string? targetAutomationId)
    {
        var target = FindByAutomationId(page, targetAutomationId);
        target?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
    }

    private static async Task<CaptureResult> CaptureAsync(Page page, CaptureRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Id))
            throw new InvalidOperationException("Capture request id is required.");
        if (string.IsNullOrWhiteSpace(request.OutputPath))
            throw new InvalidOperationException("Capture output path is required.");

        FrameworkElement? popup = (page, request.TargetAutomationId) switch
        {
            (ResultsPage results, "ResultsHistoryPopup") => results.GetHistoryVisualQaPopup()
                ?? throw new InvalidOperationException("The result selector popup is not open."),
            (ScanDebugPage tuning, "PreviewToolsPopup" or "DataExportPopup" or "PendingNoticesPopup") =>
                tuning.GetPreviewVisualQaPopup(request.TargetAutomationId)
                ?? throw new InvalidOperationException($"Popup {request.TargetAutomationId} is not open."),
            _ => null
        };
        if (page is ScanDebugPage && popup is not null)
            return await RenderCaptureAsync(page, request, popup, false);
        var scrollTarget = popup is null ? ResolveTarget(page, request.ScrollAutomationId ?? request.TargetAutomationId) : null;
        if (!string.IsNullOrWhiteSpace(request.ScrollAutomationId) && scrollTarget is null)
            throw new InvalidOperationException($"Missing scroll target AutomationId '{request.ScrollAutomationId}'.");
        scrollTarget?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
        await Task.Delay(350);

        var focusTarget = ResolveTarget(page, request.FocusAutomationId);
        var focusApplied = focusTarget?.Focus(FocusState.Keyboard) == true;
        if (focusTarget is null && popup is null)
            page.Focus(FocusState.Programmatic);
        await Task.Delay(150);

        var target = popup ?? ResolveTarget(page, request.TargetAutomationId) ?? throw new InvalidOperationException($"Missing target AutomationId '{request.TargetAutomationId}'.");
        target.UpdateLayout();
        return await RenderCaptureAsync(page, request, target, focusApplied);
    }

    private static async Task<CaptureResult> RenderCaptureAsync(Page page, CaptureRequest request, FrameworkElement target, bool focusApplied)
    {
        // Observe the cold layout before even asking RenderTargetBitmap to capture it.
        var coldIcons = request.Kind == "coldNavigation" ? GetColdNavigationIcons((ShellPage)target, request.Scenario) : null;
        var renderTarget = new RenderTargetBitmap();
        await renderTarget.RenderAsync(target);
        var contentOnly = false;
        if (target is FlyoutPresenter presenter && (renderTarget.PixelWidth == 0 || renderTarget.PixelHeight == 0)
            && presenter.Content is FrameworkElement popupContent)
        {
            // Some composited presenters only expose pixels through their content.
            contentOnly = true;
            target = popupContent;
            await renderTarget.RenderAsync(target);
        }
        if (renderTarget.PixelWidth == 0 || renderTarget.PixelHeight == 0)
            throw new InvalidOperationException($"Empty bitmap for {request.TargetAutomationId} ({target.GetType().Name}, {target.ActualWidth} x {target.ActualHeight}, loaded={target.IsLoaded}).");
        var pixels = (await renderTarget.GetPixelsAsync()).ToArray();
        var outputDirectory = Path.GetDirectoryName(request.OutputPath);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
            Directory.CreateDirectory(outputDirectory);

        var temporaryPath = request.OutputPath + ".tmp";
        if (File.Exists(temporaryPath))
            File.Delete(temporaryPath);
        using (File.Create(temporaryPath))
        {
        }

        var temporaryFile = await StorageFile.GetFileFromPathAsync(temporaryPath);
        using (var stream = await temporaryFile.OpenAsync(FileAccessMode.ReadWrite))
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                contentOnly ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Ignore,
                (uint)renderTarget.PixelWidth,
                (uint)renderTarget.PixelHeight,
                96,
                96,
                pixels);
            await encoder.FlushAsync();
        }

        if (File.Exists(request.OutputPath))
            File.Delete(request.OutputPath);
        File.Move(temporaryPath, request.OutputPath);

        if (coldIcons is not null)
            VerifyColdNavigationPixels(coldIcons, target, renderTarget.PixelWidth, renderTarget.PixelHeight, pixels);

        if (request.Kind == "workspaceCanvas")
        {
            var shell = (ShellPage)target;
            var navigation = (NavigationView)shell.FindName("NavigationViewControl");
            var contentHost = (Grid)shell.FindName("PageContentHost");
            var topInset = contentHost.TransformToVisual(navigation).TransformPoint(default).Y;
            // The one-DIP content border can round to a device pixel at the current display scale.
            if (Math.Abs(topInset) > 1 + 0.5 / shell.XamlRoot.RasterizationScale)
                throw new InvalidOperationException($"{page.GetType().Name} {request.Theme}: workspace starts {topInset} DIP below the navigation top.");

            var expected = ((SolidColorBrush)shell.Background).Color;
            var origin = page.TransformToVisual(shell).TransformPoint(default);
            // The shell title margin, the frame's left gutter and the page's inner margin are all unoccupied.
            foreach (var (name, x, y) in new[] { ("shell", 4d, 4d), ("gutter", origin.X - 4, origin.Y + 4), ("page", origin.X + 4, origin.Y + 4) })
            {
                var px = (int)(x * renderTarget.PixelWidth / shell.ActualWidth);
                var py = (int)(y * renderTarget.PixelHeight / shell.ActualHeight);
                var i = 4 * (py * renderTarget.PixelWidth + px);
                if (pixels[i] != expected.B || pixels[i + 1] != expected.G || pixels[i + 2] != expected.R || pixels[i + 3] != 255)
                    throw new InvalidOperationException($"{page.GetType().Name} {request.Theme} {name} at ({px},{py}): expected {expected}, got #{pixels[i + 3]:X2}{pixels[i + 2]:X2}{pixels[i + 1]:X2}{pixels[i]:X2}.");
            }
        }
        return new CaptureResult(
            request.Id,
            true,
            string.Empty,
            request.OutputPath,
            renderTarget.PixelWidth,
            renderTarget.PixelHeight,
            request.TargetAutomationId,
            request.FocusAutomationId,
            focusApplied,
            DateTimeOffset.UtcNow);
    }

    private static async Task<CaptureResult> CapturePreviewFrameAsync(ScanDebugPage page, CaptureRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Id))
            throw new InvalidOperationException("Capture request id is required.");
        if (string.IsNullOrWhiteSpace(request.OutputPath))
            throw new InvalidOperationException("Capture output path is required.");

        var frame = page.ViewModel.PreviewFrame ?? throw new InvalidOperationException("Preview frame is unavailable.");
        if (frame.PixelFormat != Core.Models.ScanPreviewPixelFormat.Bgra8)
            throw new InvalidOperationException($"Preview frame pixel format '{frame.PixelFormat}' is not capturable as BGRA8.");

        var outputDirectory = Path.GetDirectoryName(request.OutputPath);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
            Directory.CreateDirectory(outputDirectory);

        var pixels = GetPreviewPixels(frame);
        var temporaryPath = request.OutputPath + ".tmp";
        if (File.Exists(temporaryPath))
            File.Delete(temporaryPath);
        using (File.Create(temporaryPath))
        {
        }

        var temporaryFile = await StorageFile.GetFileFromPathAsync(temporaryPath);
        using (var stream = await temporaryFile.OpenAsync(FileAccessMode.ReadWrite))
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                (uint)frame.Width,
                (uint)frame.Height,
                96,
                96,
                pixels);
            await encoder.FlushAsync();
        }

        if (File.Exists(request.OutputPath))
            File.Delete(request.OutputPath);
        File.Move(temporaryPath, request.OutputPath);

        return new CaptureResult(
            request.Id,
            true,
            string.Empty,
            request.OutputPath,
            frame.Width,
            frame.Height,
            request.TargetAutomationId,
            request.FocusAutomationId,
            false,
            DateTimeOffset.UtcNow);
    }

    private static byte[] GetPreviewPixels(Core.Models.ScanPreviewFrame frame)
    {
        var rowBytes = frame.Width * 4;
        if (frame.StrideBytes == rowBytes)
            return frame.Pixels;

        var pixels = new byte[rowBytes * frame.Height];
        for (var y = 0; y < frame.Height; y++)
            Buffer.BlockCopy(frame.Pixels, y * frame.StrideBytes, pixels, y * rowBytes, rowBytes);

        return pixels;
    }

    private static FrameworkElement? FindByAutomationId(DependencyObject root, string? automationId)
    {
        if (string.IsNullOrWhiteSpace(automationId))
            return null;

        if (root is FrameworkElement element && string.Equals(AutomationProperties.GetAutomationId(element), automationId, StringComparison.Ordinal))
            return element;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var match = FindByAutomationId(VisualTreeHelper.GetChild(root, index), automationId);
            if (match is not null)
                return match;
        }

        return null;
    }

    private static FrameworkElement? ResolveTarget(Page page, string? automationId)
    {
        if (automationId == "ApplicationShell")
            return App.MainWindow.Content as FrameworkElement;
        if (page is ScanPage scanPage && scanPage.ResolveScanVisualQaTarget(automationId) is { } scanTarget)
            return scanTarget;
        var target = FindByAutomationId(page, automationId);
        if (target is not null || string.IsNullOrWhiteSpace(automationId))
            return target;

        return page.FindName(automationId) as FrameworkElement;
    }

    private static object BuildState(ScanDebugPage page, string? targetAutomationId)
    {
        var viewModel = page.ViewModel;
        var previewFrame = viewModel.PreviewFrame;
        var previewWidth = previewFrame?.Width ?? 0;
        var currentDraft = App.GetService<Core.Contracts.Services.IScanFilmProfileWorkspace>().Snapshot.CurrentDraft;
        var profileDraftSha256 = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            currentDraft, JsonOptions)));
        var currentFilmProfileValidationIssues = viewModel.CurrentFilmProfileValidationIssues.Select(ToIssue).ToArray();
        var stagedFilmProfileImportValidationIssues = viewModel.StagedFilmProfileImportValidationIssues.Select(ToIssue).ToArray();
        var selectedRoiRange = viewModel.TryGetSelectedRoiRange(previewWidth, out var selectedRange)
            ? selectedRange
            : null;
        var columnSampleRange = viewModel.TryGetColumnSampleRange(previewWidth, out var sampleRange)
            ? sampleRange
            : null;

        return new
        {
            targetAutomationId,
            targetGeometry = GetTargetGeometry(page, targetAutomationId),
            viewModel.SelectedRoiSelection,
            viewModel.RoiStartInput,
            viewModel.RoiEndInput,
            viewModel.RoiInputStatusText,
            viewModel.ColumnSampleStartInput,
            viewModel.ColumnSampleEndInput,
            viewModel.ColumnSampleStatusText,
            viewModel.HasUnsavedProfileChanges,
            viewModel.IsRoiEditModeEnabled,
            viewModel.IsColumnSampleEditModeEnabled,
            viewModel.IsBwActiveRoiOverlayVisible,
            viewModel.IsBwShieldRoiOverlayVisible,
            viewModel.IsFocusOverallRoiOverlayVisible,
            viewModel.IsFocusLeftRoiOverlayVisible,
            viewModel.IsFocusRightRoiOverlayVisible,
            viewModel.IsImageReferenceOverlayVisible,
            viewModel.IsGammaCorrectionEnabled,
            viewModel.PreviewGamma,
            profileDraftSha256,
            selectedCalibrationChannel = viewModel.SelectedCalibrationChannel,
            selectedChannelInCurrentDraft = currentDraft.ChannelProfiles.ContainsKey(viewModel.SelectedCalibrationChannel),
            manualReferenceMissingVisibility = viewModel.MissingCalibrationProfileVisibility.ToString(),
            manualReferenceDisabledReasonText = viewModel.ManualReferenceDisabledReasonText,
            hasPendingFilmProfileImportResult = viewModel.HasPendingFilmProfileImportResult,
            hasStagedFilmProfileImport = viewModel.HasStagedFilmProfileImport,
            canApplyStagedFilmProfileImport = viewModel.CanApplyStagedFilmProfileImport,
            isCurrentFilmProfileValidationValid = viewModel.IsCurrentFilmProfileValidationValid,
            isStagedFilmProfileImportValid = viewModel.IsStagedFilmProfileImportValid,
            currentFilmProfileValidationIssues,
            stagedFilmProfileImportValidationIssues,
            viewModel.ScanRecipeOutputGamma,
            viewModel.IsWaterfallEnabled,
            viewModel.IsWaterfallCompressedEnabled,
            viewModel.CanEditWaterfall,
            selectedAcquisitionChannelCount = viewModel.AcquisitionChannels.Count(channel => channel.IsSelected),
            acquisitionChannels = viewModel.AcquisitionChannels.Select(channel => new { channel.Role, channel.ChannelLedBindingText, channel.IsSelected }).ToArray(),
            previewFrame = previewFrame is null ? null : new
            {
                previewFrame.Width,
                previewFrame.Height,
                previewFrame.Version,
                pixelSha256 = Convert.ToHexString(SHA256.HashData(GetPreviewPixels(previewFrame)))
            },
            previewScrollViewer = GetScrollViewerState(page, "PreviewScrollViewer"),
            pointerDiagnostics = page.GetVisualQaPointerDiagnostics(),
            roiDiagnostics = viewModel.GetVisualQaRoiDiagnostics(previewWidth),
            selectedRoiRange,
            columnSampleRange,
            adcIssues = viewModel.AdcRoiValidationIssues.Select(ToIssue).ToArray(),
            focusIssues = viewModel.FocusRoiValidationIssues.Select(ToIssue).ToArray(),
            imageReferenceIssues = viewModel.ImageReferenceRoiValidationIssues.Select(ToIssue).ToArray()
        };
    }

    private static object? GetScrollViewerState(ScanDebugPage page, string automationId)
    {
        if (ResolveTarget(page, automationId) is not ScrollViewer scrollViewer)
            return null;

        var scrollableWidth = Math.Max(0, scrollViewer.ExtentWidth - scrollViewer.ViewportWidth);
        var scrollableHeight = Math.Max(0, scrollViewer.ExtentHeight - scrollViewer.ViewportHeight);
        return new
        {
            scrollViewer.ExtentWidth,
            scrollViewer.ExtentHeight,
            scrollViewer.ViewportWidth,
            scrollViewer.ViewportHeight,
            ScrollableWidth = scrollableWidth,
            ScrollableHeight = scrollableHeight,
            scrollViewer.HorizontalOffset,
            scrollViewer.VerticalOffset,
            scrollViewer.ZoomFactor,
            scrollViewer.MinZoomFactor,
            scrollViewer.MaxZoomFactor
        };
    }

    private static object BuildGeometry(ScanDebugPage page)
    {
        var root = ResolveTarget(page, "ScanDebugRootGrid")
            ?? throw new InvalidOperationException("ScanDebugRootGrid is unavailable.");
        var preview = ResolveTarget(page, "PreviewScrollViewer") as ScrollViewer
            ?? throw new InvalidOperationException("PreviewScrollViewer is unavailable.");
        var rootBounds = root.TransformToVisual(page).TransformBounds(
            new Windows.Foundation.Rect(0, 0, root.ActualWidth, root.ActualHeight));
        var previewBounds = preview.TransformToVisual(page).TransformBounds(
            new Windows.Foundation.Rect(0, 0, preview.ActualWidth, preview.ActualHeight));
        var visibleLeft = 0d;
        var visibleTop = 0d;
        var visibleRight = page.ActualWidth;
        var visibleBottom = page.ActualHeight;
        for (DependencyObject? parent = VisualTreeHelper.GetParent(preview); parent is FrameworkElement element; parent = VisualTreeHelper.GetParent(parent))
        {
            var parentBounds = element.TransformToVisual(page).TransformBounds(
                new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
            visibleLeft = Math.Max(visibleLeft, parentBounds.Left);
            visibleTop = Math.Max(visibleTop, parentBounds.Top);
            visibleRight = Math.Min(visibleRight, parentBounds.Right);
            visibleBottom = Math.Min(visibleBottom, parentBounds.Bottom);
            if (ReferenceEquals(element, page))
                break;
        }
        visibleLeft = Math.Max(visibleLeft, previewBounds.Left);
        visibleTop = Math.Max(visibleTop, previewBounds.Top);
        visibleRight = Math.Min(visibleRight, previewBounds.Right);
        visibleBottom = Math.Min(visibleBottom, previewBounds.Bottom);
        var visibleWidth = Math.Max(0, visibleRight - visibleLeft);
        var visibleHeight = Math.Max(0, visibleBottom - visibleTop);
        var visibleViewportWidth = Math.Min(preview.ViewportWidth, visibleWidth);
        var visibleViewportHeight = Math.Min(preview.ViewportHeight, visibleHeight);

        return new
        {
            xamlRootRasterizationScale = page.XamlRoot.RasterizationScale,
            scanDebugRootGrid = new
            {
                root.ActualWidth,
                root.ActualHeight,
                rectInPage = new { x = rootBounds.X, y = rootBounds.Y, width = rootBounds.Width, height = rootBounds.Height }
            },
            page = new { page.ActualWidth, page.ActualHeight },
            previewScrollViewer = new
            {
                preview.ActualWidth,
                preview.ActualHeight,
                preview.ViewportWidth,
                preview.ViewportHeight,
                preview.Visibility,
                visibleViewportWidth,
                visibleViewportHeight,
                rectInPage = new { x = previewBounds.X, y = previewBounds.Y, width = previewBounds.Width, height = previewBounds.Height },
                visibleRectInPage = new { x = visibleLeft, y = visibleTop, width = visibleWidth, height = visibleHeight }
            },
            previewFramePresent = page.ViewModel.PreviewFrame is not null,
            pendingCalibrationPresent = page.ViewModel.PendingCalibrationResult is not null,
            emptyStateCapture = PrismVisualQaPendingCalibrationHook.IsEmptyStateCapture()
        };
    }

    private static object? GetTargetGeometry(Page page, string? targetAutomationId)
    {
        var target = ResolveTarget(page, targetAutomationId);
        if (target is null)
            return null;

        var point = new Windows.Foundation.Point(0, 0);
        try
        {
            point = target.TransformToVisual(page).TransformPoint(point);
        }
        catch (ArgumentException)
        {
        }

        return new
        {
            x = point.X,
            y = point.Y,
            width = target.ActualWidth,
            height = target.ActualHeight,
            rootActualWidth = page.ActualWidth,
            rootActualHeight = page.ActualHeight,
            isVisible = target.IsLoaded && IsTargetVisible(target),
            targetAutomationId
        };
    }

    private static bool IsTargetVisible(FrameworkElement target)
    {
        for (DependencyObject? current = target; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is UIElement { Visibility: Visibility.Collapsed }) return false;
        return true;
    }

    private static object ToIssue(Core.Models.ScanRoiValidationIssue issue)
        => new { owner = issue.Owner.ToString(), code = issue.Code.ToString(), issue.FieldPath };

    private static object ToIssue(Core.Models.ScanFilmProfileValidationIssue issue)
        => new
        {
            code = issue.Code.ToString(),
            fieldPath = issue.FieldPath,
            severity = issue.Severity.ToString(),
            messageKey = issue.MessageKey,
            messageArguments = issue.MessageArguments.ToArray()
        };

    private static async Task WriteResultAsync(string resultPath, object result)
        => await File.WriteAllTextAsync(resultPath, JsonSerializer.Serialize(result, JsonOptions));

    private static void WriteReadyFile(Page page)
    {
        var ready = new
        {
            ready = true,
            page = page.GetType().Name,
            marker = PrismVisualQaPendingCalibrationHook.Marker,
            timestampUtc = DateTimeOffset.UtcNow,
            actualWidth = page.ActualWidth,
            actualHeight = page.ActualHeight
        };
        File.WriteAllText(Path.Combine(GetRequestDirectory(), ReadyFileName), JsonSerializer.Serialize(ready, JsonOptions));
    }

    private static string GetRequestDirectory()
        => Environment.GetEnvironmentVariable("PRISM_VISUAL_QA_REQUEST_DIRECTORY") is { Length: > 0 } directory
            ? Path.GetFullPath(directory) : Path.Combine(Path.GetTempPath(), RequestDirectoryName);

    private sealed record CaptureRequest(string Id, string TargetAutomationId, string OutputPath, string? ScrollAutomationId, string? FocusAutomationId, string? Kind,
        string? Scenario, double? RootWidth, double? RootHeight, string? Theme);

    private sealed record CaptureResult(
        string Id,
        bool Success,
        string Error,
        string OutputPath,
        int PixelWidth,
        int PixelHeight,
        string? TargetAutomationId,
        string? FocusAutomationId,
        bool FocusApplied,
        DateTimeOffset CompletedUtc)
    {
        public static CaptureResult Failed(string id, string error)
            => new(id, false, error, string.Empty, 0, 0, null, null, false, DateTimeOffset.UtcNow);
    }

    private sealed record StateResult(string Id, bool Success, string Error, object State, DateTimeOffset CompletedUtc)
    {
        public static StateResult Succeeded(string id, object state, DateTimeOffset completedUtc)
            => new(id, true, string.Empty, state, completedUtc);
    }
}
#endif
