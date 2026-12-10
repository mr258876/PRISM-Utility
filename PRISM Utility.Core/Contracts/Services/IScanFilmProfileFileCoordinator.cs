using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Contracts.Services;

public sealed record ScanFilmProfileFileImportResult(bool WasCanceled, ScanFilmParameterProfileSet? Profile, ScanFilmProfileValidationResult? Validation, string? FileName = null, ScanFilmProfileFileWriter? SaveTarget = null);
public sealed record ScanFilmProfileFileExportResult(bool WasCanceled, ScanFilmParameterProfileSet? Profile, string? FileName, ScanFilmProfileFileWriter? SaveTarget = null);

public interface IScanFilmProfileFileCoordinator
{
    Task<ScanFilmProfileFileExportResult> ExportAsync(ScanFilmParameterProfileSet profileSet, CancellationToken ct, ScanFilmProfileFileWriter? target = null);
    Task<ScanFilmProfileFileImportResult> ImportAsync(CancellationToken ct);
}
