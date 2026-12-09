using System.Xml.Linq;
using System.Text.RegularExpressions;
using PRISM_Utility.Core.Models;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "ScanDebugLayout")]
public sealed class ScanDebugTaskRailLayoutSourceTests
{
    [Fact]
    public void BlackWhiteTask_UsesOneInlineEditorAndPreservesSharedTaskNavigation()
    {
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var task = Named(xaml, "ChannelCalibrationTaskStack");
        var scroller = Named(xaml, "ChannelCalibrationScrollViewer");
        Assert.Contains(task, scroller.Descendants());
        Assert.Contains(Named(xaml, "BlackWhiteExposureContext"), task.Elements());
        Assert.Contains(Named(xaml, "AdcRoiEditorCard"), task.Elements());
        Assert.Contains(Named(xaml, "ChannelCalibrationIssueItemsControl"), task.Elements());
        Assert.Contains(Named(xaml, "AutoCalibrationActions"), task.Elements());
        Assert.Equal(4, Named(xaml, "WorkbenchTaskSelectorBar").Elements().Count());
        Assert.Equal(4, Named(xaml, "WorkbenchTaskComboBox").Elements().Count());
        Assert.DoesNotContain(task.Descendants(), element => element.Name.LocalName == "Expander");
        foreach (var obsolete in new[] { "ChannelCalibrationDetailsGrid", "ChannelCalibrationCompactScrollViewer",
            "ChannelCalibrationIssuePanel", "BwViewIssuesButton", "BwReturnToParametersButton", "CalibrationGuideOverviewFlyout" })
            Assert.DoesNotContain(xaml.Descendants(), element =>
                (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == obsolete);
        Assert.Equal("CandidateReturnToParametersButton_Click",
            (string?)Named(xaml, "CandidateReturnToParametersButton").Attribute("Click"));
        var editExposure = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "BwConfigureChannelButton_Click");
        Assert.Contains("SetActiveWorkbenchSection(1);", editExposure, StringComparison.Ordinal);
        Assert.Contains("ExposureScrollViewer", editExposure, StringComparison.Ordinal);
        var issueNavigation = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "OnCurrentFilmProfileIssueNavigationRequested");
        Assert.True(issueNavigation.IndexOf("SetActiveWorkbenchSection(sectionIndex);", StringComparison.Ordinal)
            < issueNavigation.IndexOf("BeginIssueTargetFocus(", StringComparison.Ordinal));
    }

    [Fact]
    public void Exposure_DeclaresOpticalEditorsDirectlyAndProvidesOneSampleToReferencePath()
    {
        var source = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml");
        var xaml = XDocument.Parse(source);
        var exposure = Named(xaml, "ExposureTaskStack");
        var references = Named(xaml, "OpticalReferenceDetails");
        foreach (var control in new[] { "WhiteSourceEditor", "ExposureMicrosecondsTextBox",
            "CurrentCalibrationIlluminationLevelTextBox", "CurrentCalibrationIlluminationEditorGrid", "OpticalAdcGrid", "ChannelCalibrationLibraryCard" })
            Assert.Contains(Named(xaml, control), exposure.Descendants());
        foreach (var control in new[] { "ManualReferenceLevelsCard", "ImageReferenceRoiEditorCard", "ChannelCalibrationLibraryCard" })
            Assert.Contains(Named(xaml, control), references.Descendants());
        foreach (var command in new[] { "UseColumnSampleAsManualBlackLevelCommand", "UseColumnSampleAsManualWhiteLevelCommand",
            "ApplyManualReferenceLevelsCommand", "RevertManualReferenceLevelsCommand", "ClearManualReferenceLevelsCommand" })
            Assert.Single(references.Descendants(), element => (string?)element.Attribute("Command") == $"{{x:Bind ViewModel.{command}}}");
        Assert.DoesNotContain("SaveColumnSampleAsBlackLevelCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveColumnSampleAsWhiteLevelCommand", source, StringComparison.Ordinal);
        Assert.Equal(1, source.Split("TextChanged=\"CurrentCalibrationIlluminationLevelTextBox_TextChanged\"", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, source.Split("TextChanged=\"CurrentCalibrationIlluminationPulseClockTextBox_TextChanged\"", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, source.Split("SelectionChanged=\"CurrentCalibrationIlluminationWorkModeComboBox_SelectionChanged\"", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void OpticalAdcMatrix_UsesSharedColumnLabelsAndPreservesConversionAndBoundsAsHelp()
    {
        var document = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var field in new[] { "Adc1Offset", "Adc1Gain", "Adc2Offset", "Adc2Gain" })
        {
            var input = Named(document, field + "TextBox");
            Assert.Same(Named(document, "OpticalAdcGrid"), input.Parent);
            Assert.Equal("Prototype_" + field, (string?)input.Attribute(x + "Uid"));
            Assert.Null(input.Attribute("Header"));
            Assert.Null(input.Attribute("HeaderTemplate"));
            Assert.Equal($"{{x:Bind ViewModel.Workbench{field}HelpText, Mode=OneWay}}", (string?)input.Attribute("ToolTipService.ToolTip"));
            foreach (var locale in new[] { "zh-CN", "en-us" })
            {
                var resources = XDocument.Parse(ReadSource("PRISM Utility", "Strings", locale, "Resources.resw"));
                Assert.DoesNotContain(resources.Descendants("data"), item => (string?)item.Attribute("name") == "Prototype_" + field + ".Header");
                Assert.False(string.IsNullOrWhiteSpace(Resource(locale, "Prototype_" + field + ".[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name")));
            }
        }
        Assert.Equal("{x:Bind ViewModel.WorkbenchExposureHelpText, Mode=OneWay}",
            (string?)Named(document, "ExposureMicrosecondsTextBox").Attribute("ToolTipService.ToolTip"));
        Assert.DoesNotContain(Named(document, "CurrentCalibrationIlluminationEditorGrid").Ancestors(), element => element.Name.LocalName == "Expander");
        var prototypeVm = ReadSource("PRISM Utility", "ViewModels", "ScanDebugViewModel.PrototypeWorkbench.cs");
        Assert.Contains("WorkbenchValueOrDash(ExposureTicks)", prototypeVm, StringComparison.Ordinal);
        foreach (var feedback in new[] { "Adc1OffsetMvDisplay", "Adc2OffsetMvDisplay", "Adc1GainVvDisplay", "Adc2GainVvDisplay",
            "Adc1OffsetLimitText", "Adc2OffsetLimitText", "Adc1GainLimitText", "Adc2GainLimitText" })
            Assert.Contains(feedback, prototypeVm, StringComparison.Ordinal);
    }

    [Fact]
    public void PreviewDisclosure_UsesLayoutAuthorityAndRestoresKeyboardFocus()
    {
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var collapse = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "HidePreviewButton_Click");
        var restore = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "OpenPreviewButton_Click");

        var toggle = Named(xaml, "PreviewToggleButton");
        var toolbar = Named(xaml, "WorkspacePreviewToolbar");
        Assert.Same(toolbar, toggle.Parent);
        Assert.Contains(toggle, toolbar.Elements());
        Assert.Equal("PreviewToggleButton_Click", (string?)toggle.Attribute("Click"));
        Assert.Null(toggle.Attribute("Visibility"));
        Assert.Equal("0", (string?)toolbar.Attribute("Grid.Row"));
        Assert.Equal("1", (string?)toolbar.Attribute("Grid.Column"));
        Assert.Equal("Right", (string?)toolbar.Attribute("HorizontalAlignment"));
        Assert.Contains("IsPreviewCollapsed: _previewCollapsedOverride ?? false", page, StringComparison.Ordinal);
        Assert.Contains("_previewCollapsedOverride = true;", collapse, StringComparison.Ordinal);
        Assert.Contains("_isNarrowPreviewOpen = false;", collapse, StringComparison.Ordinal);
        Assert.Contains("UpdateWorkbenchPreviewLayout();", collapse, StringComparison.Ordinal);
        Assert.Contains("PreviewToggleButton.Focus(FocusState.Programmatic)", collapse, StringComparison.Ordinal);
        Assert.Contains("_previewCollapsedOverride = false;", restore, StringComparison.Ordinal);
        Assert.Contains("UpdateWorkbenchPreviewLayout();", restore, StringComparison.Ordinal);
        Assert.Contains("PreviewToggleButton.Focus(FocusState.Programmatic)", restore, StringComparison.Ordinal);
        var toggleAction = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "PreviewToggleButton_Click");
        Assert.Contains("WorkbenchPreviewColumnContent.Visibility == Visibility.Visible", toggleAction, StringComparison.Ordinal);
        Assert.Contains("HidePreviewButton_Click(sender, e);", toggleAction, StringComparison.Ordinal);
        Assert.Contains("OpenPreviewButton_Click(sender, e);", toggleAction, StringComparison.Ordinal);
        var stabilize = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "StabilizePreviewToggleWidth");
        Assert.Contains("_openPreviewActionLabel", stabilize, StringComparison.Ordinal);
        Assert.Contains("_hidePreviewActionLabel", stabilize, StringComparison.Ordinal);
        Assert.Contains("Math.Max(openWidth, hideWidth)", stabilize, StringComparison.Ordinal);
        Assert.Contains("PreviewToggleButton.MinWidth", stabilize, StringComparison.Ordinal);
        Assert.DoesNotContain("Command.Execute", collapse + restore, StringComparison.Ordinal);
    }

    [Fact]
    public void CalibrationTask_ShowsInlineStatusAndOneSelectedRealCalibrationAction()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var primary = Named(xaml, "ChannelCalibrationPrimaryActions");
        var next = Named(xaml, "CalibrationGuideNextButton");
        Assert.Equal("{x:Bind ViewModel.CalibrationGuideActionText, Mode=OneWay}", (string?)next.Attribute("Content"));
        Assert.Equal("{x:Bind ViewModel.WorkbenchCalibrationNextActionVisibility, Mode=OneWay}", (string?)next.Attribute("Visibility"));
        Assert.Equal("CalibrationGuideNextButton_Click", (string?)next.Attribute("Click"));
        Assert.Null(next.Attribute("Command"));
        Assert.Contains(primary.Descendants(), element => (string?)element.Attribute("Text") == "{x:Bind ViewModel.WorkbenchCalibrationPreparationText, Mode=OneWay}");
        Assert.DoesNotContain(primary.Descendants(), element => element.Name.LocalName is "Flyout" or "Expander");
        var mode = Named(xaml, "CalibrationModeComboBox");
        Assert.Equal(3, mode.Elements().Count());
        Assert.Equal("CalibrationModeComboBox_SelectionChanged", (string?)mode.Attribute("SelectionChanged"));
        var actions = Named(xaml, "BwAutoActionGrid");
        foreach (var command in new[] { "AutoCalibrateCommand", "AutoBlackAdjustCommand", "AutoWhiteAdjustCommand" })
            Assert.Single(actions.Elements(), element => (string?)element.Attribute("Command") == $"{{x:Bind ViewModel.{command}}}");
        var layout = ReadSource("PRISM Utility", "Views", "ScanDebugPage.PrototypeLayout.cs");
        var selection = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(layout, "CalibrationModeComboBox_SelectionChanged");
        Assert.Contains("AutoCalibrateButton.Visibility = ToVisibility(mode == 0);", selection, StringComparison.Ordinal);
        Assert.Contains("BwAutoBlackButton.Visibility = ToVisibility(mode == 1);", selection, StringComparison.Ordinal);
        Assert.Contains("BwAutoWhiteButton.Visibility = ToVisibility(mode == 2);", selection, StringComparison.Ordinal);
        Assert.DoesNotContain("Command.Execute", selection, StringComparison.Ordinal);
    }

    [Fact]
    public void MotorUnitTemplates_LocalizeDisplayWhileKeepingUnderlyingSelections()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var (templateName, converterParameter, unitProperty) in new[]
        {
            ("ScanMotorUnitTemplate", "MotorUnit", "MoveUnit"),
            ("ScanMotorRateUnitTemplate", "MotorRateUnit", "SpeedUnit")
        })
        {
            var template = Assert.Single(xaml.Descendants(), element => (string?)element.Attribute(x + "Key") == templateName);
            var label = Assert.Single(template.Elements());
            Assert.Equal("TextBlock", label.Name.LocalName);
            Assert.Equal($"{{Binding Converter={{StaticResource ScanSelectorDisplayNameConverter}}, ConverterParameter={converterParameter}}}", (string?)label.Attribute("Text"));
            Assert.Empty(label.Elements());
            foreach (var motor in Enumerable.Range(1, 3))
            {
                var selector = Named(xaml, $"Motor{motor}{unitProperty}ComboBox");
                Assert.Equal($"{{StaticResource {templateName}}}", (string?)selector.Attribute("ItemTemplate"));
                Assert.Equal("{x:Bind ViewModel.MotorUnitOptions, Mode=OneWay}", (string?)selector.Attribute("ItemsSource"));
                Assert.Equal($"{{x:Bind ViewModel.Motor{motor}{unitProperty}, Mode=TwoWay}}", (string?)selector.Attribute("SelectedItem"));
            }
        }
    }

    [Fact]
    public void CalibrationGuide_NavigatesWithoutRunningCalibrationAcceptanceOrPersistence()
    {
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var next = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "CalibrationGuideNextButton_Click");
        var route = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "NavigateCalibrationGuideStep");
        var calibration = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "ShowGuidedCalibrationActions");
        var connection = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "OpenScannerConnectionFlyout");
        var navigation = next + route + calibration + connection;

        Assert.Contains("ViewModel.CalibrationGuideActionEnabled", next, StringComparison.Ordinal);
        Assert.Contains("NavigateCalibrationGuideStep(ViewModel.CalibrationGuideStep, sender as FrameworkElement);", next, StringComparison.Ordinal);
        Assert.Contains("OpenScannerConnectionFlyout(origin);", route, StringComparison.Ordinal);
        Assert.Contains("OpenScannerConnectionFlyout(origin);", calibration, StringComparison.Ordinal);
        Assert.Contains("shellPage.ShowScannerConnectionFlyout(origin);", connection, StringComparison.Ordinal);
        Assert.Contains("DeviceSettingsScrollViewer, DeviceClockMhzTextBox", route, StringComparison.Ordinal);
        Assert.Contains("BwConfigureChannelButton_Click", route, StringComparison.Ordinal);
        Assert.Contains("FocusAdcRoiEditor();", route, StringComparison.Ordinal);
        Assert.Contains("OpenCandidateReview();", route, StringComparison.Ordinal);
        Assert.Contains("shellPage.FocusWorkbenchSaveAction();", route, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfigurationFileFlyout.ShowAt(ConfigurationFileMenuButton)", route, StringComparison.Ordinal);
        Assert.Contains("goto case ScanDebugCalibrationGuideStep.ReviewConfiguration;", route, StringComparison.Ordinal);
        Assert.Contains("ShowFilmProfileReview();", route, StringComparison.Ordinal);
        Assert.Contains("CalibrationModeComboBox.SelectedIndex switch", calibration, StringComparison.Ordinal);
        Assert.Contains("BeginIssueTargetFocus(2, ChannelCalibrationScrollViewer", calibration, StringComparison.Ordinal);
        Assert.DoesNotContain("SynchronizeFilmProfileDraftFromInputs", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveSelectedCalibrationProfileAsync", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("_sessionCoordinator", navigation, StringComparison.Ordinal);

        var executedCommands = System.Text.RegularExpressions.Regex.Matches(navigation, @"\b([\w.]+Command)\.Execute(?:Async)?\(")
            .Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(["ViewModel.ValidateFilmProfileCommand"], executedCommands);
    }

    [Fact]
    public void PairedFields_SeparateLocalizedHeaderRowsFromInputAndFullWidthLimits()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        foreach (var (first, second) in new[]
        {
            ("Motor1SpeedValueTextBox", "Motor1SpeedUnitComboBox"),
            ("Motor2SpeedValueTextBox", "Motor2SpeedUnitComboBox"),
            ("Motor3SpeedValueTextBox", "Motor3SpeedUnitComboBox"),
            ("AutofocusSampleRowsTextBox", "AutofocusTiltProbeStepsTextBox"),
            ("AutofocusZProbeStepsTextBox", "AutofocusMotorIntervalUsTextBox")
        })
        {
            var left = Named(xaml, first);
            var right = Named(xaml, second);
            var grid = left.Parent!;
            var inputRow = (int)left.Attribute("Grid.Row")!;
            Assert.Same(grid, right.Parent);
            Assert.Equal(inputRow, (int)right.Attribute("Grid.Row")!);
            Assert.Equal("{StaticResource ScanDebugExternalFieldHeaderTemplate}", (string?)left.Attribute("HeaderTemplate"));
            Assert.Equal("{StaticResource ScanDebugExternalFieldHeaderTemplate}", (string?)right.Attribute("HeaderTemplate"));
            Assert.Contains(grid.Elements(), element => (int?)element.Attribute("Grid.Row") == inputRow - 1
                && (string?)element.Attribute("Text") == $"{{Binding Tag, ElementName={first}}}");
            Assert.Contains(grid.Elements(), element => (int?)element.Attribute("Grid.Row") == inputRow - 1
                && (string?)element.Attribute("Text") == $"{{Binding Tag, ElementName={second}}}");
            Assert.Null(left.Attribute("Height"));
            Assert.Null(right.Attribute("Height"));
        }

        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        Assert.Contains("unit.Tag = localizedHeader;", page, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(unit, localizedHeader);", page, StringComparison.Ordinal);
        Assert.Contains("unit.Header = null;", page, StringComparison.Ordinal);
        foreach (var speedUnit in new[] { "Motor1SpeedUnitComboBox", "Motor2SpeedUnitComboBox", "Motor3SpeedUnitComboBox" })
        {
            var comboBox = Named(xaml, speedUnit);
            Assert.Equal("{StaticResource ScanMotorRateUnitTemplate}", (string?)comboBox.Attribute("ItemTemplate"));
            Assert.Equal("{x:Bind ViewModel.MotorUnitOptions, Mode=OneWay}", (string?)comboBox.Attribute("ItemsSource"));
        }

        foreach (var name in new[] { "AutofocusSampleRowsLimitText" })
        {
            var text = xaml.Descendants().Single(element => (string?)element.Attribute("Text") == $"{{x:Bind ViewModel.{name}, Mode=OneWay}}");
            Assert.Equal("2", (string?)text.Parent!.Attribute("Grid.ColumnSpan")
                ?? (string?)text.Parent!.Parent!.Attribute("Grid.ColumnSpan"));
        }
    }

    [Fact]
    public void TransportMotorMapping_IsOwnedBySettingsAndRemovedFromBothTaskPages()
    {
        var debug = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var scan = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanPage.xaml"));
        var settings = XDocument.Parse(ReadSource("PRISM Utility", "Views", "SettingsPage.xaml"));
        foreach (var taskPage in new[] { debug, scan })
            Assert.DoesNotContain(taskPage.Descendants(), element =>
                ((string?)element.Attribute("SelectedItem"))?.Contains("ViewModel.SelectedScanMotor", StringComparison.Ordinal) == true);
        var transportMotor = Assert.Single(settings.Descendants(), element =>
            (string?)element.Attribute("SelectedItem") == "{x:Bind ViewModel.DeviceDefaultScanMotor, Mode=TwoWay}");
        Assert.Equal("{x:Bind ViewModel.DeviceMotorOptions}", (string?)transportMotor.Attribute("ItemsSource"));
        Assert.Equal("{Binding ElementName=TransportMotorLabel}", (string?)transportMotor.Attribute("AutomationProperties.LabeledBy"));
        Assert.Equal("Settings_DeviceTransportMotorLabel",
            (string?)Named(settings, "TransportMotorLabel").Attribute(XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml")));
        var rows = Assert.Single(scan.Descendants(), element =>
            (string?)element.Attribute(XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml")) == "Scan_RowsComboBox");
        Assert.Equal("{x:Bind ViewModel.RowOptions}", (string?)rows.Attribute("ItemsSource"));
        Assert.Equal("{x:Bind ViewModel.SelectedRows, Mode=TwoWay}", (string?)rows.Attribute("Text"));
        Assert.Equal("True", (string?)rows.Attribute("IsEditable"));
        Assert.Equal("{x:Bind ViewModel.IsSetupEditingEnabled, Mode=OneWay}", (string?)rows.Attribute("IsEnabled"));
        var mappingEntry = Named(debug, "AcquisitionDeviceMappingButton");
        Assert.Equal("HyperlinkButton", mappingEntry.Name.LocalName);
        Assert.Equal("OpenDeviceChannelsSettings_Click", (string?)mappingEntry.Attribute("Click"));
    }

    [Fact]
    public void Sampling_PrioritizesChannelsAndExposesTransportInputs()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var sampling = Named(xaml, "AcquisitionPlanSection");
        var children = sampling.Descendants().ToList();
        var transport = Named(xaml, "AcquisitionTransportDetailsExpander");
        var channels = Named(xaml, "AcquisitionChannelAssignmentList");
        var preview = Assert.Single(sampling.Descendants(), element => (string?)element.Attribute(XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ScanDebug_PreviewToggleSwitch");

        var rows = Named(xaml, "AcquisitionRowsComboBox");
        Assert.Same(rows.Parent, preview.Parent);
        Assert.Equal("Grid", rows.Parent!.Name.LocalName);
        Assert.Equal("1", (string?)preview.Attribute("Grid.Column"));
        Assert.True(children.IndexOf(rows) < children.IndexOf(channels));
        Assert.True(children.IndexOf(channels) < children.IndexOf(transport));
        Assert.Contains(channels.Descendants(), element => element.Name.LocalName == "WrapPanel");
        Assert.Equal("True", (string?)transport.Attribute("IsExpanded"));
        var mappingEntry = Named(xaml, "AcquisitionDeviceMappingButton");
        Assert.Contains(mappingEntry, transport.Descendants());
        Assert.Equal("HyperlinkButton", mappingEntry.Name.LocalName);
        Assert.Equal("OpenDeviceChannelsSettings_Click", (string?)mappingEntry.Attribute("Click"));
        Assert.Null(mappingEntry.Attribute("SelectedItem"));
        Assert.Contains(Named(xaml, "AcquisitionMotorDistancePerLineTextBox"), transport.Descendants());
        var order = Assert.Single(sampling.Descendants(), element => (string?)element.Attribute("Text") == "{x:Bind ViewModel.AcquisitionChannelOrderText, Mode=OneWay}");
        Assert.DoesNotContain(order.Ancestors(), element => element.Name.LocalName == "Expander");
        Assert.Contains(Named(xaml, "AcquisitionTransportStrategyToggleSwitch"), transport.Descendants());
        Assert.False(string.IsNullOrWhiteSpace(Resource("en-us", "ScanDebug_AcquisitionOrderLabel.Text")));
        Assert.False(string.IsNullOrWhiteSpace(Resource("zh-CN", "ScanDebug_AcquisitionOrderLabel.Text")));

        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        Assert.Contains("EnqueueForCurrentActivation(UpdateAcquisitionTransportVisibility);", page, StringComparison.Ordinal);
        Assert.Contains("AcquisitionTransportDetailsExpander.Visibility = ToVisibility(ViewModel.IsScanMotorTransportEnabled);", page, StringComparison.Ordinal);
        Assert.Contains("if (_isAcquisitionTransportIssueOpen && _activeWorkbenchSectionIndex == 1)", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Focus_PresentsActionsAndSelectedRangeBeforeSecondaryExplanationAndEstimates()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var focus = Named(xaml, "LiveCalibrationSection");
        var status = Assert.Single(focus.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "AutofocusSummaryText");
        var roiSummary = Named(xaml, "FocusRoiEditorCard");
        var advanced = Named(xaml, "AdvancedAutofocusContent");
        var results = Named(xaml, "AdvancedAutofocusResults");

        Assert.Contains(status, focus.Descendants());
        Assert.DoesNotContain(roiSummary.Ancestors(), element => element.Name.LocalName is "Expander" or "Flyout");
        Assert.Contains(Named(xaml, "FocusRoiTargetComboBox"), roiSummary.Elements());
        var preset = Assert.Single(focus.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "AutofocusPresetComboBox");
        Assert.DoesNotContain(preset, advanced.Descendants());
        Assert.DoesNotContain(preset.Ancestors(), element => element.Name.LocalName == "Expander");
        Assert.Equal("{x:Bind ViewModel.AutofocusInputLimitsText, Mode=OneWay}", (string?)advanced.Attribute("ToolTipService.ToolTip"));
        Assert.Contains(results, advanced.Descendants());
        Assert.Equal("{x:Bind ViewModel.AutofocusResolvedBoundsVisibility, Mode=OneWay}", (string?)results.Attribute("Visibility"));
        Assert.DoesNotContain(results.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "AutofocusEstimateDisclaimer");
        foreach (var (id, property) in new[]
        {
            ("AutofocusResolutionLimitsText", "AutofocusResolutionLimitsText"),
            ("AutofocusEstimatedCapturesText", "AutofocusEstimatedCapturesText"),
            ("AutofocusCumulativeTravelText", "AutofocusCumulativeTravelText"),
            ("AutofocusEstimatedDurationText", "AutofocusEstimatedDurationText")
        })
        {
            var readout = Assert.Single(results.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == id);
            Assert.Equal($"{{x:Bind ViewModel.{property}, Mode=OneWay}}", (string?)readout.Attribute("Text"));
        }
        Assert.Equal("{x:Bind ViewModel.AutofocusBoundsText, Mode=OneWay}",
            (string?)advanced.Elements().Last().Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.AutofocusBoundsErrorVisibility, Mode=OneWay}",
            (string?)advanced.Elements().Last().Attribute("Visibility"));
        Assert.Contains("非实测", Resource("zh-CN", "ScanDebug_AutofocusEstimateDisclaimer.Text"), StringComparison.Ordinal);
        Assert.Contains("Not measured", Resource("en-us", "ScanDebug_AutofocusEstimateDisclaimer.Text"), StringComparison.Ordinal);
        foreach (var locale in new[] { "en-us", "zh-CN" })
        {
            foreach (var key in new[]
            {
                "ScanDebug_AutofocusResolutionLimitsLabel.Text", "ScanDebug_AutofocusEstimatedCapturesLabel.Text",
                "ScanDebug_AutofocusCumulativeTravelLabel.Text", "ScanDebug_AutofocusEstimatedDurationLabel.Text",
                "ScanDebug_Runtime_AutofocusInputLimits", "ScanDebug_Runtime_AutofocusResolutionLimits",
                "ScanDebug_Runtime_AutofocusEstimatedCaptures", "ScanDebug_Runtime_AutofocusCumulativeTravel",
                "ScanDebug_Runtime_AutofocusEstimatedDuration"
            })
                Assert.False(string.IsNullOrWhiteSpace(Resource(locale, key)));
            var inputLimits = Resource(locale, "ScanDebug_Runtime_AutofocusInputLimits");
            Assert.Contains("137", string.Format(inputLimits, 137, "0.001", 1), StringComparison.Ordinal);
            Assert.Contains("0.001", string.Format(inputLimits, 137, "0.001", 1), StringComparison.Ordinal);
            Assert.Contains("1", string.Format(inputLimits, 137, "0.001", 1), StringComparison.Ordinal);
            Assert.Contains("1600", string.Format(Resource(locale, "ScanDebug_Runtime_AutofocusResolutionLimits"), 200, 1600, 400, 10000), StringComparison.Ordinal);
            Assert.Contains("141.5", string.Format(Resource(locale, "ScanDebug_Runtime_AutofocusCumulativeTravel"), "141.5"), StringComparison.Ordinal);
        }

        foreach (var (field, visibility) in new[]
        {
            ("AutofocusSampleRowsTextBox", "AutofocusSampleRowsLimitVisibility"),
            ("AutofocusTiltProbeStepsTextBox", "AutofocusTiltProbeStepsLimitVisibility"),
            ("AutofocusZProbeStepsTextBox", "AutofocusZProbeStepsLimitVisibility"),
            ("AutofocusMotorIntervalUsTextBox", "AutofocusMotorIntervalLimitVisibility")
        })
        {
            var input = Named(xaml, field);
            Assert.Contains("UpdateSourceTrigger=PropertyChanged", (string?)input.Attribute("Text"));
            var warning = Assert.Single(input.Parent!.Descendants(), element => (string?)element.Attribute("Visibility") == $"{{x:Bind ViewModel.{visibility}, Mode=OneWay}}");
            Assert.True((int)warning.Parent!.Attribute("Grid.Row")! > (int)input.Attribute("Grid.Row")!);
        }
        foreach (var visibility in new[] { "AutofocusMaxTiltIterationsLimitVisibility", "AutofocusMaxZIterationsLimitVisibility" })
            Assert.Contains(advanced.Elements(), element => (string?)element.Attribute("Visibility") == $"{{x:Bind ViewModel.{visibility}, Mode=OneWay}}");
    }

    [Fact]
    public void ValidationReview_UsesAllocatedColumnAndKeepsFeedbackOutOfHeaderFlow()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var shell = ReadSource("PRISM Utility", "Views", "ShellPage.Workbench.cs");
        var review = Named(xaml, "FilmProfileLifecycleDetailsScrollViewer");
        var split = Named(xaml, "WorkbenchContentSplitGrid");
        var status = Named(xaml, "FilmProfileOperationInfoBar");
        Assert.Same(split, review.Parent);
        Assert.Equal("0", (string?)review.Attribute("Grid.Row"));
        Assert.Equal("5", (string?)review.Attribute("Grid.Column"));
        Assert.Contains(Named(xaml, "WorkbenchValidationReviewColumn"), split.Descendants());
        Assert.Same(Named(xaml, "WorkbenchWorkspaceGrid"), status.Parent);
        Assert.DoesNotContain(status, Named(xaml, "FilmProfileLifecycleHeader").Descendants());
        Assert.Equal("Top", (string?)status.Attribute("VerticalAlignment"));
        Assert.Equal("Right", (string?)status.Attribute("HorizontalAlignment"));
        Assert.Contains("IsReviewOpen: reviewVisible", page, StringComparison.Ordinal);
        Assert.Contains("WorkbenchValidationReviewColumn.Width = new GridLength(layout.ReviewWidth + layout.ReviewGapWidth);", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Grid.SetColumnSpan(FilmProfileLifecycleDetailsScrollViewer", page, StringComparison.Ordinal);
        foreach (var method in new[] { "ShowFilmProfileReview", "CloseFilmProfileReview" })
            Assert.Contains("UpdateWorkbenchPreviewLayout();", ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, method), StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.FilmProfileValidationReviewRequested += OnFilmProfileValidationReviewRequested;", page, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.FilmProfileValidationReviewRequested -= OnFilmProfileValidationReviewRequested;", page, StringComparison.Ordinal);
        Assert.Contains("ViewModel.Tuning.FilmProfileValidationReviewRequested += OnShellValidationRequested;", shell, StringComparison.Ordinal);
        Assert.Contains("ViewModel.Tuning.FilmProfileValidationReviewRequested -= OnShellValidationRequested;", shell, StringComparison.Ordinal);
        var showReview = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(page, "ShowFilmProfileReview");
        Assert.Contains("if (App.MainWindow.Content is ShellPage shell)", showReview, StringComparison.Ordinal);
        Assert.Contains("shell.ShowProfileReview();", showReview, StringComparison.Ordinal);
        Assert.True(showReview.IndexOf("shell.ShowProfileReview();", StringComparison.Ordinal)
            < showReview.IndexOf("FilmProfileLifecycleDetailsScrollViewer.Visibility = Visibility.Visible;", StringComparison.Ordinal));
    }

    [Fact]
    public void RoiEditors_KeepRangeInputsValidationAndRecoveryInline()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        foreach (var (owner, commands) in new[]
        {
            ("Adc", new[] { "ApplyWorkbenchAdcRangesCommand", "ReloadWorkbenchAdcRangesCommand", "ResetWorkbenchAdcRangesCommand" }),
            ("Focus", new[] { "ApplyFocusRoiInputsCommand", "ReloadFocusRoiInputsCommand", "ResetFocusRoiCommand", "ResetAllRoisCommand" })
        })
        {
            var card = Named(xaml, $"{owner}RoiEditorCard");
            Assert.DoesNotContain(card.DescendantsAndSelf().SelectMany(element => element.Ancestors()),
                element => element.Name.LocalName is "Flyout" or "Expander");
            foreach (var command in commands)
                Assert.Single(card.Descendants(), element => (string?)element.Attribute("Command") == $"{{x:Bind ViewModel.{command}}}");
            Assert.Contains(Named(xaml, $"{owner}RoiStartTextBox"), card.Descendants());
            Assert.Contains(Named(xaml, $"{owner}RoiEndTextBox"), card.Descendants());
        }
        var adc = Named(xaml, "AdcRoiEditorCard");
        Assert.Contains(Named(xaml, "AdcShieldRoiStartTextBox"), adc.Descendants());
        Assert.Contains(Named(xaml, "AdcShieldRoiEndTextBox"), adc.Descendants());
        Assert.Contains(adc.Descendants(), element => (string?)element.Attribute("ItemsSource") == "{x:Bind ViewModel.WorkbenchAdcRoiValidationIssueDisplays, Mode=OneWay}");
    }

    [Fact]
    public void SharedHeader_MeasuresTaskAndToolbarFitAndKeepsFixedRunActions()
    {
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var layoutStart = page.IndexOf("private void UpdateWorkbenchPreviewLayout(double availableWidth)", StringComparison.Ordinal);
        var layoutEnd = page.IndexOf("private Control? FindWorkbenchFocusReplacement(", layoutStart, StringComparison.Ordinal);
        var layout = page[layoutStart..layoutEnd];
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var run = Named(xaml, "WorkbenchRunBar");

        Assert.Contains("MeasureNaturalWidth(WorkspacePreviewToolbar)", layout, StringComparison.Ordinal);
        Assert.Contains("MeasureNaturalWidth(WorkbenchTaskSelectorBar)", layout, StringComparison.Ordinal);
        Assert.Contains("var taskNavigationWidth = Math.Max(0, availableWidth - toolbarWidth - channelContextWidth - spacing * 3);", layout, StringComparison.Ordinal);
        Assert.Contains("var isTaskSelectorBarAvailable = !_isAuxiliaryPanelOpen && taskNavigationWidth >= taskSelectorWidth;", layout, StringComparison.Ordinal);
        Assert.Contains(Named(xaml, "WorkbenchAuxiliaryHeader"), Named(xaml, "WorkbenchWorkspaceHeader").Descendants());
        Assert.DoesNotContain(Named(xaml, "WorkbenchAuxiliaryHeader"), Named(xaml, "WorkbenchEditorColumnContent").Descendants());
        Assert.Contains("WorkbenchTaskComboBox.MaxWidth = Math.Max(WorkbenchTaskComboBox.MinWidth, taskNavigationWidth);", layout, StringComparison.Ordinal);
        var toolbar = Named(xaml, "WorkspacePreviewToolbar");
        Assert.Equal("0", (string?)toolbar.Attribute("Grid.Row"));
        Assert.Equal("1", (string?)toolbar.Attribute("Grid.Column"));
        Assert.Equal("Right", (string?)toolbar.Attribute("HorizontalAlignment"));
        Assert.Contains(Named(xaml, "PreviewToggleButton"), toolbar.Elements());
        var channels = Named(xaml, "PrototypeChannelHeaderHost");
        Assert.Equal("0", (string?)channels.Attribute("Grid.Row"));
        Assert.Equal("2", (string?)channels.Attribute("Grid.Column"));
        Assert.Null(channels.Attribute("Grid.ColumnSpan"));
        Assert.Contains("var channelTabsWidth = MeasureNaturalWidth(CalibrationChannelSelectorBar) + 8;", layout, StringComparison.Ordinal);
        Assert.Contains("var channelContextWidth = channelTabsFit ? channelTabsWidth : 130;", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("Grid.SetRow(WorkspacePreviewToolbar", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("Grid.SetColumn(WorkspacePreviewToolbar", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("var isTaskSelectorBarAvailable = availableWidth >= ScanWorkbenchPreviewLayout.WideThreshold;", layout, StringComparison.Ordinal);
        Assert.True(layout.IndexOf("FindWorkbenchFocusReplacement(focusedElement", StringComparison.Ordinal)
            < layout.IndexOf("WorkbenchTaskSelectorBar.Visibility =", StringComparison.Ordinal));
        Assert.Equal("Stretch", (string?)Named(xaml, "RunStatusPanel").Attribute("HorizontalAlignment"));
        foreach (var (id, command) in new[]
        {
            ("StartScanButton", "StartScanCommand"), ("StopScanButton", "StopScanCommand"),
            ("StopAllMotorsButton", "StopAllMotorsCommand")
        })
        {
            var button = Assert.Single(run.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == id);
            Assert.Equal($"{{x:Bind ViewModel.{command}}}", (string?)button.Attribute("Command"));
        }
    }

    [Fact]
    public void PrototypeSampling_IsSharedBelowPreviewAndAvailableWhenPreviewIsCollapsed()
    {
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var composition = ReadSource("PRISM Utility", "Views", "ScanDebugPage.PrototypeLayout.cs");
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var sampling = Named(xaml, "PrototypeSamplingBar");
        Assert.Contains(sampling, Named(xaml, "WorkbenchPreviewColumnContent").Descendants());
        Assert.DoesNotContain("ViewModel.SelectedRows", sampling.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.AcquisitionChannels", sampling.ToString(), StringComparison.Ordinal);
        Assert.Contains("ViewModel.TrialRows", sampling.ToString(), StringComparison.Ordinal);
        Assert.Contains("ViewModel.TrialCaptureMode", sampling.ToString(), StringComparison.Ordinal);
        Assert.Contains("ViewModel.TrialChannels", sampling.ToString(), StringComparison.Ordinal);
        Assert.Contains("ViewModel.StartTrialSampleCommand", sampling.ToString(), StringComparison.Ordinal);
        Assert.Contains("ViewModel.StopActiveWorkbenchOperationCommand", sampling.ToString(), StringComparison.Ordinal);
        Assert.Contains("UpdatePrototypeSamplingPlacement(layout.IsPreviewVisible", page, StringComparison.Ordinal);
        Assert.Contains("previewVisible ? _prototypePreviewSamplingHost : WorkbenchWorkspaceGrid", composition, StringComparison.Ordinal);
        Assert.Equal("Collapsed", (string?)Named(xaml, "WorkbenchRunBar").Attribute("Visibility"));
    }

    [Fact]
    public void PrototypeTaskLayout_UsesExposureEditorsAndKeepsAxisStatusBesideMotionParameters()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var composition = ReadSource("PRISM Utility", "Views", "ScanDebugPage.PrototypeLayout.cs");
        Assert.Equal("0", (string?)Named(xaml, "WorkbenchPreviewColumnContent").Attribute("Grid.Column"));
        Assert.Equal("2", (string?)Named(xaml, "WorkbenchEditorColumnContent").Attribute("Grid.Column"));
        Assert.Contains(Named(xaml, "ExposureMicrosecondsTextBox"), Named(xaml, "ExposureTaskStack").Descendants());
        Assert.Same(Named(xaml, "ExposureTaskStack"), Named(xaml, "OpticalAdcGrid").Parent);
        Assert.Contains(Named(xaml, "PrototypeAxisStatusPanel"), Named(xaml, "MotionContent").Descendants());
        Assert.DoesNotContain(Named(xaml, "PrototypeAxisStatusPanel"), Named(xaml, "WorkbenchPreviewColumnContent").Descendants());
        Assert.Contains("ViewModel.StopAllMotorsCommand", Named(xaml, "MotorActionGrid").ToString(), StringComparison.Ordinal);
        Assert.Contains("PrototypeSampleOutputContentHost.Content = WorkbenchDataExportScrollViewer", composition, StringComparison.Ordinal);
        Assert.Contains("SampleOutputButton.Flyout = null", composition, StringComparison.Ordinal);
        Assert.Equal("5", (string?)Named(xaml, "PrototypeSampleOutputPane").Attribute("Grid.Column"));
    }

    [Fact]
    public void PrototypeComposition_DetachesDeclaredOwnersBeforeAddingControlsToAnotherPanel()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var composition = ReadSource("PRISM Utility", "Views", "ScanDebugPage.PrototypeLayout.cs");
        Assert.Same(Named(xaml, "RunRecoveryActionsPanel"), Named(xaml, "WorkbenchFeedbackButton").Parent);
        Assert.Contains("MovePrototypeElement(WorkbenchFeedbackButton, RunRecoveryActionsPanel, PreviewToolbar)", composition, StringComparison.Ordinal);
        // Optical and channel controls now have their final owners in XAML.
        Assert.Contains(Named(xaml, "CalibrationChannelSelectorBar"), Named(xaml, "PrototypeChannelHeaderHost").Descendants());
        Assert.Contains(Named(xaml, "CalibrationChannelFallbackComboBox"), Named(xaml, "PrototypeChannelHeaderHost").Descendants());
        Assert.Same(Named(xaml, "ExposureTaskStack"), Named(xaml, "WhiteSourceEditor").Parent);
        Assert.DoesNotContain("MovePrototypeElement(WhiteSourceEditor", composition, StringComparison.Ordinal);
        Assert.Contains(Named(xaml, "WhiteLightSourceComboBox"), Named(xaml, "WhiteSourceEditor").Descendants());
        Assert.DoesNotContain("element.Parent", composition, StringComparison.Ordinal);
        Assert.DoesNotContain("WhiteLightSourceComboBox.Parent", composition, StringComparison.Ordinal);
        Assert.DoesNotContain("PrototypeSamplingBar.Parent", composition, StringComparison.Ordinal);
        var detach = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(composition, "DetachPrototypeElement");
        Assert.Contains("owner.Children.Remove(element);", detach, StringComparison.Ordinal);
        var move = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(composition, "MovePrototypeElement");
        Assert.True(move.IndexOf("DetachPrototypeElement(element, owner);", StringComparison.Ordinal)
            < move.IndexOf("target.Children.Add(element);", StringComparison.Ordinal));
        Assert.Contains("DetachPrototypeElement(stops[index], MotorActionGrid);", composition, StringComparison.Ordinal);
        Assert.Contains("DetachPrototypeElement(MotorActionGrid, MotionTaskSection);", composition, StringComparison.Ordinal);
        Assert.Contains("_prototypePreviewSamplingHost.Children.Contains(PrototypeSamplingBar)", composition, StringComparison.Ordinal);
    }

    [Fact]
    public void TrialRowsEditor_ProjectsInitialValueAndCommitsOnlyUserSelectionsOrSubmittedText()
    {
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var rows = Named(xaml, "TrialRowsComboBox");
        Assert.Equal("{x:Bind ViewModel.TrialRows, Mode=OneWay}", (string?)rows.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.TrialRows, Mode=OneWay}", (string?)rows.Attribute("SelectedItem"));
        Assert.Equal("Committed", (string?)rows.Attribute("SelectionChangedTrigger"));
        Assert.Equal("TrialRowsComboBox_Loaded", (string?)rows.Attribute("Loaded"));
        Assert.Equal("TrialRowsComboBox_TextSubmitted", (string?)rows.Attribute("TextSubmitted"));
        var composition = ReadSource("PRISM Utility", "Views", "ScanDebugPage.PrototypeLayout.cs");
        var synchronize = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(composition, "SynchronizeTrialRowsEditor");
        Assert.Contains("TrialRowsComboBox.SelectedItem = ViewModel.TrialRows;", synchronize, StringComparison.Ordinal);
        Assert.Contains("TrialRowsComboBox.Text = ViewModel.TrialRows;", synchronize, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewModel.TrialRows =", synchronize, StringComparison.Ordinal);
        var selected = ScanDebugFilmProfileOrchestrationSourceTests.ExtractMethod(composition, "TrialRowsComboBox_SelectionChanged");
        Assert.Contains("!_isSynchronizingTrialRows && !_isCancelingTrialRowsEdit", selected, StringComparison.Ordinal);
        var qa = ReadSource("PRISM Utility", "Views", "ScanDebugPage.WorkbenchVisualQa.cs");
        Assert.Contains("trialRows = ViewModel.TrialRows", qa, StringComparison.Ordinal);
        Assert.Contains("trialRowsEditorText = TrialRowsComboBox.Text", qa, StringComparison.Ordinal);
        Assert.Contains("trialRowsEditorMatches = !string.IsNullOrWhiteSpace(TrialRowsComboBox.Text)", qa, StringComparison.Ordinal);
        Assert.Equal("0", (string?)Named(xaml, "ScanDebugRootGrid").Attribute("RowSpacing"));
        Assert.Equal("0", (string?)Named(xaml, "WorkbenchWorkspaceGrid").Attribute("RowSpacing"));
    }

    [Theory]
    [InlineData(false, false, ScanWorkbenchPreviewLayoutMode.NarrowEditor, false, true, false)]
    [InlineData(true, false, ScanWorkbenchPreviewLayoutMode.NarrowPreview, true, false, true)]
    [InlineData(false, true, ScanWorkbenchPreviewLayoutMode.NarrowInspection, false, false, false)]
    [InlineData(true, true, ScanWorkbenchPreviewLayoutMode.NarrowInspection, false, false, false)]
    public void CompactPane_KeepsImageToolsBesideThePreviewAndPreservesTaskNavigation(
        bool previewOpen, bool inspectionOpen, ScanWorkbenchPreviewLayoutMode mode,
        bool showPreviewTools, bool showPreviewEntry, bool showBackButton)
    {
        var state = ScanWorkbenchPreviewLayout.Calculate(new ScanWorkbenchPreviewLayoutInput(
            800, HasImage: true, IsNarrowPreviewOpen: previewOpen, IsInspectionOpen: inspectionOpen));
        Assert.Equal(mode, state.Mode);
        Assert.Equal(showPreviewTools, state.IsPreviewVisible);
        Assert.Equal(showPreviewEntry, state.IsPreviewOpenButtonVisible);
        Assert.Equal(showBackButton, state.IsBackToEditorButtonVisible);

        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var layoutStart = page.IndexOf("private void UpdateWorkbenchPreviewLayout(double availableWidth)", StringComparison.Ordinal);
        var focusStart = page.IndexOf("private Control? FindWorkbenchFocusReplacement(", layoutStart, StringComparison.Ordinal);
        var focusEnd = page.IndexOf("private static bool IsFocusedWithin(", focusStart, StringComparison.Ordinal);
        var layout = page[layoutStart..focusStart];
        var focus = page[focusStart..focusEnd];
        var xaml = XDocument.Parse(ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml"));
        var workspace = Named(xaml, "WorkbenchWorkspaceHeader");
        var toolbar = Named(xaml, "WorkspacePreviewToolbar");

        Assert.Contains("PreviewToolbar.Visibility = ToVisibility(layout.IsPreviewVisible);", layout, StringComparison.Ordinal);
        Assert.Contains("RawSignalModeSelector.Visibility = ToVisibility(layout.IsPreviewVisible);", layout, StringComparison.Ordinal);
        Assert.Contains("InspectionToggleButton.Visibility = Visibility.Visible;", layout, StringComparison.Ordinal);
        Assert.Contains("PreviewToggleButton.Content = previewActionLabel;", layout, StringComparison.Ordinal);
        Assert.Contains("layout.IsPreviewVisible ? _hidePreviewActionLabel : _openPreviewActionLabel", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("PreviewToggleButton.Visibility = ToVisibility", layout, StringComparison.Ordinal);
        Assert.Contains("BackToEditorButton.Visibility = ToVisibility(layout.IsBackToEditorButtonVisible);", layout, StringComparison.Ordinal);
        Assert.Contains("WorkbenchTaskComboBox.Visibility = ToVisibility(!_isAuxiliaryPanelOpen && !isTaskSelectorBarAvailable);", layout, StringComparison.Ordinal);
        Assert.Contains("WorkbenchAuxiliaryHeader.Visibility = ToVisibility(_isAuxiliaryPanelOpen);", layout, StringComparison.Ordinal);
        Assert.Contains("var toolbarWidth = MeasureNaturalWidth(WorkspacePreviewToolbar);", layout, StringComparison.Ordinal);
        Assert.Contains("var taskNavigationWidth = Math.Max(0, availableWidth - toolbarWidth - channelContextWidth - spacing * 3);", layout, StringComparison.Ordinal);
        Assert.Contains("var isTaskSelectorBarAvailable = !_isAuxiliaryPanelOpen && taskNavigationWidth >= taskSelectorWidth;", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("Grid.SetRow(WorkspacePreviewToolbar", layout, StringComparison.Ordinal);
        Assert.DoesNotContain("Grid.SetColumn(WorkspacePreviewToolbar", layout, StringComparison.Ordinal);
        Assert.Contains("(IsFocusedWithin(focusedElement, RawSignalModeSelector) || IsFocusedWithin(focusedElement, PreviewToolbar))", focus, StringComparison.Ordinal);
        Assert.Contains("return PreviewToggleButton;", focus, StringComparison.Ordinal);
        Assert.Contains("focusHandoffVersion != _workbenchFocusHandoffVersion", layout, StringComparison.Ordinal);
        Assert.Contains("!IsCurrentActivation(activationEpoch)", layout, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(InspectionToggleButton, inspectionActionLabel", layout, StringComparison.Ordinal);
        Assert.Contains("if (!Equals(InspectionToggleButton.Content, inspectionActionLabel))", layout, StringComparison.Ordinal);
        Assert.Contains("? (_isNarrowPreviewOpen ? _openPreviewActionLabel : BackToEditorButton.Content)", layout, StringComparison.Ordinal);
        Assert.Same(Named(xaml, "PreviewToolbar"), Named(xaml, "InspectionToggleButton").Parent);
        Assert.Same(Named(xaml, "PreviewHeaderGrid"), Named(xaml, "RawSignalModeSelector").Parent);
        Assert.Same(Named(xaml, "PreviewHeaderGrid"), Named(xaml, "PreviewToolbar").Parent);
        Assert.Contains(Named(xaml, "RawSignalModeSelector"), Named(xaml, "WorkbenchPreviewColumnContent").Descendants());
        Assert.Contains(Named(xaml, "PreviewToolbar"), Named(xaml, "WorkbenchPreviewColumnContent").Descendants());
        Assert.DoesNotContain(Named(xaml, "RawSignalModeSelector"), workspace.Descendants());
        Assert.DoesNotContain(Named(xaml, "PreviewToolbar"), workspace.Descendants());
        Assert.DoesNotContain("WorkspacePreviewToolbar.Children.Insert(0, RawSignalModeSelector);", page, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspacePreviewToolbar.Children.Insert(1, PreviewToolbar);", page, StringComparison.Ordinal);
        Assert.Same(toolbar, Named(xaml, "PreviewToggleButton").Parent);
        Assert.Contains(Named(xaml, "PreviewToggleButton"), toolbar.Elements());
        Assert.Equal("0", (string?)toolbar.Attribute("Grid.Row"));
        Assert.Equal("1", (string?)toolbar.Attribute("Grid.Column"));
        Assert.Equal("Right", (string?)toolbar.Attribute("HorizontalAlignment"));
        Assert.Equal("ScanDebug_WorkbenchInspectionButton", (string?)Named(xaml, "InspectionToggleButton").Attribute(XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml")));
    }

    [Theory]
    [InlineData("en-us", "Open preview", "Hide preview")]
    [InlineData("zh-CN", "打开预览", "收起预览")]
    public void PreviewToggle_UsesPlainLocalizedActionKeysAndReadonlyLabels(string locale, string open, string hide)
    {
        Assert.Equal(open, Resource(locale, "ScanDebug_PreviewOpenAction"));
        Assert.Equal(hide, Resource(locale, "ScanDebug_PreviewHideAction"));
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        Assert.Contains("private readonly string _openPreviewActionLabel;", page, StringComparison.Ordinal);
        Assert.Contains("private readonly string _hidePreviewActionLabel;", page, StringComparison.Ordinal);
        Assert.Contains("_openPreviewActionLabel = \"ScanDebug_PreviewOpenAction\".GetLocalized();", page, StringComparison.Ordinal);
        Assert.Contains("_hidePreviewActionLabel = \"ScanDebug_PreviewHideAction\".GetLocalized();", page, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ScanDebug_OpenPreviewButton.Content\".GetLocalized()", page, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ScanDebug_HidePreviewButton.Content\".GetLocalized()", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-us", "Inspect", "Open preview", "Back to editor")]
    [InlineData("zh-CN", "信号检查", "打开预览", "返回编辑器")]
    public void InspectionToggle_RestoresItsLocalizedLabelAfterCompactInspection(
        string locale, string inspectionText, string previewText, string editorText)
    {
        var page = ReadSource("PRISM Utility", "Views", "ScanDebugPage.xaml.cs");
        var layoutStart = page.IndexOf("private void UpdateWorkbenchPreviewLayout(double availableWidth)", StringComparison.Ordinal);
        var layoutEnd = page.IndexOf("private Control? FindWorkbenchFocusReplacement(", layoutStart, StringComparison.Ordinal);
        var layout = page[layoutStart..layoutEnd];

        Assert.Equal(inspectionText, Resource(locale, "ScanDebug_WorkbenchInspectionButton.Content"));
        Assert.Equal(previewText, Resource(locale, "ScanDebug_OpenPreviewButton.Content"));
        Assert.Equal(editorText, Resource(locale, "ScanDebug_BackToEditorButton.Content"));
        Assert.Contains("InitializeComponent();\n        _inspectionActionLabel = (string)InspectionToggleButton.Content;",
            page.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("? (_isNarrowPreviewOpen ? _openPreviewActionLabel : BackToEditorButton.Content)\n            : _inspectionActionLabel;",
            layout.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("\"ScanDebug_WorkbenchInspectionButton.Content\".GetLocalized()", page, StringComparison.Ordinal);
        Assert.Contains("InspectionToggleButton.Content = inspectionActionLabel;", layout, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(InspectionToggleButton, inspectionActionLabel?.ToString() ?? string.Empty);", layout, StringComparison.Ordinal);

        string LabelFor(bool previewOpen, bool inspectionOpen)
        {
            var mode = ScanWorkbenchPreviewLayout.Calculate(new ScanWorkbenchPreviewLayoutInput(
                800, HasImage: true, IsNarrowPreviewOpen: previewOpen, IsInspectionOpen: inspectionOpen)).Mode;
            return mode == ScanWorkbenchPreviewLayoutMode.NarrowInspection
                ? (previewOpen ? previewText : editorText)
                : inspectionText;
        }

        Assert.Equal(new[] { inspectionText, editorText, inspectionText },
            new[] { LabelFor(false, false), LabelFor(false, true), LabelFor(false, false) });
        Assert.Equal(new[] { inspectionText, previewText, inspectionText },
            new[] { LabelFor(true, false), LabelFor(true, true), LabelFor(true, false) });
    }

    [Fact]
    public void CompletedBlackWhiteAndMotionCopy_IsPairedAcrossLocales()
    {
        Assert.Contains("next capture", Resource("en-us", "ScanDebug_CurrentIlluminationHelpText.Text"), StringComparison.Ordinal);
        Assert.Contains("下次采样", Resource("zh-CN", "ScanDebug_CurrentIlluminationHelpText.Text"), StringComparison.Ordinal);
        Assert.Contains("Fill copies the sample into the inputs", Resource("en-us", "ScanDebug_ImageReferenceRoiEditorScopeText.Text"), StringComparison.Ordinal);
        Assert.Contains("“填入”将采样值带入输入框", Resource("zh-CN", "ScanDebug_ImageReferenceRoiEditorScopeText.Text"), StringComparison.Ordinal);
        Assert.Contains("Save stores the reference level in this channel's preset", Resource("en-us", "ScanDebug_ImageReferenceRoiEditorScopeText.Text"), StringComparison.Ordinal);
        Assert.Contains("“保存”将参考值写入当前通道预设", Resource("zh-CN", "ScanDebug_ImageReferenceRoiEditorScopeText.Text"), StringComparison.Ordinal);
        for (var axis = 1; axis <= 3; axis++)
        {
            Assert.Equal("Speed", Resource("en-us", $"ScanDebug_Motor{axis}SpeedValueTextBox.Header"));
            Assert.Equal("速度", Resource("zh-CN", $"ScanDebug_Motor{axis}SpeedValueTextBox.Header"));
            Assert.Equal("Rate unit", Resource("en-us", $"ScanDebug_Motor{axis}SpeedUnitComboBox.Header"));
            Assert.Equal("速度单位", Resource("zh-CN", $"ScanDebug_Motor{axis}SpeedUnitComboBox.Header"));
        }
    }

    private static string Resource(string locale, string key)
    {
        var source = XDocument.Parse(ReadSource("PRISM Utility", "Strings", locale, "Resources.resw"));
        return Assert.Single(source.Descendants("data"), element => (string?)element.Attribute("name") == key).Element("value")!.Value;
    }

    private static XElement Named(XDocument document, string name)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Name") == name);
    }

    private static string ReadSource(params string[] path)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var sourcePath = Path.Combine(directory.FullName, Path.Combine(path));
            if (File.Exists(sourcePath))
                return File.ReadAllText(sourcePath);
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(path)}");
    }
}
