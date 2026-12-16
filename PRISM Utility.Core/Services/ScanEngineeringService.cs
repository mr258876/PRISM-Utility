using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

/// <summary>Partial CCD changes are merged with a fresh device read under the caller's session lease.</summary>
public sealed record ScanCcdUpdate(
    ushort? ExposureTicks = null, int? Adc1Offset = null, ushort? Adc1Gain = null,
    int? Adc2Offset = null, ushort? Adc2Gain = null, uint? SysClockKhz = null)
{
    public ScanParameterSnapshot ApplyTo(ScanParameterSnapshot current)
        => new(ExposureTicks ?? current.ExposureTicks,
            Adc1Offset ?? current.Adc1Offset, Adc1Gain ?? current.Adc1Gain,
            Adc2Offset ?? current.Adc2Offset, Adc2Gain ?? current.Adc2Gain, SysClockKhz ?? current.SysClockKhz);
}

/// <summary>One-shot operations on a connected scanner. Successful changes remain on the device.</summary>
public sealed class ScanEngineeringService(IScanParameterService parameters, IScanIlluminationService illumination,
    IPrismLogger? logger = null)
{
    public Task<ScanParameterSnapshot> ReadCcdAsync(IScanSessionService session, CancellationToken ct)
        => parameters.LoadAsync(session, ct);

    public async Task<ScanParameterSnapshot> WriteCcdAsync(IScanSessionService session, ScanCcdUpdate update, CancellationToken ct)
    {
        var original = await parameters.LoadAsync(session, ct);
        if (!ScanDebugValidation.TryNormalizeSnapshot(original, out _))
            throw new IOException("Current CCD settings cannot be safely restored.");
        var requested = update.ApplyTo(original);
        if (!ScanDebugValidation.TryNormalizeSnapshot(requested, out _))
            throw new ArgumentOutOfRangeException(nameof(update));
        if (original == requested)
            return original;

        // ApplyAsync writes exposure and ADCs only. A clock-only change must not rewrite those fields.
        var clockChanged = requested.SysClockKhz != original.SysClockKhz;
        var sensorsChanged = requested != (original with { SysClockKhz = requested.SysClockKhz });
        var sensorsStarted = false;
        ct.ThrowIfCancellationRequested();
        try
        {
            if (clockChanged)
                await parameters.ApplyGlobalClockAsync(session, requested.SysClockKhz, ct);
            if (sensorsChanged)
            {
                ct.ThrowIfCancellationRequested();
                sensorsStarted = true;
                await parameters.ApplyAsync(session, requested, ct);
            }
            var actual = await parameters.LoadAsync(session, ct);
            ct.ThrowIfCancellationRequested();
            if (actual != requested)
                throw new IOException("CCD parameters did not match the requested values on readback.");
            return actual;
        }
        catch (Exception ex)
        {
            await RecoverAsync(ex,
                () => clockChanged ? parameters.ApplyGlobalClockAsync(session, original.SysClockKhz, CancellationToken.None) : Task.CompletedTask,
                () => sensorsStarted ? parameters.ApplyAsync(session, original, CancellationToken.None) : Task.CompletedTask);
            throw;
        }
    }

    public Task<ScanIlluminationState> ReadLightingAsync(IScanSessionService session, CancellationToken ct)
        => illumination.GetStateAsync(session, ct);

    public async Task<ScanIlluminationState> SetLightingAsync(IScanSessionService session, ScanIlluminationState requested,
        bool preservePulseClocks, CancellationToken ct)
    {
        var original = await illumination.GetStateAsync(session, ct);
        if (!ScanIlluminationValidator.ValidateState(original, "illumination").IsValid)
            throw new IOException("Current illumination settings cannot be safely restored.");
        if (preservePulseClocks)
            requested = requested with
            {
                Led1PulseClock = original.Led1PulseClock, Led2PulseClock = original.Led2PulseClock,
                Led3PulseClock = original.Led3PulseClock, Led4PulseClock = original.Led4PulseClock
            };
        ScanIlluminationValidator.ValidateState(requested, "illumination").ThrowIfInvalid();
        ct.ThrowIfCancellationRequested();
        try
        {
            await illumination.ApplyStateWithSafeTransitionAsync(session, requested, ct);
            var actual = await illumination.GetStateAsync(session, ct);
            ct.ThrowIfCancellationRequested();
            // Active pulses are transient device status, not part of a configuration write.
            if ((actual with { SyncActiveMask = 0 }) != (requested with { SyncActiveMask = 0 }))
                throw new IOException("Illumination settings did not match the requested values on readback.");
            return actual;
        }
        catch (Exception ex)
        {
            await RecoverAsync(ex, () => illumination.RestoreStateAsync(session, original, CancellationToken.None));
            throw;
        }
    }

    public async Task<ScanIlluminationState> TurnLightsOffAsync(IScanSessionService session, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            await illumination.TurnOffAsync(session, ct);
            var actual = await illumination.GetStateAsync(session, ct);
            if (actual.SteadyMask != 0 || actual.SyncMask != 0)
                throw new IOException("The scanner still reports enabled illumination.");
            return actual;
        }
        catch (Exception ex)
        {
            await RecoverAsync(ex, () => illumination.TurnOffAsync(session, CancellationToken.None));
            throw;
        }
    }

    public async Task<ScanMotorState> ReadMotorAsync(IScanSessionService session, byte id, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((int)id, ScanDebugConstants.MotionMotorCount);
        var motors = await session.GetMotionStateAsync(ct);
        return motors.SingleOrDefault(motor => motor.MotorId == id)
            ?? throw new IOException($"No status returned for motor {id + 1}.");
    }

    public async Task<ScanMotorState> SetMotorEnabledAsync(IScanSessionService session, byte id, bool enabled, CancellationToken ct)
    {
        var original = await ReadMotorAsync(session, id, ct);
        if (original.Enabled == enabled)
            return original;
        ct.ThrowIfCancellationRequested();
        try
        {
            await session.SetMotorEnabledAsync(id, enabled, ct);
            var actual = await ReadMotorAsync(session, id, ct);
            ct.ThrowIfCancellationRequested();
            if (actual.Enabled != enabled)
                throw new IOException($"Motor {id + 1} enable status did not match the requested state.");
            return actual;
        }
        catch (Exception ex)
        {
            // Never re-enable a drive after a failed disable.
            await RecoverAsync(ex, () => session.SetMotorEnabledAsync(id, false, CancellationToken.None));
            throw;
        }
    }

    public async Task<ScanMotorState> MoveMotorAsync(IScanSessionService session, byte id, bool direction,
        uint steps, uint intervalNs, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfZero(steps);
        ArgumentOutOfRangeException.ThrowIfLessThan(intervalNs, ScanDebugConstants.MotionMinIntervalNs);
        var current = await ReadMotorAsync(session, id, ct);
        if (current.Running)
            throw new IOException($"Motor {id + 1} is already running.");
        if (!current.Enabled)
            throw new IOException($"Enable motor {id + 1} before moving it.");
        ct.ThrowIfCancellationRequested();
        try
        {
            var completed = await session.MoveMotorStepsAndWaitForCompletionAsync(id, direction, steps, intervalNs, ct);
            ct.ThrowIfCancellationRequested();
            if (completed.MotorId != id || completed.Running || completed.RemainingSteps != 0)
                throw new IOException($"Could not confirm completion for motor {id + 1}.");
            return completed;
        }
        catch (Exception ex)
        {
            await RecoverAsync(ex, () => session.StopMotorAsync(id, CancellationToken.None));
            // The motion-event polling loop may surface a timeout when it exits on cancellation.
            ct.ThrowIfCancellationRequested();
            throw;
        }
    }

    public async Task<ScanMotorState> StopMotorAsync(IScanSessionService session, byte id, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((int)id, ScanDebugConstants.MotionMotorCount);
        ct.ThrowIfCancellationRequested();
        try
        {
            await session.StopMotorAsync(id, ct);
            var actual = await ReadMotorAsync(session, id, ct);
            if (actual.Running)
                throw new IOException($"Motor {id + 1} is still running.");
            return actual;
        }
        catch (Exception ex)
        {
            await RecoverAsync(ex, () => session.StopMotorAsync(id, CancellationToken.None));
            throw;
        }
    }

    private async Task RecoverAsync(Exception error, params Func<Task>[] steps)
    {
        var failures = new List<Exception> { error };
        foreach (var step in steps)
        {
            try { await step(); }
            catch (Exception ex)
            {
                failures.Add(ex);
                logger.TryLog(PrismLogLevel.Critical, "Scanner.Engineering", "Scanner recovery failed.", ex);
            }
        }
        if (failures.Count > 1)
            throw new IOException($"Scanner recovery failed after '{error.Message}'. Check the device state.", new AggregateException(failures));
    }
}
