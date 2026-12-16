using Microsoft.UI.Xaml.Controls;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Models;
using PRISM_Utility.ViewModels;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed partial class ScanSavedProfileHandoffBehaviorTests
{
    private static async Task<Harness> CreateColorInputHarnessAsync()
    {
        var harness = await CreateWhiteScanHarnessAsync(WhiteLightSource.RgbComposite);
        var vm = harness.ViewModel;
        await vm.SynchronizeWorkspaceDraftAsync();
        vm.IsConnected = true;
        vm.IsDevicesPresent = true;
        Assert.True(vm.StartScanCommand.CanExecute(null), vm.ReadinessReasonText);
        return harness;
    }

    [Fact]
    public async Task ScanColor_EmptyDraftCanSetOutputBeforeChannelsAreCalibrated()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        try
        {
            var empty = ScanFilmProfileDraft.CreateDefault();
            harness.Workspace.SetCurrentDraft(empty);
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.False(vm.IsConfigProfileLoaded);
            Assert.True(vm.IsSetupEditingEnabled);
            Assert.True(vm.IsDualFileDngExportAvailable);

            vm.SelectedAlignmentMode = ScanChannelAlignmentMode.MutualInformation;
            vm.SelectedDngExportMode = ScanDngExportMode.LinearRgbIrw;
            vm.IsColorManagementEnabled = true;
            vm.OutputGamma = "2.6";
            vm.RedWavelengthNm = "635";
            vm.SelectedTargetWhitePointMode = nameof(ScanTargetWhitePointMode.ManualColorTemperature);
            vm.ManualWhitePointColorTemperatureK = "5600";
            await vm.SynchronizeWorkspaceDraftAsync();

            var current = harness.Workspace.Snapshot.CurrentDraft;
            Assert.Empty(current.ChannelProfiles);
            Assert.Equal(empty.AcquisitionSettings, current.AcquisitionSettings);
            Assert.Equal(ScanChannelAlignmentMode.MutualInformation, current.ScanRecipeSettings!.AlignmentMode);
            Assert.Equal(ScanDngExportMode.LinearRgbIrw, current.ScanRecipeSettings.DngExportMode);
            Assert.Equal(2.6, current.ScanRecipeSettings.ColorManagement!.OutputGamma);
            Assert.Equal(635, current.ScanRecipeSettings.ColorManagement.RedWavelengthNm);
            Assert.Equal(5600, current.ScanRecipeSettings.ColorManagement.ManualWhitePointColorTemperatureK);
            Assert.True(vm.IsManualWhitePointSelected);
            Assert.False(vm.HasColorInputError);
            Assert.False(vm.HasUnpublishedScanInput);
            Assert.False(vm.StartScanCommand.CanExecute(null));
            Assert.False(vm.IsConfigProfileLoaded);
            Assert.Equal(0, harness.Repository.ReplaceCount);
        }
        finally { await vm.CleanupAsync(); }
    }

    [Fact]
    public async Task ScanColor_ReviewTargetsTheFirstActiveInvalidField()
    {
        var harness = await CreateColorInputHarnessAsync();
        var vm = harness.ViewModel;
        try
        {
            vm.IsColorManagementEnabled = true;
            vm.SelectedTargetWhitePointMode = nameof(ScanTargetWhitePointMode.ManualColorTemperature);
            vm.ManualWhitePointColorTemperatureK = "";
            vm.GreenWavelengthNm = "100";
            vm.BlueWavelengthNm = "200";
            vm.RedWavelengthNm = "";
            vm.OutputGamma = "0";
            Assert.Equal(ScanFilmProfileIssueEditorTarget.OutputGamma, vm.GetColorInputTarget());
            vm.OutputGamma = "2.2";
            Assert.Equal(ScanFilmProfileIssueEditorTarget.RedWavelength, vm.GetColorInputTarget());
            vm.RedWavelengthNm = "620";
            Assert.Equal(ScanFilmProfileIssueEditorTarget.GreenWavelength, vm.GetColorInputTarget());
            vm.GreenWavelengthNm = "530";
            Assert.Equal(ScanFilmProfileIssueEditorTarget.BlueWavelength, vm.GetColorInputTarget());
            vm.BlueWavelengthNm = "460";
            Assert.Equal(ScanFilmProfileIssueEditorTarget.ManualWhitePointColorTemperature, vm.GetColorInputTarget());
            vm.IsColorManagementEnabled = false;
            Assert.False(vm.HasColorInputError);
            Assert.Equal(ScanFilmProfileIssueEditorTarget.ColorManagement, vm.GetColorInputTarget());
        }
        finally { await vm.CleanupAsync(); }
    }

    [Fact]
    public async Task ScanColor_IncompleteTuningPreservesPendingOutputAndOffersColorRepair()
    {
        var harness = CreateHarness();
        var vm = harness.ViewModel;
        try
        {
            vm.TryPublishWorkspaceDraft = () => false;
            await vm.SynchronizeWorkspaceDraftAsync();
            var before = harness.Workspace.Snapshot.CurrentDraft;
            vm.OutputGamma = "";
            Assert.True(vm.HasColorInputError);
            Assert.True(vm.HasUnpublishedScanInput);
            Assert.Same(before, harness.Workspace.Snapshot.CurrentDraft);
            var step = Assert.Single(vm.PreparationSteps, step => step.Action == ScanPreparationAction.ReviewColorSettings);
            Assert.Contains(vm.ColorInputError, step.Message);
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.Equal("", vm.OutputGamma);
            vm.OutputGamma = "2.75";
            Assert.False(vm.HasColorInputError);
            Assert.False(vm.HasUnpublishedScanInput);
            Assert.DoesNotContain(vm.PreparationSteps, step => step.Action == ScanPreparationAction.ReviewColorSettings);
            Assert.False(vm.IsConfigProfileLoaded);
            Assert.False(vm.StartScanCommand.CanExecute(null));
            Assert.Equal(before.AcquisitionSettings, harness.Workspace.Snapshot.CurrentDraft.AcquisitionSettings);
            Assert.Equal(2.75, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!.OutputGamma);
            vm.TryPublishWorkspaceDraft = () => true;
            await vm.SynchronizeWorkspaceDraftAsync();
            Assert.True(vm.IsConfigProfileLoaded, vm.WorkspaceReadinessText);
            Assert.Equal("2.75", vm.OutputGamma);
        }
        finally { await vm.CleanupAsync(); }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.099")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public async Task ScanColor_GammaMustBeValidForReadinessPublishingAndRgbProcessing(string input)
    {
        var harness = await CreateColorInputHarnessAsync();
        var vm = harness.ViewModel;
        try
        {
            var before = harness.Workspace.Snapshot.CurrentDraft;
            var processing = new ScanResultProcessingSettings(before.ScanRecipeSettings!.ColorManagement!, default, default);
            vm.OutputGamma = processing.OutputGamma = input;

            Assert.True(vm.HasUnpublishedScanInput);
            Assert.Same(before, harness.Workspace.Snapshot.CurrentDraft);
            Assert.False(vm.StartScanCommand.CanExecute(null));
            Assert.NotEqual(InfoBarSeverity.Success, vm.PreparationSeverity);
            var step = Assert.Single(vm.PreparationSteps);
            Assert.Equal(ScanPreparationAction.ReviewColorSettings, step.Action);
            Assert.False(processing.TryBuildColorManagement(out _, out var error));
            Assert.False(string.IsNullOrWhiteSpace(error));
            Assert.Equal(error, step.Message);
            Assert.Equal(error, vm.ReadinessReasonText);

            vm.OutputGamma = processing.OutputGamma = "0.1";
            Assert.False(vm.HasUnpublishedScanInput);
            Assert.True(vm.StartScanCommand.CanExecute(null));
            Assert.Equal(InfoBarSeverity.Success, vm.PreparationSeverity);
            Assert.Empty(vm.PreparationSteps);
            Assert.True(processing.TryBuildColorManagement(out var color, out _));
            Assert.Equal(0.1, color.OutputGamma);
            Assert.Equal(color.OutputGamma, harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!.OutputGamma);
        }
        finally { await vm.CleanupAsync(); }
    }

    [Theory]
    [InlineData("D65", "")]
    [InlineData("D50", "NaN")]
    [InlineData("D65", "25001")]
    [InlineData("D50", "1666")]
    public async Task ScanColor_PresetWhitePointRestoresLastValidManualTemperature(string preset, string invalidTemperature)
    {
        var harness = await CreateColorInputHarnessAsync();
        var vm = harness.ViewModel;
        try
        {
            var processing = new ScanResultProcessingSettings(ScanColorManagementOptions.CreateDefault(), default, default);
            const string manual = nameof(ScanTargetWhitePointMode.ManualColorTemperature);
            vm.SelectedTargetWhitePointMode = processing.TargetWhitePointMode = manual;
            vm.ManualWhitePointColorTemperatureK = processing.ManualWhitePointColorTemperatureK = "5800";
            vm.ManualWhitePointColorTemperatureK = processing.ManualWhitePointColorTemperatureK = invalidTemperature;
            Assert.True(vm.HasUnpublishedScanInput);
            Assert.False(vm.StartScanCommand.CanExecute(null));
            Assert.False(processing.TryBuildColorManagement(out _, out _));

            vm.SelectedTargetWhitePointMode = processing.TargetWhitePointMode = preset;
            Assert.False(vm.IsManualWhitePointColorTemperatureEditingEnabled);
            Assert.False(processing.IsManualWhitePoint);
            Assert.False(vm.HasUnpublishedScanInput);
            Assert.True(vm.StartScanCommand.CanExecute(null), vm.ReadinessReasonText);
            Assert.True(processing.TryBuildColorManagement(out var color, out var error), error);
            var shared = harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!;
            Assert.Equal(preset, shared.TargetWhitePointMode.ToString());
            Assert.Equal(shared.TargetWhitePointMode, color.TargetWhitePointMode);
            Assert.Equal(5800, shared.ManualWhitePointColorTemperatureK);
            Assert.Equal(5800, color.ManualWhitePointColorTemperatureK);

            vm.SelectedTargetWhitePointMode = processing.TargetWhitePointMode = manual;
            Assert.Equal("5800", vm.ManualWhitePointColorTemperatureK);
            Assert.Equal("5800", processing.ManualWhitePointColorTemperatureK);
            Assert.True(vm.IsManualWhitePointColorTemperatureEditingEnabled);
            Assert.True(processing.IsManualWhitePoint);
            Assert.True(vm.StartScanCommand.CanExecute(null));
        }
        finally { await vm.CleanupAsync(); }
    }

    [Fact]
    public async Task ScanColor_GammaOnlyIgnoresInactiveValuesWithoutOverwritingTheSavedWavelength()
    {
        var harness = await CreateColorInputHarnessAsync();
        var vm = harness.ViewModel;
        try
        {
            var before = harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!;
            var processing = new ScanResultProcessingSettings(before, default, default);
            vm.SelectedTargetWhitePointMode = processing.TargetWhitePointMode = nameof(ScanTargetWhitePointMode.ManualColorTemperature);
            vm.RedWavelengthNm = processing.RedWavelengthNm = "781";
            Assert.False(vm.StartScanCommand.CanExecute(null));
            Assert.False(processing.TryBuildColorManagement(out _, out _));
            vm.GreenWavelengthNm = processing.GreenWavelengthNm = "555";
            vm.ManualWhitePointColorTemperatureK = processing.ManualWhitePointColorTemperatureK = "";
            vm.IsColorManagementEnabled = processing.IsColorManagementEnabled = false;

            Assert.False(vm.IsSpectralEditingEnabled);
            Assert.False(vm.IsManualWhitePointColorTemperatureEditingEnabled);
            Assert.False(processing.IsManualWhitePoint);
            Assert.False(vm.HasUnpublishedScanInput);
            Assert.True(vm.StartScanCommand.CanExecute(null), vm.ReadinessReasonText);
            Assert.True(processing.TryBuildColorManagement(out var color, out var error), error);
            Assert.False(color.IsEnabled);
            var published = harness.Workspace.Snapshot.CurrentDraft.ScanRecipeSettings!.ColorManagement!;
            Assert.Equal(before.RedWavelengthNm, published.RedWavelengthNm);
            Assert.Equal(555, published.GreenWavelengthNm);

            vm.OutputGamma = processing.OutputGamma = "0";
            Assert.False(vm.StartScanCommand.CanExecute(null));
            Assert.False(processing.TryBuildColorManagement(out _, out _));
        }
        finally { await vm.CleanupAsync(); }
    }
}
