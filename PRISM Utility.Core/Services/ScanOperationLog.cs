using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Core.Services;

internal static class ScanOperationLog
{
    // One scope spans all passes or calibration probes, including their cleanup.
    public static async Task<T> RunAsync<T>(IPrismLogger? logger, string source, string operation,
        Func<Task<T>> execute, string? runId = null)
    {
        using var run = PrismLogContext.CurrentRunId is null ? PrismLogContext.BeginRun(runId) : null;
        logger.TryLog(PrismLogLevel.Info, source, $"{operation} started.");
        try
        {
            var result = await execute();
            logger.TryLog(PrismLogLevel.Info, source, $"{operation} completed.");
            return result;
        }
        catch (OperationCanceledException)
        {
            logger.TryLog(PrismLogLevel.Warning, source, $"{operation} canceled.");
            throw;
        }
        catch (Exception ex)
        {
            logger.TryLog(PrismLogLevel.Error, source, $"{operation} failed.", ex);
            throw;
        }
    }
}
