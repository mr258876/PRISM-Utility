using System.Diagnostics;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

internal sealed class ScanExecutionRunner
{
    private readonly IScanProtocolService _protocol;
    private readonly IScanTransferSettingsService _transferSettings;
    private readonly ScanAckChannel _ackChannel;
    private readonly IPrismLogger? _logger;

    public ScanExecutionRunner(IScanProtocolService protocol, IScanTransferSettingsService transferSettings, ScanAckChannel ackChannel, IPrismLogger? logger = null)
    {
        _protocol = protocol;
        _transferSettings = transferSettings;
        _ackChannel = ackChannel;
        _logger = logger;
    }

    public async Task<ScanStartResult> StartScanAsync(IUsbBulkDuplexSession controlSession, IUsbBulkDuplexSession imageSession, int rows, CancellationToken ct, Action<string>? onStatus = null, Action<string>? onDiagnostic = null, Action<int, int>? onProgress = null, ScanRowsAvailableHandler? onRowsAvailable = null, uint? expectedLineTimeUs = null)
    {
        ScanRowCountValidation.EnsureValidForHostBuffer(rows, nameof(rows));
        using var run = PrismLogContext.CurrentRunId is null ? PrismLogContext.BeginRun() : null;
        var targetBytes = rows * ScanDebugConstants.BytesPerLine;
        await _transferSettings.InitializeAsync();
        var transferSettings = _transferSettings.Settings;
        var diagnostics = new ScanRunDiagnostics(_logger, onDiagnostic);

        try
        {
            _ackChannel.ClearState();
            diagnostics.Report("ACK buffers reset");
            await _ackChannel.EnsureControlChannelIdleAsync(ct, diagnostics);
            diagnostics.Report("Idle probe completed");

            onProgress?.Invoke(0, targetBytes);
            var segmentResult = await ExecuteScanSegmentAsync(
                controlSession,
                imageSession,
                rows,
                transferSettings,
                ct,
                diagnostics,
                onStatus,
                onProgress,
                onRowsAvailable,
                targetBytes,
                expectedLineTimeUs,
                null,
                drainHost: true);

            onStatus?.Invoke("Scan completed.");
            diagnostics.Report("Scan completed", PrismLogLevel.Info);
            return new ScanStartResult(true, "Scan completed.", segmentResult.Buffer);
        }
        catch (OperationCanceledException)
        {
            diagnostics.Report("Scan canceled", PrismLogLevel.Warning);
            return new ScanStartResult(false, "Scan stopped.", null) { IsCanceled = true };
        }
        catch (Exception ex)
        {
            diagnostics.Report($"Scan failed: {ex.Message}", PrismLogLevel.Error, ex);
            return new ScanStartResult(false, $"Scan failed after {diagnostics.ElapsedMilliseconds} ms: {ex.Message}", null);
        }
    }

