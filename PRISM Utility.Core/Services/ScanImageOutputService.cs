using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using Windows.Graphics.Imaging;

namespace PRISM_Utility.Core.Services;

public sealed partial class ScanImageOutputService : IScanImageOutputService
{
    private readonly IScanCompositeImageProcessor _processor;
    private readonly IScanChannelAlignmentService _alignment;
    private readonly IScanImageDecoder _decoder;
    private readonly IDngWriterService _dngWriter;
    private readonly IScanDngGeometrySettingsService _dngGeometrySettings;
    private readonly IPrismLogger _logger;

    public ScanImageOutputService(
        IScanCompositeImageProcessor processor,
        IScanChannelAlignmentService alignment,
        IScanImageDecoder decoder,
        IDngWriterService dngWriter,
        IScanDngGeometrySettingsService dngGeometrySettings,
        IPrismLogger logger)
    {
        _processor = processor;
        _alignment = alignment;
        _decoder = decoder;
        _dngWriter = dngWriter;
        _dngGeometrySettings = dngGeometrySettings;
        _logger = logger;
    }

    public ScanChannelAlignmentResult BuildAlignedPassBuffers(
        ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode,
        CancellationToken cancellationToken = default)
    {
        var alignment = _alignment.BuildAlignedNormalizedPassBuffers(result, assignment, alignmentMode, cancellationToken);
        if (alignment.Diagnostics.Count != 0)
            _logger.TryLog(alignment.HasUsableBuffers ? PrismLogLevel.Warning : PrismLogLevel.Error,
                "Scan.Alignment", alignment.GetDiagnosticSummary());
        return alignment;
    }

    public async Task<ScanCompositePixelBuffer> BuildRgbCompositeBufferAsync(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, ScanChannelAlignmentMode alignmentMode, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (buffer, error) = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryBuildRgbCompositeBuffer(result, assignment, colorManagement, alignmentMode, cancellationToken, out var compositeBuffer, out var compositeError, channelProfiles, applyWhiteLevel) || compositeBuffer is null)
                return (Buffer: (ScanCompositePixelBuffer?)null, Error: compositeError);

