namespace PRISM_Utility.Core.Services;

/// <summary>Correlates messages within one async operation without sharing IDs between concurrent scans.</summary>
public static class PrismLogContext
{
    private static readonly AsyncLocal<string?> RunId = new();

    public static string? CurrentRunId => RunId.Value;

    public static IDisposable BeginRun(string? runId = null)
    {
        var scope = new RunScope(RunId.Value);
        RunId.Value = string.IsNullOrWhiteSpace(runId) ? Guid.NewGuid().ToString("N")[..8] : runId;
        return scope;
    }

    private sealed class RunScope(string? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            RunId.Value = previous;
            _disposed = true;
        }
    }
}
