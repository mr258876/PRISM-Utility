using System.Xml.Linq;
using System.Text.RegularExpressions;
using Xunit;
using static PrismUtility.Core.Tests.ScanDebugFilmProfileOrchestrationSourceTests;

namespace PrismUtility.Core.Tests;

[Trait("Category", "ScanPresentation")]
public sealed class ScanPresentationSourceContractTests
{
    [Fact]
    public void PreparationFeedbackSharesAStatusRegionAndExecutionActionsStayOutsideScrolling()
    {
        var page = XDocument.Parse(ReadAppSource("Views", "ScanPage.xaml"));
        var region = Named(page, "ScanStatusStrip");
        foreach (var name in new[] { "ScanPreparationSummary", "ScanRuntimeFeedbackBar" })
            Assert.Contains(region, Named(page, name).Ancestors());
        Assert.Null(region.Attribute("Visibility"));
        Assert.Contains("ViewModel.IsPreparationVisible", (string?)Named(page, "ScanPreparationSummary").Attribute("Visibility"));
        Assert.Contains("ViewModel.HasRuntimeFeedback", (string?)Named(page, "ScanRuntimeFeedbackBar").Attribute("Visibility"));
        Assert.DoesNotContain(page.Descendants(), element =>
            ((string?)element.Attribute("Value"))?.Contains("ViewModel.ScanProgressValue", StringComparison.Ordinal) == true
            || ((string?)element.Attribute("Command"))?.Contains("ViewModel.StopScanCommand", StringComparison.Ordinal) == true);
        var shell = XDocument.Parse(ReadAppSource("Views", "ShellPage.xaml"));
        Assert.Single(shell.Descendants(), element => ((string?)element.Attribute("Command"))?.Contains("ViewModel.StopActiveTaskCommand") == true);
        Assert.Single(shell.Descendants(), element => ((string?)element.Attribute("Value"))?.Contains("ViewModel.TaskProgress,") == true);
        var start = Named(page, "ScanStartButton");
        Assert.DoesNotContain(start.Ancestors(), element => element.Name.LocalName == "ScrollViewer");
        var plan = Named(page, "ScanPassList");
        Assert.Contains("SelectedPlanRole", (string?)plan.Attribute("SelectedValue"));
        var toggle = Assert.Single(plan.Descendants(), element => element.Name.LocalName == "CheckBox");
        Assert.Contains("IsIncluded", (string?)toggle.Attribute("IsChecked"));
        Assert.Equal("PlanChannel_Click", (string?)toggle.Attribute("Click"));
    }

