using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.ViewModels;

public partial class ScanDebugViewModel
{
    private readonly ScanMotorState?[] _workbenchMotorStates = new ScanMotorState?[3];
    private bool _prototypeWorkbenchInitialized;

    public bool HasUnpublishedWorkbenchInput => _hasInvalidFilmProfileInput;

    public bool TryPublishWorkbenchDraftForScan()
    {
        if (_isCleanedUp || _trialCaptureContext is not null || !CanEditProfileDraft())
            return false;
        return SynchronizeFilmProfileDraftFromInputs();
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
        && _filmProfileWorkspace.LastSavedDocument is not null && CanEditProfileDraft()
        && !HasActiveWorkbenchOperation;

    [RelayCommand(CanExecute = nameof(CanRevertFilmProfileChanges))]
    private async Task RevertFilmProfileChanges()
    {
        if (!CanRevertFilmProfileChanges()) return;
        var snapshot = _filmProfileWorkspace.Snapshot;
        var saved = _filmProfileWorkspace.LastSavedDocument;
        if (saved is null || !await RequestFilmProfileDiscardConfirmationAsync()) return;
        if (!CanRevertFilmProfileChanges() || !ReferenceEquals(snapshot, _filmProfileWorkspace.Snapshot)) return;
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
