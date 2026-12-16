using System.Diagnostics;
using System.Text;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;

namespace PRISM_Utility.Core.Services;

public sealed class PrismLogService : IPrismLogService
{
    public const long DefaultFileSizeLimit = 10 * 1024 * 1024;
    public const int BackupCount = 4;
    private readonly long _fileSizeLimit;
    private readonly PrismLogLevel _minimumLevel;

    [ThreadStatic]
    private static Stack<PrismLogService>? s_diagnosticDispatchStack;

    private readonly IPrismLogSettingsService _settingsService;
    private readonly object _appendWorkGate = new();
    private readonly object _recentEntriesGate = new();
    private readonly List<AppendWork> _appendWork = new();
    private readonly Queue<PrismLogEntry> _recentEntries = new();
    private readonly string _logFilePath;
    private readonly Func<string, Task> _fileAppendScheduler;
    private readonly Action<string> _diagnosticSink;
    private bool _acceptFileAppends = true;
    private Task _defaultAppendTail = Task.CompletedTask;
    private Task? _shutdownTask;

    public PrismLogService(
        IPrismLogSettingsService settingsService,
        string? applicationDataFolder = null,
        Func<string, Task>? fileAppendScheduler = null,
        Action<string>? diagnosticSink = null,
        long fileSizeLimit = DefaultFileSizeLimit,
        string? logFilePath = null,
        PrismLogLevel minimumLevel = PrismLogLevel.Debug)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fileSizeLimit);
        _fileSizeLimit = fileSizeLimit;
        _settingsService = settingsService;

        _minimumLevel = minimumLevel;
        _logFilePath = logFilePath is null
            ? ApplicationDataPathResolver.Resolve(applicationDataFolder).DebugOutputLogPath
            : Path.GetFullPath(logFilePath);
        _fileAppendScheduler = fileAppendScheduler ?? ScheduleDefaultAppendAsync;
        _diagnosticSink = diagnosticSink ?? WriteDefaultDiagnostic;
    }

    public event EventHandler<PrismLogEntry>? EntryMirrored;

    public IReadOnlyList<PrismLogEntry> RecentEntries
    {
        get
        {
            lock (_recentEntriesGate)
            {
                return _recentEntries.ToArray();
            }
        }
    }

    public void Log(PrismLogLevel level, string source, string message, Exception? exception = null, string? runId = null)
    {
        if (level < _minimumLevel || (string.IsNullOrWhiteSpace(message) && exception is null))
            return;

        var entry = new PrismLogEntry(DateTimeOffset.Now, source, message, level,
            runId ?? PrismLogContext.CurrentRunId, FormatException(exception));
        AddRecentEntry(entry);

        if (_settingsService.IsDebugConsoleEnabled)
        {
            try
            {
                var line = entry.Display;
                Debug.WriteLine(line);
                Trace.WriteLine(line);
            }
            catch (Exception ex)
            {
                ReportDiagnostic($"[PrismLog] Console listener failed: {ex.Message}");
            }
        }

        if (_settingsService.IsFileLogEnabled)
            QueueFileAppend(entry.Display);

        NotifySubscribers(entry);
    }

    private static string? FormatException(Exception? exception)
    {
        try
        {
            return exception?.ToString();
        }
        catch (Exception)
        {
            return exception?.GetType().FullName;
        }
    }

    public Task FlushAsync()
    {
        Task[] appendCompletions;
        lock (_appendWorkGate)
        {
            appendCompletions = _appendWork.Select(work => work.Completion.Task).ToArray();
        }

        return Task.WhenAll(appendCompletions);
    }

    public Task ShutdownAsync(CancellationToken ct = default)
    {
        if (IsDispatchingDiagnosticOnCurrentThread)
            return Task.CompletedTask;

        Task shutdownTask;
        lock (_appendWorkGate)
        {
            if (_shutdownTask is not null)
                shutdownTask = _shutdownTask;
            else
            {
                _acceptFileAppends = false;
                _shutdownTask = Task.WhenAll(_appendWork.Select(work => work.Completion.Task));
                shutdownTask = _shutdownTask;
            }
        }

        return ct.CanBeCanceled ? shutdownTask.WaitAsync(ct) : shutdownTask;
    }

    public void ClearRecentEntries()
    {
        lock (_recentEntriesGate)
        {
            _recentEntries.Clear();
        }
    }

    private void AddRecentEntry(PrismLogEntry entry)
    {
        lock (_recentEntriesGate)
        {
            if (_recentEntries.Count == PrismLogEntry.RecentLimit)
                _recentEntries.Dequeue();
            _recentEntries.Enqueue(entry);
        }
    }

    private void NotifySubscribers(PrismLogEntry entry)
    {
        var subscribers = EntryMirrored?.GetInvocationList();
        if (subscribers is null)
            return;

        foreach (var subscriber in subscribers)
        {
            try
            {
                ((EventHandler<PrismLogEntry>)subscriber)(this, entry);
            }
            catch (Exception ex)
            {
                ReportSubscriberFailure(ex);
            }
        }
    }

    private void ReportSubscriberFailure(Exception exception)
    {
        ReportDiagnostic($"[PrismLog] EntryMirrored subscriber failed: {exception.Message}");
    }

    private bool IsDispatchingDiagnosticOnCurrentThread
        => s_diagnosticDispatchStack?.Contains(this) == true;

    private void ReportDiagnostic(string diagnostic)
    {
        var dispatchStack = s_diagnosticDispatchStack ??= new Stack<PrismLogService>();
        dispatchStack.Push(this);
        try
        {
            TryWriteDiagnostic(_diagnosticSink, diagnostic);
        }
        finally
        {
            dispatchStack.Pop();
            if (dispatchStack.Count == 0)
                s_diagnosticDispatchStack = null;
        }
    }

    private static bool TryWriteDiagnostic(Action<string> write, string diagnostic)
    {
        try
        {
            write(diagnostic);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void WriteDefaultDiagnostic(string diagnostic)
        => Debugger.Log(0, "PrismLog", diagnostic + Environment.NewLine);

    private void QueueFileAppend(string line)
    {
        AppendWork? appendWork = null;
        Exception? schedulingFailure = null;
        var rejectedAfterShutdown = false;

        lock (_appendWorkGate)
        {
            if (!_acceptFileAppends)
            {
                rejectedAfterShutdown = true;
            }
            else
            {
                try
                {
                    appendWork = new AppendWork(_fileAppendScheduler(line));
                    _appendWork.Add(appendWork);
                }
                catch (Exception ex)
                {
                    schedulingFailure = ex;
                }
            }
        }

        if (rejectedAfterShutdown)
        {
            ReportDiagnostic($"[PrismLog] Skipped log file append after shutdown: {line}");
            return;
        }

        if (schedulingFailure is not null)
        {
            ReportAppendFailure(schedulingFailure);
            return;
        }

        if (appendWork is not null)
            _ = ObserveAppendAsync(appendWork);
    }

    private async Task ObserveAppendAsync(AppendWork appendWork)
    {
        Exception? appendFailure = null;
        try
        {
            await appendWork.AppendTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            appendFailure = ex;
        }
        finally
        {
            lock (_appendWorkGate)
            {
                _appendWork.Remove(appendWork);
            }
        }

        if (appendFailure is not null)
            ReportAppendFailure(appendFailure);

        appendWork.Completion.TrySetResult();
    }

    private void ReportAppendFailure(Exception exception)
        => ReportDiagnostic($"[PrismLog] Failed to append log file: {exception.Message}");

    // Called under _appendWorkGate. Serialize rotation and appends on the same background chain.
    private Task ScheduleDefaultAppendAsync(string line)
    {
        _defaultAppendTail = _defaultAppendTail.ContinueWith(
            _ => AppendLineAsync(line), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default)
            .Unwrap();
        return _defaultAppendTail;
    }

    private async Task AppendLineAsync(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_logFilePath)!);
        var text = line + Environment.NewLine;
        var file = new FileInfo(_logFilePath);
        if (file.Exists && file.Length > 0 && file.Length + Encoding.UTF8.GetByteCount(text) > _fileSizeLimit)
        {
            // Keep a large exception in one piece, even if the one entry exceeds the limit.
            for (var i = BackupCount; i > 0; i--)
            {
                var previous = i == 1 ? _logFilePath : $"{_logFilePath}.{i - 1}";
                if (File.Exists(previous))
                    File.Move(previous, $"{_logFilePath}.{i}", overwrite: true);
            }
        }

        await File.AppendAllTextAsync(_logFilePath, text).ConfigureAwait(false);
    }

    private sealed class AppendWork(Task appendTask)
    {
        public Task AppendTask { get; } = appendTask;

        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
