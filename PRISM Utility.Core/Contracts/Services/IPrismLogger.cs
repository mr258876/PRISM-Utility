namespace PRISM_Utility.Core.Contracts.Services;

public enum PrismLogLevel { Debug, Info, Warning, Error, Critical }

public interface IPrismLogger
{
    void Log(PrismLogLevel level, string source, string message, Exception? exception = null, string? runId = null);
}

public static class PrismLoggerExtensions
{
    // Reporting a failure must not mask the original exception or interrupt cleanup.
    public static void TryLog(this IPrismLogger? logger, PrismLogLevel level, string source, string message,
        Exception? exception = null, string? runId = null)
    {
        try
        {
            logger?.Log(level, source, message, exception, runId);
        }
        catch (Exception)
        {
            // No recursive logging if the logger itself is unavailable.
        }
    }
}
