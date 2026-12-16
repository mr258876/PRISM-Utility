using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

internal sealed partial class ScannerCommands(IServiceProvider services, IPrismLogger log)
{
    public async Task<object> ExecuteAsync(CliOptions options, LocalSettingsSnapshot settings, CancellationToken ct, ScanBatch? batch = null)
    {
        if (options.Command == "device list")
        {
            var usb = services.GetRequiredService<IUsbService>();
            try
            {
                await usb.RefreshDevicesOrThrowAsync(ct);
            }
            catch (IOException ex)
            {
                throw new CliException(6, ex.Message, inner: ex);
            }
            var devices = usb.GetDevices().Where(d =>
                (d.Vid == ScanDebugConstants.BulkInVid && d.Pid == ScanDebugConstants.BulkInPid) ||
                (d.Vid == ScanDebugConstants.BulkOutVid && d.Pid == ScanDebugConstants.BulkOutPid)).ToArray();
            return new { devices, scannerPresent = services.GetRequiredService<IScannerDeviceSessionManager>().Targets.IsDevicesPresent };
        }

        var parsed = options.Profile == null ? null : await ReadProfileAsync(options.Profile, ct);
        var profile = parsed?.Document;
        if (options.Command is "profile validate" or "profile info")
        {
            return new
            {
                valid = true,
                profile!.ProfileName,
                profile.SchemaVersion,
                channels = profile.ChannelProfiles.Keys,
                parsed!.Validation.Issues,
                profile = options.Command == "profile info" ? profile : null
            };
        }
        if (options.Command.StartsWith("calibrate ", StringComparison.Ordinal))
        {
            if (options.SaveProfile is { } destination)
            {
                var path = Path.GetFullPath(destination);
                if (Path.Exists(path) || !Directory.Exists(Path.GetDirectoryName(path)))
                    throw new CliException(7, "--save-profile requires a new file in an existing directory.");
            }
            AdjustmentCommands.CheckConfirmation(options.Confirmed, options.Json);
        }

        var transfer = services.GetRequiredService<IScanTransferSettingsService>();
        var device = services.GetRequiredService<IScanDeviceSettingsService>();
        var color = services.GetRequiredService<IScanColorManagementSettingsService>();
        try
        {
            await transfer.InitializeAsync(ct);
            await device.InitializeAsync();
            if (options.Command is "scan" or "capture trial" or "batch")
                await color.InitializeAsync(ct);
            if (options.Format == "dng" || batch?.Jobs.Any(job => job.Format == "dng") == true)
                await services.GetRequiredService<IScanDngGeometrySettingsService>().InitializeAsync();
            settings.ThrowIfReadFailed();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(5, $"Invalid scanner settings: {ex.Message}", inner: ex);
        }

        ct.ThrowIfCancellationRequested();
        if (batch != null)
            return await RunBatchAsync(batch, options, device.Settings, color.Settings, transfer.Settings, ct);
        if (options.Command is "capture single" or "capture continuous")
            return await CaptureFramesAsync(options, ct);
        if (options.Engineering is { } engineering)
            return await WithScannerAsync((session, token) => engineering.ExecuteAsync(services, session, token), ct);

        if (options.Command is not ("scan" or "capture trial"))
        {
            return await WithScannerAsync(async (session, token) =>
            {
                if (options.Command == "device info")
                    return new { session.Targets, session.SingleTransferMaxRows,
                        parameters = await services.GetRequiredService<IScanParameterService>().LoadAsync(session, token) };
                if (options.Command == "device status")
                    return new { session.IsConnected, session.Targets, illumination = await session.GetIlluminationStateAsync(token),
                        motors = await session.GetMotionStateAsync(token) };
                return await AdjustmentCommands.RunAsync(options.Command, services, session, profile, options.Confirmed, token, options.SaveProfile);
            }, ct);
        }

        var job = CreateJob(profile!, new ScanBatch.Job(options.Profile!, options.Format, options.Rows,
            options.Channels, Trial: options.IsTrial), device.Settings, color.Settings);
        if (options.DryRun)
            return Preview(job, transfer.Settings);

        using var files = ScanOutput.Begin(options.Output!, options.Format, log);
        var capture = await WithScannerAsync((session, token) =>
            AcquireAsync(job, transfer.Settings, session, restoreParameters: job.Trial, token), ct);
        return await files.PublishAsync(capture.Plan, capture.Result, capture.Started,
            services.GetRequiredService<IScanImageOutputService>(), ct);
    }

    private async Task<ScanFilmProfileDocumentParseResult> ReadProfileAsync(string path, CancellationToken ct)
    {
        try
        {
            var json = await services.GetRequiredService<ScanFilmProfileFileService>().ReadJsonAsync(path, ct);
            var parsed = services.GetRequiredService<IScanFilmProfileDocumentService>().Parse(json);
            if (!parsed.CanApply)
            {
                var issues = parsed.Validation.Issues;
                var summary = string.Join(", ", issues.Select(issue => $"{issue.FieldPath} ({issue.Code})"));
                throw new CliException(5, $"Invalid film profile: {summary}", issues);
            }
            return parsed;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or CliException))
        {
            throw new CliException(5, $"Failed to read profile '{path}': {ex.Message}", inner: ex);
        }
    }

    private async Task<T> WithScannerAsync<T>(Func<IScanSessionService, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        var coordinator = services.GetRequiredService<IScanWorkflowSessionCoordinator>();
        var manager = services.GetRequiredService<IScannerDeviceSessionManager>();
        try
        {
            ct.ThrowIfCancellationRequested();
            var connection = await coordinator.ConnectAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!connection.Success)
                throw new CliException(connection.Message switch
                {
                    ScannerProcessLock.BusyMessage => 4,
                    _ when manager.Snapshot.Fault?.Code == ScannerSessionFaultCode.DeviceDisconnected => 3,
                    _ => 6
                }, connection.Message);

            return await coordinator.RunConnectedSessionStateAsync(ScannerSessionState.Running, action,
                ct, waitForAvailability: false);
        }
        catch (Exception ex) when (ex is not (CliException or ScanPreparationException or OperationCanceledException))
        {
            // Workflow and adjustment services aggregate cleanup failures with
            // the original cancellation. Do not hide a failed restoration.
            if (ex is not AggregateException)
                ct.ThrowIfCancellationRequested();
            throw new CliException(6, $"Scanner operation failed: {ex.Message}", inner: ex);
        }
        finally
        {
            // The manager has its own bounded cleanup timeout, independent of Ctrl+C.
            var shutdown = await manager.ShutdownAsync(CancellationToken.None);
            if (!shutdown.Success)
                log.TryLog(PrismLogLevel.Critical, "Scanner", shutdown.Message);
        }
    }
}
