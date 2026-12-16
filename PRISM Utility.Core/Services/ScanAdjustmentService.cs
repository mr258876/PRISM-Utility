using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

/// <summary>Runs adjustments inside an already owned scanner session. A candidate is only
/// returned after the original acquisition state has been restored.</summary>
public sealed class ScanAdjustmentService(
    IScanParameterService parameters,
    IScanIlluminationService illumination,
    IScanAutoFocusService focus,
    IScanAutoCalibrationService calibration,
    IScanImageDecoder decoder) : IScanAdjustmentService
{
    public static (string? Role, ScanCalibrationRoiSettings Roi, ScanAdjustmentSource Source) ResolveProfile(
        ScanFilmParameterProfileSet? profile, ScanDeviceSettings settings, bool useLighting)
    {
        if (profile is null)
            return (null, ScanCalibrationRoiSettings.CreateDefault(), new(Setup: ScanAdjustmentSetup.ConfigurePerTarget));

        var role = ScanDeviceSettings.NormalizeProjectedChannelRole(profile.SelectedCalibrationChannel);
        if (!profile.ChannelProfiles.TryGetValue(role, out var channel))
            throw new ScanPreparationException("The selected calibration channel has no profile.");
        ScanIlluminationState? state = null;
        if (useLighting)
        {
            settings = settings.Normalize();
            var acquisition = profile.AcquisitionSettings ?? ScanFilmAcquisitionSettings.CreateDefault();
            var source = acquisition.WhiteChannelSettings?.Source ?? WhiteLightSource.DedicatedLed;
            if (!ScanPreparationService.TryValidateChannelMapping([role], settings.ChannelRoles, source, out var missing, out _))
                throw new ScanPreparationException($"Check the scanner LED mapping for {missing ?? role}.");
            var projected = ScanPreparationService.ProjectLighting(acquisition, settings, profile.ChannelProfiles.GetValueOrDefault("White"));
            var index = Array.IndexOf(settings.ChannelRoles.ToArray(), role);
            state = ScanIlluminationService.BuildChannelState(projected, role, (byte)(index < 0 ? 4 : index));
        }
        return (role, channel.RoiSettings, new(channel.Parameters, state, ScanAdjustmentSetup.ConfigurePerTarget));
    }

    public static ScanAutofocusRequest BuildFocusRequest(ScanDeviceSettings settings, ScanCalibrationRoiSettings roi,
        ScanAutofocusPresetDefinition preset, ScanFocusMotorMapping? mapping = null)
    {
        if (mapping is null)
        {
            settings = settings.Normalize();
            var validation = settings.ValidateMappings();
            if (!validation.IsValid)
                throw new ScanPreparationException($"Invalid device mappings ({validation.Error}).");
            mapping = settings.FocusMotorMapping!;
        }
        var mechanics = settings.GetMotorSettings(mapping.LeftMotorId);
        if (mechanics != settings.GetMotorSettings(mapping.RightMotorId))
            throw new ScanPreparationException("Both focus motors must have matching mechanical settings.");
        var resolved = ScanAutofocusPresetResolver.Resolve(preset, mechanics);
        return new ScanAutofocusRequest(preset.SampleRows, resolved.TiltProbeSteps, resolved.ZProbeSteps,
            preset.MotorIntervalNs, preset.MaxTiltIterations, preset.MaxZIterations, roi, mapping);
    }

    public Task<ScanAutofocusResult> AutoFocusAsync(IScanSessionService session, ScanAutofocusRequest request,
        ScanAdjustmentSource source, Action<string>? onStatus, Action<byte[], int, string>? onFrame, CancellationToken ct)
    {
        ValidateRoi(ScanFocusRoi.TryCreate(request.RoiSettings, decoder.GetDecodedPixelsPerLine()).Issues);
        if (request.SampleRows > session.SingleTransferMaxRows)
            throw new InvalidOperationException($"Autofocus requires {request.SampleRows} rows per transfer. The device supports {session.SingleTransferMaxRows}.");
        return RunWithCaptureSourceAsync(session, source,
            () => focus.AutoFocusAsync(session, request, onStatus, onFrame, ct), ct);
    }

    public Task<T> RunWithCaptureSourceAsync<T>(IScanSessionService session, ScanAdjustmentSource source,
        Func<Task<T>> capture, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (source.Parameters is null && source.Illumination is null && source.Setup == ScanAdjustmentSetup.SelectedSource)
            return capture();
        return RunPreparedAsync(session, source, isCalibration: false, (_, _) => capture(), ct);
    }

    public Task<ScanAutoCalibrationCandidateResult> CalibrateAsync(IScanSessionService session, ScanCalibrationMode mode,
        ScanCalibrationRoiSettings roi, ScanAdjustmentSource source, Func<ScanCalibrationPrompt, Task<bool>> confirmTarget,
        Action<string>? onStatus, Action<byte[], int, string, ScanParameterSnapshot>? onFrame, CancellationToken ct)
    {
        ValidateRoi(ScanAdcCalibrationRoi.TryCreate(roi, decoder.GetDecodedPixelsPerLine()).Issues);
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        return RunPreparedAsync(session, source, isCalibration: true, async (working, prepareStage) =>
        {
            var confirmed = 0;
            async Task<bool> ConfirmAsync(ScanCalibrationPrompt prompt)
            {
                ct.ThrowIfCancellationRequested();
                if (!await confirmTarget(prompt))
                    return false;
                if (source.Setup == ScanAdjustmentSetup.ConfigurePerTarget)
                    await prepareStage(confirmed == 0 && mode != ScanCalibrationMode.White);
                confirmed++;
                return true;
            }

            var applied = working;
            void OnApplied(ScanParameterSnapshot snapshot) => applied = snapshot;
            Action<byte[], int, string>? frame = onFrame is null ? null : (data, rows, phase) => onFrame(data, rows, phase, applied);
            var result = await (mode switch
            {
                ScanCalibrationMode.Black => calibration.AutoBlackAdjustCandidateAsync(session, working, roi, ConfirmAsync, onStatus, OnApplied, frame, ct),
                ScanCalibrationMode.White => calibration.AutoWhiteAdjustCandidateAsync(session, working, roi, ConfirmAsync, onStatus, OnApplied, frame, ct),
                _ => calibration.AutoCalibrateCandidateAsync(session, working, roi, ConfirmAsync, onStatus, OnApplied, frame, ct)
            });
            if (source.Setup == ScanAdjustmentSetup.ConfigurePerTarget && confirmed != (mode == ScanCalibrationMode.Auto ? 2 : 1))
                throw new InvalidOperationException("Calibration did not request the required targets.");
            return result with { OriginalSnapshot = working };
        }, ct);
    }

    private static void ValidateRoi(IReadOnlyList<ScanRoiValidationIssue> issues)
    {
        if (issues.Count != 0)
            throw new ScanPreparationException($"Invalid {issues[0].FieldPath} ({issues[0].Code}).");
    }

    public static ScanChannelCalibrationProfile CreateCandidateProfile(ScanParameterSnapshot candidate,
        ScanCalibrationCandidateValidation validation, ScanCalibrationRoiSettings roi, ushort? blackLevel, ushort? whiteLevel)
    {
        if (!validation.IsValid || !ScanDebugValidation.TryNormalizeSnapshot(candidate, out _))
            throw new InvalidOperationException("Calibration candidate failed validation.");
        return new ScanChannelCalibrationProfile(candidate, roi, blackLevel, whiteLevel);
    }

    /// <summary>Build an independent draft. The draft also updates the selected white source,
    /// preserving the calibration of the inactive source and every other channel.</summary>
    public static ScanFilmProfileDraft CreateCalibratedDraft(ScanFilmParameterProfileSet document,
        ScanAutoCalibrationCandidateResult result)
    {
        var role = ScanDeviceSettings.NormalizeProjectedChannelRole(document.SelectedCalibrationChannel);
        if (!document.ChannelProfiles.TryGetValue(role, out var channel))
            throw new ScanPreparationException("The selected calibration channel has no profile.");
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile>(document.ChannelProfiles, StringComparer.OrdinalIgnoreCase)
        {
            [role] = CreateCandidateProfile(result.CandidateSnapshot, result.Validation,
                channel.RoiSettings, channel.BlackLevel, channel.WhiteLevel)
        };
        return new ScanFilmProfileDraft(document.ProfileName, DateTimeOffset.UtcNow, profiles,
            document.SelectedCalibrationChannel, document.AcquisitionSettings, document.ScanRecipeSettings);
    }

    private async Task<T> RunPreparedAsync<T>(IScanSessionService session, ScanAdjustmentSource source, bool isCalibration,
        Func<ScanParameterSnapshot, Func<bool, Task>, Task<T>> operation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var original = await parameters.LoadAsync(session, ct);
        var originalLight = await illumination.GetStateAsync(session, ct);
        var perTarget = source.Setup == ScanAdjustmentSetup.ConfigurePerTarget;
        if (perTarget && (!ScanDebugValidation.TryNormalizeSnapshot(original, out _)
            || !ScanIlluminationValidator.ValidateState(originalLight, "illumination").IsValid))
            throw new InvalidOperationException("The current scanner settings cannot be safely restored.");
        var working = (source.Parameters ?? original) with { SysClockKhz = original.SysClockKhz };
        var started = false;

        async Task PrepareStageAsync(bool dark)
        {
            ct.ThrowIfCancellationRequested();
            var first = !started;
            started = true;
            if (!perTarget && source.Parameters is not null)
                await parameters.ApplyAsync(session, working, ct);
            if (dark)
                await illumination.TurnOffAsync(session, ct);
            else if (source.Illumination is not null || !first)
                await illumination.ApplyStateWithSafeTransitionAsync(session, source.Illumination ?? originalLight, ct);
            // The white stage must retain the black stage's ADC adjustments.
            if (perTarget && first && working != original)
                await parameters.ApplyAsync(session, working, ct);
        }

        Exception? primaryFailure = null;
        try
        {
            if (!isCalibration || !perTarget)
                await PrepareStageAsync(false);
            return await operation(working, PrepareStageAsync);
        }
        catch (Exception ex)
        {
            primaryFailure = ex;
            throw;
        }
        finally
        {
            if (started)
            {
                var failures = new List<Exception>();
                if (!isCalibration || perTarget)
                {
                    try { await illumination.TurnOffAsync(session, CancellationToken.None); }
                    catch (Exception ex) { failures.Add(ex); }
                }
                try { await parameters.ApplyAsync(session, original, CancellationToken.None); }
                catch (Exception ex) { failures.Add(ex); }
                try { await illumination.RestoreStateAsync(session, originalLight, CancellationToken.None); }
                catch (Exception ex) { failures.Add(ex); }
                if (failures.Count != 0)
                {
                    if (primaryFailure is not null)
                        failures.Insert(0, primaryFailure);
                    throw new AggregateException("Could not fully restore scanner parameters and illumination.", failures);
                }
            }
        }
    }
}
