namespace PRISM_Utility.Core.Contracts.Services;

public sealed record PrismLogEntry(DateTimeOffset Timestamp, string Source, string Message,
    PrismLogLevel Level, string? RunId = null, string? ExceptionText = null)
{
    public const int RecentLimit = 500;

    public string Display => Format();

    public string Format(bool includeLevel = true)
    {
        var level = includeLevel ? $" [{Level}]" : string.Empty;
        var run = string.IsNullOrEmpty(RunId) ? string.Empty : $" [run={RunId}]";
        var details = string.IsNullOrEmpty(ExceptionText) ? string.Empty : Environment.NewLine + ExceptionText;
        return $"[{Timestamp:yyyy-MM-dd HH:mm:ss.fff}]{level} [{Source}]{run} {Message}{details}";
    }
}

public interface IPrismLogService : IPrismLogger
{
    event EventHandler<PrismLogEntry>? EntryMirrored;
    IReadOnlyList<PrismLogEntry> RecentEntries { get; }
    Task FlushAsync();
    Task ShutdownAsync(CancellationToken ct = default);
    void ClearRecentEntries();
}
