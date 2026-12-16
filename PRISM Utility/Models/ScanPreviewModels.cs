namespace PRISM_Utility.Models;

internal static class ScanPreviewLimits
{
    public const int MaxPreviewRows = 8192;
    public const int WaterfallPreviewHeight = 512;
}

public enum ScanPreviewPixelFormat
{
    Bgra8,
    Gray16
}

public sealed record ScanPreviewFrame(
    byte[] Pixels,
    int Width,
    int Height,
    int StrideBytes,
    ScanPreviewPixelFormat PixelFormat,
    int Version);

public sealed record ScanPreviewRenderOptions(
    bool IsWaterfallEnabled,
    bool IsWaterfallCompressedEnabled,
    bool IsGammaCorrectionEnabled,
    double Gamma,
    bool IsWhiteLevelEnabled,
    ushort WhiteLevel);
