using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

public sealed class ScanWorkflowService : IScanWorkflowService
{
    private readonly IScanParameterService _parameters;
    private readonly IScanIlluminationService _illumination;
    private readonly IScanTransferSettingsService _transferSettings;
    private readonly Action<Action> _queueWorkflowRowsAvailable;
    private readonly IPrismLogger? _logger;

    public ScanWorkflowService(IScanParameterService parameters, IScanIlluminationService illumination, IScanTransferSettingsService transferSettings, IPrismLogger? logger = null)
        : this(
            parameters,
            illumination,
            transferSettings,
            static workItem => ThreadPool.UnsafeQueueUserWorkItem(static state => ((Action)state!).Invoke(), workItem),
            logger)
    {
    }

    internal ScanWorkflowService(
        IScanParameterService parameters,
        IScanIlluminationService illumination,
        IScanTransferSettingsService transferSettings,
        Action<Action> queueWorkflowRowsAvailable,
        IPrismLogger? logger = null)
    {
        _parameters = parameters;
        _illumination = illumination;
        _transferSettings = transferSettings;
        _queueWorkflowRowsAvailable = queueWorkflowRowsAvailable;
        _logger = logger;
    }

    public Task<ScanWorkflowResult> ExecuteAsync(
        IScanSessionService session,
        ScanWorkflowRequest request,
        CancellationToken ct,
        Action<ScanWorkflowProgress>? onProgress = null,
        Action<string>? onStatus = null,
        Action<string>? onDiagnostic = null,
        Action<int, int>? onByteProgress = null,
        ScanWorkflowRowsAvailableHandler? onRowsAvailable = null)
    {
        var captureId = Guid.NewGuid();
        return ScanOperationLog.RunAsync(_logger, "Scan.Workflow", "Scan workflow",
            () => ExecuteCoreAsync(session, request, captureId, ct, onProgress, onStatus, onDiagnostic, onByteProgress, onRowsAvailable),
            captureId.ToString("N"));
    }

