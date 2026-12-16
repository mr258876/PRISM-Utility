using Microsoft.UI.Xaml.Controls;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;

namespace PRISM_Utility.ViewModels;

public partial class ScanDebugViewModel
{
    // Only the shell links the two editors. A file can be saved without visiting Scan.
    internal ScanViewModel? ScanEditor { get; set; }
    private ScanFilmProfileEditState? _savedEditState;
    internal bool HasSavedIncompleteProfile => _savedEditState is not null;
    private bool IsWorkbenchHostCurrent => !_isCleanedUp && !_terminalCleanupCts.IsCancellationRequested;

    private static ScanFilmProfileDraft WithFileName(ScanFilmProfileDraft source, string? fileName)
        => ScanFilmProfileFileName.FromFileName(fileName) is { } name && source.ProfileName != name
            ? new ScanFilmProfileDraft(name, source.SavedAtUtc, source.ChannelProfiles,
                source.SelectedCalibrationChannel, source.AcquisitionSettings, source.ScanRecipeSettings)
            : source;

    private async Task SaveIncompleteProfileAsync(ScanFilmProfileFileWriter? target)
    {
        var inputs = CaptureFilmProfileEditorInputs();
        var source = _filmProfileWorkspace.Snapshot.CurrentDraft;
        var scanInputs = ScanEditor?.CapturePendingScanInputs();
        var raw = inputs.GlobalInputs.ToDictionary(pair => pair.Key, pair => (string?)pair.Value, StringComparer.Ordinal);
        raw["$SelectedCalibrationChannel"] = inputs.SelectedCalibrationChannel;
        if (scanInputs is not null)
            raw["$ScanInputs"] = scanInputs;
        var channels = inputs.ChannelInputs.ToDictionary(pair => pair.Key,
            pair => (IReadOnlyDictionary<string, string?>)pair.Value.ToDictionary(field => field.Key, field => (string?)field.Value, StringComparer.Ordinal),
            StringComparer.OrdinalIgnoreCase);
        var state = new ScanFilmProfileEditState(source, raw, channels);
        var written = await _filmProfileFiles.SaveIncompleteAsync(state, _terminalCleanupCts.Token, target);
        if (!IsWorkbenchHostCurrent || written.WasCanceled) return;

        // Adopt the selected filename, keeping any edits made while the picker was open.
        var saved = WithFileName(source, written.FileName);
        var current = _filmProfileWorkspace.Snapshot.CurrentDraft;
        if (current.ProfileName == source.ProfileName)
            current = ReferenceEquals(source, current) ? saved : WithFileName(current, written.FileName);
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            if (FilmProfileName == inputs.GlobalInputs[nameof(FilmProfileName)])
                FilmProfileName = saved.ProfileName;
            _filmProfileSaveTarget = written.SaveTarget ?? target;
            FilmProfileFileName = written.FileName;
            _savedEditState = state;
            _isNewFilmProfilePendingExport = false;
            _lastProjectedFilmProfileDraft = current;
            _lastEditorAuthoredFilmProfileDraft = current;
            // Updating the saved baseline changes the workspace snapshot identity, but not
            // the channel values on which the pending manual references were based.
            var rebindReferences = _manualReferenceHasLocalEdit
                && ReferenceEquals(_manualReferenceExpectedSnapshot, _filmProfileWorkspace.Snapshot);
            _filmProfileWorkspace.MarkEditingDraftSaved(saved, current);
            if (rebindReferences)
                RestoreFilmProfileManualReferenceInputs(CaptureFilmProfileEditorInputs().GlobalInputs);
            var global = new Dictionary<string, string>(inputs.GlobalInputs, StringComparer.Ordinal)
            {
                [nameof(FilmProfileName)] = saved.ProfileName
            };
            AcceptFilmProfileEditorInputBaseline(inputs with { GlobalInputs = global });
            ScanEditor?.AcceptPendingScanInputs(scanInputs);
        }
        finally { _isSynchronizingFilmProfileWorkspace = wasSynchronizing; }
        PublishProfileSaved();
    }

    private void PublishProfileSaved()
    {
        RefreshFilmProfileWorkspaceProjection();
        if (HasUnsavedProfileChanges)
            PublishFilmProfileOperation("ScanDebug_Runtime_StatusFilmProfileSavedWithNewEdits".GetLocalizedFormatOrFallback(
                "Saved {0}. Changes made during the save are still unsaved.", CurrentProfileNameText), InfoBarSeverity.Informational);
        else
            PublishFilmProfileOperation("ScanDebug_Runtime_StatusFilmProfileExported".GetLocalizedFormat(CurrentProfileNameText), InfoBarSeverity.Success);
    }

    private async Task OpenIncompleteProfileAsync(ScanFilmProfileEditState state, string? fileName,
        ScanFilmProfileFileWriter? target, Func<bool> canReplace, bool confirm = true)
    {
        var draft = WithFileName(state.CurrentDraft, fileName);
        var raw = state.RawFields.ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty, StringComparer.Ordinal);
        raw[nameof(FilmProfileName)] = draft.ProfileName;
        raw.Remove("$ScanInputs", out var scanInputs);
        raw.Remove("$SelectedCalibrationChannel", out var selectedChannel);
        var inputs = new ScanFilmProfileEditorInputs(raw,
            state.ChannelRawFields.ToDictionary(pair => pair.Key,
                pair => (IReadOnlyDictionary<string, string>)pair.Value.ToDictionary(field => field.Key, field => field.Value ?? string.Empty, StringComparer.Ordinal),
                StringComparer.OrdinalIgnoreCase), selectedChannel ?? draft.SelectedCalibrationChannel);
        if (!TryValidateFilmProfileEditorInputs(inputs, out _) || !ScanViewModel.ArePendingScanInputsValid(scanInputs)
            || (scanInputs is not null && ScanEditor is null))
        {
            PublishFilmProfileOperation("ScanDebug_Runtime_StatusFilmProfileImportInvalid".GetLocalized(), InfoBarSeverity.Error);
            return;
        }

        if (confirm && HasPendingFilmProfileImportResult && !await RequestFilmProfileImportDiscardConfirmationAsync()) return;
        if (!canReplace()) return;
        if (confirm && HasUnsavedProfileChanges && !await RequestFilmProfileDiscardConfirmationAsync()) return;
        if (!canReplace()) return;

        // Restore the editor locally. Never apply incomplete values to a device or the calibration library.
        _copiedUnverifiedCalibrationProfiles.Clear();
        ClearSelectedCalibrationEditorBaseline();
        _filmProfileWorkspace.RestoreEditingDraft(draft);
        RestoreFilmProfileEditorInputs(inputs);
        _filmProfileWorkspace.MarkEditingDraftSaved(_filmProfileWorkspace.Snapshot.CurrentDraft);
        RestoreFilmProfileManualReferenceInputs(inputs.GlobalInputs);
        AcceptFilmProfileEditorInputBaseline();
        _filmProfileSaveTarget = target;
        FilmProfileFileName = fileName;
        _savedEditState = state;
        ScanEditor?.RestorePendingScanInputs(scanInputs);
        _stagedFilmProfileSaveTarget = null;
        _stagedFilmProfileFileName = null;
        _isNewFilmProfilePendingExport = false;
        SetFilmProfileImportNone();
        SynchronizeFilmProfileDraftFromInputs();
    }

    internal void OnScanInputsChanged()
    {
        if (!_isSynchronizingFilmProfileWorkspace)
            RefreshFilmProfileWorkspaceProjection();
    }

    private static bool HaveIdenticalEditorInputs(ScanFilmProfileEditorInputs left, ScanFilmProfileEditorInputs right)
        => left.SelectedCalibrationChannel == right.SelectedCalibrationChannel
            && SameFields(left.GlobalInputs, right.GlobalInputs)
            && left.ChannelInputs.Count == right.ChannelInputs.Count
            && left.ChannelInputs.All(pair => right.ChannelInputs.TryGetValue(pair.Key, out var values) && SameFields(pair.Value, values));

    private static bool SameFields(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right)
        => left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);
}
