using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.Models;

/// <summary>A completed acquisition owns its buffers and submitted parameter snapshot.</summary>
public sealed class ScanCaptureRecord : ObservableObject
{
    public ScanCaptureRecord(int sequence, DateTimeOffset capturedAt, string profileName,
        ScanWorkflowResult result, ScanChannelAssignment assignment, WhiteLightSource whiteLightSource,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile> channelProfiles,
        ScanColorManagementOptions colorManagement, ScanChannelAlignmentMode alignmentMode, ScanDngExportMode dngMode)
    {
        Sequence = sequence;
        CapturedAt = capturedAt;
        ProfileName = profileName;
        Result = result;
        Assignment = assignment;
        WhiteLightSource = whiteLightSource;
        ChannelProfiles = channelProfiles;
        CapturedColorManagement = colorManagement;
        Processing = new ScanResultProcessingSettings(colorManagement, alignmentMode, dngMode);
        ByteCount = result.Passes.Sum(pass => (long)pass.ImageBytes.Length);
        Passes = result.Passes.Select(pass => new ScanCapturedPassItem(pass, result, assignment)).ToArray();
    }

    public int Sequence { get; }
    public DateTimeOffset CapturedAt { get; }
    public string ProfileName { get; }
    public ScanWorkflowResult Result { get; }
    public ScanChannelAssignment Assignment { get; }
    public WhiteLightSource WhiteLightSource { get; }
    public IReadOnlyDictionary<string, ScanChannelCalibrationProfile> ChannelProfiles { get; }
    public ScanColorManagementOptions CapturedColorManagement { get; }
    public ScanResultProcessingSettings Processing { get; }
    public IReadOnlyList<ScanCapturedPassItem> Passes { get; }
    public long ByteCount { get; }
    public string Name => "Results_CaptureName".GetLocalizedFormatOrFallback("Scan {0:000}", Sequence);
    public string Caption => "Results_CaptureCaption".GetLocalizedFormatOrFallback("{0} · {1:N0} rows", CapturedAt.ToLocalTime().ToString("HH:mm:ss"), Result.Rows);
    public string ChannelSummary => string.Join(" / ", Passes.Select(pass => pass.Channel));
    public string SelectionSummary => $"{Name} · {Caption} · {ChannelSummary}";
    public string SizeSummary => $"{ByteCount / 1048576d:N1} MiB";
    public string ProvenanceText => "Results_Provenance".GetLocalizedFormatOrFallback(
        "{0} · {1} · submitted acquisition parameters", ProfileName, CapturedAt.ToLocalTime().ToString("g"));

    public string OutputFeedback { get; set; } = string.Empty;
    public InfoBarSeverity OutputSeverity { get; set; } = InfoBarSeverity.Informational;
    public string OutputPath { get; set; } = string.Empty;
    public bool OutputIsFile { get; set; }
    public string OutputSuccessText { get; set; } = string.Empty;
    public string OutputWarningText { get; set; } = string.Empty;
}

public sealed class ScanCapturedPassItem
{
    public ScanCapturedPassItem(ScanPassCapture pass, ScanWorkflowResult result, ScanChannelAssignment assignment)
    {
        var provenance = pass.Provenance;
        var role = provenance?.ChannelRole ?? (pass.LedChannelIndex < assignment.Roles.Count ? assignment.Roles[pass.LedChannelIndex] : "—");
        Channel = CompactRole(role);
        CaptureId = (provenance?.CaptureId ?? result.CaptureId)?.ToString("N") ?? "—";
        var parameters = provenance?.SubmittedParameters;
        var clock = parameters?.SysClockKhz ?? result.SysClockKhz;
        Exposure = clock > 0 ? $"{ScanTimingMath.ExposureTicksToMicroseconds(parameters?.ExposureTicks ?? result.ExposureTicks, clock):N1} µs" : "—";
        Direction = (pass.DirectionPositive ? "Scan_Runtime_DirectionForward" : "Scan_Runtime_DirectionReverse").GetLocalizedOrFallback(pass.DirectionPositive ? "Forward" : "Reverse");
        DataSize = $"{pass.ImageBytes.LongLength / 1048576d:N1} MiB";
        Illumination = provenance?.WhiteLightSource == WhiteLightSource.RgbComposite
            ? "ScanDebug_WhiteSourceRgb".GetLocalizedOrFallback("RGB combined light")
            : provenance?.SubmittedLedChannelIndex is { } led
                ? $"LED {led + 1}" + (provenance.SubmittedLedLevel is { } level ? $" · {level}" : string.Empty)
                : Channel;
    }

    public string Channel { get; }
    public string CaptureId { get; }
    public string Exposure { get; }
    public string Illumination { get; }
    public string Direction { get; }
    public string DataSize { get; }

    public static string CompactRole(string role) => role switch
    {
        "Red" => "R", "Green" => "G", "Blue" => "B", "White" => "W", "IR" => "IR", _ => role
    };
}

