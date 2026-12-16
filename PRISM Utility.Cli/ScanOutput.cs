using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;

namespace PRISM_Utility.Cli;

// Only expose a completed capture after the final image and its manifest are on disk.
internal sealed class ScanOutput : IDisposable
{
    private readonly string _format;
    private readonly string _destination;
    private readonly string _staging;
    private readonly IPrismLogger _log;
    private bool _published;

    private ScanOutput(string directory, string format, IPrismLogger log)
    {
        _format = format;
        _log = log;
        var id = $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}";
        var root = Path.GetFullPath(directory);
        _staging = Path.Combine(root, $".prism_{id}.partial");
        _destination = Path.Combine(root, $"scan_{id}");
        Directory.CreateDirectory(_staging);
    }

    public static ScanOutput Begin(string directory, string format, IPrismLogger log, bool requireDng = false)
    {
        try
        {
            if (format == "dng" || requireDng)
                DngWriterService.VerifyDeployment();
            return new(directory, format, log);
        }
        catch (Exception ex)
        {
            throw new CliException(7, $"Cannot prepare {format} output: {ex.Message}", inner: ex);
        }
    }

    private async Task CommitAsync(object manifest, CancellationToken ct)
    {
        await File.WriteAllTextAsync(Path.Combine(_staging, "manifest.json"), CliApplication.Serialize(manifest, true), ct);
        ct.ThrowIfCancellationRequested();
        Directory.Move(_staging, _destination);
        _published = true;
    }

    public async Task<string> PublishFrameAsync(int frame, int rows, DateTimeOffset started, ScanParameterSnapshot parameters,
        byte[] image, IScanImageOutputService output, CancellationToken ct)
    {
        try
        {
            var file = "frame.raw";
            if (_format == "dng")
            {
                var metadata = new ScanDngCaptureMetadata(started, await output.SnapshotDngGeometryAsync(), null)
                    { IlluminationUncontrolled = true };
                var path = await output.ExportMonochromeDngAsync(_staging, image, rows,
                    parameters.ExposureTicks, parameters.SysClockKhz, "CCD", cancellationToken: ct, captureMetadata: metadata);
                file = Path.GetFileName(path);
            }
            else
            {
                await File.WriteAllBytesAsync(Path.Combine(_staging, file), image, ct);
            }

            await CommitAsync(new { frame, rows, started, parameters, format = _format,
                rawBytesPerLine = ScanDebugConstants.BytesPerLine, files = new[] { file } }, ct);
            return _destination;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(7, $"Cannot export frame {frame}: {ex.Message}", inner: ex);
        }
    }

    public async Task<object> PublishAsync(PreparedScan plan, ScanWorkflowResult result,
        DateTimeOffset started, IScanImageOutputService output, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            if (result.Passes.Count == 0)
                throw new InvalidDataException("The scan returned no images.");
            var files = new List<string>();
            ScanDngExportResult? alignment = null;
            switch (_format)
            {
                case "raw":
                    foreach (var pass in result.Passes)
                    {
                        var name = $"pass_{pass.PassIndex:D2}_ch{pass.LedChannelIndex + 1}.raw";
                        await File.WriteAllBytesAsync(Path.Combine(_staging, name), pass.ImageBytes, ct);
                        files.Add(name);
                    }
                    break;
                case "png":
                    var buffer = await output.BuildRgbCompositeBufferAsync(result, plan.ChannelAssignment,
                        plan.ColorManagement, plan.AlignmentMode, plan.ChannelProfiles, true, ct);
                    await output.SaveRgbImageAsync(Path.Combine(_staging, "rgb.png"), buffer, ct);
                    files.Add("rgb.png");
                    break;
                case "dng":
                    var metadata = new ScanDngCaptureMetadata(started, await output.SnapshotDngGeometryAsync(),
                        result.Passes.Select(p => p.Provenance?.WhiteLightSource).FirstOrDefault(v => v.HasValue))
                    {
                        IlluminationUncontrolled = result.Passes.Any(p => p.Provenance?.IlluminationUncontrolled == true)
                    };
                    var dng = await output.ExportDngChannelsAsync(_staging, result, plan.ChannelAssignment,
                        plan.AlignmentMode, plan.DngExportMode, plan.ChannelProfiles, ct, metadata, "scan");
                    files.AddRange(dng.Paths.Select(path => Path.GetFileName(path)));
                    alignment = dng.Result;
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported format {_format}.");
            }

            var manifest = new
            {
                format = _format,
                plan.ProfileName,
                plan.Request.EnableMotorTransport,
                result.CaptureId,
                started,
                result.Rows,
                result.SysClockKhz,
                result.ExposureTicks,
                rawBytesPerLine = ScanDebugConstants.BytesPerLine,
                passes = result.Passes.Select((pass, index) => new
                {
                    pass.PassIndex, pass.LedChannelIndex, pass.DirectionPositive, pass.Rows, pass.MotorSteps,
                    role = plan.Request.PassChannelRoles[pass.LedChannelIndex],
                    rawFile = _format == "raw" ? files[index] : null,
                    bytes = pass.ImageBytes.Length,
                    pass.Provenance
                }),
                alignment,
                files
            };
            await CommitAsync(manifest, ct);
            return new { directory = _destination, result.CaptureId, result.Rows, files, manifest = "manifest.json", alignment };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new CliException(7, $"Cannot export {_format}: {ex.Message}", inner: ex);
        }
    }

    public void Dispose()
    {
        if (_published)
            return;
        try
        {
            Directory.Delete(_staging, recursive: true);
        }
        catch (Exception ex)
        {
            _log.TryLog(PrismLogLevel.Warning, "CLI", $"Failed to clean up {_staging}.", ex);
        }
    }
}
