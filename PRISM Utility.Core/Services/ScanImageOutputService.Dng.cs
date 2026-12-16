using System.Buffers.Binary;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

public sealed partial class ScanImageOutputService
{
    private const string ScannerMake = "Project PRISM";
    private const string ScannerModel = "PRISM Film Scanner";
    private const string ScannerSoftware = "PRISM Utility";
    private static readonly DngColorMetadata LinearRgbColorMetadata = new(
        AnalogBalance: [1.0, 1.0, 1.0],
        CameraNeutral: [1.0, 1.0, 1.0],
        ColorMatrix1: [1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0]);

    public async Task<ScanDngGeometrySettings> SnapshotDngGeometryAsync()
    {
        await _dngGeometrySettings.InitializeAsync();
        var geometry = _dngGeometrySettings.Settings;
        return geometry with { MaskedBlackRanges = [.. geometry.MaskedBlackRanges] };
    }

    public async Task<ScanDngFileSet> ExportDngChannelsAsync(
        string outputDirectory, ScanWorkflowResult result, ScanChannelAssignment assignment,
        ScanChannelAlignmentMode alignmentMode, ScanDngExportMode exportMode = ScanDngExportMode.LinearRaw4,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null,
        CancellationToken cancellationToken = default, ScanDngCaptureMetadata? captureMetadata = null,
        string? baseFileName = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        var outputTime = DateTimeOffset.Now;
        var captureTime = captureMetadata?.CaptureTime ?? outputTime;
        baseFileName ??= $"scan_{outputTime:yyyyMMdd_HHmmss}";
        ValidateFileNamePart(baseFileName);

        var outputPlan = ScanDngOutputPlan.Build(assignment,
            result.Passes.Select(capture => (int)capture.LedChannelIndex).ToArray(), exportMode);
        var (width, effectiveArea, maskedAreas) = await GetDngGeometryAsync(captureMetadata, result.Rows, cancellationToken);
        var alignmentResult = await Task.Run(
            () => BuildAlignedPassBuffers(result, assignment, alignmentMode, cancellationToken),
            cancellationToken);
        if (!alignmentResult.HasUsableBuffers)
            throw new InvalidOperationException(alignmentResult.GetDiagnosticSummary());

        var directory = Path.GetFullPath(outputDirectory);
        var targets = outputPlan.Select(part => Path.Combine(directory, $"{baseFileName}_{part.FileSuffix}.dng")).ToArray();
        await ExportDngPlanAsync(targets, result, assignment, outputPlan, alignmentResult.AlignedPassBuffers,
            width, effectiveArea, maskedAreas, BuildExposureTime(result.ExposureTicks, result.SysClockKhz),
            captureTime, channelProfiles, cancellationToken);

        return new ScanDngFileSet(Array.AsReadOnly(targets), ScanDngExportResult.FromAlignmentResult(alignmentResult));
    }

