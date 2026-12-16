using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

internal static class AdjustmentCommands
{
    internal static void CheckConfirmation(bool confirmed, bool json)
    {
        if (!confirmed)
            throw new CliException(8, "Calibration requires --yes and confirmation of each physical target.");
        if (json || Console.IsInputRedirected || Console.IsOutputRedirected || Console.IsErrorRedirected)
            throw new CliException(8, "Calibration requires an interactive terminal without --json or redirected streams.");
    }

    public static Task<object> RunAsync(string command, IServiceProvider services, IScanSessionService session,
        ScanFilmParameterProfileSet? profile, bool confirmed, CancellationToken ct)
    {
        if (command.StartsWith("calibrate ", StringComparison.Ordinal))
            CheckConfirmation(confirmed, json: false);
        return ExecuteAsync(command, services, session, profile, Console.In, Console.Error, ct);
    }

    internal static async Task<object> ExecuteAsync(string command, IServiceProvider services, IScanSessionService session,
        ScanFilmParameterProfileSet? profile, TextReader input, TextWriter prompts, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var focus = command == "focus auto";
        if (focus && profile is null)
            throw new CliException(2, "focus auto requires --profile.");
        if (!focus && command is not ("calibrate black" or "calibrate white" or "calibrate auto"))
            throw new CliException(2, $"Unknown adjustment command '{command}'.");

        var settings = services.GetRequiredService<IScanDeviceSettingsService>().Settings.Normalize();
        var role = profile is null ? null : ScanDeviceSettings.NormalizeProjectedChannelRole(profile.SelectedCalibrationChannel);
        ScanChannelCalibrationProfile? channel = null;
        ScanIlluminationState? lighting = null;
        if (profile is not null)
        {
            if (!profile.ChannelProfiles.TryGetValue(role!, out channel))
                throw new CliException(5, "The selected calibration channel has no profile.");
            if (command != "calibrate black")
                lighting = BuildLighting(profile, settings, role!);
        }

        var roi = channel?.RoiSettings ?? ScanCalibrationRoiSettings.CreateDefault();
        var width = services.GetRequiredService<IScanImageDecoder>().GetDecodedPixelsPerLine();
        var issues = focus ? ScanFocusRoi.TryCreate(roi, width).Issues : ScanAdcCalibrationRoi.TryCreate(roi, width).Issues;
        if (issues.Count != 0)
            throw new CliException(5, $"Invalid {issues[0].FieldPath} ({issues[0].Code}).");
        var focusRequest = focus ? BuildFocusRequest(settings, roi, session.SingleTransferMaxRows) : null;

        var parameters = services.GetRequiredService<IScanParameterService>();
        var illumination = services.GetRequiredService<IScanIlluminationService>();
        var logger = services.GetService<IPrismLogger>();
        var original = await parameters.LoadAsync(session, ct);
        var originalLight = await illumination.GetStateAsync(session, ct);
        if (!ScanDebugValidation.TryNormalizeSnapshot(original, out _)
            || !ScanIlluminationValidator.ValidateState(originalLight, "illumination").IsValid)
            throw new CliException(6, "The current scanner settings cannot be safely restored.");
        var working = (channel?.Parameters ?? original) with { SysClockKhz = original.SysClockKhz };
        var started = false;
        void Report(string status) => logger.TryLog(PrismLogLevel.Debug, focus ? "Scan.Autofocus" : "Scan.Calibration", status);

        async Task PrepareStageAsync(bool dark)
        {
            ct.ThrowIfCancellationRequested();
            var first = !started;
            started = true;
            if (dark)
                await illumination.TurnOffAsync(session, ct);
            else if (lighting is not null || !first)
                await illumination.ApplyStateWithSafeTransitionAsync(session, lighting ?? originalLight, ct);
            // The white phase of auto calibration must keep the black phase's ADC adjustments.
            if (first && working != original)
                await parameters.ApplyAsync(session, working, ct);
        }

        async Task<bool> ConfirmStageAsync(ScanCalibrationPrompt prompt)
        {
            ct.ThrowIfCancellationRequested();
            await prompts.WriteLineAsync($"{prompt.Title}. {prompt.Content}");
            await prompts.WriteAsync("Target ready? [y/N] ");
            await prompts.FlushAsync(ct);
            // Console.In may implement asynchronous reads synchronously. Keep cancellation responsive.
            var answer = (await Task.Run(input.ReadLine, ct).WaitAsync(ct))?.Trim();
            if (!string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase))
                throw new CliException(8, $"{prompt.Title} was not confirmed.");
            await PrepareStageAsync(dark: !started && command != "calibrate white");
            return true;
        }