    private async Task<ScanWorkflowResult> ExecuteCoreAsync(
        IScanSessionService session,
        ScanWorkflowRequest request,
        Guid captureId,
        CancellationToken ct,
        Action<ScanWorkflowProgress>? onProgress,
        Action<string>? onStatus,
        Action<string>? onDiagnostic,
        Action<int, int>? onByteProgress,
        ScanWorkflowRowsAvailableHandler? onRowsAvailable)
    {
        var executionRequest = request.CreateExecutionSnapshot();
        ValidateRequest(session, executionRequest);

        var workflowPasses = ScanWorkflowTransportPlan.Resolve(executionRequest);
        var passIllumination = executionRequest.EnableLedAutoControl
            ? workflowPasses.ToDictionary(
                pass => pass.PassIndex,
                pass => ScanIlluminationService.BuildChannelState(
                    BuildAcquisitionSettings(executionRequest, pass.MotorIntervalNanoseconds),
                    pass.ChannelRole,
                    (byte)pass.PassIndex))
            : null;
        ScanIlluminationState? originalIllumination = null;

        var totalPasses = workflowPasses.Count;
        var computedMotorSteps = 0u;
        var computedMotorIntervalNanoseconds = 0u;
        var captures = new List<ScanPassCapture>(totalPasses);
        var rowsDelivery = onRowsAvailable is null ? null : new WorkflowRowsDelivery(_queueWorkflowRowsAvailable, onRowsAvailable, _logger);
        ScanWorkflowTransportPass? activeMotion = null;
        var enabledMotorForWorkflow = false;
        var warmUpEnabledForWorkflow = false;
        Exception? primaryFailure = null;

        try
        {
            if (executionRequest.WarmUpEnabled)
            {
                var enableWarmUpResult = await session.SetWarmUpEnabledAsync(true, ct);
                if (!enableWarmUpResult.Success)
                    throw new IOException($"Scan workflow warm-up enable failed: {enableWarmUpResult.Message}");

                warmUpEnabledForWorkflow = true;
            }

            await _parameters.ApplyGlobalClockAsync(session, executionRequest.SysClockKhz, ct);

            for (var activePassIndex = 0; activePassIndex < totalPasses; activePassIndex++)
            {
                ct.ThrowIfCancellationRequested();

                var workflowPass = workflowPasses[activePassIndex];
                var passIndex = workflowPass.PassIndex;
                var ledIndex = (byte)passIndex;
                var directionPositive = GetDirectionForPass(executionRequest, activePassIndex);
                var passProfile = workflowPass.ParameterProfile;
                var effectivePassProfile = passProfile with { SysClockKhz = executionRequest.SysClockKhz };
                var passRole = workflowPass.ChannelRole;
                var expectedLineTimeUs = ScanTimingMath.ExposureTicksToMicrosecondsCeil(effectivePassProfile.ExposureTicks, effectivePassProfile.SysClockKhz);
                var passMotorSteps = workflowPass.MotorSteps;
                var passMotorIntervalNanoseconds = workflowPass.MotorIntervalNanoseconds;
                var passAcquisitionSettings = executionRequest.EnableLedAutoControl
                    ? BuildAcquisitionSettings(executionRequest, passMotorIntervalNanoseconds)
                    : null;
                ScanWorkflowProgress CreateProgress(bool direction, string stage)
                    => new(activePassIndex + 1, totalPasses, ledIndex, direction, stage)
                    {
                        ChannelRole = passRole,
                        WhiteLightSource = passAcquisitionSettings is not null && string.Equals(passRole, "White", StringComparison.OrdinalIgnoreCase)
                            ? passAcquisitionSettings.WhiteChannelSettings?.Source ?? WhiteLightSource.DedicatedLed
                            : null
                    };
                if (activePassIndex == 0)
                {
                    computedMotorSteps = passMotorSteps;
                    computedMotorIntervalNanoseconds = passMotorIntervalNanoseconds;
                }

                _logger.TryLog(PrismLogLevel.Debug, "Scan.Workflow",
                    $"Pass {activePassIndex + 1}/{totalPasses}: {passRole}, rows={executionRequest.Rows}, capture={captureId:N}.");
                onProgress?.Invoke(CreateProgress(directionPositive, "Preparing"));
                onStatus?.Invoke($"Pass {activePassIndex + 1}/{totalPasses}: applying CCD profile for {passRole} channel...");
                await _parameters.ApplyAsync(session, effectivePassProfile, ct);
                var readback = await VerifyPassParametersAsync(session, passRole, effectivePassProfile, ct);
                if (activePassIndex == 0 && executionRequest.EnableMotorTransport)
                {
                    var motors = await session.GetMotionStateAsync(ct);
                    if (!motors.Any(state => state.MotorId == executionRequest.ScanMotorId && state.Enabled))
                    {
                        onStatus?.Invoke($"Enabling Motor{executionRequest.ScanMotorId + 1} for scan transport...");
                        await session.SetMotorEnabledAsync(executionRequest.ScanMotorId, true, ct);
                        enabledMotorForWorkflow = true;
                    }
                }

                var illuminationState = passIllumination?.GetValueOrDefault(passIndex);
                var isWhiteSource = string.Equals(passRole, "White", StringComparison.OrdinalIgnoreCase)
                    && passAcquisitionSettings is not null;
                WhiteLightSource? whiteSource = isWhiteSource
                    ? passAcquisitionSettings!.WhiteChannelSettings?.Source ?? WhiteLightSource.DedicatedLed
                    : null;
                if (passAcquisitionSettings is not null)
                {
                    originalIllumination ??= await _illumination.GetStateAsync(session, ct);
                    if (isWhiteSource)
                        await _illumination.ApplyStateWithSafeTransitionAsync(session, illuminationState!, ct);
                    else
                        await _illumination.ApplySingleChannelAsync(session, passAcquisitionSettings, ledIndex, ct);
                }

                if (passMotorSteps > 0)
                {
                    onStatus?.Invoke($"Pass {activePassIndex + 1}/{totalPasses}: preparing Motor{executionRequest.ScanMotorId + 1} {(directionPositive ? "forward" : "reverse")} for {passMotorSteps} step(s), waiting for EXPOSURE_SYNC...");
                    activeMotion = workflowPass;
                    await session.PrepareMotorOnExposureSyncAsync(executionRequest.ScanMotorId, directionPositive, passMotorSteps, passMotorIntervalNanoseconds, ct);
                }

                onProgress?.Invoke(CreateProgress(directionPositive, "Scanning"));
                onStatus?.Invoke(passAcquisitionSettings is null
                    ? $"Pass {activePassIndex + 1}/{totalPasses}: uncontrolled lighting, capturing {executionRequest.Rows} rows..."
                    : isWhiteSource
                    ? $"Pass {activePassIndex + 1}/{totalPasses}: White ({whiteSource}) active, capturing {executionRequest.Rows} row(s)..."
                    : $"Pass {activePassIndex + 1}/{totalPasses}: LED{ledIndex + 1} active, capturing {executionRequest.Rows} row(s)...");

                var rowsCallbackGate = new object();
                var rowsCallbackOpen = true;
                var lastReportedRows = 0;
                ScanStartResult scanResult;
                var requestedAtUtc = DateTimeOffset.UtcNow;
                try
                {
                    scanResult = await RunScanAsync(
                    session,
                    executionRequest.Rows,
                    expectedLineTimeUs,
                    ct,
                    onStatus,
                    onDiagnostic,
                    onByteProgress is null
                        ? null
                        : (transferredBytes, totalBytes) =>
                        {
                            var workflowTotalBytes = Math.Min(int.MaxValue, Math.Max(1L, (long)totalBytes * totalPasses));
                            var workflowTransferredBytes = Math.Min(workflowTotalBytes, Math.Max(0L, ((long)activePassIndex * totalBytes) + transferredBytes));
                            onByteProgress((int)workflowTransferredBytes, (int)workflowTotalBytes);
                        },
                    rowsDelivery is null
                        ? null
                        : (imageBytes, completedRows) =>
                        {
                            ScanWorkflowRowsAvailable? snapshot = null;
                            lock (rowsCallbackGate)
                            {
                                if (!rowsCallbackOpen || completedRows <= lastReportedRows || completedRows > executionRequest.Rows)
                                    return;

                                var startRow = lastReportedRows;
                                var rowCount = completedRows - startRow;
                                int byteOffset;
                                int byteCount;
                                int endOffset;
                                try
                                {
                                    byteOffset = checked(startRow * ScanDebugConstants.BytesPerLine);
                                    byteCount = checked(rowCount * ScanDebugConstants.BytesPerLine);
                                    endOffset = checked(byteOffset + byteCount);
                                }
                                catch (OverflowException)
                                {
                                    return;
                                }

                                if (imageBytes.Length < endOffset)
                                    return;

                                snapshot = new ScanWorkflowRowsAvailable(
                                    activePassIndex + 1,
                                    totalPasses,
                                    passIndex,
                                    ledIndex,
                                    directionPositive,
                                    passRole,
                                    imageBytes.AsSpan(byteOffset, byteCount).ToArray(),
                                    completedRows,
                                    passMotorSteps,
                                    passMotorIntervalNanoseconds)
                                {
                                    CaptureId = captureId,
                                    StartRow = startRow,
                                    RowCount = rowCount
                                };
                                lastReportedRows = completedRows;
                            }

                            rowsDelivery.Enqueue(snapshot);
                        });
                }
                finally
                {
                    lock (rowsCallbackGate)
                        rowsCallbackOpen = false;
                }
                if (!scanResult.Success || scanResult.ImageBytes is null)
                {
                    // Both capture runners can return a failed result on cancellation.
                    // Preserve the caller's cancellation instead of faulting the USB session.
                    scanResult.ThrowIfCanceled(ct);
                    throw new IOException($"Pass {activePassIndex + 1} failed: {scanResult.Message}");
                }

                var isRgbWhite = whiteSource == WhiteLightSource.RgbComposite;
                byte? submittedLedIndex = passAcquisitionSettings is null || isRgbWhite
                    ? null
                    : isWhiteSource
                        ? (byte)Array.FindIndex(
                            new[] { passAcquisitionSettings.Led1ChannelColor, passAcquisitionSettings.Led2ChannelColor, passAcquisitionSettings.Led3ChannelColor, passAcquisitionSettings.Led4ChannelColor },
                            role => string.Equals(role, "White", StringComparison.OrdinalIgnoreCase))
                        : ledIndex;
                var submittedLedLevel = illuminationState is null ? (ushort?)null : submittedLedIndex switch
                {
                    0 => illuminationState.Led1Level,
                    1 => illuminationState.Led2Level,
                    2 => illuminationState.Led3Level,
                    3 => illuminationState.Led4Level,
                    _ => null
                };
                captures.Add(new ScanPassCapture(activePassIndex + 1, ledIndex, directionPositive, executionRequest.Rows, passMotorSteps, scanResult.ImageBytes)
                {
                    Provenance = new ScanPassCaptureProvenance(
                        captureId,
                        passRole,
                        submittedLedIndex,
                        submittedLedLevel,
                        effectivePassProfile,
                        executionRequest.Rows,
                        executionRequest.Rows,
                        requestedAtUtc,
                        DateTimeOffset.UtcNow,
                        1)
                    {
                        DeviceReadbackParameters = readback,
                        WhiteLightSource = whiteSource,
                        SubmittedIllumination = illuminationState,
                        IlluminationUncontrolled = !executionRequest.EnableLedAutoControl
                    }
                });

                if (passMotorSteps > 0)
                {
                    onProgress?.Invoke(CreateProgress(directionPositive, "Waiting for motor"));
                    await WaitForMotorIdleAsync(session, executionRequest.ScanMotorId, passMotorSteps, passMotorIntervalNanoseconds, ct);
                    activeMotion = null;
                }

                if (executionRequest.EnableLedAutoControl)
                    await _illumination.TurnOffAsync(session, ct);

                if (!executionRequest.AlternateMotorDirection && passMotorSteps > 0)
                {
                    onProgress?.Invoke(CreateProgress(!directionPositive, "Returning"));
                    onStatus?.Invoke($"Pass {activePassIndex + 1}/{totalPasses}: returning Motor{executionRequest.ScanMotorId + 1} to start position...");
                    activeMotion = workflowPass;
                    await session.MoveMotorStepsAndWaitForCompletionAsync(executionRequest.ScanMotorId, !directionPositive, passMotorSteps, passMotorIntervalNanoseconds, ct);
                    activeMotion = null;
                }

                onProgress?.Invoke(CreateProgress(directionPositive, "Completed"));
                onStatus?.Invoke($"Pass {activePassIndex + 1}/{totalPasses} complete.");
            }

            onStatus?.Invoke($"Scan workflow completed with {totalPasses} pass(es).");
            return new ScanWorkflowResult(executionRequest.Rows, captures, computedMotorSteps, computedMotorIntervalNanoseconds, executionRequest.ExposureTicks, executionRequest.SysClockKhz)
            {
                CaptureId = captureId,
                CompletedResultVersion = 1
            };
        }
        catch (Exception ex)
        {
            primaryFailure = ex;
            throw;
        }
        finally
        {
            var cleanupFailures = new List<Exception>();
            if (warmUpEnabledForWorkflow)
            {
                try
                {
                    var disableWarmUpResult = await session.SetWarmUpEnabledAsync(false, CancellationToken.None);
                    if (!disableWarmUpResult.Success)
                        throw new IOException(disableWarmUpResult.Message);
                }
                catch (Exception ex)
                {
                    cleanupFailures.Add(ex);
                    ReportCleanupDiagnostic(onDiagnostic, $"Scan workflow warm-up cleanup failed: {ex.Message}");
                }
            }

            if (activeMotion is not null)
            {
                try
                {
                    await session.StopMotorAsync(executionRequest.ScanMotorId, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    cleanupFailures.Add(ex);
                    ReportCleanupDiagnostic(onDiagnostic, $"Scan workflow motor stop cleanup failed: {ex.Message}");
                }

                try
                {
                    await WaitForMotorIdleAsync(
                        session,
                        executionRequest.ScanMotorId,
                        activeMotion.MotorSteps,
                        activeMotion.MotorIntervalNanoseconds,
                        CancellationToken.None);
                }
                catch (Exception ex)
                {
                    cleanupFailures.Add(new ScanMotorIdleUnconfirmedException(ex));
                    ReportCleanupDiagnostic(onDiagnostic, $"Scan workflow motor idle cleanup failed: {ex.Message}");
                }
            }

            if (originalIllumination is not null)
            {
                try
                {
                    await _illumination.RestoreStateAsync(session, originalIllumination, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    cleanupFailures.Add(ex);
                    ReportCleanupDiagnostic(onDiagnostic, $"Scan workflow illumination cleanup failed: {ex.Message}");
                }
            }

            if (enabledMotorForWorkflow)
            {
                try
                {
                await session.SetMotorEnabledAsync(executionRequest.ScanMotorId, false, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    cleanupFailures.Add(ex);
                    ReportCleanupDiagnostic(onDiagnostic, $"Scan workflow motor restore failed: {ex.Message}");
                }
            }

            if (cleanupFailures.Count > 0)
            {
                var failures = primaryFailure is null
                    ? cleanupFailures
                    : new[] { primaryFailure }.Concat(cleanupFailures);
                throw new AggregateException("Scan workflow cleanup failed.", failures);
            }
        }
    }

    private void ReportCleanupDiagnostic(Action<string>? onDiagnostic, string message)
    {
        _logger.TryLog(PrismLogLevel.Warning, "Scan.Workflow.Cleanup", message);
        try
        {
            onDiagnostic?.Invoke(message);
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Warning, "Scan.Workflow", "Cleanup diagnostic callback failed.", ex);
        }
    }

    private async Task<ScanParameterSnapshot> VerifyPassParametersAsync(IScanSessionService session, string role, ScanParameterSnapshot expected, CancellationToken ct)
    {
        ScanParameterSnapshot actual;
        try
        {
            actual = await _parameters.LoadAsync(session, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new IOException($"{role} parameter readback failed: {ex.Message}", ex);
        }

        ct.ThrowIfCancellationRequested();
        void Verify(string field, long requested, long read)
        {
            if (requested != read)
                throw new IOException(FormattableString.Invariant($"{role} parameter mismatch: {field} expected {requested}, read {read}."));
        }

        Verify(nameof(expected.ExposureTicks), expected.ExposureTicks, actual.ExposureTicks);
        Verify(nameof(expected.Adc1Offset), expected.Adc1Offset, actual.Adc1Offset);
        Verify(nameof(expected.Adc1Gain), expected.Adc1Gain, actual.Adc1Gain);
        Verify(nameof(expected.Adc2Offset), expected.Adc2Offset, actual.Adc2Offset);
        Verify(nameof(expected.Adc2Gain), expected.Adc2Gain, actual.Adc2Gain);
        Verify(nameof(expected.SysClockKhz), expected.SysClockKhz, actual.SysClockKhz);
        return actual;
    }

    private async Task<ScanStartResult> RunScanAsync(
        IScanSessionService session,
        int rows,
        uint expectedLineTimeUs,
        CancellationToken ct,
        Action<string>? onStatus,
        Action<string>? onDiagnostic,
        Action<int, int>? onByteProgress,
        ScanRowsAvailableHandler? onRowsAvailable)
    {
        var useExtendedSingleRead = await ShouldUseFullStartReadPathAsync();
        if (rows > session.SingleTransferMaxRows && !useExtendedSingleRead)
        {
            return await session.StartSegmentedScanAsync(
                rows,
                ct,
                onStatus,
                onDiagnostic,
                onByteProgress,
                onRowsAvailable,
                expectedLineTimeUs);
        }

        return await session.StartScanAsync(
            rows,
            ct,
            onStatus,
            onDiagnostic,
            onByteProgress,
            onRowsAvailable,
            expectedLineTimeUs);
    }

    private sealed class WorkflowRowsDelivery(Action<Action> queue, ScanWorkflowRowsAvailableHandler callback, IPrismLogger? logger)
    {
        // UnsafeQueueUserWorkItem does not carry the workflow's execution context.
        private readonly string? _runId = PrismLogContext.CurrentRunId;
        private readonly object _gate = new();
        private readonly Queue<ScanWorkflowRowsAvailable> _pending = new();
        private bool _drainScheduled;

        public void Enqueue(ScanWorkflowRowsAvailable snapshot)
        {
            var scheduleDrain = false;
            lock (_gate)
            {
                _pending.Enqueue(snapshot);
                if (!_drainScheduled)
                {
                    _drainScheduled = true;
                    scheduleDrain = true;
                }
            }

            if (scheduleDrain)
                queue(Drain);
        }

        private void Drain()
        {
            while (true)
            {
                ScanWorkflowRowsAvailable snapshot;
                lock (_gate)
                {
                    if (_pending.Count == 0)
                    {
                        _drainScheduled = false;
                        return;
                    }

                    snapshot = _pending.Dequeue();
                }

                try
                {
                    callback(snapshot);
                }
                catch (Exception ex)
                {
                    logger.TryLog(PrismLogLevel.Warning, "Scan.Workflow", "Preview rows callback failed.", ex, _runId);
                }
            }
        }
    }

    private async Task<bool> ShouldUseFullStartReadPathAsync()
    {
        await _transferSettings.InitializeAsync();
        var settings = _transferSettings.Settings;
        return settings.ReadMode == ScanBulkInReadMode.MultiBuffered && settings.RawIoEnabled;
    }

    private static ScanFilmAcquisitionSettings BuildAcquisitionSettings(ScanWorkflowRequest request, uint motorIntervalNanoseconds)
        => request.AcquisitionSettings?.Normalize() ?? BuildDefaultAcquisitionSettings(request.LedLevels, motorIntervalNanoseconds);

    private static ScanFilmAcquisitionSettings BuildDefaultAcquisitionSettings(ushort[] ledLevels, uint motorIntervalNs)
    {
        var level1 = ledLevels.Length > 0 ? ledLevels[0] : (ushort)0;
        var level2 = ledLevels.Length > 1 ? ledLevels[1] : (ushort)0;
        var level3 = ledLevels.Length > 2 ? ledLevels[2] : (ushort)0;
        var level4 = ledLevels.Length > 3 ? ledLevels[3] : (ushort)0;

        return new ScanFilmAcquisitionSettings(
            level1,
            level2,
            level3,
            level4,
            ScanDebugConstants.IlluminationValidMask,
            0,
            ScanDebugConstants.IlluminationMinSyncPulseClock,
            ScanDebugConstants.IlluminationMinSyncPulseClock,
            ScanDebugConstants.IlluminationMinSyncPulseClock,
            ScanDebugConstants.IlluminationMinSyncPulseClock,
            motorIntervalNs).Normalize();
    }

    private static async Task WaitForMotorIdleAsync(IScanSessionService session, byte motorId, uint steps, uint intervalNs, CancellationToken ct)
    {
        await session.WaitForMotorMotionCompleteAsync(motorId, steps, intervalNs, ct);
    }

    private static bool GetDirectionForPass(ScanWorkflowRequest request, int activePassIndex)
    {
        if (!request.AlternateMotorDirection)
            return request.StartingDirectionPositive;

        return (activePassIndex % 2) == 0 ? request.StartingDirectionPositive : !request.StartingDirectionPositive;
    }

    private static void ValidateRequest(IScanSessionService session, ScanWorkflowRequest request)
    {
        ScanRowCountValidation.EnsureValidForHostBuffer(request.Rows, nameof(request.Rows));

        if (!session.IsConnected)
            throw new InvalidOperationException("Scanner not connected.");

        if (request.LedLevels.Length != ScanDebugConstants.IlluminationChannelCount)
            throw new ArgumentException($"LED level count must be {ScanDebugConstants.IlluminationChannelCount}.", nameof(request));

        if (request.PassChannelRoles.Length is < ScanDebugConstants.IlluminationChannelCount or > ScanDebugConstants.IlluminationChannelCount + 1)
            throw new ArgumentException("Pass channel role count must be four physical slots with an optional fifth white channel.", nameof(request));

        if (request.PassParameterProfiles.Length != request.PassChannelRoles.Length)
            throw new ArgumentException("Pass parameter profile count must match the channel role count.", nameof(request));

        if (request.PassChannelRoles.Length > ScanDebugConstants.IlluminationChannelCount
            && !string.Equals(request.PassChannelRoles[4], "White", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(request.PassChannelRoles[4], "Unused", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The fifth logical capture slot is reserved for white illumination.", nameof(request));

        if (request.PassChannelRoles.Count(role => string.Equals(role, "White", StringComparison.OrdinalIgnoreCase)) > 1)
            throw new ArgumentException("White illumination can only be captured once in a workflow.", nameof(request));

        if (!request.PassChannelRoles.Any(role => !string.Equals(role, "Unused", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("At least one active scan channel is required.", nameof(request));

        if (request.EnableMotorTransport && request.ScanMotorId >= ScanDebugConstants.MotionMotorCount)
            throw new ArgumentOutOfRangeException(nameof(request), $"Scan motor id must be in [0, {ScanDebugConstants.MotionMotorCount - 1}].");

        if (request.SysClockKhz is < ScanDebugConstants.MinSysClockKhz or > ScanDebugConstants.MaxSysClockKhz)
            throw new ArgumentOutOfRangeException(nameof(request), $"System clock must be in [{ScanDebugConstants.MinSysClockKhz}, {ScanDebugConstants.MaxSysClockKhz}] kHz.");
    }

}
