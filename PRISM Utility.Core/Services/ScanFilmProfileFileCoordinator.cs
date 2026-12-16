using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

public sealed class ScanFilmProfileFileCoordinator : IScanFilmProfileFileCoordinator
{
    private readonly IScanFilmProfileFileGateway _gateway;
    private readonly IScanFilmProfileDocumentService _documents;
    private readonly ScanFilmProfileEditStateService _editStates = new();

    public ScanFilmProfileFileCoordinator(IScanFilmProfileFileGateway gateway, IScanFilmProfileDocumentService documents)
    { _gateway = gateway; _documents = documents; }

    public async Task<ScanFilmProfileFileExportResult> ExportAsync(ScanFilmParameterProfileSet profileSet, CancellationToken ct, ScanFilmProfileFileWriter? target = null)
    {
        ct.ThrowIfCancellationRequested();
        ScanFilmParameterProfileSet? exportedProfile = null;
        string SerializeForFile(string fileName)
        {
            exportedProfile = profileSet with { ProfileName = ScanFilmProfileFileName.FromFileName(fileName) ?? profileSet.ProfileName };
            return _documents.Serialize(exportedProfile);
        }
        var result = await WriteAsync(profileSet.ProfileName, SerializeForFile, target);
        if (result.WasCanceled)
            return new(true, null, null);
        return new(false, exportedProfile ?? throw new InvalidOperationException("The file gateway did not serialize the selected configuration file."), result.FileName, result.SaveTarget);
    }

    public Task<ScanFilmProfileFileWriteResult> SaveIncompleteAsync(
        ScanFilmProfileEditState state, CancellationToken ct, ScanFilmProfileFileWriter? target = null)
    {
        ct.ThrowIfCancellationRequested();
        var text = _editStates.Serialize(state);
        return WriteAsync(state.CurrentDraft.ProfileName, _ => text, target);
    }

    private async Task<ScanFilmProfileFileWriteResult> WriteAsync(
        string profileName, Func<string, string> serialize, ScanFilmProfileFileWriter? target)
    {
        var result = target is null
            ? await _gateway.WriteJsonAsync(ScanFilmProfileFileName.CreateSuggestedName(profileName), serialize)
            : await target(serialize);
        return result.WasCanceled ? new(true) : result with { SaveTarget = result.SaveTarget ?? target };
    }

    public async Task<ScanFilmProfileFileImportResult> ImportAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var file = await _gateway.ReadJsonAsync();
        if (file.WasCanceled)
            return new(true, null, null);

        var edit = _editStates.Parse(file.Text);
        if (edit.CanOpen)
            return new(false, null, null, file.FileName, file.SaveTarget, edit.EditState);
        if (edit.Error != ScanFilmProfileEditStateError.UnsupportedKind)
        {
            var issue = new ScanFilmProfileValidationIssue(ScanFilmProfileValidationCode.MalformedJson,
                edit.FieldPath ?? "document", ScanFilmProfileValidationSeverity.Error, "FilmProfile.Validation.MalformedJson");
            return new(false, null, new ScanFilmProfileValidationResult([issue]), file.FileName);
        }

        var parsed = _documents.Parse(file.Text ?? string.Empty);
        var profile = parsed.CanApply ? parsed.Document : null;
        if (profile is not null && ScanFilmProfileFileName.FromFileName(file.FileName) is { } name)
            profile = profile with { ProfileName = name };
        return new(false, profile, parsed.Validation, file.FileName, profile is null ? null : file.SaveTarget);
    }
}
