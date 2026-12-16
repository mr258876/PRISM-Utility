using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Contracts.Services;

/// <summary>Processes captured passes and publishes images without any window or picker.</summary>
public interface IScanImageOutputService
{
    ScanChannelAlignmentResult BuildAlignedPassBuffers(
        ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode,
        CancellationToken cancellationToken = default);

    bool TryBuildRgbCompositeBuffer(
        ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement,
        ScanChannelAlignmentMode alignmentMode, CancellationToken cancellationToken,
        out ScanCompositePixelBuffer? buffer, out string error,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false);

    bool TryBuildPartialRgbCompositeBuffer(
        ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement,
        IReadOnlyDictionary<int, int> completedRowsByPassIndex, out ScanCompositePixelBuffer? buffer, out string error,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false);

    Task<ScanCompositePixelBuffer> BuildRgbCompositeBufferAsync(
        ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement,
        ScanChannelAlignmentMode alignmentMode, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null,
        bool applyWhiteLevel = false, CancellationToken cancellationToken = default);

    Task SaveRgbImageAsync(string path, ScanCompositePixelBuffer buffer, CancellationToken cancellationToken = default);

    Task<ScanDngGeometrySettings> SnapshotDngGeometryAsync();

    Task<ScanDngFileSet> ExportDngChannelsAsync(
        string outputDirectory, ScanWorkflowResult result, ScanChannelAssignment assignment,
        ScanChannelAlignmentMode alignmentMode, ScanDngExportMode exportMode = ScanDngExportMode.LinearRaw4,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null,
        CancellationToken cancellationToken = default, ScanDngCaptureMetadata? captureMetadata = null,
        string? baseFileName = null);

    Task<string> ExportMonochromeDngAsync(
        string outputDirectory, byte[] pixelData, int rows, ushort exposureTicks, uint sysClockKhz, string channelLabel,
        ScanChannelCalibrationProfile? profile = null, CancellationToken cancellationToken = default,
        ScanDngCaptureMetadata? captureMetadata = null);

    bool TryComputeAlignedChannelColumnAverage(
        ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode,
        string channelRole, ScanColumnRange range, out ushort average, out string error);
}