            cancellationToken.ThrowIfCancellationRequested();
            return (Buffer: compositeBuffer, Error: string.Empty);
        }, cancellationToken);

        if (buffer is null)
            throw new InvalidOperationException(error);

        return buffer;
    }

    public async Task SaveRgbImageAsync(string path, ScanCompositePixelBuffer buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(buffer);
        if (buffer.Width <= 0 || buffer.Height <= 0 || buffer.Pixels.Length != checked(buffer.Width * buffer.Height * 4))
            throw new ArgumentException("Expected a complete BGRA8 image.", nameof(buffer));

        using var transaction = new ScanOutputFileTransaction(Path.GetFullPath(path));
        using (var file = File.Open(transaction.TemporaryPath, FileMode.Truncate, FileAccess.ReadWrite, FileShare.None))
        using (var stream = file.AsRandomAccessStream())
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            cancellationToken.ThrowIfCancellationRequested();
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)buffer.Width, (uint)buffer.Height, 96, 96, buffer.Pixels);
            cancellationToken.ThrowIfCancellationRequested();
            await encoder.FlushAsync();
        }

        // Release the encoder's stream before moving the temporary file into place.
        transaction.Publish(cancellationToken);
    }

    public bool TryComputeAlignedChannelColumnAverage(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, string channelRole, ScanColumnRange range, out ushort average, out string error)
    {
        average = 0;
        error = string.Empty;

        var alignmentResult = BuildAlignedPassBuffers(result, assignment, alignmentMode);
        if (!alignmentResult.HasUsableBuffers)
        {
            error = alignmentResult.GetDiagnosticSummary();
            return false;
        }

        var alignedPasses = alignmentResult.AlignedPassBuffers;

        var channelIndex = Array.FindIndex(GetCapturedRoles(result, assignment), role => string.Equals(role, channelRole, StringComparison.OrdinalIgnoreCase));
        if (channelIndex < 0 || channelIndex >= alignedPasses.Length)
        {
            error = $"Channel role '{channelRole}' is not present in the current scan preview.";
            return false;
        }

        return TryComputeColumnAverage(alignedPasses[channelIndex], result.Rows, range, out average, out error);
    }

    private static ScanWorkflowResult BuildAlignedResult(ScanWorkflowResult result, byte[][] alignedPasses)
        => result with
        {
            Passes = result.Passes.Select((capture, index) => capture with
            {
                DirectionPositive = true,
                ImageBytes = alignedPasses[index]
            }).ToArray()
        };

    public bool TryBuildRgbCompositeBuffer(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, ScanChannelAlignmentMode alignmentMode, CancellationToken cancellationToken, out ScanCompositePixelBuffer? buffer, out string error, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        buffer = null;
        var alignmentResult = BuildAlignedPassBuffers(result, assignment, alignmentMode, cancellationToken);
        if (!alignmentResult.HasUsableBuffers)
        {
            error = alignmentResult.GetDiagnosticSummary();
            return false;
        }

        var alignedPasses = alignmentResult.AlignedPassBuffers;

        var previewPasses = applyWhiteLevel ? ApplyWhiteLevelOverrides(alignedPasses, GetCapturedRoles(result, assignment), result.Rows, channelProfiles, cancellationToken) : alignedPasses;
        var alignedResult = BuildAlignedResult(result, previewPasses);
        var normalizedAssignment = BuildNormalizedAssignment(assignment);
        return _processor.TryBuildRgbComposite(alignedResult, normalizedAssignment, colorManagement, cancellationToken, out buffer, out error);
    }

    public bool TryBuildPartialRgbCompositeBuffer(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, IReadOnlyDictionary<int, int> completedRowsByPassIndex, out ScanCompositePixelBuffer? buffer, out string error, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false)
    {
        buffer = null;

        var normalizedPasses = BuildNormalizedPassBuffers(result, assignment);
        var previewPasses = applyWhiteLevel ? ApplyWhiteLevelOverrides(normalizedPasses, GetCapturedRoles(result, assignment), result.Rows, channelProfiles, CancellationToken.None) : normalizedPasses;
        var normalizedResult = BuildAlignedResult(result, previewPasses);
        var normalizedAssignment = BuildNormalizedAssignment(assignment);
        var availableRowsByRole = BuildRoleAvailabilityMap(result, assignment, completedRowsByPassIndex);
        return _processor.TryBuildPartialRgbComposite(normalizedResult, normalizedAssignment, colorManagement, availableRowsByRole, CancellationToken.None, out buffer, out error);
    }

    private byte[][] BuildNormalizedPassBuffers(ScanWorkflowResult result, ScanChannelAssignment assignment)
    {
        var normalizedPasses = new byte[result.Passes.Count][];
        for (var index = 0; index < result.Passes.Count; index++)
        {
            var slot = result.Passes[index].LedChannelIndex;
            normalizedPasses[index] = _processor.NormalizePassBuffer(result.Passes[index], slot < assignment.ReversedFlags.Count && assignment.ReversedFlags[slot], CancellationToken.None);
        }

        return normalizedPasses;
    }

    private static IReadOnlyDictionary<string, ScanRowAvailability> BuildRoleAvailabilityMap(ScanWorkflowResult result, ScanChannelAssignment assignment, IReadOnlyDictionary<int, int> completedRowsByPassIndex)
    {
        var availability = new Dictionary<string, ScanRowAvailability>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < result.Passes.Count; index++)
        {
            var slot = result.Passes[index].LedChannelIndex;
            if (slot >= assignment.Roles.Count)
                continue;
            var role = assignment.Roles[slot];
            if (string.Equals(role, "Unused", StringComparison.OrdinalIgnoreCase) || availability.ContainsKey(role))
                continue;

            var completedRows = completedRowsByPassIndex.TryGetValue(index, out var explicitCompletedRows)
                ? explicitCompletedRows
                : result.Rows;
            completedRows = Math.Clamp(completedRows, 0, result.Rows);

            var shouldReverse = !result.Passes[index].DirectionPositive ^ assignment.ReversedFlags[slot];
            var startRow = shouldReverse ? result.Rows - completedRows : 0;
            availability[role] = new ScanRowAvailability(startRow, completedRows);
        }

        return availability;
    }

    private static ScanChannelAssignment BuildNormalizedAssignment(ScanChannelAssignment assignment)
        => assignment with
        {
            Channel1Reversed = false,
            Channel2Reversed = false,
            Channel3Reversed = false,
            Channel4Reversed = false,
            Channel5Reversed = false
        };

    private static string[] GetCapturedRoles(ScanWorkflowResult result, ScanChannelAssignment assignment)
        => result.Passes.Select(capture => capture.LedChannelIndex < assignment.Roles.Count
            ? assignment.Roles[capture.LedChannelIndex]
            : throw new InvalidOperationException($"Capture slot {capture.LedChannelIndex} has no channel assignment.")).ToArray();

    private bool TryComputeColumnAverage(byte[] lineBuffer, int rows, ScanColumnRange range, out ushort average, out string error)
    {
        average = 0;
        error = string.Empty;

        var width = _decoder.GetDecodedPixelsPerLine();
        if (rows <= 0 || width <= 0)
        {
            error = "Scan dimensions are invalid for column sampling.";
            return false;
        }

        var referenceRange = ScanImageReferenceColumnRange.TryCreate(range, width).Value;
        if (referenceRange is null)
        {
            error = "The selected columns are outside the decoded image bounds.";
            return false;
        }

        ulong sum = 0;
        long count = 0;
        for (var y = 0; y < rows; y++)
        {
            for (var x = referenceRange.ColumnRange.Start; x <= referenceRange.ColumnRange.EndInclusive; x++)
            {
                if (!_decoder.TryGetSample16(lineBuffer, rows, x, y, out var sample))
                    continue;

                sum += sample;
                count++;
            }
        }

        if (count == 0)
        {
            error = "No valid pixels were available in the selected columns.";
            return false;
        }

        average = (ushort)Math.Clamp((int)Math.Round(sum / (double)count), 0, ushort.MaxValue);
        return true;
    }

    private byte[][] ApplyWhiteLevelOverrides(byte[][] alignedPasses, IReadOnlyList<string> roles, int rows, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles, CancellationToken cancellationToken)
    {
        var adjusted = new byte[alignedPasses.Length][];
        for (var index = 0; index < alignedPasses.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index < roles.Count && TryGetProfileWhiteLevel(roles[index], channelProfiles, out var whiteLevel))
                adjusted[index] = ScalePassToWhiteLevel(alignedPasses[index], rows, whiteLevel, cancellationToken);
            else
                adjusted[index] = alignedPasses[index];
        }

        return adjusted;
    }

    private static bool TryGetProfileWhiteLevel(string role, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles, out ushort whiteLevel)
    {
        whiteLevel = 0;
        if (channelProfiles is null
            || !channelProfiles.TryGetValue(role, out var profile)
            || profile.WhiteLevel is not ushort configuredWhiteLevel
            || configuredWhiteLevel == 0)
        {
            return false;
        }

        whiteLevel = configuredWhiteLevel;
        return true;
    }

    private static byte[] ScalePassToWhiteLevel(byte[] lineBuffer, int rows, ushort whiteLevel, CancellationToken cancellationToken)
    {
        if (whiteLevel == 0 || whiteLevel == ushort.MaxValue)
            return lineBuffer;

        var scaled = (byte[])lineBuffer.Clone();
        for (var y = 0; y < rows; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rowStart = y * ScanDebugConstants.BytesPerLine;
            var decodeStart = rowStart + ScanDebugConstants.LineBufferMarginLeft;
            var decodeEndExclusive = rowStart + ScanDebugConstants.BytesPerLine - ScanDebugConstants.LineBufferMarginRight;
            for (var i = decodeStart; i + (ScanDebugConstants.PackedGroupBytes - 1) < decodeEndExclusive; i += ScanDebugConstants.PackedGroupBytes)
            {
                var sample0 = ReadPackedSample0(scaled, i);
                var sample1 = ReadPackedSample1(scaled, i);
                WritePackedGroupSamples(scaled, i, ScaleSampleToWhiteLevel(sample0, whiteLevel), ScaleSampleToWhiteLevel(sample1, whiteLevel));
            }
        }

        return scaled;
    }

    private static ushort ScaleSampleToWhiteLevel(ushort sample, ushort whiteLevel)
        => (ushort)Math.Clamp((int)Math.Round(sample * (ushort.MaxValue / (double)whiteLevel)), 0, ushort.MaxValue);

    private static ushort ReadPackedSample0(byte[] buffer, int startIndex)
        => (ushort)((buffer[startIndex + 1] << 8) | buffer[startIndex + 3]);

    private static ushort ReadPackedSample1(byte[] buffer, int startIndex)
        => (ushort)((buffer[startIndex] << 8) | buffer[startIndex + 2]);

    private static void WritePackedGroupSamples(byte[] buffer, int startIndex, ushort sample0, ushort sample1)
    {
        buffer[startIndex] = (byte)(sample1 >> 8);
        buffer[startIndex + 1] = (byte)(sample0 >> 8);
        buffer[startIndex + 2] = (byte)(sample1 & 0xFF);
        buffer[startIndex + 3] = (byte)(sample0 & 0xFF);
    }
}
