using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "Workflow")]
public sealed class ScanPreparationServiceTests
{
    private static readonly ScanDeviceSettings Device = ScanDeviceSettings.CreateDefault().Normalize();
    private static readonly ScanBulkInTransferOptions Transfer = new(ScanBulkInReadMode.SingleRequest, 16384, 2, 5000, false);
    private static readonly ScanParameterSnapshot Live = new(900, 0, 1, 0, 1, 100_000);

    [Fact]
    public void Prepare_RebuildsOfflinePreviewWithLiveClockAndPreservesProfile()
    {
        var profile = CreateProfile();
        var preview = ScanPreparationService.Prepare(profile, Device, Transfer);
        var scan = ScanPreparationService.Prepare(profile, Device, Transfer, Live, 128);

        Assert.True(preview.RequiresLiveClockVerification);
        Assert.Equal(120_000u, preview.Request.SysClockKhz);
        Assert.False(scan.RequiresLiveClockVerification);
        Assert.Equal(Live.SysClockKhz, scan.Request.SysClockKhz);
        Assert.Equal(Live.ExposureTicks, scan.Request.ExposureTicks);
        Assert.Equal(Device.DefaultScanMotorId!.Value, scan.Request.ScanMotorId);
        Assert.NotEqual(preview.Request.LinePitchInput!.TargetLinePitchMicrometers, scan.Request.LinePitchInput!.TargetLinePitchMicrometers);
        Assert.True(scan.LinePitchPlan.CanScan);
        Assert.All(scan.Request.PassParameterProfiles, p => Assert.Equal(Live.SysClockKhz, p.SysClockKhz));
        Assert.Equal(profile.ChannelProfiles["Blue"].Parameters.ExposureTicks, scan.ChannelProfiles["Blue"].Parameters.ExposureTicks);
        Assert.Equal(Live.SysClockKhz, scan.ChannelProfiles["Blue"].Parameters.SysClockKhz);
        Assert.Equal(120_000u, profile.ChannelProfiles["Blue"].Parameters.SysClockKhz);
        profile.ChannelProfiles.Clear();
        Assert.Equal(4, scan.ChannelProfiles.Count);

        // ExecuteAsync resolves transport from this raw input and the live clock.
        var passes = ScanWorkflowTransportPlan.Resolve(scan.Request);
        Assert.Equal(scan.LinePitchPlan.Passes.Select(p => p.SelectedMotorIntervalNanoseconds),
            passes.Select(p => p.MotorIntervalNanoseconds));
        Assert.Equal(scan.LinePitchPlan.Passes.Select(p => p.MotorStepsPerPass), passes.Select(p => p.MotorSteps));
        ScanPreparationService.VerifyClock(scan.Request, Live);
        Assert.Throws<ScanPreparationException>(() => ScanPreparationService.VerifyClock(preview.Request, Live));
        Assert.Throws<ScanPreparationException>(() => ScanPreparationService.VerifyClock(scan.Request, Live with { SysClockKhz = 0 }));
        Assert.Throws<ScanPreparationException>(() => ScanPreparationService.Prepare(CreateProfile(), Device, Transfer, Live with { SysClockKhz = 0 }));
    }

