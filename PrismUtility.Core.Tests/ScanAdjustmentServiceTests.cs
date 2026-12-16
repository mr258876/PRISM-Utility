using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class ScanAdjustmentServiceTests
{
    [Fact]
    public void CreateCalibratedDraft_PreservesOtherSourceAndWhiteReferences()
    {
        var original = new ScanParameterSnapshot(1500, 12, 8, 14, 9, 48_000);
        var profile = new ScanChannelCalibrationProfile(original, ScanCalibrationRoiSettings.CreateDefault(), 250, 4_000);
        var other = profile with { Parameters = original with { ExposureTicks = 1800 } };
        var white = new WhiteChannelSettings(WhiteLightSource.RgbComposite, new(other), new(profile));
        var acquisition = ScanFilmAcquisitionSettings.CreateDefault() with { WhiteChannelSettings = white };
        var document = new ScanFilmParameterProfileSet(7, "White", DateTimeOffset.UnixEpoch,
            new() { ["White"] = profile }, "White", acquisition);
        var metrics = new ScanCalibrationMetrics(1, 2, 3, 4);
        var candidate = new ScanAutoCalibrationCandidateResult(original, original with { Adc2Gain = 16 },
            metrics, metrics, ScanCalibrationCandidateValidation.Valid);

        var draft = ScanAdjustmentService.CreateCalibratedDraft(document, candidate);

        Assert.Equal(profile with { Parameters = candidate.CandidateSnapshot }, draft.ChannelProfiles["White"]);
        Assert.Equal(draft.ChannelProfiles["White"], draft.WhiteChannelSettings.RgbComposite!.Profile);
        Assert.Equal(other, draft.WhiteChannelSettings.DedicatedLed!.Profile);
        Assert.Equal(profile, document.ChannelProfiles["White"]);
        Assert.Equal(profile, white.RgbComposite!.Profile);
    }

    [Fact]
    public void CandidateMayNotBePersistedWhenHardwareParametersAreInvalid()
    {
        var snapshot = new ScanParameterSnapshot(1500, 12, 64, 14, 9, 48_000);
        Assert.Throws<InvalidOperationException>(() => ScanAdjustmentService.CreateCandidateProfile(
            snapshot, ScanCalibrationCandidateValidation.Valid, ScanCalibrationRoiSettings.CreateDefault(), null, null));
    }

    [Fact]
    public void Focus_UsesExplicitEditorMappingOrValidatedDeviceMapping()
    {
        var settings = ScanDeviceSettings.CreateDefault() with { Motor3 = new ScanMotorMechanicalSettings(200, 8, 8) };
        var roi = ScanCalibrationRoiSettings.CreateDefault();
        var preset = ScanAutofocusPresetCatalog.Get(ScanAutofocusPresetKind.Standard);
        Assert.Throws<ScanPreparationException>(() => ScanAdjustmentService.BuildFocusRequest(settings, roi, preset));

        var editorMapping = new ScanFocusMotorMapping(1, 0);
        var request = ScanAdjustmentService.BuildFocusRequest(settings, roi, preset, editorMapping);
        Assert.Equal(editorMapping, request.FocusMotorMapping);
        Assert.Equal(roi, request.RoiSettings);
        Assert.Equal(ScanAutofocusPresetResolver.Resolve(preset, settings.Motor1!).TiltProbeSteps, request.TiltProbeSteps);
    }
}