    public async Task<ScanStartResult> StartSegmentedScanAsync(IUsbBulkDuplexSession controlSession, IUsbBulkDuplexSession imageSession, int totalRows, int singleTransferMaxRows, CancellationToken ct, Action<string>? onStatus = null, Action<string>? onDiagnostic = null, Action<int, int>? onProgress = null, ScanRowsAvailableHandler? onRowsAvailable = null, uint? expectedLineTimeUs = null)
    {
        ScanRowCountValidation.EnsureValidForHostBuffer(totalRows, nameof(totalRows));
        if (singleTransferMaxRows <= 0)
            throw new ArgumentOutOfRangeException(nameof(singleTransferMaxRows));
        if (totalRows <= singleTransferMaxRows)
            return await StartScanAsync(controlSession, imageSession, totalRows, ct, onStatus, onDiagnostic, onProgress, onRowsAvailable, expectedLineTimeUs);

        using var run = PrismLogContext.CurrentRunId is null ? PrismLogContext.BeginRun() : null;
        var totalTargetBytes = totalRows * ScanDebugConstants.BytesPerLine;
        onProgress?.Invoke(0, totalTargetBytes);
        var segmentCount = (int)Math.Ceiling((double)totalRows / singleTransferMaxRows);
        var diagnostics = new ScanRunDiagnostics(_logger, onDiagnostic);

        try
        {
            _ackChannel.ClearState();
            diagnostics.Report("ACK buffers reset");
            await _ackChannel.EnsureControlChannelIdleAsync(ct, diagnostics);
            diagnostics.Report("Idle probe completed");

            var buffer = new byte[totalTargetBytes];
            var completedRows = 0;
            var bufferOffset = 0;
            var totalTransferMs = 0L;
            var totalAckWaitMs = 0L;
            var reportedRows = 0;
            for (var segmentIndex = 1; segmentIndex <= segmentCount; segmentIndex++)
            {
                ct.ThrowIfCancellationRequested();

                var segmentWatch = Stopwatch.StartNew();
                var segmentRows = Math.Min(singleTransferMaxRows, totalRows - completedRows);
                var segmentTargetBytes = checked(segmentRows * ScanDebugConstants.BytesPerLine);
                var segmentBaseOffset = bufferOffset;

                var segmentResult = await ExecuteScanSegmentAsync(
                    controlSession,
                    imageSession,
                    segmentRows,
                    new ScanBulkInTransferOptions(ScanBulkInReadMode.SingleRequest, ScanDebugConstants.ImageMultiBufferRequestBytes, ScanDebugConstants.ImageMultiBufferOutstandingReads, ScanDebugConstants.ImageReadTimeoutMs, false),
                    ct,
                    diagnostics,
                    status => onStatus?.Invoke($"[{segmentIndex}/{segmentCount}] {status}"),
                    (segmentTransferred, _) => onProgress?.Invoke(segmentBaseOffset + segmentTransferred, totalTargetBytes),
                    null,
                    segmentTargetBytes,
                    expectedLineTimeUs,
                    $"Segment {segmentIndex}/{segmentCount}",
                    drainHost: segmentIndex == 1);

                totalTransferMs += segmentResult.TransferMs;
                totalAckWaitMs += segmentResult.AckWaitMs;
                var imageChunk = segmentResult.Buffer;

                Buffer.BlockCopy(imageChunk, 0, buffer, bufferOffset, segmentTargetBytes);
                bufferOffset += segmentTargetBytes;

                completedRows += segmentRows;
                reportedRows = UsbBulkDuplexSession.ReportCompletedWholeRows(bufferOffset, reportedRows, buffer, onRowsAvailable);
                var segmentElapsedMs = Math.Max(1L, segmentWatch.ElapsedMilliseconds);
                var transferPercent = (segmentResult.TransferMs * 100.0) / segmentElapsedMs;
                var ackWaitPercent = (segmentResult.AckWaitMs * 100.0) / segmentElapsedMs;
                diagnostics.Report($"Segment {segmentIndex}/{segmentCount}: completed rows={completedRows}/{totalRows}, bytes={bufferOffset}/{totalTargetBytes}, elapsed={segmentElapsedMs} ms, transfer={segmentResult.TransferMs} ms ({transferPercent:F1}%), ack-wait={segmentResult.AckWaitMs} ms ({ackWaitPercent:F1}%)");
            }

            diagnostics.Report($"Segmented scan image bytes={bufferOffset}/{totalTargetBytes}");
            if (bufferOffset != totalTargetBytes)
                throw new IOException($"619C transfer size mismatch: expected {totalTargetBytes}, actual {bufferOffset}");

            var totalTransferSeconds = Math.Max(totalTransferMs, 1L) / 1000.0;
            var totalMegabytes = totalTargetBytes / (1024.0 * 1024.0);
            var totalDataRateMBps = totalMegabytes / totalTransferSeconds;
            diagnostics.Report($"Segmented scan totals: bytes={totalTargetBytes}, transfer={totalTransferMs} ms, ack-wait={totalAckWaitMs} ms, data-rate={totalDataRateMBps:F2} MiB/s");

            onStatus?.Invoke($"Scan completed in {segmentCount} segment(s).");
            diagnostics.Report("Segmented scan completed", PrismLogLevel.Info);
            return new ScanStartResult(true, $"Scan completed in {segmentCount} segment(s).", buffer);
        }
        catch (OperationCanceledException)
        {
            diagnostics.Report("Segmented scan canceled", PrismLogLevel.Warning);
            return new ScanStartResult(false, "Scan stopped.", null) { IsCanceled = true };
        }
        catch (Exception ex)
        {
            diagnostics.Report($"Segmented scan failed: {ex.Message}", PrismLogLevel.Error, ex);
            return new ScanStartResult(false, $"Scan failed after {diagnostics.ElapsedMilliseconds} ms: {ex.Message}", null);
        }
    }

