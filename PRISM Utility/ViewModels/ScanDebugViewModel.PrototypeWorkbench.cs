using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;

namespace PRISM_Utility.ViewModels;

public partial class ScanDebugViewModel
{
    private readonly ScanMotorState?[] _workbenchMotorStates = new ScanMotorState?[3];
    private bool _prototypeWorkbenchInitialized;

    private static string WorkbenchValueOrDash(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    public string WorkbenchAdcSummaryText => new[] { Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain }.All(string.IsNullOrWhiteSpace)
        ? string.Empty : "Prototype_AdcSummary".GetLocalizedFormatOrFallback(
            "ADC 1: offset {0} · gain {1}   ADC 2: offset {2} · gain {3}",
            WorkbenchValueOrDash(Adc1Offset), WorkbenchValueOrDash(Adc1Gain), WorkbenchValueOrDash(Adc2Offset), WorkbenchValueOrDash(Adc2Gain));

    public string WorkbenchExposureHelpText => string.Join(Environment.NewLine,
        "Prototype_ExposureTicks".GetLocalizedFormatOrFallback("Exposure clock ticks: {0}", WorkbenchValueOrDash(ExposureTicks)),
        ExposureTimeDisplay, ExposureInputRangeText);
    public string WorkbenchAdc1OffsetHelpText => $"{Adc1OffsetMvDisplay}{Environment.NewLine}{Adc1OffsetLimitText}";
    public string WorkbenchAdc1GainHelpText => $"{Adc1GainVvDisplay}{Environment.NewLine}{Adc1GainLimitText}";
    public string WorkbenchAdc2OffsetHelpText => $"{Adc2OffsetMvDisplay}{Environment.NewLine}{Adc2OffsetLimitText}";
    public string WorkbenchAdc2GainHelpText => $"{Adc2GainVvDisplay}{Environment.NewLine}{Adc2GainLimitText}";

    public string WorkbenchCalibrationPreparationText => CalibrationGuideStep switch
    {
        ScanDebugCalibrationGuideStep.PrepareDeviceClock => "Prototype_CalibrationNeedsClock".GetLocalizedOrFallback("Check the device clock before calibration."),
        ScanDebugCalibrationGuideStep.PrepareChannelParameters => "Prototype_CalibrationNeedsExposure".GetLocalizedOrFallback("Complete the exposure and ADC values for this channel."),
        ScanDebugCalibrationGuideStep.ShowCalibrationActions => CalibrationGuideCalibrationStatus,
        _ => string.Empty
    };

    public Visibility WorkbenchCalibrationNextActionVisibility => CalibrationGuideStep is
        ScanDebugCalibrationGuideStep.PrepareDeviceClock or ScanDebugCalibrationGuideStep.PrepareChannelParameters
        ? Visibility.Visible : Visibility.Collapsed;

    public string AdcActiveStartInput
    {
        get => GetRoiNumericDraft(RoiSelectionBwActive)?.Start ?? string.Empty;
        set => SetRoiNumericDraft(RoiSelectionBwActive, value, true);
    }
    public string AdcActiveEndInput
    {
        get => GetRoiNumericDraft(RoiSelectionBwActive)?.End ?? string.Empty;
        set => SetRoiNumericDraft(RoiSelectionBwActive, value, false);
    }
    public string AdcShieldStartInput
    {
        get => GetRoiNumericDraft(RoiSelectionBwShield)?.Start ?? string.Empty;
        set => SetRoiNumericDraft(RoiSelectionBwShield, value, true);
    }
    public string AdcShieldEndInput
    {
        get => GetRoiNumericDraft(RoiSelectionBwShield)?.End ?? string.Empty;
        set => SetRoiNumericDraft(RoiSelectionBwShield, value, false);
    }

    public IReadOnlyList<ScanRoiValidationIssueDisplay> WorkbenchAdcRoiValidationIssueDisplays
        => BuildRoiValidationIssueDisplays(BuildWorkbenchAdcRoiValidationIssues());

    public string WorkbenchAdcRangeStatusText
    {
        get
        {
            foreach (var selection in new[] { RoiSelectionBwActive, RoiSelectionBwShield })
                if (GetRoiNumericDraft(selection) is { } draft && draft.AppliedRange != GetRoiRange(_roiSettings, selection))
                    return "ScanDebug_Runtime_RoiNumericConflict".GetLocalizedFormat(FormatRoiNumericTarget(selection));
            return HasUnappliedCalibrationGuideRoiInputs()
                ? "Prototype_AdcRangesPending".GetLocalizedOrFallback("Apply the edited ranges before calibration.") : string.Empty;
        }
    }

    private IReadOnlyList<ScanRoiValidationIssue> BuildWorkbenchAdcRoiValidationIssues()
    {
        if (!IsRoiNumericChannelReady())
            return ScanAdcCalibrationRoi.TryCreate(_roiSettings, GetRoiEditingWidth()).Issues;
        TryBuildWorkbenchAdcRanges(out _, out var issues);
        return issues;
    }

    private bool TryBuildWorkbenchAdcRanges(out ScanCalibrationRoiSettings candidate,
        out IReadOnlyList<ScanRoiValidationIssue> issues)
    {
        candidate = _roiSettings;
        var parseIssues = new List<ScanRoiValidationIssue>();
        foreach (var selection in new[] { RoiSelectionBwActive, RoiSelectionBwShield })
        {
            var draft = GetRoiNumericDraft(selection);
            if (draft is null || !int.TryParse(draft.Start, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)
                || !int.TryParse(draft.End, NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
            {
                parseIssues.Add(new ScanRoiValidationIssue(ScanRoiOperationOwner.AdcCalibration, ScanRoiValidationCode.Missing,
                    selection == RoiSelectionBwActive ? "EffectiveRange" : "ShieldRange"));
                continue;
            }
            candidate = selection == RoiSelectionBwActive
                ? candidate with { EffectiveRange = new ScanColumnRange(start, end) }
                : candidate with { ShieldRange = new ScanColumnRange(start, end) };
        }
        issues = parseIssues.Count > 0 ? parseIssues : ScanAdcCalibrationRoi.TryCreate(candidate, GetRoiEditingWidth()).Issues;
        return issues.Count == 0;
    }

    private bool CanReloadWorkbenchAdcRanges() => CanEditAdcRoiDraft() && HasUnappliedCalibrationGuideRoiInputs();

    private bool CanApplyWorkbenchAdcRanges()
        => CanReloadWorkbenchAdcRanges()
            && GetRoiNumericDraft(RoiSelectionBwActive)?.AppliedRange == _roiSettings.EffectiveRange
            && GetRoiNumericDraft(RoiSelectionBwShield)?.AppliedRange == _roiSettings.ShieldRange
            && TryBuildWorkbenchAdcRanges(out _, out _);

    // Both rows are one edit. Never publish the first range while the other one is invalid,
    // or apply a range captured from a previous channel/projection after a runtime claim.
    [RelayCommand(CanExecute = nameof(CanApplyWorkbenchAdcRanges))]
    private void ApplyWorkbenchAdcRanges()
    {
        if (!CanApplyWorkbenchAdcRanges()) return;
        var role = SelectedCalibrationChannel;
        var channelLoad = _selectedCalibrationChannelLoad;
        var original = _roiSettings;
        var active = GetRoiNumericDraft(RoiSelectionBwActive);
        var shield = GetRoiNumericDraft(RoiSelectionBwShield);
        if (active is null || shield is null || active.AppliedRange != original.EffectiveRange
            || shield.AppliedRange != original.ShieldRange || !TryBuildWorkbenchAdcRanges(out _, out _))
        {
            NotifyRoiNumericDraftsChanged();
            return;
        }
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplySelectedRoiInputs, out var runtimeClaim)) return;
        using (runtimeClaim)
        {
            if (!IsRoiNumericChannelReady() || !string.Equals(role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
                || !ReferenceEquals(channelLoad, _selectedCalibrationChannelLoad) || original != _roiSettings
                || active != GetRoiNumericDraft(RoiSelectionBwActive) || shield != GetRoiNumericDraft(RoiSelectionBwShield)
                || !TryBuildWorkbenchAdcRanges(out var candidate, out _)) return;
            CommitWorkbenchAdcRanges(role, candidate);
        }
    }

    [RelayCommand(CanExecute = nameof(CanReloadWorkbenchAdcRanges))]
    private void ReloadWorkbenchAdcRanges()
    {
        if (!CanReloadWorkbenchAdcRanges()) return;
        ReloadRoiNumericDraft(RoiSelectionBwActive);
        ReloadRoiNumericDraft(RoiSelectionBwShield);
    }

    [RelayCommand(CanExecute = nameof(CanEditAdcRoiDraft))]
    private void ResetWorkbenchAdcRanges()
    {
        if (!CanEditAdcRoiDraft()) return;
        var role = SelectedCalibrationChannel;
        var channelLoad = _selectedCalibrationChannelLoad;
        var original = _roiSettings;
        var defaults = ScanCalibrationRoiSettings.CreateDefault();
        var candidate = original with { EffectiveRange = defaults.EffectiveRange, ShieldRange = defaults.ShieldRange };
        if (!TryValidateRoiOperation(candidate, GetRoiEditingWidth(), ScanRoiOperationOwner.AdcCalibration, out _)
            || !TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ResetSelectedRoi, out var runtimeClaim)) return;
        using (runtimeClaim)
        {
            if (!IsRoiNumericChannelReady() || !string.Equals(role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
                || !ReferenceEquals(channelLoad, _selectedCalibrationChannelLoad) || original != _roiSettings
                || !TryValidateRoiOperation(candidate, GetRoiEditingWidth(), ScanRoiOperationOwner.AdcCalibration, out _)) return;
            CommitWorkbenchAdcRanges(role, candidate);
        }
    }

    private void CommitWorkbenchAdcRanges(string role, ScanCalibrationRoiSettings candidate)
    {
        _roiSettings = candidate;
        // Normalize both text rows so e.g. "0490" no longer counts as a pending edit.
        foreach (var selection in new[] { RoiSelectionBwActive, RoiSelectionBwShield })
        {
            var range = GetRoiRange(candidate, selection);
            _roiNumericDrafts[(role.ToUpperInvariant(), selection)] = new RoiNumericDraft(
                range.Start.ToString(CultureInfo.InvariantCulture), range.EndInclusive.ToString(CultureInfo.InvariantCulture), range);
        }
        RefreshRoiStatus();
        SynchronizeFilmProfileDraftFromInputs();
    }

    public bool HasUnpublishedWorkbenchInput => _hasInvalidFilmProfileInput;

    public bool TryPublishWorkbenchDraftForScan()
    {
        if (_isCleanedUp || _trialCaptureContext is not null || !CanEditProfileDraft())
            return false;
        return SynchronizeFilmProfileDraftFromInputs() && !HasUnappliedProfileInputs;
    }

    internal void PublishFormalScanDraft(ScanFilmProfileDraft draft)
    {
        var repairingOutput = ReadPendingRecipeInputs() is not null;
        if (!_hasInvalidFilmProfileInput && !_manualReferenceHasLocalEdit && !repairingOutput)
        {
            _filmProfileWorkspace.SetCurrentDraft(draft);
            return;
        }

        // Only project fields changed by the scan workspace. An incomplete exposure
        // or manual reference still belongs to the tuning editor until corrected.
        var previous = _filmProfileWorkspace.Snapshot.CurrentDraft;
        var before = CaptureFilmProfileEditorInputs().GlobalInputs;
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            if (draft.AcquisitionSettings is { } acquisition && acquisition != previous.AcquisitionSettings)
                ApplyProfileAcquisitionSettings(acquisition, includeIllumination: false);
            if (draft.ScanRecipeSettings is { } recipe)
            {
                if (recipe.DngExportMode is { } mode && mode != previous.ScanRecipeSettings?.DngExportMode)
                    SelectedProfileDngExportMode = mode;
                if (recipe.AlignmentMode is { } alignment && alignment != previous.ScanRecipeSettings?.AlignmentMode)
                    SelectedProfileAlignmentMode = alignment;
                if (recipe.ColorManagement is { } color && (repairingOutput || color != previous.ScanRecipeSettings?.ColorManagement))
                {
                    // Correcting an unfinished string to its previous numeric value
                    // still needs to replace the raw text in the editing draft.
                    var old = repairingOutput ? null : previous.ScanRecipeSettings?.ColorManagement;
                    if (old?.IsEnabled != color.IsEnabled) IsScanRecipeColorManagementEnabled = color.IsEnabled;
                    if (old?.RedWavelengthNm != color.RedWavelengthNm) ScanRecipeRedWavelengthNm = FormatColorDouble(color.RedWavelengthNm);
                    if (old?.GreenWavelengthNm != color.GreenWavelengthNm) ScanRecipeGreenWavelengthNm = FormatColorDouble(color.GreenWavelengthNm);
                    if (old?.BlueWavelengthNm != color.BlueWavelengthNm) ScanRecipeBlueWavelengthNm = FormatColorDouble(color.BlueWavelengthNm);
                    if (old?.OutputGamma != color.OutputGamma) ScanRecipeOutputGamma = FormatColorDouble(color.OutputGamma);
                    if (old?.TargetWhitePointMode != color.TargetWhitePointMode) SelectedScanRecipeTargetWhitePointMode = color.TargetWhitePointMode.ToString();
                    if (old?.ManualWhitePointColorTemperatureK != color.ManualWhitePointColorTemperatureK)
                        ScanRecipeManualWhitePointColorTemperatureK = FormatColorDouble(color.ManualWhitePointColorTemperatureK);
                }
            }
            if (!repairingOutput && _filmProfileEditorInputBaseline is { } baseline)
            {
                var merged = baseline.GlobalInputs.ToDictionary(pair => pair.Key, pair => pair.Value);
                foreach (var (key, value) in CaptureFilmProfileEditorInputs().GlobalInputs)
                    if (before.GetValueOrDefault(key) != value) merged[key] = value;
                _filmProfileEditorInputBaseline = baseline with { GlobalInputs = merged };
            }
            _filmProfileEditorInputBaselineDraft = _lastProjectedFilmProfileDraft = draft;
            _lastEditorAuthoredFilmProfileDraft = null;
            _filmProfileWorkspace.SetCurrentDraft(draft);
        }
        finally { _isSynchronizingFilmProfileWorkspace = wasSynchronizing; }
    }

    public bool HasActiveWorkbenchOperation => !string.IsNullOrEmpty(RunActivityText)
        || IsConnecting || HasKnownRunningWorkbenchMotor;
    public string ActiveWorkbenchOperationText => !string.IsNullOrEmpty(RunActivityText)
        ? RunActivityText : IsConnecting ? DeviceStateText
        : HasKnownRunningWorkbenchMotor ? "Prototype_MotionRunning".GetLocalizedOrFallback("Motor motion") : string.Empty;
    public double ActiveWorkbenchProgress => ScanReadProgressMaximum > 0
        ? Math.Clamp(ScanReadProgressValue / ScanReadProgressMaximum * 100, 0, 100) : 0;
    public bool IsWorkbenchProgressIndeterminate => !IsScanReadProgressVisible;
    private bool HasKnownRunningWorkbenchMotor => IsConnected && !_motionRuntimeState.RequiresRead
        && _workbenchMotorStates.Any(state => state?.Running == true);

    private void InitializePrototypeWorkbench()
    {
        if (_prototypeWorkbenchInitialized) return;
        _prototypeWorkbenchInitialized = true;
        InitializeTrialSampling();
        PropertyChanged += OnPrototypeWorkbenchPropertyChanged;
    }

    private void OnPrototypeWorkbenchPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Adc1Offset) or nameof(Adc1Gain) or nameof(Adc2Offset) or nameof(Adc2Gain))
            OnPropertyChanged(nameof(WorkbenchAdcSummaryText));
        if (e.PropertyName is nameof(ExposureTicks) or nameof(ExposureTimeDisplay) or nameof(ExposureInputRangeText))
            OnPropertyChanged(nameof(WorkbenchExposureHelpText));
        if (e.PropertyName is nameof(Adc1OffsetMvDisplay) or nameof(Adc2OffsetMvDisplay)
            or nameof(Adc1GainVvDisplay) or nameof(Adc2GainVvDisplay) or nameof(Adc1OffsetLimitText)
            or nameof(Adc2OffsetLimitText) or nameof(Adc1GainLimitText) or nameof(Adc2GainLimitText))
        {
            OnPropertyChanged(nameof(WorkbenchAdc1OffsetHelpText));
            OnPropertyChanged(nameof(WorkbenchAdc1GainHelpText));
            OnPropertyChanged(nameof(WorkbenchAdc2OffsetHelpText));
            OnPropertyChanged(nameof(WorkbenchAdc2GainHelpText));
        }
        if (e.PropertyName == nameof(CalibrationGuideStep))
        {
            OnPropertyChanged(nameof(WorkbenchCalibrationNextActionVisibility));
            OnPropertyChanged(nameof(WorkbenchCalibrationPreparationText));
        }
        if (TrialCaptureMode == ScanDebugCaptureMode.Transport && e.PropertyName is
            nameof(MotorDistancePerLineValue) or nameof(MotorDistancePerLineUnit) or nameof(MotorIntervalUs) or nameof(SelectedScanMotor)
            or nameof(SelectedStartingDirection) or nameof(IsAlternateMotorDirectionEnabled)
            or nameof(ExposureMicroseconds) or nameof(SysClockMhz) or nameof(Adc1Offset) or nameof(Adc1Gain)
            or nameof(Adc2Offset) or nameof(Adc2Gain))
            NotifyTrialSamplingState();
        if (e.PropertyName is nameof(IsRunning) or nameof(IsConnecting) or nameof(IsConnected)
            or nameof(IsAutoCalibrating) or nameof(IsAutoFocusing) or nameof(IsManualFocusing)
            or nameof(IsApplyingParameters) or nameof(IsApplyingDeviceClock) or nameof(IsApplyingMotion)
            or nameof(IsApplyingIllumination) or nameof(IsUpdatingFocusMapping) or nameof(IsOutputOperationRunning)
            or nameof(IsFilmProfileOperationRunning) or nameof(IsCalibrationRepositoryOperationRunning)
            or nameof(ScanReadProgressValue) or nameof(ScanReadProgressMaximum) or nameof(IsScanReadProgressVisible)
            or nameof(RunActivityText) or nameof(HasUnsavedProfileChanges) or nameof(SelectedCalibrationChannel)
            or nameof(MotionStateReadRequiredVisibility) or nameof(Motor1StatusText) or nameof(Motor2StatusText)
            or nameof(Motor3StatusText) or nameof(CurrentCalibrationChannelSummaryText)
            or nameof(AcquisitionChannelsInDisplayOrder) or nameof(WhiteSourceAvailabilityText))
        {
            NotifyPrototypeWorkbenchState();
            NotifyTrialSamplingState();
        }
    }

    private void NotifyPrototypeWorkbenchState()
    {
        OnPropertyChanged(nameof(HasActiveWorkbenchOperation));
        OnPropertyChanged(nameof(ActiveWorkbenchOperationText));
        OnPropertyChanged(nameof(ActiveWorkbenchProgress));
        OnPropertyChanged(nameof(IsWorkbenchProgressIndeterminate));
        StopActiveWorkbenchOperationCommand.NotifyCanExecuteChanged();
        RevertFilmProfileChangesCommand.NotifyCanExecuteChanged();
        ToggleWorkbenchMotorCommand.NotifyCanExecuteChanged();
        for (var index = 1; index <= 3; index++)
        {
            OnPropertyChanged($"WorkbenchMotor{index}Enabled");
            OnPropertyChanged($"WorkbenchMotor{index}StatusText");
            OnPropertyChanged($"WorkbenchMotor{index}RemainingText");
        }
    }

    private bool CanStopActiveWorkbenchOperation() => !_isCleanedUp && (
        IsRunning || IsAutoCalibrating || CanStopAllFocus() || ExportDngCommand.IsRunning
        || ((IsApplyingMotion || HasKnownRunningWorkbenchMotor) && CanStopAllMotors()));

    [RelayCommand(CanExecute = nameof(CanStopActiveWorkbenchOperation))]
    private async Task StopActiveWorkbenchOperation()
    {
        if (IsRunning)
            await StopScanCommand.ExecuteAsync(null);
        else if (IsAutoCalibrating)
        {
            _autoCalibrationCts?.Cancel();
            StatusText = "ScanDebug_Runtime_StatusStopRequested".GetLocalized();
        }
        else if (CanStopAllFocus())
            await StopAllFocusCommand.ExecuteAsync(null);
        else if (ExportDngCommand.IsRunning)
            ExportDngCommand.Cancel();
        else if (CanStopAllMotors())
            await StopAllMotorsCommand.ExecuteAsync(null);
        NotifyPrototypeWorkbenchState();
    }

    private bool CanRevertFilmProfileChanges() => !_isCleanedUp && HasUnsavedProfileChanges
        && (_filmProfileWorkspace.LastSavedDocument is not null || HasSavedIncompleteProfile) && CanEditProfileDraft()
        && !HasActiveWorkbenchOperation;

    [RelayCommand(CanExecute = nameof(CanRevertFilmProfileChanges))]
    private async Task RevertFilmProfileChanges()
    {
        if (!CanRevertFilmProfileChanges()) return;
        var snapshot = _filmProfileWorkspace.Snapshot;
        var saved = _filmProfileWorkspace.LastSavedDocument;
        if (!await RequestFilmProfileDiscardConfirmationAsync()) return;
        if (!CanRevertFilmProfileChanges() || !ReferenceEquals(snapshot, _filmProfileWorkspace.Snapshot)) return;
        if (_savedEditState is { } state)
        {
            await OpenIncompleteProfileAsync(state, FilmProfileFileName, _filmProfileSaveTarget, () => IsWorkbenchHostCurrent, confirm: false);
            return;
        }
        if (saved is null) return;
        ScanEditor?.RestorePendingScanInputs(null);
        var draft = ScanFilmProfileDraft.FromDocument(saved).Draft;
        _copiedUnverifiedCalibrationProfiles.Clear();
        PendingCalibrationResult = null;
        _isNewFilmProfilePendingExport = false;
        _filmProfileWorkspace.SetCurrentDraft(draft);
        // Re-project even when typed invalid inputs did not change the typed draft.
        ApplyDraftToFields(draft);
        LoadManualReferenceFromCurrentTarget();
        RefreshFilmProfileWorkspaceProjection();
        StatusText = "Prototype_RevertedSavedConfiguration".GetLocalizedOrFallback("Restored the saved configuration.");
    }

    public bool WorkbenchMotor1Enabled => _workbenchMotorStates[0]?.Enabled == true;
    public bool WorkbenchMotor2Enabled => _workbenchMotorStates[1]?.Enabled == true;
    public bool WorkbenchMotor3Enabled => _workbenchMotorStates[2]?.Enabled == true;
    public string WorkbenchMotor1StatusText => WorkbenchMotorStatus(0);
    public string WorkbenchMotor2StatusText => WorkbenchMotorStatus(1);
    public string WorkbenchMotor3StatusText => WorkbenchMotorStatus(2);
    public string WorkbenchMotor1RemainingText => WorkbenchMotorRemaining(0);
    public string WorkbenchMotor2RemainingText => WorkbenchMotorRemaining(1);
    public string WorkbenchMotor3RemainingText => WorkbenchMotorRemaining(2);

    private string WorkbenchMotorStatus(int index) => !IsConnected
        ? "Prototype_DeviceOffline".GetLocalizedOrFallback("Offline")
        : _motionRuntimeState.RequiresRead || _workbenchMotorStates[index] is null
            ? "Prototype_MotionReadRequired".GetLocalizedOrFallback("Read required")
            : _workbenchMotorStates[index]!.Running
                ? "Prototype_MotorRunning".GetLocalizedOrFallback("Moving")
                : "Prototype_MotorIdle".GetLocalizedOrFallback("Idle");
    private string WorkbenchMotorRemaining(int index) => IsConnected && !_motionRuntimeState.RequiresRead
        && _workbenchMotorStates[index] is { } state
            ? "Prototype_MotorRemaining".GetLocalizedFormatOrFallback("{0} steps remaining", state.RemainingSteps.ToString("N0", CultureInfo.CurrentCulture))
            : "—";

    private void ProjectWorkbenchMotorStates(IReadOnlyList<ScanMotorState> states)
    {
        Array.Clear(_workbenchMotorStates);
        foreach (var state in states)
            if (state.MotorId < _workbenchMotorStates.Length) _workbenchMotorStates[state.MotorId] = state;
        NotifyPrototypeWorkbenchState();
    }

    private bool CanToggleWorkbenchMotor(string? displayId) => int.TryParse(displayId, out var id)
        && id is >= 1 and <= 3 && (_workbenchMotorStates[id - 1]?.Enabled == true
            ? CanDisableMotor() : CanEnableMotor());

    [RelayCommand(CanExecute = nameof(CanToggleWorkbenchMotor))]
    private async Task ToggleWorkbenchMotor(string? displayId)
    {
        if (!CanToggleWorkbenchMotor(displayId) || !int.TryParse(displayId, out var id)) return;
        try
        {
            if (_workbenchMotorStates[id - 1]?.Enabled == true)
                await DisableMotorCommand.ExecuteAsync(displayId);
            else
                await EnableMotorCommand.ExecuteAsync(displayId);
        }
        finally { NotifyPrototypeWorkbenchState(); }
    }
}
