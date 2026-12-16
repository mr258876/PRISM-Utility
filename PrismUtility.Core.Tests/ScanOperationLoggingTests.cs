using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class ScanOperationLoggingTests
{
    private readonly PrismLogService _log = new(new PrismLogSettingsService(new Set003RecordingLocalSettings()));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Acquisition_WithoutUiCallbacks_LogsEachSegmentOnce(int segments)
    {
        var scanner = new ScanFifoClearTests.Scanner();

        var result = await scanner.RunAsync(segments: segments, logger: _log);

        Assert.True(result.Success, result.Message);
        var entries = _log.RecentEntries;
        var runId = Assert.Single(entries.Select(entry => entry.RunId).Distinct());
        Assert.False(string.IsNullOrWhiteSpace(runId));
        Assert.Null(PrismLogContext.CurrentRunId);
        Assert.All(entries, entry => Assert.Equal("Scan.Diagnostic", entry.Source));
        Assert.Equal(segments, entries.Count(entry => entry.Level == PrismLogLevel.Debug
            && entry.Message.Contains("START_SCAN sent", StringComparison.Ordinal)));
        Assert.Equal(PrismLogLevel.Info, entries[^1].Level);
    }

    [Fact]
    public async Task Acquisition_UsesParentRunId_AndStillReportsToLegacyObserver()
    {
        using var run = PrismLogContext.BeginRun("sample-42");
        var scanner = new ScanFifoClearTests.Scanner { FailClearAt = 1 };
        var diagnostics = new List<string>();

        var result = await scanner.RunAsync(logger: _log, onDiagnostic: diagnostics.Add);

        Assert.False(result.Success);
        Assert.Equal("sample-42", PrismLogContext.CurrentRunId);
        var entries = _log.RecentEntries;
        Assert.Equal(entries.Count, diagnostics.Count);
        Assert.All(entries, entry =>
        {
            Assert.Equal("sample-42", entry.RunId);
            Assert.DoesNotContain("[run=", entry.Message);
            Assert.Contains($"[ScanDebug][run=sample-42]{entry.Message}", diagnostics);
        });
        var error = Assert.Single(entries, entry => entry.Level == PrismLogLevel.Error);
        Assert.Contains("IOException", error.ExceptionText);
        Assert.Contains("EP2", error.Message);
    }

    [Fact]
    public async Task Acquisition_ThrowingDiagnosticObserver_DoesNotTurnCancellationIntoFailure()
    {
        var scanner = new ScanFifoClearTests.Scanner { CancelOnClear = true };

        var result = await scanner.RunAsync(logger: _log, onDiagnostic: _ => throw new InvalidOperationException("observer"));

        Assert.Equal("Scan stopped.", result.Message);
        Assert.True(result.IsCanceled);
        Assert.Throws<OperationCanceledException>(() => result.ThrowIfCanceled(CancellationToken.None));
        Assert.Contains(_log.RecentEntries, entry => entry.Level == PrismLogLevel.Warning
            && entry.Message.Contains("Scan canceled", StringComparison.Ordinal));
        Assert.DoesNotContain(_log.RecentEntries, entry => entry.Level == PrismLogLevel.Error);
    }

    [Fact]
    public async Task Workflow_Disconnected_LogsOriginalFailureAndDoesNotReportSuccess()
    {
        using var session = new ScanWorkflowSessionCoordinatorTests.FakeScanSessionServiceFactory().CreateSession();
        var service = new ScanWorkflowService(new ScanParameterService(new ScanProtocolService()), new ScanIlluminationService(),
            new ScanTransferSettingsService(new Set003RecordingLocalSettings()), _log);
        var profile = new ScanParameterSnapshot(0, 0, 0, 0, 0, ScanDebugConstants.MinSysClockKhz);
        var request = new ScanWorkflowRequest(1, false, [100, 100, 100, 100], ["Red", "Green", "Blue", "IR"],
            [profile, profile, profile, profile], 0, 0, true, false, 0, profile.SysClockKhz, EnableMotorTransport: false);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteAsync(session, request, CancellationToken.None));

        var entries = _log.RecentEntries;
        Assert.Equal(new[] { PrismLogLevel.Info, PrismLogLevel.Error }, entries.Select(entry => entry.Level));
        Assert.All(entries, entry => Assert.Equal("Scan.Workflow", entry.Source));
        Assert.NotNull(entries[0].RunId);
        Assert.Equal(entries[0].RunId, entries[1].RunId);
        Assert.Contains(failure.Message, entries[1].ExceptionText);
    }

    [Fact]
    public async Task Calibration_UserDeclinesPrompt_LogsCancellationAsWarning()
    {
        using var session = new ScanWorkflowSessionCoordinatorTests.FakeScanSessionServiceFactory().CreateSession();
        var service = new ScanAutoCalibrationService(new ScanParameterService(new ScanProtocolService()),
            new ScanImageDecoder(), new ScanTransferSettingsService(new Set003RecordingLocalSettings()), _log);
        var profile = new ScanParameterSnapshot(0, 0, 0, 0, 0, ScanDebugConstants.MinSysClockKhz);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.AutoBlackAdjustAsync(session, profile,
            ScanCalibrationRoiSettings.CreateDefault(), _ => Task.FromResult(false), null, null, null, CancellationToken.None));

        Assert.All(_log.RecentEntries, entry => Assert.Equal("Scan.Calibration", entry.Source));
        Assert.Equal(new[] { PrismLogLevel.Info, PrismLogLevel.Warning }, _log.RecentEntries.Select(entry => entry.Level));
    }
}

public sealed partial class ScanDebugCalibrationStatusTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppedCapture_OnlyActualFailuresCreateErrorNotices(bool canceled)
    {
        var session = new StatusSession(isConnected: true, startScan: (_, _, _) =>
            Task.FromResult(new ScanStartResult(false, "Same message", null) { IsCanceled = canceled }));
        var harness = await StatusHarness.CreateAsync(EmptyProfiles, null, attachRuntimeBindings: true, connected: true,
            scanSession: session, sessionCoordinator: new StatusSessionCoordinator(session, useConnectedSession: true));

        await InvokeRunSingleScanAsync(harness.ViewModel, 1, CancellationToken.None);
        await harness.FlushAsync();

        Assert.Equal(!canceled, harness.ViewModel.OperationNotices.Any(notice => notice.Target == "Scan"));
    }
}