    private async Task<ScanSegmentResult> ExecuteScanSegmentAsync(
        IUsbBulkDuplexSession controlSession,
        IUsbBulkDuplexSession imageSession,
        int rows,
        ScanBulkInTransferOptions transferSettings,
        CancellationToken ct,
        ScanRunDiagnostics diagnostics,
        Action<string>? onStatus,
        Action<int, int>? onProgress,
        ScanRowsAvailableHandler? onRowsAvailable,
        int targetBytes,
        uint? expectedLineTimeUs,
        string? segmentLabel,
        bool drainHost)
    {
        var doneAckWaitTimeoutMs = ResolveStartScanDoneAckWaitMs(rows, expectedLineTimeUs);
        var segmentPrefix = string.IsNullOrWhiteSpace(segmentLabel) ? string.Empty : $"{segmentLabel}: ";

        onStatus?.Invoke($"Configuring {rows} lines...");
        var setRowsFrame = await SendControlCommandAndWaitAckAsync(controlSession, _protocol.BuildSetScanLinesCommand(rows), ScanDebugConstants.UsbCmdSetScanLines, ScanDebugConstants.SetRowsAckTotalTimeoutMs, ct, true);
        var setRowsAck = _protocol.ParseScanAck(setRowsFrame);
        _protocol.EnsureAckOk(setRowsAck, rows, "SET_SCAN_LINES");
        diagnostics.Report($"{segmentPrefix}SET_SCAN_LINES ACK received for {rows} rows");

        // SET_SCAN_LINES rejects a busy writer but permits CCD warm-up.
        // Clear EP2 for every hardware start before submitting any IN reads.
        await imageSession.ClearImageFifoAsync(ct);
        ct.ThrowIfCancellationRequested();
        diagnostics.Report($"{segmentPrefix}619C EP2 FIFO cleared");
        if (drainHost)
        {
            var drained = await DrainImageBeforeScanAsync(imageSession, ct);
            diagnostics.Report($"619C pre-start drain bytes={drained}");
        }

        var readMode = transferSettings.ReadMode;
        var imageReadTask = await ArmImageReadAsync(imageSession, targetBytes, transferSettings, ct, diagnostics, onProgress, onRowsAvailable);
        diagnostics.Report($"{segmentPrefix}619C {(readMode == ScanBulkInReadMode.MultiBuffered ? "multi-buffer" : "single-request")} read armed for {targetBytes} bytes");

        onStatus?.Invoke("Sending START_SCAN...");
        ct.ThrowIfCancellationRequested();
        await controlSession.WriteBulkOutAsync(_protocol.BuildStartScanCommand(), ScanDebugConstants.AckTimeoutMs, ct);
        diagnostics.Report($"{segmentPrefix}START_SCAN sent");

        using var monitor = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var ackTask = _ackChannel.MonitorStartScanAcksAsync(rows, doneAckWaitTimeoutMs, monitor.Token, diagnostics, onStatus);
        var waitForLateAck = false;
        try
        {
            onStatus?.Invoke("Scan command sent, receiving image lines...");
            var transferWatch = Stopwatch.StartNew();
            var buffer = await imageReadTask;
            transferWatch.Stop();
            diagnostics.Report($"{segmentPrefix}619C image bytes: {buffer.Length}/{targetBytes} (transfer={transferWatch.ElapsedMilliseconds} ms)");
            if (buffer.Length != targetBytes)
                throw new IOException($"{segmentPrefix}619C transfer size mismatch: expected {targetBytes}, actual {buffer.Length}");

            var ackWaitWatch = Stopwatch.StartNew();
            var gotDoneAck = await WaitForStartScanDoneAckAsync(ackTask, doneAckWaitTimeoutMs);
            ackWaitWatch.Stop();
            diagnostics.Report($"{segmentPrefix}{(gotDoneAck ? "Done ACK observed" : "Done ACK wait timed out")} (ack-wait={ackWaitWatch.ElapsedMilliseconds} ms)",
                gotDoneAck ? PrismLogLevel.Debug : PrismLogLevel.Warning);
            if (!gotDoneAck)
            {
                // The monitor also returns false when its token is cancelled.
                ct.ThrowIfCancellationRequested();
                onStatus?.Invoke("START_SCAN done ACK not received in time.");
                waitForLateAck = true;
                throw new IOException($"{segmentPrefix}START_SCAN done ACK not received in time.");
            }

            return new ScanSegmentResult(buffer, transferWatch.ElapsedMilliseconds, ackWaitWatch.ElapsedMilliseconds);
        }
        catch
        {
            try
            {
                await FinalizeInterruptedScanAsync(controlSession, ackTask, monitor, waitForLateAck, diagnostics);
            }
            catch (Exception ex)
            {
                diagnostics.Report($"Finalize: scan cleanup failed: {ex.Message}", PrismLogLevel.Error, ex);
            }
            throw;
        }
    }

