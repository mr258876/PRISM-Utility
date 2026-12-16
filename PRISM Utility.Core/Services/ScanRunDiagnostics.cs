using System.Diagnostics;
using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Core.Services;

internal sealed class ScanRunDiagnostics(IPrismLogger? logger, Action<string>? onDiagnostic)
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly string? _runId = PrismLogContext.CurrentRunId;

    public long ElapsedMilliseconds => _watch.ElapsedMilliseconds;

    public void Report(string message, PrismLogLevel level = PrismLogLevel.Debug, Exception? exception = null)
    {
        var timedMessage = $"[{ElapsedMilliseconds,6} ms] {message}";
        logger.TryLog(level, "Scan.Diagnostic", timedMessage, exception, _runId);

        // Preserve the callback's existing text format without repeating the run ID in the log.
        try
        {
            onDiagnostic?.Invoke($"[ScanDebug][run={_runId}]{timedMessage}");
        }
        catch (Exception ex)
        {
            logger.TryLog(PrismLogLevel.Warning, "Scan.Diagnostic", "Scan diagnostic callback failed.", ex, _runId);
        }
    }
}
