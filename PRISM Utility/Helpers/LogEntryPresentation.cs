using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Helpers;

public sealed class LogDisplayEntry(PrismLogEntry entry)
{
    public PrismLogEntry Entry { get; } = entry;
    public PrismLogLevel Level => Entry.Level;
    public bool IsError => Level is PrismLogLevel.Error or PrismLogLevel.Critical;
    public string Display => Entry.Display;
    public string RowText => Entry.Format(includeLevel: false);
    public override string ToString() => $"{LevelText}: {RowText}";
    public string LevelText => Level switch
    {
        PrismLogLevel.Debug => "Log_LevelDebug".GetLocalizedOrFallback("Debug"),
        PrismLogLevel.Info => "Log_LevelInfo".GetLocalizedOrFallback("Info"),
        PrismLogLevel.Warning => "Log_LevelWarning".GetLocalizedOrFallback("Warning"),
        PrismLogLevel.Error => "Log_LevelError".GetLocalizedOrFallback("Error"),
        PrismLogLevel.Critical => "Log_LevelCritical".GetLocalizedOrFallback("Critical"),
        _ => Level.ToString()
    };
}

public static class LogEntryPresentation
{
    public static bool Matches(LogDisplayEntry entry, string? query, string? levelFilter)
        => (string.IsNullOrEmpty(levelFilter) || levelFilter == "All"
                || string.Equals(entry.Level.ToString(), levelFilter, StringComparison.Ordinal))
            && (string.IsNullOrWhiteSpace(query) || entry.Display.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
}