    [Fact]
    public void OutputFeedbackAndItsFolderActionRemainInsideTheScrollableResultRegion()
    {
        var page = XDocument.Parse(ReadAppSource("Views", "ResultsPage.xaml"));
        var output = Named(page, "OutputScroller");
        var feedback = Named(page, "ResultsOutputFeedbackBar");
        var openFolder = Named(page, "ResultsOpenOutputFolderButton");
        Assert.Contains(output, feedback.Ancestors());
        Assert.Contains(Named(page, "OutputPanel"), output.Ancestors());
        Assert.Contains(output, openFolder.Ancestors());
        Assert.Contains("ViewModel.HasOutputFeedback", (string?)feedback.Attribute("Visibility"));
        Assert.Contains("ViewModel.OutputFeedbackText", (string?)feedback.Attribute("Message"));
        Assert.Equal("{x:Bind ViewModel.OpenLastOutputFolderCommand}", (string?)openFolder.Attribute("Command"));
        Assert.DoesNotContain(output.Descendants(), element => (string?)element.Attribute("Click") == "CancelOutput_Click");
        var historyNotice = Assert.Single(page.Descendants(), element =>
            ((string?)element.Attribute("Text"))?.Contains("ViewModel.ResultHistoryNotice", StringComparison.Ordinal) == true);
        Assert.Equal(Named(page, "ContentArea"), historyNotice.Parent);
        Assert.Equal("{StaticResource CompactHistoryTemplate}", (string?)Named(page, "CompactResultSelector").Attribute("ItemTemplate"));
        Assert.DoesNotContain(feedback.Ancestors(), element =>
            ((string?)element.Attribute("Visibility"))?.Contains("ViewModel.IsRunning", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void ActionablePreparationItemsInvokeTheCorrespondingGuardedCommandOrDeviceMappingPage()
    {
        var page = XDocument.Parse(ReadAppSource("Views", "ScanPage.xaml"));
        var preparation = Named(page, "ScanPreparationSummary");
        var button = Assert.Single(preparation.Descendants().Where(element =>
            (string?)element.Attribute("Click") == "PreparationStep_Click"));
        Assert.Equal("{Binding IsEnabled}", (string?)button.Attribute("IsEnabled"));
        Assert.Contains("IsActionVisible", (string?)button.Attribute("Visibility"));

        var handler = ExtractMethod(ReadAppSource("Views", "ScanPage.xaml.cs"), "PreparationStep_Click");
        Assert.Contains("!step.IsEnabled", handler, StringComparison.Ordinal);
        Assert.Contains("ScanPreparationAction.UseSavedConfiguration", handler, StringComparison.Ordinal);
        Assert.Contains("ViewModel.UseSavedFilmProfileCommand.ExecuteAsync(null)", handler, StringComparison.Ordinal);
        Assert.Contains("ChooseProfile_Click(sender, e)", handler, StringComparison.Ordinal);
        Assert.Contains("ScanPreparationAction.LoadConfiguration", handler, StringComparison.Ordinal);
        Assert.Contains("ScanPreparationAction.ReplaceConfiguration", handler, StringComparison.Ordinal);
        var picker = ExtractMethod(ReadAppSource("Views", "ScanPage.xaml.cs"), "ChooseProfile_Click");
        Assert.Contains("ViewModel.IsSetupEditingEnabled", picker, StringComparison.Ordinal);
        Assert.Contains("shell.ShowProfilePicker", picker, StringComparison.Ordinal);
        Assert.Contains("ScanPreparationAction.ReviewDeviceMappings", handler, StringComparison.Ordinal);
        Assert.Contains("OpenDeviceMappings_Click(sender, e)", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeCompletionAndSuccessfulOutputPathsPublishPersistentFeedback()
    {
        var source = ReadAppSource("ViewModels", "ScanViewModel.cs");
        var start = ExtractMethod(source, "StartScan");
        Assert.Contains("ResetScanPresentationForNewRun();", start, StringComparison.Ordinal);
        Assert.True(start.IndexOf("ResetScanPresentationForNewRun();", StringComparison.Ordinal)
                    < start.IndexOf("_workflow.ExecuteAsync", StringComparison.Ordinal));
        Assert.Equal(3, Regex.Matches(start, "RecordScanCompletion\\(").Count);
        Assert.Contains("catch (OperationCanceledException)", start, StringComparison.Ordinal);
        Assert.Contains("RecordScanCompletion(StatusText, InfoBarSeverity.Warning);", start, StringComparison.Ordinal);
        Assert.Contains("RecordScanCompletion(StatusText, InfoBarSeverity.Error);", start, StringComparison.Ordinal);

        var rgb = ExtractMethod(source, "SaveRgbImage");
        Assert.True(rgb.IndexOf("RecordOutputSuccess", StringComparison.Ordinal)
                    > rgb.IndexOf("await _channelImages.SaveRgbImageAsync", StringComparison.Ordinal));
        var dng = ExtractMethod(source, "ExportDngChannels");
        Assert.True(dng.IndexOf("RecordOutputSuccess", StringComparison.Ordinal)
                    > dng.IndexOf("await _channelImages.ExportDngChannelsAsync", StringComparison.Ordinal));
    }

    private static XElement Named(XDocument page, string name)
        => Assert.Single(page.Descendants().Where(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == name));

    [Fact]
    public void DngAlignmentFallbackPreservesItsWarningAndSeparatelyPublishesTheSuccessfulOutputLocation()
    {
        var export = ExtractMethod(ReadAppSource("ViewModels", "ScanViewModel.cs"), "ExportDngChannels");
        var warningStart = export.IndexOf("if (exportResult.HasAlignmentWarning)", StringComparison.Ordinal);
        Assert.True(warningStart >= 0);
        var warningEnd = export.IndexOf("else", warningStart, StringComparison.Ordinal);
        var warning = export[warningStart..warningEnd];
        Assert.Contains("Scan_Runtime_StatusDngExportedWithAlignmentWarning", warning, StringComparison.Ordinal);
        Assert.Contains("ShowTopRiskBanner(", warning, StringComparison.Ordinal);
        Assert.Contains("Scan_Runtime_DngAlignmentWarningText", warning, StringComparison.Ordinal);
        Assert.Matches("RecordOutputSuccess\\(folder\\.Path, false,\\s*\"Scan_Runtime_StatusDngExported\"\\.GetLocalizedFormat\\(folder\\.Path\\)\\)", warning);
        Assert.DoesNotContain("SetOutputFeedback(StatusText", warning, StringComparison.Ordinal);
    }

    private static string ReadAppSource(params string[] path)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var app = Path.Combine(directory.FullName, "PRISM Utility");
            if (Directory.Exists(app))
                return File.ReadAllText(Path.Combine(app, Path.Combine(path)));
        }
        throw new DirectoryNotFoundException("Could not locate Host Software source root.");
    }
}
