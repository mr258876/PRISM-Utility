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