    public async Task<ScanStopResult> StopScanAsync(IUsbBulkDuplexSession controlSession, CancellationToken ct)
    {
        try
        {
            await controlSession.WriteBulkOutAsync(_protocol.BuildStopScanCommand(), ScanDebugConstants.AckTimeoutMs, ct);
            var stopAckFrame = await _ackChannel.ReadAckForCommandAsync(ScanDebugConstants.UsbCmdStopScan, ScanDebugConstants.StopAckTotalTimeoutMs, ct, true);
            var stopAck = _protocol.ParseScanAck(stopAckFrame);

            if (stopAck.Command != ScanDebugConstants.UsbCmdStopScan)
                return new ScanStopResult(false, $"Unexpected ACK cmd while stopping: 0x{stopAck.Command:X2}");

            if (stopAck.Status == 0x00)
                return new ScanStopResult(true, $"STOP_SCAN ACK received (target={stopAck.Target}, completed={stopAck.Completed}).");

            return new ScanStopResult(false, $"STOP_SCAN ACK status: {_protocol.MapStatus(stopAck.Status)} (0x{stopAck.Status:X2})");
        }
        catch (Exception ex)
        {
            return new ScanStopResult(false, $"STOP_SCAN send failed: {ex.Message}");
        }
    }

    public async Task<ScanControlFrame> SendControlCommandAndWaitAckAsync(IUsbBulkDuplexSession controlSession, byte[] command, byte expectedCommand, int totalTimeoutMs, CancellationToken ct, bool ignoreForeignCommands = true)
    {
        await controlSession.WriteBulkOutAsync(command, ScanDebugConstants.AckTimeoutMs, ct);
        return await _ackChannel.ReadAckForCommandAsync(expectedCommand, totalTimeoutMs, ct, ignoreForeignCommands);
    }

    private async Task FinalizeInterruptedScanAsync(IUsbBulkDuplexSession controlSession, Task<bool> ackTask,
        CancellationTokenSource monitor, bool waitForLateAck, ScanRunDiagnostics diagnostics)
    {
        // START and STOP share the same ACK queue. The monitor skips unrelated
        // commands, so it must be finished before the STOP command is sent.
        try
        {
            if (waitForLateAck)
            {
                var done = await WaitForStartScanDoneAckAsync(ackTask, ScanDebugConstants.FailureDoneAckWaitMs);
                diagnostics.Report(done ? "Finalize: done ACK received during grace wait" : "Finalize: done ACK not received during grace wait",
                    done ? PrismLogLevel.Debug : PrismLogLevel.Warning);
                if (done)
                    return;
            }
            monitor.Cancel();
            await ackTask;
        }
        catch (Exception ex)
        {
            diagnostics.Report($"Finalize: ack task ended with error: {ex.Message}", PrismLogLevel.Warning, ex);
        }

        using var timeout = new CancellationTokenSource(ScanDebugConstants.AckTimeoutMs + ScanDebugConstants.StopAckTotalTimeoutMs);
        var stop = await StopScanAsync(controlSession, timeout.Token);
        diagnostics.Report($"Finalize: {stop.Message}", stop.Success ? PrismLogLevel.Debug : PrismLogLevel.Error);

        if (waitForLateAck)
        {
            var drained = await _ackChannel.DrainPendingAcksAsync(ScanDebugConstants.PreScanAckDrainWindowMs, timeout.Token);
            diagnostics.Report($"Finalize: drained {drained} pending ACK frame(s)");
        }
    }

