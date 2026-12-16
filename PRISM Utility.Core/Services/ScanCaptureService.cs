using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

/// <summary>Capture successive raw CCD frames using the scanner's current exposure and illumination.</summary>
public sealed class ScanCaptureService(IScanParameterService parameters, IScanTransferSettingsService transfer)
{
    public static bool SupportsExtendedRead(ScanBulkInTransferOptions settings)
        => settings.ReadMode == ScanBulkInReadMode.MultiBuffered && settings.RawIoEnabled;

    // Exposure sync can start a previously armed motor even if this capture
    // does not issue any motion commands of its own.
    public static async Task EnsureMotorsIdleAsync(IScanSessionService session, CancellationToken ct)
    {
        var states = await session.GetMotionStateAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!ScanMotionRuntimeState.HasExactlyOneStateForEachMotor(states))
            throw new IOException("Cannot confirm all motor states before capture.");
        var pending = states.FirstOrDefault(state => state.Running || state.RemainingSteps != 0);
        if (pending != null)
            throw new IOException($"Motor {pending.MotorId + 1} is running or has pending motion.");
    }

    public async Task CaptureAsync(IScanSessionService session, int rows, int count,
        Func<int, DateTimeOffset, ScanParameterSnapshot, byte[], CancellationToken, Task> publishFrame,
        CancellationToken ct)
    {
        ScanRowCountValidation.EnsureValidForHostBuffer(rows, nameof(rows));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ct.ThrowIfCancellationRequested();
        await transfer.InitializeAsync(ct);
        var snapshot = await parameters.LoadAsync(session, ct);
        if (!ScanDebugValidation.TryNormalizeSnapshot(snapshot, out _))
            throw new InvalidDataException("The scanner returned invalid CCD parameters.");
        var lineTime = ScanTimingMath.ExposureTicksToMicrosecondsCeil(snapshot.ExposureTicks, snapshot.SysClockKhz);
        var segment = rows > session.SingleTransferMaxRows && !SupportsExtendedRead(transfer.Settings);

        for (var i = 0; i < count; ++i)
        {
            ct.ThrowIfCancellationRequested();
            await EnsureMotorsIdleAsync(session, ct);
            var started = DateTimeOffset.Now;
            var frame = segment
                ? await session.StartSegmentedScanAsync(rows, ct, expectedLineTimeUs: lineTime)
                : await session.StartScanAsync(rows, ct, expectedLineTimeUs: lineTime);
            frame.ThrowIfCanceled(ct);
            if (!frame.Success)
                throw new IOException($"Frame {i + 1} failed: {frame.Message}");
            if (frame.ImageBytes is null || frame.ImageBytes.Length != checked(rows * ScanDebugConstants.BytesPerLine))
                throw new InvalidDataException($"Frame {i + 1} has an incomplete line buffer.");

            // Await disk publication before reading the next frame, bounding memory
            // and leaving every published frame intact on later cancellation.
            await publishFrame(i + 1, started, snapshot, frame.ImageBytes, ct);
        }
    }
}