    [Theory]
    [InlineData("5207-v5.json")]
    [InlineData("full-v5.json")]
    public void Prepare_LegacyProfileRequiresExplicitSelectionOfCalibratedChannels(string fixture)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "FilmProfile", fixture));
        var parsed = new ScanFilmProfileDocumentService().Parse(json);
        Assert.True(parsed.CanApply);
        var profile = parsed.Document!;
        Assert.Contains("White", Assert.Throws<ScanPreparationException>(() =>
            ScanPreparationService.Prepare(profile, Device, Transfer)).Message);

        var acquisition = profile.AcquisitionSettings!;
        var selected = acquisition.AcquisitionChannelAssignment! with { Channel2Role = "Unused", Channel3Role = "Unused" };
        profile = profile with
        {
            AcquisitionSettings = acquisition with
            {
                AcquisitionChannelAssignment = selected,
                TransportStrategy = ScanFilmTransportStrategy.ReturnToStart
            }
        };
        var preview = ScanPreparationService.Prepare(profile, Device, Transfer);
        Assert.True(preview.RequiresLiveClockVerification);
        Assert.Equal(new[] { "Blue", "Unused", "Unused", "Green" }, preview.Request.PassChannelRoles);
        Assert.True(preview.ChannelAssignment.Channel4Reversed);
        Assert.False(preview.ChannelAssignment.Channel2Reversed);
        Assert.Equal(2, preview.LinePitchPlan.Passes.Count);
        Assert.Equal(2, preview.ChannelProfiles.Count);
    }

    [Fact]
    public void Prepare_DoesNotUseDedicatedCalibrationForAnUncalibratedCompositeWhiteSource()
    {
        var profile = CreateProfile();
        var white = new WhiteChannelSettings(WhiteLightSource.RgbComposite,
            DedicatedLed: new WhiteChannelSourceSettings(profile.ChannelProfiles["White"]));
        var acquisition = profile.AcquisitionSettings! with { WhiteChannelSettings = white };
        profile = profile with { AcquisitionSettings = acquisition };
        Assert.Throws<ScanPreparationException>(() => ScanPreparationService.Prepare(profile, Device, Transfer));

        profile.ChannelProfiles.Remove("White");
        Assert.Contains("White", Assert.Throws<ScanPreparationException>(() =>
            ScanPreparationService.Prepare(profile, Device, Transfer)).Message);
    }

    [Fact]
    public void Prepare_ExplicitPitchTakesPriorityOverSavedInterval()
    {
        var profile = CreateProfile();
        profile = profile with { AcquisitionSettings = profile.AcquisitionSettings! with { TargetLinePitchMicrometers = 12.5 } };

        var scan = ScanPreparationService.Prepare(profile, Device, Transfer, Live);

        Assert.True(ScanTimingMath.TryConvertLineDistanceMillimetersToMotorIntervalNs(
            0.0125, Live.ExposureTicks, Live.SysClockKhz, Device.GetMotorSettings(scan.Request.ScanMotorId),
            ScanDebugConstants.MotionMinIntervalNs, out var expected));
        Assert.Equal(expected, scan.Request.MotorIntervalNs);
        Assert.Equal(12.5, scan.Request.LinePitchInput!.TargetLinePitchMicrometers);
        Assert.NotEqual(profile.AcquisitionSettings!.MotorIntervalNs, expected);
    }

    [Fact]
    public void Prepare_ValidatesSettingsAndRequiresEverySelectedProfileAndPhysicalRole()
    {
        var profile = CreateProfile();
        var invalid = profile with { AcquisitionSettings = profile.AcquisitionSettings! with { Rows = ScanRowCountValidation.MaxHostRows + 1 } };
        Assert.Throws<ScanPreparationException>(() => ScanPreparationService.Prepare(invalid, Device, Transfer));
        var noWhite = Device with { Channel2Role = "IR" };
        Assert.Contains("White", Assert.Throws<ScanPreparationException>(() =>
            ScanPreparationService.Prepare(profile, noWhite, Transfer)).Message);
        profile.ChannelProfiles.Remove("Green");
        Assert.Contains("Green", Assert.Throws<ScanPreparationException>(() =>
            ScanPreparationService.Prepare(profile, Device, Transfer)).Message);
    }

    [Fact]
    public void Prepare_RejectsInvalidActiveColorInputsBeforeCapture()
    {
        var profile = CreateProfile();
        var defaults = ScanColorManagementOptions.CreateDefault();
        PreparedScan Prepare(ScanColorManagementOptions color) => ScanPreparationService.Prepare(
            profile with { ScanRecipeSettings = new ScanFilmScanRecipeSettings(ColorManagement: color) }, Device, Transfer);

        Assert.Throws<ScanPreparationException>(() => Prepare(defaults with { IsEnabled = false, OutputGamma = 0.01 }));
        Assert.Throws<ScanPreparationException>(() => Prepare(defaults with { GreenWavelengthNm = 790 }));
        var manual = defaults with { TargetWhitePointMode = ScanTargetWhitePointMode.ManualColorTemperature, ManualWhitePointColorTemperatureK = 1500 };
        Assert.Throws<ScanPreparationException>(() => Prepare(manual));
        var disabled = Prepare(manual with { IsEnabled = false, GreenWavelengthNm = 790 }).ColorManagement;
        Assert.False(disabled.IsEnabled);
        Assert.Equal(defaults.GreenWavelengthNm, disabled.GreenWavelengthNm);
        Assert.Equal(defaults.ManualWhitePointColorTemperatureK, disabled.ManualWhitePointColorTemperatureK);
    }

    [Fact]
    public void Prepare_EnforcesSingleTransferLimitAndExtendedReadRequirements()
    {
        var profile = CreateProfile();
        var buffered = Transfer with { ReadMode = ScanBulkInReadMode.MultiBuffered };
        Assert.Throws<ScanPreparationException>(() => ScanPreparationService.Prepare(profile, Device, Transfer, Live, 127));
        Assert.Throws<ScanPreparationException>(() => ScanPreparationService.Prepare(profile, Device, buffered, Live, 127));
        var raw = ScanPreparationService.Prepare(profile, Device, buffered with { RawIoEnabled = true }, Live, 127);
        Assert.Equal(128, raw.Request.Rows);

        var warm = profile with { AcquisitionSettings = profile.AcquisitionSettings! with { WarmUpEnabled = true } };
        Assert.True(ScanPreparationService.Prepare(warm, Device, Transfer, Live, 127).Request.WarmUpEnabled);
    }

    private static ScanFilmParameterProfileSet CreateProfile()
    {
        var calibration = new ScanChannelCalibrationProfile(
            new ScanParameterSnapshot(100, 0, 1, 0, 1, 120_000), ScanCalibrationRoiSettings.CreateDefault().Normalize());
        return new(ScanFilmProfileDocumentService.CurrentSchemaVersionValue, "Test", DateTimeOffset.UnixEpoch,
            Device.ChannelRoles.ToDictionary(role => role, _ => calibration), "Red",
            ScanFilmAcquisitionSettings.CreateDefault() with
            {
                ScanMotorId = 2,
                MotorIntervalNs = 100_000,
                TransportStrategy = ScanFilmTransportStrategy.ReturnToStart
            });
    }
}

