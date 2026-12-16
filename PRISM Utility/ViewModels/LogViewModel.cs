using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.ViewModels;

public partial class LogViewModel : ObservableRecipient, IDisposable
{
    private readonly IPrismLogService _log;
    private readonly IUiDispatcher _dispatcher;
    private readonly Queue<LogDisplayEntry> _recentEntries = new();
    private bool _isActive;
    private int _refreshQueued;
    private bool _disposed;

    [ObservableProperty]
    public partial string StatusText { get; set; }

    [ObservableProperty]
    public partial Visibility EmptyStateVisibility { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LevelFilter { get; set; } = "All";

    [ObservableProperty]
    public partial bool IsFollowing { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedEntry))]
    public partial LogDisplayEntry? SelectedEntry { get; set; }

    [ObservableProperty]
    public partial string CopyStatusText { get; set; } = string.Empty;

    public bool HasSelectedEntry => SelectedEntry is not null;
    public bool HasVisibleErrors => Entries.Any(entry => entry.IsError);
    public string EmptyStateText => _recentEntries.Count == 0
        ? "Log_StatusEmpty".GetLocalizedOrFallback("No log entries yet.")
        : "Log_NoMatches".GetLocalizedOrFallback("No entries match these filters.");
    public event EventHandler? VisibleEntriesChanged;

    public LogViewModel(IPrismLogService log, IUiDispatcher dispatcher)
    {
        _log = log;
        _dispatcher = dispatcher;
        StatusText = string.Empty;
        EmptyStateVisibility = Visibility.Visible;

        RefreshStatus();
    }

    public ObservableCollection<LogDisplayEntry> Entries { get; } = new();

    public void Activate()
    {
        if (_disposed || _isActive)
            return;
        _isActive = true;
        CopyStatusText = string.Empty;
        _log.EntryMirrored += OnEntryMirrored;
        RefreshFromLog();
    }

    public void Deactivate()
    {
        _isActive = false;
        _log.EntryMirrored -= OnEntryMirrored;
    }

    partial void OnSearchTextChanged(string value) => RefreshVisibleEntries();
    partial void OnLevelFilterChanged(string value) => RefreshVisibleEntries();
    partial void OnIsFollowingChanged(bool value)
    {
        if (value)
            VisibleEntriesChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetVisibleErrorsText()
        => string.Join(Environment.NewLine, Entries.Where(entry => entry.IsError).Select(entry => entry.Display));

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        _log.ClearRecentEntries();
        _recentEntries.Clear();
        RefreshVisibleEntries();
    }

    private bool CanClear()
        => _recentEntries.Count > 0;

    private void OnEntryMirrored(object? sender, PrismLogEntry entry)
    {
        // Drain bursts once per dispatcher turn, without keeping a second backlog of log messages.
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 0 && !_dispatcher.TryEnqueue(DrainPendingEntries))
            Interlocked.Exchange(ref _refreshQueued, 0);
    }

    private void DrainPendingEntries()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);
        if (_isActive && !_disposed)
            RefreshFromLog();
    }

    private void RefreshFromLog()
    {
        // The current snapshot is authoritative even after Clear, reentry or out-of-order callbacks.
        var snapshot = _log.RecentEntries;
        var start = Math.Max(0, snapshot.Count - PrismLogEntry.RecentLimit);
        while (_recentEntries.TryPeek(out var expired)
            && (snapshot.Count == 0 || !ReferenceEquals(expired.Entry, snapshot[start])))
        {
            _recentEntries.Dequeue();
            if (Entries.Count > 0 && ReferenceEquals(Entries[0], expired))
                Entries.RemoveAt(0);
            if (ReferenceEquals(SelectedEntry, expired))
                SelectedEntry = null;
        }
        for (var index = start + _recentEntries.Count; index < snapshot.Count; index++)
        {
            var display = new LogDisplayEntry(snapshot[index]);
            _recentEntries.Enqueue(display);
            if (LogEntryPresentation.Matches(display, SearchText, LevelFilter))
                Entries.Add(display);
        }
        RefreshStatus();
        VisibleEntriesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshVisibleEntries()
    {
        Entries.Clear();
        foreach (var entry in _recentEntries.Where(entry => LogEntryPresentation.Matches(entry, SearchText, LevelFilter)))
            Entries.Add(entry);
        if (SelectedEntry is not null && !Entries.Contains(SelectedEntry))
            SelectedEntry = null;
        CopyStatusText = string.Empty;
        RefreshStatus();
        VisibleEntriesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshStatus()
    {
        StatusText = "Log_FilteredStatus".GetLocalizedFormatOrFallback("Showing {0} of {1} entries · latest {2} retained", Entries.Count, _recentEntries.Count, PrismLogEntry.RecentLimit);
        EmptyStateVisibility = Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(HasVisibleErrors));
        ClearCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        Deactivate();
        _disposed = true;
    }
}