    private async Task<int> DrainImageBeforeScanAsync(IUsbBulkDuplexSession imageSession, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(ScanDebugConstants.ImagePreStartDrainWindowMs);
        var drained = 0;
        while (!ct.IsCancellationRequested && DateTime.UtcNow < deadline)
        {
            var remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
            if (remaining <= 0)
                break;

            var timeout = Math.Min(remaining, ScanDebugConstants.ImagePreStartDrainSliceTimeoutMs);
            var chunk = await imageSession.ReadBulkInOnceAsync(ScanDebugConstants.ImageReadChunkSize, timeout, ct);
            if (chunk.transferred <= 0)
                return drained;

            drained += chunk.transferred;
        }

        ct.ThrowIfCancellationRequested();
        throw new IOException("619C image pipe did not become idle after the EP2 FIFO clear.");
    }

    private static async Task<Task<byte[]>> ArmImageReadAsync(IUsbBulkDuplexSession imageSession, int expectedBytes, ScanBulkInTransferOptions transferSettings, CancellationToken ct, ScanRunDiagnostics diagnostics, Action<int, int>? onProgress, ScanRowsAvailableHandler? onRowsAvailable)
    {
        var readMode = transferSettings.ReadMode;
        for (var attempt = 1; attempt <= ScanDebugConstants.ImageReadArmMaxAttempts; attempt++)
        {
            var task = readMode == ScanBulkInReadMode.MultiBuffered
                ? imageSession.ReadBulkInExactMultiBufferedAsync(expectedBytes, transferSettings.RequestBytes, transferSettings.OutstandingReads, transferSettings.TimeoutMs, transferSettings.RawIoEnabled, ct, onProgress, onRowsAvailable)
                : imageSession.ReadBulkInExactAsync(expectedBytes, transferSettings.TimeoutMs, ct, onProgress, onRowsAvailable);

            await Task.Delay(ScanDebugConstants.ImageReadArmDelayMs, ct);
            if (!task.IsCompleted)
            {
                diagnostics.Report($"619C {readMode} read armed on attempt {attempt}");
                return task;
            }

            var chunk = await task;
            diagnostics.Report($"619C {readMode} read completed too early on attempt {attempt}, bytes={chunk.Length}", PrismLogLevel.Warning);
        }

        throw new IOException("Failed to arm 619C read before START_SCAN");
    }

    private static async Task<bool> WaitForStartScanDoneAckAsync(Task<bool> ackTask, int timeoutMs)
    {
        var completed = await Task.WhenAny(ackTask, Task.Delay(timeoutMs));
        if (completed != ackTask)
            return false;

        return await ackTask;
    }

    private static int ResolveStartScanDoneAckWaitMs(int rows, uint? expectedLineTimeUs)
    {
        if (rows <= 0 || expectedLineTimeUs is null || expectedLineTimeUs.Value == 0)
            return ScanDebugConstants.StartScanDoneAckWaitAfterImageMs;

        var expectedScanMs = Math.Ceiling((double)rows * expectedLineTimeUs.Value / 1000.0);
        var timeoutMs = (expectedScanMs * ScanDebugConstants.StartScanDoneAckWaitMultiplier) + ScanDebugConstants.StartScanDoneAckWaitPaddingMs;
        return (int)Math.Min(int.MaxValue, Math.Max(ScanDebugConstants.StartScanDoneAckWaitAfterImageMs, timeoutMs));
    }

    private sealed record ScanSegmentResult(byte[] Buffer, long TransferMs, long AckWaitMs);
}