        Exception? primaryFailure = null;
        try
        {
            if (focusRequest is not null)
            {
                var autofocus = services.GetRequiredService<IScanAutoFocusService>();
                await PrepareStageAsync(dark: false);
                var result = await autofocus.AutoFocusAsync(session, focusRequest, Report, null, ct);
                return new { channel = role, preset = nameof(ScanAutofocusPresetKind.Standard), result };
            }

            var calibration = services.GetRequiredService<IScanAutoCalibrationService>();
            var candidate = await (command switch
            {
                "calibrate black" => calibration.AutoBlackAdjustCandidateAsync(session, working, roi, ConfirmStageAsync, Report, null, null, ct),
                "calibrate white" => calibration.AutoWhiteAdjustCandidateAsync(session, working, roi, ConfirmStageAsync, Report, null, null, ct),
                _ => calibration.AutoCalibrateCandidateAsync(session, working, roi, ConfirmStageAsync, Report, null, null, ct)
            });
            if (!candidate.Validation.IsValid)
                throw new CliException(6, "Calibration candidate failed validation.", candidate.Validation.Issues);
            return new
            {
                channel = role, saved = false, candidate = candidate.CandidateSnapshot,
                candidate.BeforeMetrics, candidate.AfterMetrics, candidate.Validation.Issues
            };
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
                try { await illumination.TurnOffAsync(session, CancellationToken.None); }
                catch (Exception ex) { failures.Add(ex); }
                try { await parameters.ApplyAsync(session, original, CancellationToken.None); }
                catch (Exception ex) { failures.Add(ex); }
                try { await illumination.RestoreStateAsync(session, originalLight, CancellationToken.None); }
                catch (Exception ex) { failures.Add(ex); }
                if (failures.Count != 0)
                {
                    if (primaryFailure is not null)
                        failures.Insert(0, primaryFailure);
                    throw new CliException(6, "Could not fully restore scanner parameters and illumination.",
                        inner: new AggregateException(failures));
                }
            }
        }
    }

    private static ScanIlluminationState BuildLighting(ScanFilmParameterProfileSet profile, ScanDeviceSettings settings, string role)
    {
        var acquisition = profile.AcquisitionSettings ?? ScanFilmAcquisitionSettings.CreateDefault();
        var source = acquisition.WhiteChannelSettings?.Source ?? WhiteLightSource.DedicatedLed;
        if (!ScanPreparationService.TryValidateChannelMapping([role], settings.ChannelRoles, source, out var missing, out _))
            throw new CliException(5, $"Check the scanner LED mapping for {missing ?? role}.");
        var projected = ScanPreparationService.ProjectLighting(acquisition, settings, profile.ChannelProfiles.GetValueOrDefault("White"));
        var index = Array.IndexOf(settings.ChannelRoles.ToArray(), role);
        return ScanIlluminationService.BuildChannelState(projected, role, (byte)(index < 0 ? 4 : index));
    }

    private static ScanAutofocusRequest BuildFocusRequest(ScanDeviceSettings settings, ScanCalibrationRoiSettings roi, int maxRows)
    {
        var validation = settings.ValidateMappings();
        if (!validation.IsValid)
            throw new CliException(5, $"Invalid device mappings ({validation.Error}).");
        var mapping = settings.FocusMotorMapping!;
        var mechanics = settings.GetMotorSettings(mapping.LeftMotorId);
        if (mechanics != settings.GetMotorSettings(mapping.RightMotorId))
            throw new CliException(5, "Both focus motors must have matching mechanical settings.");
        var preset = ScanAutofocusPresetCatalog.Get(ScanAutofocusPresetKind.Standard);
        if (preset.SampleRows > maxRows)
            throw new CliException(6, $"Autofocus requires {preset.SampleRows} rows per transfer. The device supports {maxRows}.");
        var resolved = ScanAutofocusPresetResolver.Resolve(preset, mechanics);
        return new ScanAutofocusRequest(preset.SampleRows, resolved.TiltProbeSteps, resolved.ZProbeSteps,
            preset.MotorIntervalNs, preset.MaxTiltIterations, preset.MaxZIterations, roi, mapping);
    }
}
