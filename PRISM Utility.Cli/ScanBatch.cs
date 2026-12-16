using System.Text.Json;
using System.Text.Json.Serialization;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

// Batch files are data, not shell commands. They can only describe scan jobs.
internal sealed record ScanBatch(int Version, ScanBatch.Job[] Jobs)
{
    public sealed record Job(string Profile, string Format = "raw", int? Rows = null, string[]? Channels = null,
        int Repeat = 1, bool Trial = false);

    private const int MaximumCaptures = 1000;

    public static async Task<ScanBatch> LoadAsync(string path, CancellationToken ct)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var json = await new ScanFilmProfileFileService().ReadJsonAsync(fullPath, ct);
            using var document = JsonDocument.Parse(json);
            CheckProperties(document.RootElement);
            var batch = document.Deserialize<ScanBatch>(new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            });
            if (batch is not { Version: 1, Jobs.Length: > 0 })
                throw new InvalidDataException("Expected version 1 and a non-empty jobs array.");

            var total = 0;
            for (var i = 0; i < batch.Jobs.Length; ++i)
            {
                var job = batch.Jobs[i];
                if (job == null || string.IsNullOrWhiteSpace(job.Profile) || job.Format == null ||
                    job.Rows is int rows && !ScanRowCountValidation.IsValidForHostBuffer(rows))
                    throw new InvalidDataException($"Invalid profile, format or rows in job {i + 1}.");
                if (job.Repeat < 1 || job.Repeat > MaximumCaptures - total)
                    throw new InvalidDataException($"Each job needs at least one capture. Maximum batch size is {MaximumCaptures}.");
                total += job.Repeat;
                batch.Jobs[i] = job with
                {
                    Profile = Path.GetFullPath(job.Profile, Path.GetDirectoryName(fullPath)!),
                    Format = CliOptions.ParseFormat(job.Format),
                    Channels = job.Channels == null ? null : CliOptions.ParseChannels(job.Channels)
                };
            }
            return batch;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(5, $"Invalid batch '{path}': {ex.Message}", inner: ex);
        }
    }

    private static void CheckProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CheckProperties(item);
        }
        if (element.ValueKind != JsonValueKind.Object)
            return;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!keys.Add(property.Name))
                throw new InvalidDataException($"Duplicate batch property '{property.Name}'.");
            CheckProperties(property.Value);
        }
    }
}
