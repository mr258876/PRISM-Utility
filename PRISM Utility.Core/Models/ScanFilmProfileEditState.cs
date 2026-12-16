using System.Collections.ObjectModel;

namespace PRISM_Utility.Core.Models;

/// <summary>
/// A saved configuration that can be reopened for editing. Raw input is kept
/// separately from the last typed values so unfinished edits survive a round trip.
/// </summary>
public sealed record ScanFilmProfileEditState
{
    public ScanFilmProfileEditState(
        ScanFilmProfileDraft currentDraft,
        IReadOnlyDictionary<string, string?>? rawFields = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>? channelRawFields = null)
    {
        ArgumentNullException.ThrowIfNull(currentDraft);
        CurrentDraft = currentDraft;
        RawFields = CopyFields(rawFields);
        var channels = new Dictionary<string, IReadOnlyDictionary<string, string?>>(StringComparer.OrdinalIgnoreCase);
        if (channelRawFields is not null)
        {
            foreach (var pair in channelRawFields)
                channels.Add(pair.Key, CopyFields(pair.Value));
        }

        ChannelRawFields = new ReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>(channels);
    }

    public ScanFilmProfileDraft CurrentDraft { get; }
    public IReadOnlyDictionary<string, string?> RawFields { get; }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> ChannelRawFields { get; }

    private static IReadOnlyDictionary<string, string?> CopyFields(IReadOnlyDictionary<string, string?>? source)
    {
        var copy = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (source is not null)
        {
            foreach (var pair in source)
                copy.Add(pair.Key, pair.Value);
        }

        return new ReadOnlyDictionary<string, string?>(copy);
    }
}

public enum ScanFilmProfileEditStateError
{
    None,
    InvalidJson,
    UnsupportedKind,
    UnsupportedVersion,
    InvalidShape,
    TooLarge
}

public sealed record ScanFilmProfileEditStateParseResult(
    ScanFilmProfileEditState? EditState,
    ScanFilmProfileEditStateError Error,
    string? FieldPath = null)
{
    public bool CanOpen => EditState is not null && Error == ScanFilmProfileEditStateError.None;
}
