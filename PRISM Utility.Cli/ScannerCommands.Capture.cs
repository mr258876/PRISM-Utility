using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

internal sealed partial class ScannerCommands
{
    private sealed record Job(ScanProfileSelection Selection, string Format, int Repeat, bool Trial);
    private sealed record Capture(PreparedScan Plan, ScanWorkflowResult Result, DateTimeOffset Started);

    private static Job CreateJob(ScanFilmParameterProfileSet profile, ScanBatch.Job options,
        ScanDeviceSettings device, ScanColorManagementOptions color)
    {
        var acquisition = profile.AcquisitionSettings!;
        var assignment = acquisition.AcquisitionChannelAssignment!;
        if (options.Channels != null)
        {
            var slots = options.Channels.Concat(Enumerable.Repeat("Unused", 4)).Take(5).ToArray();
            assignment = ScanPreparationService.ProjectAssignment(slots, assignment.Roles, assignment.ReversedFlags);
        }

        var selected = profile with
        {
            AcquisitionSettings = acquisition with
            {
                Rows = options.Rows ?? acquisition.Rows,
                AcquisitionChannelAssignment = assignment
            }
        };
        var selection = ScanPreparationService.ResolveProfile(selected, device, color);
        if (options.Format == "png" && !ScanChannelRoleHelper.HasRgbChannels(selection.ChannelAssignment.Roles))
            throw new ScanPreparationException("PNG export requires Red, Green and Blue channels.");
        return new Job(selection, options.Format, options.Repeat, options.Trial);
    }

    private static object Preview(Job job, ScanBulkInTransferOptions transfer)
    {
        var plan = ScanPreparationService.Prepare(job.Selection, transfer, enableMotorTransport: !job.Trial);
        var request = plan.Request;
        var channels = request.PassChannelRoles.Where(ScanChannelRoleHelper.IsActiveRole).ToArray();
        return new
        {
            dryRun = true, plan.ProfileName, job.Format, job.Repeat, job.Trial,
            request.Rows, channels, request.SysClockKhz, request.EnableMotorTransport,
            request.ScanMotorId, request.MotorIntervalNs, request.AlternateMotorDirection,
            targetLinePitchMicrometers = request.LinePitchInput?.TargetLinePitchMicrometers,
            plan.LinePitchPlan.Issues, plan.RequiresLiveClockVerification,
            estimatedRawBytes = (long)request.Rows * ScanDebugConstants.BytesPerLine * channels.Length
        };
    }

    private async Task<Capture> AcquireAsync(Job job, ScanBulkInTransferOptions transfer, IScanSessionService session,
        bool restoreParameters, CancellationToken ct)
    {
        await ScanCaptureService.EnsureMotorsIdleAsync(session, ct);
        var parameters = services.GetRequiredService<IScanParameterService>();
        var original = await parameters.LoadAsync(session, ct);
        if (restoreParameters && !ScanDebugValidation.TryNormalizeSnapshot(original, out _))
            throw new CliException(6, "The current scanner settings cannot be restored.");
        var plan = ScanPreparationService.Prepare(job.Selection, transfer, original, session.SingleTransferMaxRows,
            enableMotorTransport: !job.Trial);
        ScanPreparationService.VerifyClock(plan.Request, await parameters.LoadAsync(session, ct));
        var started = DateTimeOffset.Now;
        Exception? acquisitionFailure = null;
        try
        {
            var result = await services.GetRequiredService<IScanWorkflowService>().ExecuteAsync(session,
                plan.Request, ct, onProgress: progress => log.TryLog(PrismLogLevel.Info, "Scan",
                    $"{progress.CurrentPass}/{progress.TotalPasses} {progress.ChannelRole} {progress.Stage}"));
            return new Capture(plan, result, started);
        }
        catch (Exception ex)
        {
            acquisitionFailure = ex;
            throw;
        }
        finally
        {
            if (restoreParameters)
            {
                try
                {
                    await parameters.ApplyAsync(session, original, CancellationToken.None);
                }
                catch (Exception restoreFailure)
                {
                    var failure = acquisitionFailure == null ? restoreFailure
                        : new AggregateException(acquisitionFailure, restoreFailure);
                    var message = $"Failed to restore CCD parameters: {failure.Message}";
                    log.TryLog(PrismLogLevel.Critical, "Scan", message, failure);
                    throw new CliException(6, message, inner: failure);
                }
            }
        }
    }

