using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Models;

public enum ScanRoiEditorTarget
{
    AdcEffective,
    AdcShield,
    FocusLeft,
    FocusRight,
    FocusOverall,
    ImageReferenceColumn
}

public sealed record ScanRoiIssueNavigationRequest(
    ScanRoiOperationOwner Owner,
    ScanRoiEditorTarget Target,
    string FieldPath);
