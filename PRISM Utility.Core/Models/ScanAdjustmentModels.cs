namespace PRISM_Utility.Core.Models;

public enum ScanCalibrationMode
{
    Black,
    White,
    Auto
}

public enum ScanAdjustmentSetup
{
    // Use the operator's current source, or apply an explicitly supplied source before acquisition.
    SelectedSource,
    // Manage dark and illuminated stages automatically, only after each target has been confirmed.
    ConfigurePerTarget
}

public sealed record ScanAdjustmentSource(
    ScanParameterSnapshot? Parameters = null,
    ScanIlluminationState? Illumination = null,
    ScanAdjustmentSetup Setup = ScanAdjustmentSetup.SelectedSource);