    private async Task<object> RunBatchAsync(ScanBatch batch, CliOptions options, ScanDeviceSettings device,
        ScanColorManagementOptions color, ScanBulkInTransferOptions transfer, CancellationToken ct)
    {
        // Resolve every input before opening USB. Repeated jobs use the same in-memory
        // profile even if another application replaces the file mid-run.
        var jobs = new List<Job>();
        var profiles = new Dictionary<string, ScanFilmParameterProfileSet>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in batch.Jobs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!profiles.TryGetValue(row.Profile, out var profile))
                    profiles[row.Profile] = profile = (await ReadProfileAsync(row.Profile, ct)).Document!;
                jobs.Add(CreateJob(profile, row, device, color));
            }
            catch (Exception ex) when (ex is CliException or ScanPreparationException)
            {
                throw new CliException(5, $"Batch job {jobs.Count + 1}: {ex.Message}", (ex as CliException)?.Details, ex);
            }
        }

        var totalCaptures = jobs.Sum(job => job.Repeat);
        if (options.DryRun)
        {
            var previews = new List<object>();
            foreach (var job in jobs)
            {
                ct.ThrowIfCancellationRequested();
                try { previews.Add(Preview(job, transfer)); }
                catch (ScanPreparationException ex)
                {
                    throw new CliException(5, $"Batch job {previews.Count + 1}: {ex.Message}", inner: ex);
                }
            }
            return new { dryRun = true, totalCaptures, jobs = previews };
        }

        var output = services.GetRequiredService<IScanImageOutputService>();
        // Reserve the first output and verify DNG support even for a later job.
        using var first = ScanOutput.Begin(options.Output!, jobs[0].Format, log, requireDng: jobs.Any(j => j.Format == "dng"));
        var completed = new List<object>();
        return await WithScannerAsync(async (session, token) =>
        {
            var original = await services.GetRequiredService<IScanParameterService>().LoadAsync(session, token);
            for (var i = 0; i < jobs.Count; ++i)
            {
                token.ThrowIfCancellationRequested();
                var job = jobs[i];
                try { ScanPreparationService.Prepare(job.Selection, transfer, original, session.SingleTransferMaxRows, !job.Trial); }
                catch (ScanPreparationException ex)
                {
                    throw new CliException(5, $"Batch job {i + 1}: {ex.Message}", inner: ex);
                }
            }

            for (var index = 0; index < jobs.Count; index++)
            {
                var job = jobs[index];
                for (var iteration = 1; iteration <= job.Repeat; iteration++)
                {
                    token.ThrowIfCancellationRequested();
                    log.TryLog(PrismLogLevel.Info, "Batch", $"Job {index + 1}, capture {completed.Count + 1}/{totalCaptures}.");
                    try
                    {
                        using var next = completed.Count == 0 ? null : ScanOutput.Begin(options.Output!, job.Format, log);
                        var capture = await AcquireAsync(job, transfer, session, restoreParameters: true, token);
                        var result = await (next ?? first).PublishAsync(capture.Plan, capture.Result, capture.Started, output, token);
                        completed.Add(new { job = index + 1, iteration, result });
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        var code = ex is CliException error ? error.ExitCode : ex is ScanPreparationException ? 5 : 6;
                        throw new CliException(code, $"Batch job {index + 1}, iteration {iteration}: {ex.Message}",
                            new { completed, totalCaptures }, ex);
                    }
                }
            }
            return new { totalCaptures, completed };
        }, ct);
    }

    private async Task<object> CaptureFramesAsync(CliOptions options, CancellationToken ct)
    {
        var frames = options.Count ?? 1;
        var rows = options.Rows!.Value;
        var output = services.GetRequiredService<IScanImageOutputService>();
        using var first = ScanOutput.Begin(options.Output!, options.Format, log);
        return await WithScannerAsync(async (session, token) =>
        {
            var directories = new List<string>();
            await services.GetRequiredService<ScanCaptureService>().CaptureAsync(session, rows, frames,
                async (frame, started, parameters, image, cancellation) =>
                {
                    using var next = frame == 1 ? null : ScanOutput.Begin(options.Output!, options.Format, log);
                    var directory = await (next ?? first).PublishFrameAsync(frame, rows, started, parameters, image,
                        output, cancellation);
                    directories.Add(directory);
                    log.TryLog(PrismLogLevel.Info, "Capture", $"Frame {frame}/{frames} saved to {directory}.");
                }, token);
            return new { frames, rows, options.Format, directories };
        }, ct);
    }
}
