using System.Text;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class PrismLogServiceTests
{
    private readonly PrismLogSettingsService _settings = new(new Set003RecordingLocalSettings());

    [Theory]
    [InlineData(PrismLogLevel.Debug, "失败")]
    [InlineData(PrismLogLevel.Info, "[ERROR] timed out")]
    [InlineData(PrismLogLevel.Warning, "完成")]
    [InlineData(PrismLogLevel.Error, "Ready")]
    [InlineData(PrismLogLevel.Critical, "[info] 成功")]
    public void ExplicitLevel_IsIndependentOfMessageLanguageAndMarkers(PrismLogLevel level, string message)
    {
        var log = new PrismLogService(_settings);
        var notifications = new List<PrismLogEntry>();
        log.EntryMirrored += (_, entry) => notifications.Add(entry);

        log.Log(level, "Scan", message);

        var entry = Assert.Single(log.RecentEntries);
        Assert.Same(entry, Assert.Single(notifications));
        Assert.Equal(level, entry.Level);
        Assert.Equal(message, entry.Message);
        Assert.EndsWith($"[{level}] [Scan] {message}", entry.Display);
    }

    [Fact]
    public async Task ConcurrentRuns_IsolateNestedIdsAndRestoreOuterScope()
    {
        var log = new PrismLogService(_settings);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task WriteChildAsync(string id)
        {
            using var child = PrismLogContext.BeginRun(id);
            await release.Task;
            log.Log(PrismLogLevel.Debug, "Scan", id);
        }

        using (PrismLogContext.BeginRun("outer"))
        {
            var first = WriteChildAsync("first");
            var second = WriteChildAsync("second");
            release.SetResult();
            await Task.WhenAll(first, second);
            log.Log(PrismLogLevel.Info, "Scan", "override", runId: "override");
            log.Log(PrismLogLevel.Info, "Scan", "outer");
        }

        Assert.Null(PrismLogContext.CurrentRunId);
        Assert.Equal(4, log.RecentEntries.Count);
        Assert.All(log.RecentEntries, entry => Assert.Equal(entry.Message, entry.RunId));
    }

    [Fact]
    public void RecentEntries_KeepLast500InOrderAndReturnStableSnapshots()
    {
        var log = new PrismLogService(_settings);
        for (var i = 0; i < 510; i++)
            log.Log(PrismLogLevel.Debug, "Scan", i.ToString());

        var snapshot = log.RecentEntries;
        log.ClearRecentEntries();

        Assert.Empty(log.RecentEntries);
        Assert.Equal(Enumerable.Range(10, 500).Select(i => i.ToString()), snapshot.Select(entry => entry.Message));
    }

    [Fact]
    public async Task FileSwitch_OnlyAppendsEnabledEntriesInOrderEvenAfterClearingMemory()
    {
        await using var files = new LogFiles(_settings);
        var log = files.Service;
        log.Log(PrismLogLevel.Info, "Scan", "before");
        await _settings.SetFileLogEnabledAsync(true);
        for (var i = 0; i < 100; i++)
            log.Log(PrismLogLevel.Info, "Scan", $"批次 {i}");
        await _settings.SetFileLogEnabledAsync(false);
        log.Log(PrismLogLevel.Info, "Scan", "disabled");
        await _settings.SetFileLogEnabledAsync(true);
        log.Log(PrismLogLevel.Info, "Scan", "after");
        var expected = log.RecentEntries.Where(entry => entry.Message is not ("before" or "disabled")).Select(entry => entry.Display);
        log.ClearRecentEntries();
        await log.FlushAsync();

        var lines = await File.ReadAllLinesAsync(files.Path);
        Assert.Equal(101, lines.Length);
        Assert.Equal(expected, lines);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Rotation_CountsUtf8BytesAndNewlineAndAllowsExactFit(int overflowBytes)
    {
        const string message = "扫描开始";
        const string previous = "previous log\r\n";
        var sample = new PrismLogEntry(DateTimeOffset.Now, "Scan", message, PrismLogLevel.Info);
        var limit = Encoding.UTF8.GetByteCount(previous + sample.Display + Environment.NewLine) - overflowBytes;
        await using var files = new LogFiles(_settings, limit);
        await _settings.SetFileLogEnabledAsync(true);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(files.Path)!);
        await File.WriteAllTextAsync(files.Path, previous);

        files.Service.Log(PrismLogLevel.Info, "Scan", message);
        await files.Service.FlushAsync();

        var appended = Assert.Single(files.Service.RecentEntries).Display + Environment.NewLine;
        Assert.Equal(overflowBytes == 0 ? previous + appended : appended, await File.ReadAllTextAsync(files.Path));
        if (overflowBytes == 0)
            Assert.False(File.Exists(files.Path + ".1"));
        else
            Assert.Equal(previous, await File.ReadAllTextAsync(files.Path + ".1"));
    }

    [Fact]
    public async Task Rotation_KeepsFourNewestBackupsAndPreservesOversizedExceptionAsOneRecord()
    {
        await using var files = new LogFiles(_settings, limit: 1);
        await _settings.SetFileLogEnabledAsync(true);
        var log = files.Service;
        var failure = new IOException("读取失败", new InvalidOperationException("offline"));
        for (var i = 0; i < 5; i++)
            log.Log(PrismLogLevel.Info, "Scan", $"pass {i}");
        log.Log(PrismLogLevel.Error, "Scan", "Transfer failed", failure, "scan-42");
        log.Log(PrismLogLevel.Info, "Scan", "recovered");
        await log.ShutdownAsync();

        var entries = log.RecentEntries;
        Assert.Equal(failure.ToString(), entries[^2].ExceptionText);
        Assert.Contains("[run=scan-42] Transfer failed" + Environment.NewLine + failure, entries[^2].Display);
        Assert.Equal(entries[^1].Display + Environment.NewLine, await File.ReadAllTextAsync(files.Path));
        for (var i = 1; i <= 4; i++)
            Assert.Equal(entries[^(i + 1)].Display + Environment.NewLine, await File.ReadAllTextAsync($"{files.Path}.{i}"));
        Assert.False(File.Exists(files.Path + ".5"));
    }

    private sealed class LogFiles : IAsyncDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("PrismLogTests-");
        public PrismLogService Service { get; }
        public string Path { get; }

        public LogFiles(IPrismLogSettingsService settings, long limit = PrismLogService.DefaultFileSizeLimit)
        {
            Service = new PrismLogService(settings, _directory.FullName, fileSizeLimit: limit);
            Path = ApplicationDataPathResolver.Resolve(_directory.FullName).DebugOutputLogPath;
        }

        public async ValueTask DisposeAsync()
        {
            await Service.ShutdownAsync();
            _directory.Delete(recursive: true);
        }
    }
}
