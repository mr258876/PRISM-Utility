using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Helpers;

/// <summary>Color values used by both the scan plan and each capture's RGB processing.</summary>
internal static class ScanColorInputs
{
    private static readonly ScanColorManagementOptions Defaults = ScanColorManagementOptions.CreateDefault();

    public static bool TryParseTemperature(string text, out double temperature)
        => InvariantNumericText.TryParseDouble(text, out temperature) && temperature is >= 1667 and <= 25000;

    public static bool TryParseWavelength(string text, out double wavelength)
        => InvariantNumericText.TryParseDouble(text, out wavelength) && wavelength is >= 380 and <= 780;

    public static bool TryBuild(bool enabled, string redText, string greenText, string blueText, string gammaText,
        string whitePointText, string temperatureText, out ScanColorManagementOptions options, out string error)
        => TryBuild(enabled, redText, greenText, blueText, gammaText, whitePointText, temperatureText,
            out options, out error, out _);

    public static bool TryBuild(bool enabled, string redText, string greenText, string blueText, string gammaText,
        string whitePointText, string temperatureText, out ScanColorManagementOptions options, out string error,
        out ScanFilmProfileIssueEditorTarget target, bool validateInactive = false)
    {
        options = Defaults;
        // Gamma is also applied when spectral color management is off.
        if (!InvariantNumericText.TryParseDouble(gammaText, out var gamma) || !double.IsFinite(gamma) || gamma < 0.1)
        {
            target = ScanFilmProfileIssueEditorTarget.OutputGamma;
            error = "Scan_Runtime_InvalidOutputGamma".GetLocalizedOrFallback("Enter an output gamma of at least 0.1.");
            return false;
        }

        var redValid = TryParseWavelength(redText, out var red);
        var greenValid = TryParseWavelength(greenText, out var green);
        var blueValid = TryParseWavelength(blueText, out var blue);
        if ((enabled || validateInactive) && !(redValid && greenValid && blueValid))
        {
            target = !redValid ? ScanFilmProfileIssueEditorTarget.RedWavelength
                : !greenValid ? ScanFilmProfileIssueEditorTarget.GreenWavelength : ScanFilmProfileIssueEditorTarget.BlueWavelength;
            error = "Scan_Runtime_InvalidWavelength".GetLocalizedOrFallback("Enter red, green and blue wavelengths between 380 and 780 nm.");
            return false;
        }

        var modeValid = Enum.TryParse<ScanTargetWhitePointMode>(whitePointText, out var mode) && Enum.IsDefined(mode);
        if ((enabled || validateInactive) && !modeValid)
        {
            target = ScanFilmProfileIssueEditorTarget.TargetWhitePointMode;
            error = "Scan_TargetWhitePointComboBox/Header".GetLocalizedOrFallback("Target white point");
            return false;
        }

        var temperatureValid = TryParseTemperature(temperatureText, out var temperature);
        if ((validateInactive || enabled && mode == ScanTargetWhitePointMode.ManualColorTemperature) && !temperatureValid)
        {
            target = ScanFilmProfileIssueEditorTarget.ManualWhitePointColorTemperature;
            error = "Scan_Runtime_InvalidManualTemperature".GetLocalizedOrFallback("Enter a manual color temperature between 1667 and 25000 K.");
            return false;
        }

        // The compositor requires a complete, finite options object even for inactive fields.
        options = new(enabled, redValid ? red : Defaults.RedWavelengthNm, greenValid ? green : Defaults.GreenWavelengthNm,
            blueValid ? blue : Defaults.BlueWavelengthNm, gamma, modeValid ? mode : Defaults.TargetWhitePointMode,
            temperatureValid ? temperature : Defaults.ManualWhitePointColorTemperatureK);
        target = ScanFilmProfileIssueEditorTarget.ColorManagement;
        error = string.Empty;
        return true;
    }
}