/// <summary>Output adjustments belong to the selected acquisition, not the next scan.</summary>
public sealed class ScanResultProcessingSettings : ObservableObject
{
    private bool _isColorManagementEnabled;
    private string _redWavelengthNm;
    private string _greenWavelengthNm;
    private string _blueWavelengthNm;
    private string _outputGamma;
    private string _targetWhitePointMode;
    private string _manualWhitePointColorTemperatureK;
    private ScanChannelAlignmentMode _alignmentMode;
    private ScanDngExportMode _dngMode;

    public ScanResultProcessingSettings(ScanColorManagementOptions options, ScanChannelAlignmentMode alignmentMode, ScanDngExportMode dngMode)
    {
        _isColorManagementEnabled = options.IsEnabled;
        _redWavelengthNm = InvariantNumericText.FormatCompactDouble(options.RedWavelengthNm);
        _greenWavelengthNm = InvariantNumericText.FormatCompactDouble(options.GreenWavelengthNm);
        _blueWavelengthNm = InvariantNumericText.FormatCompactDouble(options.BlueWavelengthNm);
        _outputGamma = InvariantNumericText.FormatCompactDouble(options.OutputGamma);
        _targetWhitePointMode = options.TargetWhitePointMode.ToString();
        _manualWhitePointColorTemperatureK = InvariantNumericText.FormatCompactDouble(options.ManualWhitePointColorTemperatureK);
        _alignmentMode = alignmentMode;
        _dngMode = dngMode;
    }

    public bool IsColorManagementEnabled { get => _isColorManagementEnabled; set => SetProperty(ref _isColorManagementEnabled, value); }
    public string RedWavelengthNm { get => _redWavelengthNm; set => SetProperty(ref _redWavelengthNm, value); }
    public string GreenWavelengthNm { get => _greenWavelengthNm; set => SetProperty(ref _greenWavelengthNm, value); }
    public string BlueWavelengthNm { get => _blueWavelengthNm; set => SetProperty(ref _blueWavelengthNm, value); }
    public string OutputGamma { get => _outputGamma; set => SetProperty(ref _outputGamma, value); }
    public string TargetWhitePointMode { get => _targetWhitePointMode; set { if (SetProperty(ref _targetWhitePointMode, value)) OnPropertyChanged(nameof(IsManualWhitePoint)); } }
    public string ManualWhitePointColorTemperatureK { get => _manualWhitePointColorTemperatureK; set => SetProperty(ref _manualWhitePointColorTemperatureK, value); }
    public bool IsManualWhitePoint => TargetWhitePointMode == nameof(ScanTargetWhitePointMode.ManualColorTemperature);
    public ScanChannelAlignmentMode AlignmentMode { get => _alignmentMode; set => SetProperty(ref _alignmentMode, value); }
    public ScanDngExportMode DngMode { get => _dngMode; set => SetProperty(ref _dngMode, value); }

    public bool TryBuildColorManagement(out ScanColorManagementOptions options, out string error)
    {
        options = ScanColorManagementOptions.CreateDefault();
        error = string.Empty;
        if (!InvariantNumericText.TryParseDouble(RedWavelengthNm, out var red) || !double.IsFinite(red) || red is < 380 or > 780
            || !InvariantNumericText.TryParseDouble(GreenWavelengthNm, out var green) || !double.IsFinite(green) || green is < 380 or > 780
            || !InvariantNumericText.TryParseDouble(BlueWavelengthNm, out var blue) || !double.IsFinite(blue) || blue is < 380 or > 780
            || !InvariantNumericText.TryParseDouble(OutputGamma, out var gamma) || !double.IsFinite(gamma) || gamma < 0.1
            || !Enum.TryParse<ScanTargetWhitePointMode>(TargetWhitePointMode, out var whitePoint) || !Enum.IsDefined(whitePoint)
            || !InvariantNumericText.TryParseDouble(ManualWhitePointColorTemperatureK, out var temperature)
            || (whitePoint == ScanTargetWhitePointMode.ManualColorTemperature
                && (!double.IsFinite(temperature) || temperature is < 1667 or > 25000)))
        {
            error = "Results_InvalidProcessing".GetLocalizedOrFallback("Check wavelengths (380–780 nm), gamma (at least 0.1), and manual white point (1,667–25,000 K).");
            return false;
        }
        options = new(IsColorManagementEnabled, red, green, blue, gamma, whitePoint, temperature);
        return true;
    }
}

public sealed record ScanPassPlanItem(string Role, string Channel, string Illumination, string Exposure,
    string Direction, string State, string Adc1Offset, string Adc1Gain, string Adc2Offset, string Adc2Gain,
    string ReferenceLevels, string Clock, string LightLevel, bool IsIncluded, bool CanToggle, string ToggleLabel);
