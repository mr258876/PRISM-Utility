namespace PRISM_Utility.Core.Contracts.Services;

// Holds the file selected by the user. A display name alone cannot identify a save destination.
public delegate Task<ScanFilmProfileFileWriteResult> ScanFilmProfileFileWriter(Func<string, string> createText);

public sealed record ScanFilmProfileFileReadResult(bool WasCanceled, string? Text, string? FileName = null, ScanFilmProfileFileWriter? SaveTarget = null);
public sealed record ScanFilmProfileFileWriteResult(bool WasCanceled, string? FileName = null, ScanFilmProfileFileWriter? SaveTarget = null);

public interface IScanFilmProfileFileGateway
{
    Task<ScanFilmProfileFileReadResult> ReadJsonAsync();
    Task<ScanFilmProfileFileWriteResult> WriteJsonAsync(string suggestedFileName, Func<string, string> createText);
}
