using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class CoreServiceLoggingTests
{
    [Fact]
    public async Task UnreadableSettings_KeepDefaultsAndLogOneWarningPerService()
    {
        var failure = new IOException("Settings file unavailable");
        var settings = new UnreadableSettings(failure);
        var logger = new RecordingLogger();
        var device = new ScanDeviceSettingsService(settings, logger);
        var transfer = new ScanTransferSettingsService(settings, logger);
        var color = new ScanColorManagementSettingsService(settings, logger);
        var calibration = new ScanCalibrationProfileRepository(new LocalSettingsScanCalibrationProfileStorage(settings), logger);

        await device.InitializeAsync();
        await transfer.InitializeAsync();
        await color.InitializeAsync();
        await calibration.InitializeAsync(CancellationToken.None);

        Assert.Equal(device.DefaultSettings.Normalize(), device.Settings);
        Assert.Equal(transfer.DefaultSettings, transfer.Settings);
        Assert.Equal(color.DefaultSettings, color.Settings);
        Assert.Empty(calibration.Snapshot.Profiles);
        Assert.Equal(
            [nameof(ScanDeviceSettingsService), nameof(ScanTransferSettingsService), nameof(ScanColorManagementSettingsService), nameof(ScanCalibrationProfileRepository)],
            logger.Entries.Select(entry => entry.Source));
        Assert.All(logger.Entries, entry =>
        {
            Assert.Equal(PrismLogLevel.Warning, entry.Level);
            Assert.Same(failure, entry.Exception);
            Assert.DoesNotContain(failure.Message, entry.Message);
        });
    }

    [Fact]
    public async Task FailedUsbRefresh_CompletesEvenIfLoggerThrows()
    {
        var failure = new IOException("Device enumeration unavailable");
        var logger = new RecordingLogger(throwOnLog: true);
        using var catalog = new UsbDeviceCatalog(() => throw failure, logger);

        await catalog.RefreshAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(nameof(UsbDeviceCatalog), entry.Source);
        Assert.Equal(PrismLogLevel.Error, entry.Level);
        Assert.Same(failure, entry.Exception);
    }

    [Fact]
    public async Task FailingSnapshotSubscriber_LogsAndAllowsOtherSubscribersToRun()
    {
        var failure = new InvalidOperationException("Subscriber failed");
        var logger = new RecordingLogger();
        var factory = new ScanWorkflowSessionCoordinatorTests.FakeScanSessionServiceFactory();
        await using var manager = new ScannerDeviceSessionManager(factory, new UsbUsageCoordinator(), logger: logger);
        var owner = new ScannerSessionOwner("scan", ScannerSessionOwnerType.ScanWorkflow, ScannerSessionOperation.Connect, DateTimeOffset.UtcNow, "lease");
        var received = 0;
        manager.SnapshotChanged += (_, _) => throw failure;
        manager.SnapshotChanged += (_, _) => received++;

        var result = await manager.ConnectAsync(owner, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotEmpty(logger.Entries);
        Assert.Equal(received, logger.Entries.Count);
        Assert.All(logger.Entries, entry =>
        {
            Assert.Equal(nameof(ScannerDeviceSessionManager), entry.Source);
            Assert.Equal(PrismLogLevel.Error, entry.Level);
            Assert.Same(failure, entry.Exception);
        });
    }

    private sealed class UnreadableSettings(Exception failure) : ILocalSettingsService
    {
        public Task<T?> ReadSettingAsync<T>(string key) => Task.FromException<T?>(failure);
        public Task SaveSettingAsync<T>(string key, T value) => throw new NotSupportedException();
    }

    private sealed class RecordingLogger(bool throwOnLog = false) : IPrismLogger
    {
        public List<(PrismLogLevel Level, string Source, string Message, Exception? Exception)> Entries { get; } = [];

        public void Log(PrismLogLevel level, string source, string message, Exception? exception = null, string? runId = null)
        {
            Entries.Add((level, source, message, exception));
            if (throwOnLog)
                throw new InvalidOperationException("Logger unavailable");
        }
    }
}
