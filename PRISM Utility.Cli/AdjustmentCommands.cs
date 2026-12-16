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
        ScanFilmParameterProfileSet? profile, bool confirmed, CancellationToken ct, string? saveProfile = null)
    {
        if (command.StartsWith("calibrate ", StringComparison.Ordinal))
            CheckConfirmation(confirmed, json: false);
        return ExecuteAsync(command, services, session, profile, Console.In, Console.Error, ct, saveProfile);
    }

    internal static async Task<object> ExecuteAsync(string command, IServiceProvider services, IScanSessionService session,
        ScanFilmParameterProfileSet? profile, TextReader input, TextWriter prompts, CancellationToken ct, string? saveProfile = null)
    {
        ct.ThrowIfCancellationRequested();
        var focus = command == "focus auto";
        if (focus && profile is null)
            throw new CliException(2, "focus auto requires --profile.");
        if (!focus && command is not ("calibrate black" or "calibrate white" or "calibrate auto"))
            throw new CliException(2, $"Unknown adjustment command '{command}'.");

        if (saveProfile is not null && (focus || profile is null))
            throw new CliException(2, "--save-profile requires a calibration command and --profile.");

        var settings = services.GetRequiredService<IScanDeviceSettingsService>().Settings.Normalize();
        var adjustments = services.GetRequiredService<IScanAdjustmentService>();
        var (role, roi, source) = ScanAdjustmentService.ResolveProfile(profile, settings, useLighting: command != "calibrate black");
        var logger = services.GetService<IPrismLogger>();
        void Report(string status) => logger.TryLog(PrismLogLevel.Debug, focus ? "Scan.Autofocus" : "Scan.Calibration", status);

        if (focus)
        {
            var preset = ScanAutofocusPresetCatalog.Get(ScanAutofocusPresetKind.Standard);
            var request = ScanAdjustmentService.BuildFocusRequest(settings, roi, preset);
            var result = await adjustments.AutoFocusAsync(session, request, source, Report, null, ct);
            return new { channel = role, preset = nameof(ScanAutofocusPresetKind.Standard), result };
        }

        async Task<bool> ConfirmStageAsync(ScanCalibrationPrompt prompt)
        {
            await prompts.WriteLineAsync($"{prompt.Title}. {prompt.Content}");
            if (!await ConfirmAsync("Target ready?", input, prompts, ct))
                throw new CliException(8, $"{prompt.Title} was not confirmed.");
            return true;
        }

        var mode = command switch
        {
            "calibrate black" => ScanCalibrationMode.Black,
            "calibrate white" => ScanCalibrationMode.White,
            _ => ScanCalibrationMode.Auto
        };
        var candidate = await adjustments.CalibrateAsync(session, mode, roi, source, ConfirmStageAsync, Report, null, ct);
        if (!candidate.Validation.IsValid || !ScanDebugValidation.TryNormalizeSnapshot(candidate.CandidateSnapshot, out _))
            throw new CliException(6, "Calibration candidate failed validation.", candidate.Validation.Issues);
        var savedProfile = saveProfile is null ? null
            : await SaveProfileAsync(services, profile!, candidate, saveProfile, input, prompts, ct);
        return new
        {
            channel = role, saved = savedProfile is not null, savedProfile, candidate = candidate.CandidateSnapshot,
            candidate.BeforeMetrics, candidate.AfterMetrics, candidate.Validation.Issues
        };
    }

    private static async Task<string> SaveProfileAsync(IServiceProvider services, ScanFilmParameterProfileSet profile,
        ScanAutoCalibrationCandidateResult candidate, string destination, TextReader input, TextWriter prompts, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var documents = services.GetRequiredService<IScanFilmProfileDocumentService>();
        var updated = documents.Build(ScanAdjustmentService.CreateCalibratedDraft(profile, candidate));
        if (!updated.CanApply)
            throw new CliException(5, "The calibrated profile failed validation.", updated.Validation.Issues);
        var path = Path.GetFullPath(destination);
        await prompts.WriteLineAsync($"Channel {profile.SelectedCalibrationChannel}. Candidate: {candidate.CandidateSnapshot}");
        await prompts.WriteLineAsync($"Before: {candidate.BeforeMetrics}. After: {candidate.AfterMetrics}.");
        if (!await ConfirmAsync($"Save this calibration to a new profile '{path}'?", input, prompts, ct))
            throw new CliException(8, "Saving the calibration was not confirmed.");
        try
        {
            var files = services.GetRequiredService<ScanFilmProfileFileService>();
            await files.WriteJsonAsync(path, documents.Serialize(updated.Document!), ct);
            return path;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(7, $"Failed to save profile '{path}': {ex.Message}", inner: ex);
        }
    }

    private static async Task<bool> ConfirmAsync(string question, TextReader input, TextWriter prompts, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await prompts.WriteAsync($"{question} [y/N] ");
        await prompts.FlushAsync(ct);
        // Console.In may implement asynchronous reads synchronously. Keep cancellation responsive.
        var answer = (await Task.Run(input.ReadLine, ct).WaitAsync(ct))?.Trim();
        return string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase)
            || string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase);
    }
}
