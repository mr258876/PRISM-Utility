using System.Runtime.InteropServices;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Services;
using Windows.Storage;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "DNG001")]
public sealed class ScanDngPixelExportTests
{
    [WindowsFact]
    public async Task MonochromeExport_TwoCapturesPassDifferentActivePixelsToNativeWriter()
    {
        var native = new PixelRecorder();
        var output = new ScanImageOutputService(null!, null!, new ScanImageDecoder(), new DngWriterService(native), null!, null!);
        var images = new ScanChannelImageService(output, null!);
        var metadata = new ScanDngCaptureMetadata(DateTimeOffset.UtcNow, ScanDngGeometrySettings.CreateDefault(), null);
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(directory.FullName);
            // The scanner sends odd/even high bytes followed by odd/even low bytes.
            await ExportAsync([0x56, 0x12, 0x78, 0x34]);
            await ExportAsync([0xC3, 0xA1, 0xD4, 0xB2]);
            Assert.Equal(new ushort[] { 0x1234, 0x5678, 0xA1B2, 0xC3D4 }, native.Samples);

            Task ExportAsync(byte[] pair)
            {
                var line = new byte[ScanDebugConstants.BytesPerLine];
                const int group = ScanDebugConstants.EffectivePixelStart / ScanDebugConstants.PackedGroupPixels;
                pair.CopyTo(line, ScanDebugConstants.LineBufferMarginLeft + group * ScanDebugConstants.PackedGroupBytes);
                return images.ExportMonochromeDngAsync(folder, line, 1, 60, 120000, "Red", captureMetadata: metadata);
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class PixelRecorder : IDngNativeApi
    {
        public List<ushort> Samples { get; } = [];

        public int WriteFromBuffer(ref NativePrismDngWriteRequestV2 request)
        {
            Assert.Equal((ushort)16, request.Image.BitsPerSample);
            Assert.Equal((ushort)1, request.Image.SamplesPerPixel);
            const int offset = ScanDebugConstants.EffectivePixelStart * sizeof(ushort);
            Assert.True(request.Image.DataBytes >= offset + 2 * sizeof(ushort));
            // The managed buffer is pinned only for this call.
            Samples.Add(unchecked((ushort)Marshal.ReadInt16(request.Image.Data, offset)));
            Samples.Add(unchecked((ushort)Marshal.ReadInt16(request.Image.Data, offset + sizeof(ushort))));
            return DngNativeConstants.StatusOk;
        }

        public int GetLastErrorMessage(char[] buffer, uint bufferChars) => throw new NotSupportedException();
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
                Skip = "StorageFolder requires Windows.";
        }
    }
}
