using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Models;

namespace PRISM_Utility.Helpers;

/// <summary>Color values used by both the scan plan and each capture's RGB processing.</summary>
internal static class ScanColorInputs
{
    public static bool TryParseTemperature(string text, out double temperature)
        => InvariantNumericText.TryParseDouble(text, out temperature) && ScanColorValidation.IsTemperatureValid(temperature);

    public static bool TryParseWavelength(string text, out double wavelength)
        => InvariantNumericText.TryParseDouble(text, out wavelength) && ScanColorValidation.IsWavelengthValid(wavelength);

    public static bool TryBuild(bool enabled, string redText, string greenText, string blueText, string gammaText,
        string whitePointText, string temperatureText, out ScanColorManagementOptions options, out string error)
        => TryBuild(enabled, redText, greenText, blueText, gammaText, whitePointText, temperatureText,
            out options, out error, out _);

    public static bool TryBuild(bool enabled, string redText, string greenText, string blueText, string gammaText,
        string whitePointText, string temperatureText, out ScanColorManagementOptions options, out string error,
        out ScanFilmProfileIssueEditorTarget target, bool validateInactive = false)
    {
        static double Parse(string value) => InvariantNumericText.TryParseDouble(value, out var parsed) ? parsed : double.NaN;
        if (!Enum.TryParse<ScanTargetWhitePointMode>(whitePointText, out var mode))
            mode = (ScanTargetWhitePointMode)(-1);
        var input = new ScanColorManagementOptions(enabled, Parse(redText), Parse(greenText), Parse(blueText),
            Parse(gammaText), mode, Parse(temperatureText));
        var issue = ScanColorValidation.Normalize(input, out options, validateInactive);
        target = issue switch
        {
            ScanColorIssue.OutputGamma => ScanFilmProfileIssueEditorTarget.OutputGamma,
            ScanColorIssue.RedWavelength => ScanFilmProfileIssueEditorTarget.RedWavelength,
            ScanColorIssue.GreenWavelength => ScanFilmProfileIssueEditorTarget.GreenWavelength,
            ScanColorIssue.BlueWavelength => ScanFilmProfileIssueEditorTarget.BlueWavelength,
            ScanColorIssue.WhitePoint => ScanFilmProfileIssueEditorTarget.TargetWhitePointMode,
            ScanColorIssue.Temperature => ScanFilmProfileIssueEditorTarget.ManualWhitePointColorTemperature,
            _ => ScanFilmProfileIssueEditorTarget.ColorManagement
        };
        error = issue switch
        {
            ScanColorIssue.None => string.Empty,
            ScanColorIssue.OutputGamma => "Scan_Runtime_InvalidOutputGamma".GetLocalizedOrFallback("Enter an output gamma of at least 0.1."),
            ScanColorIssue.WhitePoint => "Scan_TargetWhitePointComboBox/Header".GetLocalizedOrFallback("Target white point"),
            ScanColorIssue.Temperature => "Scan_Runtime_InvalidManualTemperature".GetLocalizedOrFallback("Enter a manual color temperature between 1667 and 25000 K."),
            _ => "Scan_Runtime_InvalidWavelength".GetLocalizedOrFallback("Enter red, green and blue wavelengths between 380 and 780 nm.")
        };
        return issue == ScanColorIssue.None;
    }
}