public sealed partial class ScanSavedProfileHandoffBehaviorTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Prepare_ProjectsCompositeWhiteAndMatchesScanViewModel(bool whiteOnly)
    {
        var harness = await CreateWhiteScanHarnessAsync(WhiteLightSource.RgbComposite, whiteOnly: whiteOnly);
        try
        {
            var vm = harness.ViewModel;
            var expected = BuildMappedScanRequest(vm);
            var document = vm.LoadedFilmProfileEditRequest!.Profile;
            var device = harness.DeviceSettings.Settings;
            var live = harness.Repository.Snapshot.Profiles["White"].Parameters;
            var prepared = ScanPreparationService.Prepare(document, device,
                new ScanBulkInTransferOptions(ScanBulkInReadMode.SingleRequest, 16384, 2, 5000, false), live, expected.Rows);

            Assert.Equal(GetProjectedScanAssignment(vm), prepared.ChannelAssignment);
            Assert.Equal(expected.AcquisitionSettings, prepared.Request.AcquisitionSettings);
            Assert.Equal(expected.LedLevels, prepared.Request.LedLevels);
            Assert.Equal(expected.PassChannelRoles, prepared.Request.PassChannelRoles);
            Assert.Equal(expected.PassParameterProfiles, prepared.Request.PassParameterProfiles);
            Assert.Equal(expected.LinePitchInput!.TargetLinePitchMicrometers, prepared.Request.LinePitchInput!.TargetLinePitchMicrometers);
            Assert.Equal(whiteOnly ? 1 : 5, prepared.ChannelProfiles.Count);
            Assert.Equal(vm.SelectedAlignmentMode, prepared.AlignmentMode);
            Assert.Equal(vm.SelectedDngExportMode, prepared.DngExportMode);
            Assert.Equal(document.ScanRecipeSettings!.ColorManagement, prepared.ColorManagement);
            Assert.Equal(prepared.Request.AcquisitionSettings, ScanPreparationService.ProjectLighting(document.AcquisitionSettings!, device));
            var pass = Assert.Single(ScanWorkflowTransportPlan.Resolve(prepared.Request), p => p.ChannelRole == "White");
            Assert.Equal(4, pass.PassIndex);
            var lighting = ScanIlluminationService.BuildChannelState(prepared.Request.AcquisitionSettings!, pass.ChannelRole, (byte)pass.PassIndex);
            Assert.Equal(new ushort[] { 300, 0, 200, 100 },
                new[] { lighting.Led1Level, lighting.Led2Level, lighting.Led3Level, lighting.Led4Level });
        }
        finally
        {
            await harness.ViewModel.CleanupAsync();
        }
    }
}
