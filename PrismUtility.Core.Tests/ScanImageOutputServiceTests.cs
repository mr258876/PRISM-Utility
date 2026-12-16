using System.Buffers.Binary;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using Windows.Graphics.Imaging;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class ScanImageOutputServiceTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly RecordingWriter _writer = new();
    private readonly RecordingLogger _logger = new();
    private readonly ScanChannelAssignment _assignment = new("Red", "Green", "Blue", "IR", false, true, false, false);
    private readonly ScanDngCaptureMetadata _metadata = new(DateTimeOffset.UnixEpoch, new(new(4, 7), [new(0, 3)]), null);
    private readonly Dictionary<string, ScanChannelCalibrationProfile> _profiles = new()
    {
        ["Red"] = new(new(60, 0, 0, 0, 0, 120000), ScanCalibrationRoiSettings.CreateDefault(), 42, 4096)
    };

    [Fact]
    public async Task Rgb_UsesCapturedSlotsAndWhiteLevelWithoutApplyingDirectionTwice()
    {
        var scan = Capture();
        var originals = scan.Passes.Select(pass => pass.ImageBytes.ToArray()).ToArray();
        var colors = ScanColorManagementOptions.CreateDefault() with { IsEnabled = false, OutputGamma = 1 };
        var pixels = await CreateService().BuildRgbCompositeBufferAsync(scan, _assignment, colors,
            ScanChannelAlignmentMode.Ecc, _profiles, applyWhiteLevel: true);

        Assert.Equal(new byte[] { 10, 20, 255, 255 }, pixels.Pixels[..4]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixels.Pixels.AsSpan(pixels.Width * 4, 4).ToArray());
        for (var index = 0; index < originals.Length; index++)
            Assert.Equal(originals[index], scan.Passes[index].ImageBytes);
    }

    [WindowsFact]
    public async Task Png_RoundTripsBgraThroughPathWithoutWindowOrPicker()
    {
        var path = Path.Combine(_directory.FullName, "result.png");
        var buffer = new ScanCompositePixelBuffer([10, 23, 45, 255, 67, 89, 101, 255], 2, 1);
        await CreateService().SaveRgbImageAsync(path, buffer);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_directory.FullName)));

        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        Assert.Equal(buffer.Pixels, data.DetachPixelData());
    }

    [Fact]
    public async Task Dng_UsesRawSamplesAndGeometryAndReturnsPublishedPathsWithAlignmentWarning()
    {
        var files = await ExportAsync(CreateService());

        Assert.Equal(new[] { "frame_rgb.dng", "frame_irw.dng" }, files.Paths.Select(Path.GetFileName));
        Assert.All(files.Paths, path => Assert.True(File.Exists(path)));
        Assert.True(files.Result.HasAlignmentWarning);
        Assert.Equal(PrismLogLevel.Warning, Assert.Single(_logger.Levels));
        var rgb = _writer.Requests[0];
        Assert.Equal(DngPixelLayout.LinearRgb, rgb.PixelLayout);
        Assert.Equal(_metadata.CaptureTime, rgb.CaptureTime);
        Assert.Equal(new DngRectangle(0, 4, 2, 8), rgb.ActiveArea);
        Assert.Equal(rgb.ActiveArea, rgb.DefaultCrop);
        Assert.Equal(new DngRectangle(0, 0, 2, 4), Assert.Single(rgb.MaskedAreas!));
        Assert.Equal(new DngBlackLevelPlane(42, 42, 42, 42), rgb.BlackLevelPlanes![0]);
        Assert.Equal(new DngBlackLevelPlane(2570, 50, 2570, 50), rgb.BlackLevelPlanes[1]);
        Assert.Equal(4096u, rgb.WhiteLevel);
        Assert.Equal((ushort)4096, BinaryPrimitives.ReadUInt16LittleEndian(rgb.PixelData));
        Assert.Equal((ushort)5140, BinaryPrimitives.ReadUInt16LittleEndian(rgb.PixelData.AsSpan(2)));
        Assert.Equal((ushort)2570, BinaryPrimitives.ReadUInt16LittleEndian(rgb.PixelData.AsSpan(4)));
        Assert.Equal(DngPixelLayout.MonochromeRaw, _writer.Requests[1].PixelLayout);
    }

    [Fact]
    public async Task Dng_ReportsFatalAlignmentBeforeRejectingUnusableBuffers()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExportAsync(CreateService(failAlignment: true)));
        Assert.Equal(PrismLogLevel.Error, Assert.Single(_logger.Levels));
        Assert.Empty(_writer.Requests);
        Assert.Empty(_directory.GetFiles());
    }

    [Fact]
    public async Task Dng_SecondFileFailureLeavesExistingOutputsUntouchedAndRemovesTemporaryFiles()
    {
        var original = Path.Combine(_directory.FullName, "frame_rgb.dng");
        await File.WriteAllTextAsync(original, "original");
        _writer.FailOnSecondWrite = true;
        await Assert.ThrowsAsync<IOException>(() => ExportAsync(CreateService()));
        Assert.Equal(original, Assert.Single(Directory.GetFiles(_directory.FullName)));
        Assert.Equal("original", await File.ReadAllTextAsync(original));
    }

    [Fact]
    public async Task Dng_CancellationAfterFirstWriteDiscardsTheWholeSet()
    {
        using var cancellation = new CancellationTokenSource();
        _writer.AfterWrite = cancellation.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ExportAsync(CreateService(), cancellationToken: cancellation.Token));
        Assert.Single(_writer.Requests);
        Assert.Empty(_directory.GetFiles());
    }

    [Fact]
    public async Task Dng_RejectsDirectoryComponentsInBaseName()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ExportAsync(CreateService(), "../outside"));
        Assert.Empty(_writer.Requests);
        Assert.Empty(_directory.GetFiles());
    }

    private Task<ScanDngFileSet> ExportAsync(IScanImageOutputService service, string baseFileName = "frame",
        CancellationToken cancellationToken = default)
        => service.ExportDngChannelsAsync(_directory.FullName, Capture(), _assignment, ScanChannelAlignmentMode.Ecc,
            ScanDngExportMode.LinearRgbIrw, _profiles, cancellationToken, _metadata, baseFileName);

    private IScanImageOutputService CreateService(bool failAlignment = false)
    {
        var decoder = new ScanImageDecoder();
        var processor = new ScanCompositeImageProcessor(decoder);
        return new ScanImageOutputService(processor, new NormalizingAlignment(processor, failAlignment),
            decoder, _writer, null!, _logger);
    }

    // Capture order differs from slot order. Red runs backwards, green has a manual reversal.
    private static ScanWorkflowResult Capture()
        => new(2, [Pass(0, 2, 2570, 0), Pass(1, 1, 0, 5140), Pass(2, 0, 0, 4096, false), Pass(3, 3, 16, 32)],
            1, 1000, 60, 120000);

    private static ScanPassCapture Pass(int index, byte slot, ushort first, ushort second, bool forward = true)
    {
        var data = new byte[2 * ScanDebugConstants.BytesPerLine];
        for (int row = 0; row < 2; row++)
        {
            var sample = row == 0 ? first : second;
            for (var group = 0; group < 4; group++)
            {
                var offset = row * ScanDebugConstants.BytesPerLine + ScanDebugConstants.LineBufferMarginLeft
                    + group * ScanDebugConstants.PackedGroupBytes;
                data[offset + 1] = (byte)(sample >> 8);
                data[offset + 2] = 50;
                data[offset + 3] = (byte)sample;
            }
        }
        return new ScanPassCapture(index, slot, forward, 2, 1, data);
    }

    private sealed class NormalizingAlignment(IScanCompositeImageProcessor processor, bool fail) : IScanChannelAlignmentService
    {
        public ScanChannelAlignmentResult BuildAlignedNormalizedPassBuffers(ScanWorkflowResult result,
            ScanChannelAssignment assignment, ScanChannelAlignmentMode alignmentMode, CancellationToken cancellationToken)
        {
            var diagnostic = new ScanChannelAlignmentDiagnostic(ScanChannelAlignmentDiagnosticKind.InvalidRoi, 0, "Blue", "Invalid ROI");
            if (fail)
                return new(ScanChannelAlignmentStatus.Failed, [], [], [diagnostic]);
            var passes = result.Passes.Select(pass => processor.NormalizePassBuffer(pass,
                assignment.ReversedFlags[pass.LedChannelIndex], cancellationToken)).ToArray();
            return new(ScanChannelAlignmentStatus.Fallback, passes, [], [diagnostic]);
        }
    }

    private sealed class RecordingLogger : IPrismLogger
    {
        public List<PrismLogLevel> Levels { get; } = [];
        public void Log(PrismLogLevel level, string source, string message, Exception? exception = null, string? runId = null)
            => Levels.Add(level);
    }

    private sealed class RecordingWriter : IDngWriterService
    {
        public List<DngWriteRequest> Requests { get; } = [];
        public bool FailOnSecondWrite { get; set; }
        public Action? AfterWrite { get; set; }
        public void WriteRawDng(DngWriteRequest request)
        {
            Requests.Add(request);
            if (Requests.Count == 2 && FailOnSecondWrite)
                throw new IOException("Injected writer failure.");
            File.WriteAllBytes(request.OutputPath, request.PixelData);
            AfterWrite?.Invoke();
        }
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
                Skip = "The PNG codec uses Windows.Graphics.Imaging.";
        }
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
