using System.Text;

namespace PRISM_Utility.Core.Services;

/// <summary>Bounded profile I/O for paths and picker-provided streams.</summary>
public sealed class ScanFilmProfileFileService
{
    private const string SizeError = "The configuration exceeds the maximum file size.";
    // Let StreamReader consume the UTF-8 preamble without switching to the
    // replacement-fallback decoder. GetBytes still writes no preamble.
    private static readonly Encoding Utf8 = new UTF8Encoding(true, throwOnInvalidBytes: true);

    public async Task<string> ReadJsonAsync(string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await ReadJsonAsync(stream, ct).ConfigureAwait(false);
    }

    public async Task<string> ReadJsonAsync(Stream stream, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var size = stream.Length;
        if (size > ScanFilmProfileEditStateService.MaximumFileBytes)
            throw new InvalidDataException(SizeError);
        // Bound the allocation even if the selected file grows after inspecting Length.
        stream.Position = 0;
        var bytes = new byte[checked((int)size)];
        await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        using var reader = new StreamReader(new MemoryStream(bytes), Utf8, detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        ValidateSize(text);
        return text;
    }

    /// <summary>Publish a new file atomically. An existing destination is never replaced.</summary>
    public Task WriteJsonAsync(string path, string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ValidateSize(text);
        return Task.Run(() => AtomicFileWriter.WriteNew(path, text, ct), ct);
    }

    /// <summary>Write the complete content of a transaction owned and committed by the file picker host.</summary>
    public async Task WriteJsonAsync(Stream transaction, string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ValidateSize(text);
        var bytes = Utf8.GetBytes(text);
        transaction.Position = 0;
        transaction.SetLength(0);
        await transaction.WriteAsync(bytes, ct).ConfigureAwait(false);
        await transaction.FlushAsync(ct).ConfigureAwait(false);
    }

    private static void ValidateSize(string text)
    {
        if (ScanFilmProfileEditStateService.IsTooLarge(text))
            throw new InvalidDataException(SizeError);
    }
}
