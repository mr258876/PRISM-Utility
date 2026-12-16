using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Contracts.Services;

public interface IScanAdjustmentService
{
    Task<ScanAutofocusResult> AutoFocusAsync(IScanSessionService session, ScanAutofocusRequest request,
        ScanAdjustmentSource source, Action<string>? onStatus, Action<byte[], int, string>? onFrame, CancellationToken ct);

    Task<ScanAutoCalibrationCandidateResult> CalibrateAsync(IScanSessionService session, ScanCalibrationMode mode,
        ScanCalibrationRoiSettings roi, ScanAdjustmentSource source, Func<ScanCalibrationPrompt, Task<bool>> confirmTarget,
        Action<string>? onStatus, Action<byte[], int, string, ScanParameterSnapshot>? onFrame, CancellationToken ct);

    Task<T> RunWithCaptureSourceAsync<T>(IScanSessionService session, ScanAdjustmentSource source,
        Func<Task<T>> capture, CancellationToken ct);
}
