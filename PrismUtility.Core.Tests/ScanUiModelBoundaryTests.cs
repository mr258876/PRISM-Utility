using PRISM_Utility.Core.Models;
using PRISM_Utility.Models;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class ScanUiModelBoundaryTests
{
    [Fact]
    public void CoreOwnsScanRulesWithoutDependingOnWinUi()
    {
        var core = typeof(ScanWorkflowRequest).Assembly;
        Assert.Same(core, typeof(ScanRoiValidationIssue).Assembly);
        Assert.Same(core, typeof(ScanFilmProfileValidationIssue).Assembly);
        Assert.Same(core, typeof(ScanFilmProfileEditState).Assembly);
        Assert.Same(core, typeof(ScanRawSignalResult).Assembly);
        Assert.DoesNotContain(core.GetReferencedAssemblies(), assembly =>
            assembly.Name is "Microsoft.WinUI" or "Microsoft.UI.Xaml" or "WindowsAppSDK");
    }

    [Fact]
    public void PreviewLimitsDoNotRestrictHostCaptureSize()
    {
        Assert.Equal(512, ScanPreviewLimits.WaterfallPreviewHeight);
        Assert.Equal(8192, ScanPreviewLimits.MaxPreviewRows);
        Assert.True(ScanRowCountValidation.IsValidForHostBuffer(ScanPreviewLimits.MaxPreviewRows + 1));
        Assert.Null(typeof(ScanDebugConstants).GetField(nameof(ScanPreviewLimits.MaxPreviewRows)));
        Assert.Null(typeof(ScanDebugConstants).GetField(nameof(ScanPreviewLimits.WaterfallPreviewHeight)));
    }

    [Theory]
    [InlineData(typeof(ScanWorkbenchPreviewLayout))]
    [InlineData(typeof(ScanRoiOverlayLabelLayout))]
    [InlineData(typeof(ScanRoiDragMath))]
    [InlineData(typeof(ScanRoiEditorTarget))]
    [InlineData(typeof(ScanRoiIssueNavigationRequest))]
    [InlineData(typeof(ScanFilmProfileIssueNavigation))]
    [InlineData(typeof(ScanFilmProfileIssueEditorTarget))]
    [InlineData(typeof(ScanFilmProfileEditorInputs))]
    [InlineData(typeof(ScanPreviewFrame))]
    [InlineData(typeof(ScanPreviewRenderOptions))]
    [InlineData(typeof(ScanRawPreviewRowMapping))]
    [InlineData(typeof(ScanObservationSnapshot))]
    public void PresentationModelsLiveOutsideCore(Type model)
    {
        var core = typeof(ScanWorkflowRequest).Assembly;
        Assert.Equal("PRISM_Utility.Models", model.Namespace);
        Assert.NotSame(core, model.Assembly);
        Assert.Null(core.GetType($"PRISM_Utility.Core.Models.{model.Name}"));
    }
}
