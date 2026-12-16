using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

internal sealed class ScannerCommands(IServiceProvider services, IPrismLogger log)
{
    public async Task<object> ExecuteAsync(CliOptions options, LocalSettingsSnapshot settings, CancellationToken ct)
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
            AdjustmentCommands.CheckConfirmation(options.Confirmed, options.Json);

        var transfer = services.GetRequiredService<IScanTransferSettingsService>();
        var device = services.GetRequiredService<IScanDeviceSettingsService>();
        var color = services.GetRequiredService<IScanColorManagementSettingsService>();
        try
        {
            await transfer.InitializeAsync(ct);
            await device.InitializeAsync();
            if (options.Command == "scan")
            {
                await color.InitializeAsync(ct);
                if (options.Format == "dng")
                    await services.GetRequiredService<IScanDngGeometrySettingsService>().InitializeAsync();
            }
            settings.ThrowIfReadFailed();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(5, $"Invalid scanner settings: {ex.Message}", inner: ex);
        }

        ct.ThrowIfCancellationRequested();
        if (options.Command != "scan")
        {
            return await WithScannerAsync(async (session, token) =>
            {
                if (options.Command == "device info")
                    return new { session.Targets, session.SingleTransferMaxRows,
                        parameters = await services.GetRequiredService<IScanParameterService>().LoadAsync(session, token) };
                if (options.Command == "device status")
                    return new { session.IsConnected, session.Targets, illumination = await session.GetIlluminationStateAsync(token),
                        motors = await session.GetMotionStateAsync(token) };
                return await AdjustmentCommands.RunAsync(options.Command, services, session, profile, options.Confirmed, token);
            }, ct);
        }

        var acquisition = profile!.AcquisitionSettings!;
        var assignment = acquisition.AcquisitionChannelAssignment!;
        if (options.Channels != null)
        {
            var slots = options.Channels.Concat(Enumerable.Repeat("Unused", 4)).Take(5).ToArray();
            assignment = ScanPreparationService.ProjectAssignment(slots, assignment.Roles, assignment.ReversedFlags);
        }
        var selectedProfile = profile with
        {
            AcquisitionSettings = acquisition with
            {
                Rows = options.Rows ?? acquisition.Rows,
                AcquisitionChannelAssignment = assignment
            }
        };
        var selection = ScanPreparationService.ResolveProfile(selectedProfile, device.Settings, color.Settings);
        var roles = selection.ChannelAssignment.Roles.Where(ScanChannelRoleHelper.IsActiveRole).ToArray();
        if (options.Format == "png" && !new[] { "Red", "Green", "Blue" }.All(roles.Contains))
            throw new CliException(5, "PNG export requires Red, Green and Blue channels.");

        if (options.DryRun)
        {
            var preview = ScanPreparationService.Prepare(selection, transfer.Settings);
            var request = preview.Request;
            return new
            {
                dryRun = true,
                preview.ProfileName,
                options.Format,
                request.Rows,
                channels = request.PassChannelRoles.Where(ScanChannelRoleHelper.IsActiveRole),
                request.SysClockKhz,
                request.ScanMotorId,
                request.MotorIntervalNs,
                request.AlternateMotorDirection,
                request.LinePitchInput!.TargetLinePitchMicrometers,
                preview.LinePitchPlan.Issues,
                preview.RequiresLiveClockVerification,
                estimatedRawBytes = (long)request.Rows * ScanDebugConstants.BytesPerLine * roles.Length
            };
        }

        var output = services.GetRequiredService<IScanImageOutputService>();
        using var files = ScanOutput.Begin(options.Output!, options.Format, log);
        var capture = await WithScannerAsync(async (session, token) =>
        {
            var parameters = services.GetRequiredService<IScanParameterService>();
            var plan = ScanPreparationService.Prepare(selection, transfer.Settings,
                await parameters.LoadAsync(session, token), session.SingleTransferMaxRows);
            ScanPreparationService.VerifyClock(plan.Request, await parameters.LoadAsync(session, token));
            var started = DateTimeOffset.Now;
            var result = await services.GetRequiredService<IScanWorkflowService>().ExecuteAsync(session,
                plan.Request, token, onProgress: progress => log.TryLog(PrismLogLevel.Info, "Scan",
                    $"{progress.CurrentPass}/{progress.TotalPasses} {progress.ChannelRole} {progress.Stage}"));
            return (plan, result, started);
        }, ct);
        return await files.PublishAsync(capture.plan, capture.result, capture.started, output, ct);
    }

    private async Task<ScanFilmProfileDocumentParseResult> ReadProfileAsync(string path, CancellationToken ct)
    {
        try
        {
            var json = await File.ReadAllTextAsync(path, ct);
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
