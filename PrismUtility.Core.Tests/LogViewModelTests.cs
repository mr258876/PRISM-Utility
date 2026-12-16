using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.ViewModels;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class LogViewModelTests
{
    [Theory]
    [InlineData(PrismLogLevel.Debug, "[ERROR] ACK monitor timed out")]
    [InlineData(PrismLogLevel.Info, "上次加载失败，现已恢复。")]
    [InlineData(PrismLogLevel.Warning, "扫描已取消。")]
    [InlineData(PrismLogLevel.Error, "Device disconnected")]
    [InlineData(PrismLogLevel.Critical, "[INFO] Shutdown requested")]
    public void Filter_UsesRecordedLevelRegardlessOfMessage(PrismLogLevel level, string message)
    {
        var log = new FakeLog();
        foreach (var candidate in Enum.GetValues<PrismLogLevel>())
            log.Log(candidate, "Scan", message);
        using var viewModel = new LogViewModel(log, new QueuedDispatcher());
        viewModel.Activate();

        viewModel.LevelFilter = level.ToString();

        var entry = Assert.Single(viewModel.Entries);
        Assert.Equal(level, entry.Level);
        Assert.Equal(message, entry.Entry.Message);
        Assert.False(string.IsNullOrWhiteSpace(entry.LevelText));
    }

    [Fact]
    public void Filters_CombineSearchAndLevel_AndCopyOnlyVisibleErrorsAndCriticalEntries()
    {
        var log = new FakeLog();
        log.Log(PrismLogLevel.Error, "Scan.Status", "load failed: red");
        log.Log(PrismLogLevel.Error, "Scan.Status", "load failed: blue");
        log.Log(PrismLogLevel.Info, "Scan.Diagnostic", "red channel ready");
        log.Log(PrismLogLevel.Critical, "Scan.Status", "red channel lost", new IOException("disk full"), "job-7");
        using var viewModel = new LogViewModel(log, new QueuedDispatcher());
        viewModel.Activate();

        viewModel.SearchText = " RED ";
        Assert.Equal(3, viewModel.Entries.Count);
        Assert.Equal(viewModel.Entries[0].Display + Environment.NewLine + viewModel.Entries[2].Display,
            viewModel.GetVisibleErrorsText());

        viewModel.LevelFilter = "Error";
        Assert.Equal("load failed: red", Assert.Single(viewModel.Entries).Entry.Message);
        Assert.True(viewModel.HasVisibleErrors);
        Assert.DoesNotContain("blue", viewModel.GetVisibleErrorsText(), StringComparison.Ordinal);

        viewModel.LevelFilter = "Critical";
        var critical = Assert.Single(viewModel.Entries);
        Assert.True(viewModel.HasVisibleErrors);
        Assert.Equal(critical.Display, viewModel.GetVisibleErrorsText());
        Assert.Contains("[Critical]", critical.Display, StringComparison.Ordinal);
        Assert.DoesNotContain("[Critical]", critical.RowText, StringComparison.Ordinal);
        Assert.Contains("[run=job-7]", critical.RowText, StringComparison.Ordinal);
        Assert.Contains("disk full", critical.RowText, StringComparison.Ordinal);

        viewModel.LevelFilter = "Info";
        Assert.Equal("red channel ready", Assert.Single(viewModel.Entries).Entry.Message);
        Assert.False(viewModel.HasVisibleErrors);
        Assert.Empty(viewModel.GetVisibleErrorsText());

        viewModel.SearchText = "no match";
        Assert.Empty(viewModel.Entries);
        Assert.True(viewModel.ClearCommand.CanExecute(null));
    }

    [Fact]
    public void Reentry_ResubscribesOnceAndRejectsQueuedEventsFromPreviousActivation()
    {
        var log = new FakeLog();
        var dispatcher = new QueuedDispatcher();
        using var viewModel = new LogViewModel(log, dispatcher);
        viewModel.Activate();
        viewModel.Activate();
        Assert.Equal(1, log.SubscriberCount);

        log.Log(PrismLogLevel.Info, "Scan", "before leaving");
        viewModel.Deactivate();
        Assert.Equal(0, log.SubscriberCount);
        log.Log(PrismLogLevel.Info, "Scan", "while away");
        viewModel.Activate();
        dispatcher.Drain();

        Assert.Equal(new[] { "before leaving", "while away" }, viewModel.Entries.Select(entry => entry.Entry.Message));
        Assert.Equal(1, log.SubscriberCount);
        viewModel.Dispose();
        Assert.Equal(0, log.SubscriberCount);
    }

    [Fact]
    public void Clear_DoesNotRestoreEntriesAlreadyQueuedForTheUi()
    {
        var log = new FakeLog();
        var dispatcher = new QueuedDispatcher();
        log.Log(PrismLogLevel.Info, "Scan", "initial");
        using var viewModel = new LogViewModel(log, dispatcher);
        viewModel.Activate();
        log.Log(PrismLogLevel.Info, "Scan", "queued before clear");

        viewModel.ClearCommand.Execute(null);
        dispatcher.Drain();

        Assert.Empty(viewModel.Entries);
        Assert.Empty(log.RecentEntries);
        Assert.False(viewModel.ClearCommand.CanExecute(null));
        log.Log(PrismLogLevel.Info, "Scan", "new after clear");
        dispatcher.Drain();
        Assert.Equal("new after clear", Assert.Single(viewModel.Entries).Entry.Message);
    }

    [Fact]
    public void Clear_RejectsAnEntryRecordedBeforeClearButNotifiedAfterwards()
    {
        var log = new FakeLog();
        var dispatcher = new QueuedDispatcher();
        log.Log(PrismLogLevel.Info, "Scan", "initial");
        using var viewModel = new LogViewModel(log, dispatcher);
        viewModel.Activate();
        var delayedEntry = log.RecordWithoutNotification(PrismLogLevel.Info, "Scan", "recorded before clear");

        viewModel.ClearCommand.Execute(null);
        log.Notify(delayedEntry);
        dispatcher.Drain();

        Assert.Empty(viewModel.Entries);
        Assert.Empty(log.RecentEntries);
        log.Log(PrismLogLevel.Info, "Scan", "recorded after clear");
        dispatcher.Drain();
        Assert.Equal("recorded after clear", Assert.Single(viewModel.Entries).Entry.Message);
    }

    [Fact]
    public void PausedFollowing_StillReceivesLogsAndKeepsOnlyLatestFiveHundred()
    {
        var log = new FakeLog();
        var dispatcher = new QueuedDispatcher();
        using var viewModel = new LogViewModel(log, dispatcher);
        viewModel.Activate();
        viewModel.IsFollowing = false;
        log.Log(PrismLogLevel.Info, "Scan", "0");
        dispatcher.Drain();
        viewModel.SelectedEntry = Assert.Single(viewModel.Entries);
        for (var index = 1; index <= 510; index++)
            log.Log(PrismLogLevel.Info, "Scan", index.ToString());
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();

        Assert.False(viewModel.IsFollowing);
        Assert.Equal(500, viewModel.Entries.Count);
        Assert.Equal("11", viewModel.Entries[0].Entry.Message);
        Assert.Equal("510", viewModel.Entries[^1].Entry.Message);
        Assert.Null(viewModel.SelectedEntry);
    }

    [Fact]
    public void NewEntries_RespectActiveFiltersWithoutDiscardingOtherRetainedEntries()
    {
        var log = new FakeLog();
        var dispatcher = new QueuedDispatcher();
        using var viewModel = new LogViewModel(log, dispatcher);
        viewModel.Activate();
        viewModel.LevelFilter = "Error";
        log.Log(PrismLogLevel.Info, "Scan", "ready");
        log.Log(PrismLogLevel.Error, "Scan", "scan failed");
        dispatcher.Drain();
        Assert.Single(viewModel.Entries);

        viewModel.LevelFilter = "All";
        Assert.Equal(2, viewModel.Entries.Count);
    }

    [Fact]
    public void Burst_UsesRecordedOrderAndPreservesDistinctEntriesWithIdenticalValues()
    {
        var log = new FakeLog();
        var dispatcher = new QueuedDispatcher();
        using var viewModel = new LogViewModel(log, dispatcher);
        viewModel.Activate();

        var first = log.RecordWithoutNotification(PrismLogLevel.Info, "Scan", "same");
        var second = log.RecordWithoutNotification(PrismLogLevel.Info, "Scan", "same");
        log.Notify(second);
        log.Notify(first);
        log.Notify(first);
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();
        Assert.Equal(2, viewModel.Entries.Count);
        Assert.Same(first, viewModel.Entries[0].Entry);
        Assert.Same(second, viewModel.Entries[1].Entry);

        var selection = viewModel.SelectedEntry = viewModel.Entries[1];
        for (var i = 0; i < PrismLogEntry.RecentLimit - 1; i++)
            log.Log(PrismLogLevel.Debug, "Scan", "next");
        dispatcher.Drain();
        Assert.Same(selection, viewModel.SelectedEntry);
        Assert.Same(selection, viewModel.Entries[0]);
    }

    [Fact]
    public void RejectedDispatch_IsRetriedOnNextNotification()
    {
        var log = new FakeLog();
        var dispatcher = new QueuedDispatcher { Accepting = false };
        using var viewModel = new LogViewModel(log, dispatcher);
        viewModel.Activate();
        log.Log(PrismLogLevel.Info, "Scan", "first");
        Assert.Empty(viewModel.Entries);

        dispatcher.Accepting = true;
        log.Log(PrismLogLevel.Info, "Scan", "second");
        dispatcher.Drain();
        Assert.Equal(new[] { "first", "second" }, viewModel.Entries.Select(entry => entry.Entry.Message));
    }

    private sealed class QueuedDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> _actions = new();
        public int PendingCount => _actions.Count;
        public bool Accepting { get; set; } = true;
        public bool TryEnqueue(Action action)
        {
            if (!Accepting)
                return false;
            _actions.Enqueue(action);
            return true;
        }
        public void Drain() { while (_actions.TryDequeue(out var action)) action(); }
    }

    private sealed class FakeLog : IPrismLogService
    {
        private readonly List<PrismLogEntry> _entries = new();
        public event EventHandler<PrismLogEntry>? EntryMirrored;
        public int SubscriberCount => EntryMirrored?.GetInvocationList().Length ?? 0;
        public IReadOnlyList<PrismLogEntry> RecentEntries => _entries.ToArray();
        public void Log(PrismLogLevel level, string source, string message, Exception? exception = null, string? runId = null)
            => Notify(RecordWithoutNotification(level, source, message, exception, runId));
        public PrismLogEntry RecordWithoutNotification(PrismLogLevel level, string source, string message,
            Exception? exception = null, string? runId = null)
        {
            var entry = new PrismLogEntry(DateTimeOffset.UnixEpoch, source, message, level, runId, exception?.ToString());
            _entries.Add(entry);
            if (_entries.Count > PrismLogEntry.RecentLimit)
                _entries.RemoveAt(0);
            return entry;
        }
        public void Notify(PrismLogEntry entry) => EntryMirrored?.Invoke(this, entry);
        public void ClearRecentEntries() => _entries.Clear();
        public Task FlushAsync() => Task.CompletedTask;
        public Task ShutdownAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
