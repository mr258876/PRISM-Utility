using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "App001")]
public sealed class UnhandledExceptionReporterTests
{
    [Fact]
    public void Report_MirrorsNestedExceptionWithoutFallback()
    {
        var log = new PrismLogService(new PrismLogSettingsService(new Set003RecordingLocalSettings()));
        var debugFallback = new List<string>();
        var traceFallback = new List<string>();
        var exception = new Exception(message: null, innerException: new IOException("nested file scheduling failure"));

        var reportFailure = InvokeReport(
            exception,
            log,
            debugFallback.Add,
            traceFallback.Add);

        Assert.Null(reportFailure);
        var entry = Assert.Single(log.RecentEntries);
        Assert.Equal(PrismLogLevel.Critical, entry.Level);
        Assert.Equal("WinUI.UnhandledException", entry.Source);
        Assert.Contains("nested file scheduling failure", entry.ExceptionText, StringComparison.Ordinal);
        Assert.Empty(debugFallback);
        Assert.Empty(traceFallback);
    }

    [Fact]
    public void Report_WhenMirrorThrowsForFileSchedulingFailure_AttemptsBothFallbacksAndDoesNotThrow()
    {
        var debugFallback = new List<string>();
        var traceFallback = new List<string>();
        var exception = new InvalidOperationException("top-level failure", new IOException("file scheduling failure"));

        var reportFailure = InvokeReport(
            exception,
            new FailingLogger(),
            debugFallback.Add,
            traceFallback.Add);

        Assert.Null(reportFailure);
        Assert.Contains("file scheduling failure", Assert.Single(debugFallback), StringComparison.Ordinal);
        Assert.Contains("file scheduling failure", Assert.Single(traceFallback), StringComparison.Ordinal);
    }

    [Fact]
    public void Report_WhenMirrorAndDebugFallbackThrow_StillAttemptsTraceAndDoesNotThrow()
    {
        var traceFallback = new List<string>();
        var exception = new InvalidOperationException("log subscriber failure");

        var reportFailure = InvokeReport(
            exception,
            new FailingLogger(),
            _ => throw new InvalidOperationException("debug listener failure"),
            traceFallback.Add);

        Assert.Null(reportFailure);
        Assert.Contains("log subscriber failure", Assert.Single(traceFallback), StringComparison.Ordinal);
    }

    private static Exception? InvokeReport(Exception exception, IPrismLogger logger, Action<string> debugFallback, Action<string> traceFallback)
        => Record.Exception(() => UnhandledExceptionReporter.Report(exception, logger, debugFallback, traceFallback));

    private sealed class FailingLogger : IPrismLogger
    {
        public void Log(PrismLogLevel level, string source, string message, Exception? exception = null, string? runId = null)
            => throw new IOException("Logging failed.");
    }
}
