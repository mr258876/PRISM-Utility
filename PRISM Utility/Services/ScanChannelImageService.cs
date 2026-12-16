using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Models;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace PRISM_Utility.Services;

public sealed class ScanChannelImageService : IScanChannelImageService
{
    private readonly IScanImageOutputService _output;
    private readonly IScanPreviewPresenter _previewPresenter;

    public ScanChannelImageService(IScanImageOutputService output, IScanPreviewPresenter previewPresenter)
    {
        _output = output;
        _previewPresenter = previewPresenter;
    }

    public bool TryBuildRawPreview(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, int channelIndex, WriteableBitmap? currentBitmap, out WriteableBitmap? bitmap, out string error)
    {
        bitmap = null;
        error = string.Empty;

        if (channelIndex < 0 || channelIndex >= result.Passes.Count)
        {
            error = "Requested channel preview index is out of range.";
            return false;
        }

        var alignmentResult = _output.BuildAlignedPassBuffers(result, assignment, alignmentMode);
        if (!alignmentResult.HasUsableBuffers)
        {
            error = alignmentResult.GetDiagnosticSummary();
            return false;
        }

        var alignedPasses = alignmentResult.AlignedPassBuffers;

        if (channelIndex >= alignedPasses.Length)
        {
            error = "Aligned channel preview index is out of range.";
            return false;
        }

        return _previewPresenter.TryRender(alignedPasses[channelIndex], result.Rows, new ScanPreviewRenderOptions(false, false, false, 1.0, false, 0), currentBitmap, out bitmap, out error);
    }

    public bool TryBuildRgbComposite(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, ScanChannelAlignmentMode alignmentMode, WriteableBitmap? currentBitmap, out ScanCompositeFrame? frame, out string error, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false)
    {
        frame = null;
        if (!_output.TryBuildRgbCompositeBuffer(result, assignment, colorManagement, alignmentMode, CancellationToken.None, out var buffer, out error, channelProfiles, applyWhiteLevel) || buffer is null)
            return false;

        frame = RenderFrame(buffer, currentBitmap);
        return true;
    }

    public bool TryBuildPartialRgbComposite(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, IReadOnlyDictionary<int, int> completedRowsByPassIndex, WriteableBitmap? currentBitmap, out ScanCompositeFrame? frame, out string error, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false)
    {
        frame = null;
        if (!_output.TryBuildPartialRgbCompositeBuffer(result, assignment, colorManagement, completedRowsByPassIndex, out var buffer, out error, channelProfiles, applyWhiteLevel) || buffer is null)
            return false;

        frame = RenderFrame(buffer, currentBitmap);
        return true;
    }

    private static ScanCompositeFrame RenderFrame(ScanCompositePixelBuffer buffer, WriteableBitmap? currentBitmap)
    {
        var bitmap = currentBitmap;
        if (bitmap is null || bitmap.PixelWidth != buffer.Width || bitmap.PixelHeight != buffer.Height)
            bitmap = new WriteableBitmap(buffer.Width, buffer.Height);

        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Position = 0;
            stream.Write(buffer.Pixels, 0, buffer.Pixels.Length);
        }

        bitmap.Invalidate();
        return new ScanCompositeFrame(buffer, bitmap);
    }

    public Task<ScanCompositePixelBuffer> BuildRgbCompositeBufferAsync(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanColorManagementOptions colorManagement, ScanChannelAlignmentMode alignmentMode, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, bool applyWhiteLevel = false, CancellationToken cancellationToken = default)
        => _output.BuildRgbCompositeBufferAsync(result, assignment, colorManagement, alignmentMode, channelProfiles, applyWhiteLevel, cancellationToken);

    public async Task<StorageFile?> PickRgbImageFileAsync(string suggestedFileName)
    {
        var picker = new FileSavePicker();
        picker.FileTypeChoices.Add("PNG image", new List<string> { ".png" });
        picker.SuggestedFileName = suggestedFileName;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return await picker.PickSaveFileAsync();
    }

    public Task SaveRgbImageAsync(StorageFile file, ScanCompositeFrame frame, CancellationToken cancellationToken = default)
        => SaveRgbImageAsync(file, frame.Buffer, cancellationToken);

    public Task SaveRgbImageAsync(StorageFile file, ScanCompositePixelBuffer buffer, CancellationToken cancellationToken = default)
        => _output.SaveRgbImageAsync(file.Path, buffer, cancellationToken);

    public Task<ScanDngGeometrySettings> SnapshotDngGeometryAsync() => _output.SnapshotDngGeometryAsync();

    public async Task<StorageFolder?> PickDngExportFolderAsync()
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return await picker.PickSingleFolderAsync();
    }

    public async Task<ScanDngExportResult> ExportDngChannelsAsync(StorageFolder folder, ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, ScanDngExportMode exportMode = ScanDngExportMode.LinearRaw4, IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? channelProfiles = null, CancellationToken cancellationToken = default, ScanDngCaptureMetadata? captureMetadata = null)
    {
        var files = await _output.ExportDngChannelsAsync(folder.Path, result, assignment, alignmentMode,
            exportMode, channelProfiles, cancellationToken, captureMetadata);
        return files.Result;
    }

    public Task ExportMonochromeDngAsync(StorageFolder folder, byte[] pixelData, int rows, ushort exposureTicks, uint sysClockKhz, string channelLabel, ScanChannelCalibrationProfile? profile = null, CancellationToken cancellationToken = default, ScanDngCaptureMetadata? captureMetadata = null)
        => _output.ExportMonochromeDngAsync(folder.Path, pixelData, rows, exposureTicks, sysClockKhz,
            channelLabel, profile, cancellationToken, captureMetadata);

    public bool TryComputeAlignedChannelColumnAverage(ScanWorkflowResult result, ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, string channelRole, ScanColumnRange range, out ushort average, out string error)
        => _output.TryComputeAlignedChannelColumnAverage(result, assignment, alignmentMode, channelRole, range, out average, out error);
}
