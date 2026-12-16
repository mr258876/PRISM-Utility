using System.Xml.Linq;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class SettingsTabsSourceTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private readonly XDocument _layout = XDocument.Parse(FilmProfileContractSource.ReadAppText("Views", "SettingsPage.xaml"));
    private readonly string _source = FilmProfileContractSource.ReadAppText("Views", "SettingsPage.xaml.cs");

    private XElement Named(string name) =>
        Assert.Single(_layout.Descendants(), element => (string?)element.Attribute(Xaml + "Name") == name);

    private string Method(string name) => ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(_source, name);

    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-us")]
    public void Tabs_EachHaveADistinctLocalizedAccessibleLabel(string culture)
    {
        var resources = FilmProfileContractSource.ReadResources(culture);
        var tabs = Named("SettingsCategoryList").Elements().Where(e => e.Name.LocalName == "ListViewItem").ToArray();
        Assert.Equal(new[] { "Connection", "Motors", "Channels", "Application", "Engineering" },
            tabs.Select(tab => (string?)tab.Attribute("Tag")));
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tab in tabs)
        {
            var label = Assert.Single(tab.Descendants(), e => e.Name.LocalName == "TextBlock");
            var text = resources[label.Attribute(Xaml + "Uid")!.Value + ".Text"];
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.True(labels.Add(text), $"Duplicate settings tab label: {text}");
            Assert.Equal($"{{Binding ElementName={label.Attribute(Xaml + "Name")!.Value}}}",
                (string?)tab.Attribute("AutomationProperties.LabeledBy"));
        }
    }

    [Fact]
    public void Tabs_StayToTheLeftOfTheScrollableSettings()
    {
        var list = Named("SettingsCategoryList");
        var viewer = Named("SettingsScrollViewer");
        Assert.Equal("ListView", list.Name.LocalName);
        Assert.Equal("Single", (string?)list.Attribute("SelectionMode"));
        Assert.Equal("SettingsCategoryList_SelectionChanged", (string?)list.Attribute("SelectionChanged"));
        Assert.Same(viewer.Parent, list.Parent);
        Assert.True(((int?)list.Attribute("Grid.Column") ?? 0) < ((int?)viewer.Attribute("Grid.Column") ?? 0));
        Assert.DoesNotContain(_layout.Descendants(), e => e.Name.LocalName == "BreadcrumbBar");
    }

    [Fact]
    public void Tabs_RelatedSettingsShareOneVisibleGroup()
    {
        var viewer = Named("SettingsScrollViewer");
        var content = Method("SetSection");
        CheckGroup("Connection", "ConnectionGroup", "ConnectionSettingsPanel", "TransferSettingsPanel");
        CheckGroup("Motors", "MotorSettingsPanel");
        CheckGroup("Channels", "ChannelsGroup", "LightSettingsPanel", "GeometrySettingsPanel");
        CheckGroup("Application", "ApplicationGroup", "ApplicationSettingsPanel", "OutputSettingsPanel", "AboutSettingsPanel");
        CheckGroup("Engineering", "EngineeringSettingsPanel");

        void CheckGroup(string tab, string groupName, params string[] members)
        {
            var group = Named(groupName);
            Assert.Contains(group, viewer.Descendants());
            Assert.Matches($@"{groupName}\.Visibility\s*=[^;]*SettingsSection\.{tab}\b", content);
            foreach (var name in members)
            {
                var panel = Named(name);
                Assert.Contains(panel, group.Descendants());
                Assert.NotEqual("Collapsed", (string?)panel.Attribute("Visibility"));
            }
        }
    }

    [Fact]
    public void Navigation_TabChangesReuseTheEditorAndBackReturnsToTheCallingWorkspace()
    {
        var navigation = FilmProfileContractSource.ReadAppText("Services", "NavigationService.cs");
        var goBack = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(navigation, "GoBack");
        Assert.Contains("frame.GoBack()", goBack);
        Assert.DoesNotContain("TryReturnToOverview", goBack);
        Assert.Contains("settingsPage.TryNavigateWithinSettings", navigation);
        var selection = Method("SettingsCategoryList_SelectionChanged");
        Assert.Contains("ShowSectionAsync", selection);
        Assert.DoesNotContain("NavigateTo(", selection);
        Assert.Contains("QueueSectionScroll(", Method("ShowSectionAsync"));
        Assert.Contains("SettingsSystemClockTextBox.Focus(", Method("QueueSectionScroll"));
    }

    [Fact]
    public void Engineering_GroupsTheHardwareAndLogControlsAndChecksLightingOnBothExitPaths()
    {
        var panel = Named("EngineeringSettingsPanel");
        Assert.Contains(Named("EngineeringTools"), panel.Descendants());
        foreach (var setting in new[] { "IsDebugFileLogEnabled", "IsDebugConsoleMirrorEnabled" })
        {
            var toggle = Assert.Single(_layout.Descendants(), element =>
                (string?)element.Attribute("IsOn") == $"{{x:Bind ViewModel.{setting}, Mode=TwoWay}}");
            Assert.Contains(toggle, panel.Descendants());
        }

        Assert.Contains("await ConfirmEngineeringLeaveAsync()", Method("ShowSectionAsync"));
        Assert.Contains("await ConfirmEngineeringLeaveAsync()", Method("OnNavigatingFrom"));
        Assert.Contains("await ConfirmDeviceSettingsLeaveAsync()", Method("OnNavigatingFrom"));
    }

    [Fact]
    public void DeviceDraft_UsesOneSaveBarOutsideTheScrollingDetails()
    {
        var viewer = Named("SettingsScrollViewer");
        var bar = Named("DeviceSaveBar");
        Assert.Same(viewer.Parent, bar.Parent);
        Assert.Equal((string?)viewer.Attribute("Grid.Column"), (string?)bar.Attribute("Grid.Column"));
        var firstRowAfterViewer = ((int?)viewer.Attribute("Grid.Row") ?? 0) + ((int?)viewer.Attribute("Grid.RowSpan") ?? 1);
        Assert.True(((int?)bar.Attribute("Grid.Row") ?? 0) >= firstRowAfterViewer);
        foreach (var panel in new[] { "MotorSettingsPanel", "LightSettingsPanel", "GeometrySettingsPanel" })
            Assert.Contains(Named(panel), viewer.Descendants());
        Assert.Single(bar.Descendants(), element => (string?)element.Attribute("Click") == "SaveDeviceSettings_Click");
        Assert.Contains("ViewModel.HasDeviceSettingsChanges", Method("UpdateDeviceEditingState"));
        Assert.DoesNotContain("RevertDeviceSettingsCommand", Method("SetSection"));
        Assert.DoesNotContain("SaveDeviceSettingsCommand", Method("SetSection"));
    }
}
