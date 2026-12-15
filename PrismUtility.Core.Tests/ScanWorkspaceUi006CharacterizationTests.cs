using System.Text.RegularExpressions;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "UI006")]
[Trait("Category", "ScanWorkspace")]
[Trait("Category", "Lifecycle")]
public sealed class ScanWorkspaceUi006CharacterizationTests
{
    [Fact]
    public void Ui006_SourceOnly_ScanPageBindingAndCommandSurfaceStaysEnumerated()
    {
        var xaml = ReadHostSource("PRISM Utility", "Views", "ScanPage.xaml");
        var results = ReadHostSource("PRISM Utility", "Views", "ResultsPage.xaml");
        var page = ReadHostSource("PRISM Utility", "Views", "ScanPage.xaml.cs");
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanViewModel.cs");
        var shellViewModel = ReadHostSource("PRISM Utility", "ViewModels", "ShellViewModel.cs");

        Assert.Contains("NavigationCacheMode=\"Enabled\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Command=\"{x:Bind ViewModel.StartScanCommand}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.StopScanCommand", xaml, StringComparison.Ordinal);
        Assert.Contains("shell.ShowProfilePicker", page, StringComparison.Ordinal);
        Assert.Contains("Command=\"{x:Bind ViewModel.ExportDngChannelsCommand}\"", results, StringComparison.Ordinal);
        Assert.Contains("Command=\"{x:Bind ViewModel.SaveRgbImageCommand}\"", results, StringComparison.Ordinal);

        foreach (var binding in new[]
        {
            "ViewModel.SelectedPlanRole",
            "ViewModel.TopRiskBannerText",
            "ViewModel.PreparationTitle",
            "ViewModel.PreparationSteps",
            "ViewModel.ScanPassPlan",
            "ViewModel.SelectedPlanPass",
            "ViewModel.LatestCaptureSummary",
            "ViewModel.IsColorManagementEnabled",
            "ViewModel.RedWavelengthNm",
            "ViewModel.GreenWavelengthNm",
            "ViewModel.BlueWavelengthNm",
            "ViewModel.OutputGamma",
            "ViewModel.SelectedTargetWhitePointMode",
            "ViewModel.ManualWhitePointColorTemperatureK",
            "ViewModel.RuntimeFeedbackText",
            "ViewModel.OutputFeedbackText",
            "ViewModel.RestoreLoadedSettingsCommand",
            "ViewModel.OpenLastOutputFolderCommand",
            "ViewModel.RowOptions",
            "ViewModel.SelectedRows",
            "ViewModel.MotorDistancePerLineValue",
            "ViewModel.MotorDistancePerLineUnitOptions",
            "ViewModel.IsWarmUpEnabled",
            "ViewModel.IsAlternateMotorDirectionEnabled",
            "ViewModel.DirectionOptions",
            "ViewModel.SelectedStartingDirection",
            "ViewModel.ComputedMotorSummaryText",
            "ViewModel.PreviewImage",
            "ViewModel.PreviewModeOptions",
            "ViewModel.SelectedPreviewMode",
            "ViewModel.AlignmentModeOptions",
            "ViewModel.SelectedAlignmentMode",
            "ViewModel.DngExportModeOptions",
            "ViewModel.SelectedDngExportMode"
        })
        {
            Assert.Contains(binding, xaml + results, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("ViewModel.SelectedScanMotor", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("x:Uid=\"Scan_ScanMotorComboBox\"", xaml, StringComparison.Ordinal);

        foreach (var command in new[]
        {
            "private async Task ConnectDevices()",
            "private async Task DisconnectDevices()",
            "private async Task StartScan()",
            "private async Task StopScan()",
            "private async Task SaveRgbImage(CancellationToken cancellationToken)",
            "private async Task ExportDngChannels(CancellationToken cancellationToken)",
            "private async Task LoadConfigProfile()"
        })
        {
            Assert.Contains(command, viewModel, StringComparison.Ordinal);
        }

        Assert.Contains("ScanViewModel viewModel => viewModel.ConnectDevicesCommand", shellViewModel, StringComparison.Ordinal);
        Assert.Contains("ScanViewModel viewModel => viewModel.DisconnectDevicesCommand", shellViewModel, StringComparison.Ordinal);
    }

    [Fact]
    public void Ui006_SourceOnly_ScanExecutionAndPreviewOwnershipRemainInScanViewModelAndServices()
    {
        var scanPage = ReadHostSource("PRISM Utility", "Views", "ScanPage.xaml.cs");
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanViewModel.cs");
        var imageService = ReadHostSource("PRISM Utility", "Services", "ScanChannelImageService.cs");
        var previewPresenter = ReadHostSource("PRISM Utility", "Services", "ScanPreviewPresenter.cs");
        var startScan = ExtractMemberBodyAtDeclaration(viewModel, "private async Task StartScan()");
        var stopScan = ExtractMemberBodyAtDeclaration(viewModel, "private async Task StopScan()");
        var updatePreview = ExtractMemberBodyAtDeclaration(viewModel, "private void UpdatePreviewState()");

        Assert.DoesNotContain("_workflow", scanPage, StringComparison.Ordinal);
        Assert.DoesNotContain("_scanSessionCoordinator", scanPage, StringComparison.Ordinal);
        Assert.DoesNotContain("_channelImages", scanPage, StringComparison.Ordinal);
        Assert.Contains("_scanSessionCoordinator.RunConnectedSessionStateAsync", startScan, StringComparison.Ordinal);
        Assert.Contains("_workflow.ExecuteAsync", startScan, StringComparison.Ordinal);
        Assert.Contains("_debugOutputMirror.Mirror(\"Scan.Diagnostic\", diagnostic)", startScan, StringComparison.Ordinal);
        Assert.Contains("_scanSessionCoordinator.StopAsync(CancellationToken.None)", stopScan, StringComparison.Ordinal);

        Assert.Contains("_channelImages.TryBuildRgbComposite", updatePreview, StringComparison.Ordinal);
        Assert.Contains("_channelImages.TryBuildRawPreview", updatePreview, StringComparison.Ordinal);
        Assert.Contains("private readonly IScanChannelImageService _channelImages;", viewModel, StringComparison.Ordinal);
        Assert.DoesNotContain("IScanPreviewPresenter previewPresenter", viewModel, StringComparison.Ordinal);
        Assert.Contains("private readonly IScanPreviewPresenter _previewPresenter;", imageService, StringComparison.Ordinal);
        Assert.Contains("_previewPresenter.TryRender", imageService, StringComparison.Ordinal);
        Assert.Contains("public sealed class ScanPreviewPresenter : IScanPreviewPresenter", previewPresenter, StringComparison.Ordinal);
    }

    [Fact]
    public void Ui006_SourceOnly_SettingsProjectionsAndCachedStateRemainViewModelResponsibilities()
    {
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanViewModel.cs");
        var constructor = ExtractMemberBodyAtDeclaration(viewModel, "public ScanViewModel(");
        var loadConfig = ExtractMemberBodyAtDeclaration(viewModel, "private async Task LoadConfigProfile()");
        var applyConfig = ExtractMemberBodyAtDeclaration(viewModel, "private async Task ApplyConfigProfileAsync(ScanFilmParameterProfileSet profile, int activationEpoch, CancellationToken ct, bool replaceCalibrationLibrary = true)");
        var applyRecipe = ExtractMemberBodyAtDeclaration(viewModel, "private void ApplyScanRecipeSettings(ScanFilmScanRecipeSettings? settings)");
        var disconnect = ExtractMemberBodyAtDeclaration(viewModel, "private async Task DisconnectDevices()");

        Assert.Contains("private ScanWorkflowResult? _lastResult;", viewModel, StringComparison.Ordinal);
        Assert.Contains("private ScanParameterSnapshot? _loadedSnapshot;", viewModel, StringComparison.Ordinal);
        Assert.Contains("private ScanFilmAcquisitionSettings? _selectedConfigAcquisitionSettings;", viewModel, StringComparison.Ordinal);
        Assert.Contains("SelectedRows = RowOptions[1];", constructor, StringComparison.Ordinal);
        Assert.Contains("IsPreviewEnabled = true;", constructor, StringComparison.Ordinal);
        Assert.Contains("SelectedDngExportMode = DngExportModeOptions[0];", constructor, StringComparison.Ordinal);
        Assert.Contains("SelectedAlignmentMode = AlignmentModeOptions[0];", constructor, StringComparison.Ordinal);
        Assert.Contains("UpdatePreviewState();", constructor, StringComparison.Ordinal);
        Assert.Contains("UpdateReadinessSummaries();", constructor, StringComparison.Ordinal);

        Assert.Contains("_filmProfileFiles.ImportAsync(ct)", loadConfig, StringComparison.Ordinal);
        Assert.Contains("await ApplyConfigProfileAsync(imported.Profile, activationEpoch, ct);", loadConfig, StringComparison.Ordinal);
        Assert.Contains("_calibrationProfiles.ReplaceAsync", applyConfig, StringComparison.Ordinal);
        Assert.Contains("_selectedConfigAcquisitionSettings = profile.AcquisitionSettings?.Normalize();", applyConfig, StringComparison.Ordinal);
        Assert.Contains("ApplyAcquisitionSettingsToInputs(_selectedConfigAcquisitionSettings ?? (ScanFilmAcquisitionSettings.CreateDefault() with", applyConfig, StringComparison.Ordinal);
        Assert.Contains("ScanMotorId = _deviceSettings.Settings.Normalize().DefaultScanMotorId!.Value", applyConfig, StringComparison.Ordinal);
        Assert.Contains("ApplyScanRecipeSettings(profile.ScanRecipeSettings);", applyConfig, StringComparison.Ordinal);
        Assert.Contains("RefreshLoadedScanRecipeSummary();", applyConfig, StringComparison.Ordinal);
        Assert.Contains("UpdateExecutionConfigSummary();", applyConfig, StringComparison.Ordinal);
        Assert.Contains("UpdateReadinessSummaries();", applyConfig, StringComparison.Ordinal);

        Assert.Contains("IsColorManagementEnabled = colorManagement.IsEnabled;", applyRecipe, StringComparison.Ordinal);
        Assert.Contains("SelectedAlignmentMode = alignmentMode;", applyRecipe, StringComparison.Ordinal);
        Assert.Contains("SelectedDngExportMode = dngExportMode;", applyRecipe, StringComparison.Ordinal);
        Assert.Contains("var loadedAssignment = settings?.ChannelAssignment ?? _selectedConfigAcquisitionSettings?.AcquisitionChannelAssignment;", applyRecipe, StringComparison.Ordinal);
        Assert.Contains("_loadedConfigChannelRoles = loadedAssignment?.Roles.ToArray()", applyRecipe, StringComparison.Ordinal);
        Assert.DoesNotContain("_colorManagementSettings.SetSettingsAsync", viewModel, StringComparison.Ordinal);
        var defaultsIndex = applyConfig.IndexOf("ApplyColorManagementSettings(_colorManagementSettings.Settings);", StringComparison.Ordinal);
        var profileIndex = applyConfig.IndexOf("ApplyScanRecipeSettings(profile.ScanRecipeSettings);", StringComparison.Ordinal);
        Assert.True(defaultsIndex >= 0 && profileIndex > defaultsIndex,
            "Each import must reset to current defaults before applying the configuration's own color settings.");

        Assert.Contains("InvalidateScannerParameters();", disconnect, StringComparison.Ordinal);
        Assert.Contains("SetScannerParameters(null);", ExtractMemberBodyAtDeclaration(viewModel, "private void InvalidateScannerParameters()"), StringComparison.Ordinal);
        Assert.Contains("_lastResult = null;", disconnect, StringComparison.Ordinal);
        Assert.Contains("PreviewImage = null;", disconnect, StringComparison.Ordinal);
    }

    [Fact]
    public void Ui006_SourceOnly_CachedLeaveReturnGuardsPageEventsWhileAppOwnsTerminalVmCleanup()
    {
        var scanPage = ReadHostSource("PRISM Utility", "Views", "ScanPage.xaml.cs");
        var xaml = ReadHostSource("PRISM Utility", "Views", "ScanPage.xaml");
        var viewModel = ReadHostSource("PRISM Utility", "ViewModels", "ScanViewModel.cs");
        var app = ReadHostSource("PRISM Utility", "App.xaml.cs");
        var closing = ExtractMemberBodyAtDeclaration(app, "private async void MainWindow_Closing(");
        var shutdown = ExtractMemberBodyAtDeclaration(app, "private async Task ShutdownAsync()");
        var appCleanup = ExtractMemberBodyAtDeclaration(app, "private async Task CleanupCreatedViewModelsAsync()");
        var constructor = ExtractMemberBodyAtDeclaration(scanPage, "public ScanPage()");
        var loaded = ExtractMemberBodyAtDeclaration(scanPage, "private void OnLoaded(object sender, RoutedEventArgs e)");
        var unloaded = ExtractMemberBodyAtDeclaration(scanPage, "private void OnUnloaded(object sender, RoutedEventArgs e)");
        var activate = ExtractMemberBodyAtDeclaration(viewModel, "public void Activate()");
        var deactivate = ExtractMemberBodyAtDeclaration(viewModel, "public void Deactivate()");
        var cleanup = ExtractMemberBodyAtDeclaration(viewModel, "public Task CleanupAsync()");

        Assert.Contains("NavigationCacheMode=\"Enabled\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Loaded += OnLoaded;", constructor, StringComparison.Ordinal);
        Assert.Contains("Unloaded += OnUnloaded;", constructor, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged += OnViewModelPropertyChanged;", loaded, StringComparison.Ordinal);
        Assert.Contains("ViewModel.Activate();", loaded, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged -= OnViewModelPropertyChanged;", unloaded, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.Deactivate();", unloaded, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(loaded, "PropertyChanged \\+= OnViewModelPropertyChanged", RegexOptions.CultureInvariant));
        Assert.Single(Regex.Matches(unloaded, "PropertyChanged -= OnViewModelPropertyChanged", RegexOptions.CultureInvariant));
        Assert.Contains("private bool _isLoaded;", scanPage, StringComparison.Ordinal);
        Assert.Matches(@"\A\{\s*if \(_isLoaded\)\s*return;[\s\S]*?ViewModel.PropertyChanged \+= OnViewModelPropertyChanged;\s*_isLoaded = true;\s*ViewModel.Activate\(\);", loaded);
        Assert.Matches(@"\A\{\s*if \(!_isLoaded\)\s*return;[\s\S]*?ViewModel.PropertyChanged -= OnViewModelPropertyChanged;\s*_isLoaded = false;", unloaded);

        Assert.Contains("if (!_areSessionEventsSubscribed)", activate, StringComparison.Ordinal);
        Assert.Contains("_sessionManager.TargetsChanged += OnSessionTargetsChanged;", activate, StringComparison.Ordinal);
        Assert.Contains("_sessionManager.SnapshotChanged += OnSessionSnapshotChanged;", activate, StringComparison.Ordinal);
        Assert.Contains("ApplyManagerSnapshot(_sessionManager.Snapshot);", activate, StringComparison.Ordinal);
        Assert.Contains("RefreshTargets();", activate, StringComparison.Ordinal);
        Assert.Contains("_sessionManager.TargetsChanged -= OnSessionTargetsChanged;", deactivate, StringComparison.Ordinal);
        Assert.Contains("_sessionManager.SnapshotChanged -= OnSessionSnapshotChanged;", deactivate, StringComparison.Ordinal);

        Assert.Contains("await ShutdownAsync();", closing, StringComparison.Ordinal);
        Assert.Contains("scanViewModels = _createdScanViewModels.ToArray();", appCleanup, StringComparison.Ordinal);
        Assert.Contains("reference.TryGetTarget(out var scanViewModel)", appCleanup, StringComparison.Ordinal);
        Assert.Contains("scanViewModel.CleanupAsync", appCleanup, StringComparison.Ordinal);
        Assert.DoesNotContain("GetService<ScanViewModel>", appCleanup, StringComparison.Ordinal);
        Assert.Matches(@"await CleanupCreatedViewModelsAsync\(\);[\s\S]*?_scannerDeviceSessionManager\.ShutdownAsync\(", shutdown);
        Assert.DoesNotContain("ViewModel.CleanupAsync()", scanPage, StringComparison.Ordinal);
        Assert.DoesNotContain("_lastResult = null;", unloaded, StringComparison.Ordinal);
        Assert.DoesNotContain("_loadedSnapshot = null;", unloaded, StringComparison.Ordinal);
        Assert.Contains("_uiLifetimeCts.Cancel();", cleanup, StringComparison.Ordinal);
        Assert.Contains("PreviewImage = null;", cleanup, StringComparison.Ordinal);
    }

    [Fact]
    public void ScanOwnership_DoesNotIntroduceDuplicateWorkspacesOrPresenters()
    {
        var productionSources = EnumerateProductionSources().ToArray();
        var app = ReadHostSource("PRISM Utility", "App.xaml.cs");
        foreach (var forbidden in new[]
        {
            "IScanPageWorkspace",
            "ScanPageWorkspace",
            "IScanWorkflowWorkspace",
            "ScanWorkflowWorkspace",
            "IScanRuntimeWorkspace",
            "ScanRuntimeWorkspace",
            "IScanExecutionWorkspace",
            "ScanExecutionWorkspace",
            "IScanPagePresenter",
            "ScanPagePresenter",
            "IScanWorkflowPresenter",
            "ScanWorkflowPresenter"
        })
        {
            Assert.DoesNotContain(productionSources, source => source.Content.Contains(forbidden, StringComparison.Ordinal));
        }

        Assert.Contains("services.AddSingleton<ScanViewModel>(provider =>", app, StringComparison.Ordinal);
        Assert.DoesNotContain("IScanPageWorkspace", app, StringComparison.Ordinal);
        Assert.DoesNotContain("IScanWorkflowWorkspace", app, StringComparison.Ordinal);
        Assert.Contains("services.AddTransient<IScanPreviewPresenter, ScanPreviewPresenter>();", app, StringComparison.Ordinal);
    }

    private static IEnumerable<(string Path, string Content)> EnumerateProductionSources()
    {
        foreach (var root in new[] { "PRISM Utility", "PRISM Utility.Core" })
        {
            var fullRoot = Path.Combine(FindHostSoftwareRoot(), root);
            foreach (var file in Directory.EnumerateFiles(fullRoot, "*.cs", SearchOption.AllDirectories))
                yield return (file, File.ReadAllText(file));
        }
    }

    private static string ReadHostSource(params string[] path)
        => File.ReadAllText(Path.Combine(FindHostSoftwareRoot(), Path.Combine(path)));

    private static string ExtractMemberBodyAtDeclaration(string source, string declaration)
    {
        var declarationIndex = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(declarationIndex >= 0, $"Could not find declaration: {declaration}");

        var bodyStart = source.IndexOf('{', declarationIndex);
        Assert.True(bodyStart >= 0, $"Could not find body for declaration: {declaration}");

        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[bodyStart..(index + 1)];
        }

        throw new InvalidOperationException($"Could not extract body for declaration: {declaration}");
    }

    private static string FindHostSoftwareRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "PRISM Utility")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate Host Software source root.");
    }
}
