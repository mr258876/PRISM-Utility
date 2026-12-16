using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Helpers;

public enum ScanColorIssue
{
    None, OutputGamma, RedWavelength, GreenWavelength, BlueWavelength, WhitePoint, Temperature
}

public static class ScanColorValidation
{
    public static bool IsTemperatureValid(double value) => value is >= 1667 and <= 25000;
    public static bool IsWavelengthValid(double value) => value is >= 380 and <= 780;

    // Inactive fields can contain stale values in imported profiles. The compositor
    // still needs finite numbers. The draft repair UI can request strict validation.
    public static ScanColorIssue Normalize(ScanColorManagementOptions input, out ScanColorManagementOptions output,
        bool validateInactive = false)
    {
        var defaults = ScanColorManagementOptions.CreateDefault();
        output = defaults;
        if (!double.IsFinite(input.OutputGamma) || input.OutputGamma < 0.1)
            return ScanColorIssue.OutputGamma;
        var red = IsWavelengthValid(input.RedWavelengthNm);
        var green = IsWavelengthValid(input.GreenWavelengthNm);
        var blue = IsWavelengthValid(input.BlueWavelengthNm);
        var mode = Enum.IsDefined(input.TargetWhitePointMode);
        var temperature = IsTemperatureValid(input.ManualWhitePointColorTemperatureK);
        if (input.IsEnabled || validateInactive)
        {
            if (!red) return ScanColorIssue.RedWavelength;
            if (!green) return ScanColorIssue.GreenWavelength;
            if (!blue) return ScanColorIssue.BlueWavelength;
            if (!mode) return ScanColorIssue.WhitePoint;
            if (!temperature && (validateInactive || input.TargetWhitePointMode == ScanTargetWhitePointMode.ManualColorTemperature))
                return ScanColorIssue.Temperature;
        }

        output = input with
        {
            RedWavelengthNm = red ? input.RedWavelengthNm : defaults.RedWavelengthNm,
            GreenWavelengthNm = green ? input.GreenWavelengthNm : defaults.GreenWavelengthNm,
            BlueWavelengthNm = blue ? input.BlueWavelengthNm : defaults.BlueWavelengthNm,
            TargetWhitePointMode = mode ? input.TargetWhitePointMode : defaults.TargetWhitePointMode,
            ManualWhitePointColorTemperatureK = temperature ? input.ManualWhitePointColorTemperatureK : defaults.ManualWhitePointColorTemperatureK
        };
        return ScanColorIssue.None;
    }
}