    public async Task<string> ExportMonochromeDngAsync(
        string outputDirectory, byte[] pixelData, int rows, ushort exposureTicks, uint sysClockKhz, string channelLabel,
        ScanChannelCalibrationProfile? profile = null, CancellationToken cancellationToken = default,
        ScanDngCaptureMetadata? captureMetadata = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentNullException.ThrowIfNull(pixelData);
        ValidateFileNamePart(channelLabel);
        var (width, effectiveArea, maskedAreas) = await GetDngGeometryAsync(captureMetadata, rows, cancellationToken);

        var outputTime = DateTimeOffset.Now;
        var captureTime = captureMetadata?.CaptureTime ?? outputTime;
        var timestamp = outputTime.ToString("yyyyMMdd_HHmmss");
        var uncontrolled = captureMetadata?.IlluminationUncontrolled == true;
        var fileLabel = uncontrolled ? $"{channelLabel.ToLowerInvariant()}_uncontrolled" : channelLabel.ToLowerInvariant();
        var modelLabel = uncontrolled ? $"{channelLabel} profile (uncontrolled lighting)"
            : channelLabel + WhiteLightModelSuffix(captureMetadata?.WhiteLightSource);
        var targetPath = Path.Combine(Path.GetFullPath(outputDirectory), $"scan_{timestamp}_{fileLabel}.dng");
        using var transaction = new ScanOutputFileTransaction(targetPath);
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var blackLevelPlane = BuildSingleBlackLevelPlane(pixelData, rows, maskedAreas, profile?.BlackLevel, cancellationToken);
            var packedPixelData = BuildPacked16Buffer([pixelData], rows, width, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            _dngWriter.WriteRawDng(new DngWriteRequest(
                transaction.TemporaryPath,
                packedPixelData,
                (uint)width,
                (uint)rows,
                (uint)(width * sizeof(ushort)),
                16,
                1,
                DngPixelLayout.MonochromeRaw,
                DngCfaPattern.Unknown,
                Make: ScannerMake,
                Model: $"{ScannerModel} {modelLabel}",
                Software: ScannerSoftware,
                ExposureTime: BuildExposureTime(exposureTicks, sysClockKhz),
                WhiteLevel: profile?.WhiteLevel ?? ushort.MaxValue,
                CaptureTime: captureTime,
                ActiveArea: effectiveArea,
                DefaultCrop: effectiveArea,
                MaskedAreas: maskedAreas,
                BlackLevelPlanes: [blackLevelPlane]));
            cancellationToken.ThrowIfCancellationRequested();
        }, cancellationToken);
        transaction.Publish(cancellationToken);
        return targetPath;
    }

    private static void ValidateFileNamePart(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Expected a file name without directory components.", nameof(name));
    }

    private async Task<(int Width, DngRectangle ActiveArea, DngRectangle[] MaskedAreas)> GetDngGeometryAsync(
        ScanDngCaptureMetadata? captureMetadata, int rows, CancellationToken cancellationToken)
    {
        var width = _decoder.GetDecodedPixelsPerLine();
        if (rows <= 0 || width <= 0)
            throw new ArgumentException("Rows and decoded width must be positive.");

        var geometry = (captureMetadata?.Geometry ?? await SnapshotDngGeometryAsync()).Clamp(width);
        cancellationToken.ThrowIfCancellationRequested();
        var effectiveArea = BuildRectangle(geometry.ActiveRange, rows);
        var maskedAreas = BuildMaskedAreaRectangles(geometry.MaskedBlackRanges, rows);
        if (maskedAreas.Length == 0)
            throw new InvalidOperationException("At least one valid masked pixel range is required for DNG export black-level estimation.");
        return (width, effectiveArea, maskedAreas);
    }

    private static string WhiteLightModelSuffix(WhiteLightSource? source) => source switch
    {
        WhiteLightSource.RgbComposite => " (White: RGB combined light)",
        WhiteLightSource.DedicatedLed => " (White: dedicated LED)",
        _ => string.Empty
    };

    private async Task ExportDngPlanAsync(
        IReadOnlyList<string> targets,
        ScanWorkflowResult result,
        ScanChannelAssignment assignment,
        IReadOnlyList<ScanDngOutputPart> outputPlan,
        byte[][] normalizedPasses,
        int width,
        DngRectangle effectiveArea,
        DngRectangle[] maskedAreas,
        DngRational? exposureTime,
        DateTimeOffset captureTime,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles,
        CancellationToken cancellationToken)
    {
        using var transaction = new ScanOutputFileSetTransaction(targets);
        var capturedRoles = GetCapturedRoles(result, assignment);
        await Task.Run(() =>
        {
            for (var outputIndex = 0; outputIndex < outputPlan.Count; outputIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var part = outputPlan[outputIndex];
                var passes = part.PassIndexes.Select(index => normalizedPasses[index]).ToArray();
                var roles = part.PassIndexes.Select(index => capturedRoles[index]).ToArray();
                var interleaved = BuildPacked16Buffer(passes, result.Rows, width, cancellationToken);
                var blackLevels = BuildBlackLevelPlanes(passes, result.Rows, maskedAreas, roles, channelProfiles, cancellationToken);
                var partExposure = exposureTime;
                if (part.PassIndexes.Count == 1 && result.Passes[part.PassIndexes[0]].Provenance is { } provenance)
                    partExposure = BuildExposureTime(provenance.SubmittedParameters.ExposureTicks, provenance.SubmittedParameters.SysClockKhz);
                var modelSuffix = part.ModelSuffix;
                var whiteCapture = part.PassIndexes.Where(index => string.Equals(capturedRoles[index], "White", StringComparison.OrdinalIgnoreCase))
                    .Select(index => result.Passes[index]).FirstOrDefault();
                if (whiteCapture?.Provenance?.WhiteLightSource is { } whiteSource)
                    modelSuffix += WhiteLightModelSuffix(whiteSource);

                _dngWriter.WriteRawDng(new DngWriteRequest(
                    transaction.TemporaryPaths[outputIndex],
                    interleaved,
                    (uint)width,
                    (uint)result.Rows,
                    (uint)(width * passes.Length * sizeof(ushort)),
                    16,
                    (ushort)passes.Length,
                    part.PixelLayout,
                    DngCfaPattern.Unknown,
                    ChannelColors: part.PixelLayout == DngPixelLayout.LinearRawMultiChannel ? roles.Select(MapRoleToChannelColor).ToArray() : null,
                    Make: ScannerMake,
                    Model: $"{ScannerModel} {modelSuffix}",
                    Software: ScannerSoftware,
                    ExposureTime: partExposure,
                    WhiteLevel: ResolveWhiteLevel(roles, channelProfiles),
                    CaptureTime: captureTime,
                    ActiveArea: effectiveArea,
                    DefaultCrop: effectiveArea,
                    MaskedAreas: maskedAreas,
                    BlackLevelPlanes: blackLevels,
                    Color: part.PixelLayout == DngPixelLayout.LinearRgb ? LinearRgbColorMetadata : null));
                cancellationToken.ThrowIfCancellationRequested();
            }
        }, cancellationToken);
        transaction.Publish(cancellationToken);
    }

    private byte[] BuildPacked16Buffer(byte[][] normalizedPasses, int rows, int width, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(normalizedPasses);

        var rowStrideBytes = checked(width * normalizedPasses.Length * sizeof(ushort));
        var combined = new byte[checked(rowStrideBytes * rows)];

        for (var y = 0; y < rows; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rowOffset = y * rowStrideBytes;
            for (var x = 0; x < width; x++)
            {
                var pixelOffset = rowOffset + (x * normalizedPasses.Length * sizeof(ushort));
                for (var channel = 0; channel < normalizedPasses.Length; channel++)
                {
                    if (!_decoder.TryGetSample16(normalizedPasses[channel], rows, x, y, out var sample))
                        throw new InvalidOperationException($"Failed to decode sample at ({x}, {y}) for channel {channel + 1}.");

                    BinaryPrimitives.WriteUInt16LittleEndian(combined.AsSpan(pixelOffset + (channel * sizeof(ushort)), sizeof(ushort)), sample);
                }
            }
        }

        return combined;
    }

    private DngBlackLevelPlane[] BuildBlackLevelPlanes(byte[][] normalizedPasses, int rows, DngRectangle[] maskedAreas,
        IReadOnlyList<string> roles, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles, CancellationToken cancellationToken)
    {
        var blackLevels = new DngBlackLevelPlane[normalizedPasses.Length];
        for (var channel = 0; channel < normalizedPasses.Length; channel++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var profile = channelProfiles?.GetValueOrDefault(roles[channel]);
            blackLevels[channel] = BuildSingleBlackLevelPlane(normalizedPasses[channel], rows, maskedAreas, profile?.BlackLevel, cancellationToken);
        }
        return blackLevels;
    }

    private DngBlackLevelPlane BuildSingleBlackLevelPlane(byte[] pixelData, int rows, DngRectangle[] maskedAreas, ushort? configuredBlackLevel, CancellationToken cancellationToken)
    {
        if (configuredBlackLevel is ushort blackLevel)
            return BuildConstantBlackLevelPlane(blackLevel);

        double evenSum = 0;
        double oddSum = 0;
        long evenCount = 0;
        long oddCount = 0;

        foreach (var area in maskedAreas)
        {
            for (var y = (int)area.Top; y < area.Bottom; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var x = (int)area.Left; x < area.Right; x++)
                {
                    if (!_decoder.TryGetSample16(pixelData, rows, x, y, out var sample))
                        continue;

                    if ((x & 1) == 0)
                    {
                        evenSum += sample;
                        evenCount++;
                    }
                    else
                    {
                        oddSum += sample;
                        oddCount++;
                    }
                }
            }
        }

        if (evenCount == 0 || oddCount == 0)
            throw new InvalidOperationException("Masked pixel ranges must contain both even and odd columns for black-level estimation.");

        var evenMean = evenSum / evenCount;
        var oddMean = oddSum / oddCount;
        return new DngBlackLevelPlane(evenMean, oddMean, evenMean, oddMean);
    }

    private static DngBlackLevelPlane BuildConstantBlackLevelPlane(ushort blackLevel)
        => new(blackLevel, blackLevel, blackLevel, blackLevel);

    private static uint ResolveWhiteLevel(IEnumerable<string> roles, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles)
    {
        ushort resolved = ushort.MaxValue;
        var found = false;
        foreach (var role in roles)
        {
            if (!TryGetProfileWhiteLevel(role, channelProfiles, out var whiteLevel))
                continue;

            resolved = found ? (ushort)Math.Max(resolved, whiteLevel) : whiteLevel;
            found = true;
        }

        return found ? resolved : ushort.MaxValue;
    }

    private static DngChannelColor MapRoleToChannelColor(string role)
        => role switch
        {
            "Red" => DngChannelColor.Red,
            "Green" => DngChannelColor.Green,
            "Blue" => DngChannelColor.Blue,
            "White" => DngChannelColor.White,
            "IR" => DngChannelColor.White,
            "Unused" => DngChannelColor.White,
            _ => DngChannelColor.White
        };

    private static DngRectangle BuildRectangle(ScanColumnRange range, int rows)
        => new(0, (uint)range.Start, (uint)rows, (uint)(range.EndInclusive + 1));

    private static DngRectangle[] BuildMaskedAreaRectangles(ScanColumnRange[] ranges, int rows)
        => ranges.Select(range => BuildRectangle(range, rows)).ToArray();

    private static DngRational? BuildExposureTime(ushort exposureTicks, uint sysClockKhz)
    {
        if (sysClockKhz == 0)
            return null;

        var exposureNanoseconds = ScanTimingMath.ExposureTicksToNanosecondsFloor(exposureTicks, sysClockKhz);
        return exposureNanoseconds == 0
            ? null
            : new DngRational(exposureNanoseconds, 1_000_000_000u);
    }
}
