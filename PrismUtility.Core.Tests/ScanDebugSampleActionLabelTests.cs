using System.Xml.Linq;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "ScanDebugSampleActions")]
public sealed class ScanDebugSampleActionLabelTests
{
    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData("en-us", "Fill black", "Fill white", "Use column sample as black reference",
        "Use column sample as white reference", "Update references", "save")]
    [InlineData("zh-CN", "填入黑值", "填入白值", "将列采样值用作黑值",
        "将列采样值用作白值", "更新参考值", "保存")]
    public void LocalizedButtons_DistinguishFillingReferencesFromApplyingEdits(
        string culture, string expectedBlackFill, string expectedWhiteFill, string expectedBlackAccessibleName,
        string expectedWhiteAccessibleName, string expectedApply, string saveVerb)
    {
        var resources = FilmProfileContractSource.ReadResources(culture);
        var blackFill = resources["Prototype_UseSampleBlack.Content"];
        var whiteFill = resources["Prototype_UseSampleWhite.Content"];
        var apply = resources["ScanDebug_ApplyManualReferenceLevelsButton.Content"];

        Assert.Equal(expectedBlackFill, blackFill);
        Assert.Equal(expectedWhiteFill, whiteFill);
        Assert.NotEqual(blackFill, whiteFill);
        Assert.Equal(expectedBlackAccessibleName,
            resources["Prototype_UseSampleBlack.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name"]);
        Assert.Equal(expectedWhiteAccessibleName,
            resources["Prototype_UseSampleWhite.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name"]);
        Assert.Equal(expectedApply, apply);
        foreach (var fillLabel in new[] { blackFill, whiteFill })
        {
            Assert.DoesNotContain(saveVerb, fillLabel, StringComparison.OrdinalIgnoreCase);
            Assert.NotEqual(fillLabel, apply);
        }
    }

    [Fact]
    public void SampleButtons_UseOneFillThenApplyReferencePath()
    {
        var page = XDocument.Parse(FilmProfileContractSource.ReadAppText("Views", "ScanDebugPage.xaml"));
        var references = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(XamlNamespace + "Name") == "ManualReferenceLevelsCard");
        foreach (var (uid, command) in new[]
        {
            ("Prototype_UseSampleBlack", "UseColumnSampleAsManualBlackLevelCommand"),
            ("Prototype_UseSampleWhite", "UseColumnSampleAsManualWhiteLevelCommand"),
            ("ScanDebug_ApplyManualReferenceLevelsButton", "ApplyManualReferenceLevelsCommand"),
            ("ScanDebug_RevertManualReferenceLevelsButton", "RevertManualReferenceLevelsCommand"),
            ("ScanDebug_ClearManualReferenceLevelsButton", "ClearManualReferenceLevelsCommand")
        })
        {
            var button = Assert.Single(page.Descendants(), element => element.Name.LocalName == "Button"
                && (string?)element.Attribute("Command") == $"{{x:Bind ViewModel.{command}}}");
            Assert.Equal(uid, (string?)button.Attribute(XamlNamespace + "Uid"));
            Assert.Contains(references, button.Ancestors());
        }
        foreach (var input in new[] { "ManualBlackLevelInput", "ManualWhiteLevelInput" })
            Assert.Single(references.Descendants(), element => element.Name.LocalName == "TextBox"
                && (string?)element.Attribute("Text") == $"{{x:Bind ViewModel.{input}, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}}");
        foreach (var retiredCommand in new[] { "SaveColumnSampleAsBlackLevelCommand", "SaveColumnSampleAsWhiteLevelCommand" })
            Assert.DoesNotContain(page.Descendants(), element =>
                (string?)element.Attribute("Command") == $"{{x:Bind ViewModel.{retiredCommand}}}");
    }
}
