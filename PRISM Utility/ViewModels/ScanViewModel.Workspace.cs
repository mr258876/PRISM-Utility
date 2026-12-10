using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.ViewModels;

public partial class ScanViewModel
{
    private readonly SemaphoreSlim _workspaceProjectionGate = new(1, 1);
    private ScanFilmProfileDraft? _projectedWorkspaceDraft;
    private LoadedScanSettings? _publishedScanSettings;
    private bool _isWorkspaceLinked;
    private bool _isProjectingWorkspace;
    private bool _isWritingWorkspace;
    private string _workspaceReadinessText = string.Empty;

    // The visual host supplies the existing tuning editor's pending-input guard.
    // Keeping the dependency outside this view model avoids creating a second editor.
    public Func<bool>? TryPublishWorkspaceDraft { private get; set; }
    public Action<ScanFilmProfileDraft>? PublishEditedWorkspaceDraft { private get; set; }
    public string WorkspaceReadinessText => _workspaceReadinessText;
    public bool HasWorkspaceReadinessMessage => !string.IsNullOrEmpty(_workspaceReadinessText);
    public bool HasUnpublishedScanInput { get; private set; }

    public async Task SynchronizeWorkspaceDraftAsync()
    {
        if (_isDisposed || IsRunning || IsOutputOperationRunning)
            return;
        Activate();
        _isWorkspaceLinked = true;
        var activationEpoch = _configurationActivationEpoch;
        var ct = _configurationActivationCts!.Token;
        try
        {
            await _workspaceProjectionGate.WaitAsync(ct);
        }
        catch (OperationCanceledException) { return; }
        try
        {
            EnsureCurrentConfigurationActivation(activationEpoch, ct);
            if (IsRunning || IsOutputOperationRunning)
                return;
            _isProjectingWorkspace = true;
            if (HasUnpublishedScanInput)
            {
                SetWorkspaceReadiness("ScanWorkbench_UnpublishedScanInput".GetLocalizedOrFallback(
                    "Complete the current scan inputs before using the shared configuration. Your input is preserved."));
                return;
            }
            await _deviceSettingsInitializationTask;
            await _filmProfileWorkspace.InitializeAsync(ct);
            EnsureCurrentConfigurationActivation(activationEpoch, ct);
            if (TryPublishWorkspaceDraft?.Invoke() == false)
            {
                SetWorkspaceUnavailable("ScanWorkbench_UnpublishedTuningInput".GetLocalizedOrFallback(
                    "Complete the highlighted inputs in Tuning before scanning this configuration."));
                return;
            }
            var draft = _filmProfileWorkspace.Snapshot.CurrentDraft;
            if (_isConfigProfileLoaded && _projectedWorkspaceDraft?.HasSameContentAs(draft) == true)
            {
                SetWorkspaceReadiness(string.Empty);
                return;
            }
            var built = _filmProfileWorkspace.BuildExportDocument().Document;
            if (!built.CanApply || built.Document is null)
            {
                var issue = built.Validation.Issues.FirstOrDefault(item => item.Severity == ScanFilmProfileValidationSeverity.Error);
                SetWorkspaceUnavailable(issue is null
                    ? "ScanWorkbench_ChooseOrCreate".GetLocalizedOrFallback("Choose a configuration, or create one in Tuning.")
                    : FilmProfileValidationTextPresenter.GetValidationIssueText(issue));
                return;
            }
            _isConfigProfileLoading = true;
            RefreshInteractionState();
            // Navigation only projects the shared document. It does not replace
            // the persistent calibration library or write hardware parameters.
            await ApplyConfigProfileAsync(built.Document, activationEpoch, ct, replaceCalibrationLibrary: false);
            EnsureCurrentConfigurationActivation(activationEpoch, ct);
            _loadedConfigProfileDraft = draft;
            _projectedWorkspaceDraft = draft;
            _publishedScanSettings = CaptureCurrentScanSettings();
            SetWorkspaceReadiness(string.Empty);
            OnPropertyChanged(nameof(ScanPassPlan));
            UpdateReadinessSummaries();
        }
        catch (OperationCanceledException) when (_isDisposed || ct.IsCancellationRequested || activationEpoch != _configurationActivationEpoch) { }
        catch (Exception exception)
        {
            if (!_isDisposed && !ct.IsCancellationRequested && activationEpoch == _configurationActivationEpoch)
                SetWorkspaceUnavailable(exception.Message);
        }
        finally
        {
            _isProjectingWorkspace = false;
            FinishConfigProfileLoad(activationEpoch);
            _workspaceProjectionGate.Release();
        }
    }

    private void SetWorkspaceUnavailable(string message)
    {
        _isConfigProfileLoaded = false;
        var draft = _filmProfileWorkspace.Snapshot.CurrentDraft;
        if (_publishedScanSettings is null || _projectedWorkspaceDraft?.HasSameContentAs(draft) != true)
        {
            _loadedSettingsBaseline = null;
            _projectedWorkspaceDraft = _loadedConfigProfileDraft = draft;
            _selectedConfigAcquisitionSettings = draft.AcquisitionSettings?.Normalize() ?? GetDefaultPlanAcquisition();
            ApplyAcquisitionSettingsToInputs(_selectedConfigAcquisitionSettings);
            ApplyColorManagementSettings(_colorManagementSettings.Settings);
            ApplyScanRecipeSettings(draft.ScanRecipeSettings);
            _publishedScanSettings = CaptureCurrentScanSettings();
        }
        SelectedConfigProfileName = draft.ProfileName;
        LoadedFilmProfileEditRequest = null;
        SetWorkspaceReadiness(message);
        OnPropertyChanged(nameof(IsConfigProfileLoaded));
        OnPropertyChanged(nameof(NeedsConfigProfile));
        OnPropertyChanged(nameof(FilmProfileEditorActionText));
        OnPropertyChanged(nameof(ScanPassPlan));
        UpdateReadinessSummaries();
    }

    private void SetWorkspaceReadiness(string message)
    {
        _workspaceReadinessText = message;
        OnPropertyChanged(nameof(WorkspaceReadinessText));
        OnPropertyChanged(nameof(HasWorkspaceReadinessMessage));
    }

    private void PublishScanSettingsToWorkspace()
    {
        if (!_isWorkspaceLinked || _isProjectingWorkspace || _isWritingWorkspace || _isDisposed
            || _isConfigProfileLoading || _isRestoringLoadedSettings || _isApplyingDerivedMotorDistance
            || IsRunning || IsOutputOperationRunning)
            return;
        var current = _filmProfileWorkspace.Snapshot.CurrentDraft;
        if (_publishedScanSettings is not { } published)
            return;
        var externalChange = _projectedWorkspaceDraft?.HasSameContentAs(current) != true;
        var local = CaptureCurrentScanSettings();
        if (local == published && !HasUnpublishedScanInput)
            return;
        var sourceAcquisition = current.AcquisitionSettings ?? GetDefaultPlanAcquisition();
        var intervalNs = sourceAcquisition.MotorIntervalNs;
        // The displayed integer-microsecond interval is derived information for
        // an explicit line pitch. A valid imported nanosecond value may have no
        // lossless representation in that text box; retain the typed value.
        if (_isMotorDistanceDerivedFromInterval && local.MotorInterval != published.MotorInterval
            && (!ScanMotorIntervalText.TryParseMicroseconds(MotorIntervalUs, out intervalNs)
                || intervalNs < ScanDebugConstants.MotionMinIntervalNs))
        {
            SetUnpublishedScanInput(true);
            return;
        }
        if (!int.TryParse(SelectedRows, out var rows) || rows <= 0
            || !TryBuildColorManagementOptions(out var color, out _)
            || !double.IsFinite(color.RedWavelengthNm) || !double.IsFinite(color.GreenWavelengthNm)
            || !double.IsFinite(color.BlueWavelengthNm) || !double.IsFinite(color.OutputGamma)
            || color.RedWavelengthNm <= 0 || color.GreenWavelengthNm <= 0 || color.BlueWavelengthNm <= 0 || color.OutputGamma <= 0)
        {
            SetUnpublishedScanInput(true);
            return;
        }
        double? linePitch = null;
        if (!_isMotorDistanceDerivedFromInterval)
        {
            if (!ScanMotorDistanceText.TryParseMillimeters(MotorDistancePerLineValue, MotorDistancePerLineUnit,
                GetCurrentMotorSettings(), out var millimeters) || !double.IsFinite(millimeters) || millimeters <= 0)
            {
                SetUnpublishedScanInput(true);
                return;
            }
            linePitch = millimeters * 1000;
        }
        var pitchChanged = local.DistanceDerivedFromInterval != published.DistanceDerivedFromInterval
            || (local.DistanceDerivedFromInterval
                ? local.MotorInterval != published.MotorInterval
                : local.LineDistance != published.LineDistance || local.LineDistanceUnit != published.LineDistanceUnit);
        var acquisitionChanged = local.PlanChannels != published.PlanChannels || local.Rows != published.Rows || local.StartingDirection != published.StartingDirection
            || local.WarmUp != published.WarmUp || local.AlternateDirection != published.AlternateDirection || pitchChanged;
        var acquisition = acquisitionChanged ? sourceAcquisition with
        {
            AcquisitionChannelAssignment = local.PlanChannels != published.PlanChannels ? local.PlanChannels : sourceAcquisition.AcquisitionChannelAssignment,
            Rows = local.Rows != published.Rows ? rows : sourceAcquisition.Rows,
            StartingDirectionPositive = local.StartingDirection != published.StartingDirection
                ? SelectedStartingDirection == ForwardDirection : sourceAcquisition.StartingDirectionPositive,
            WarmUpEnabled = local.WarmUp != published.WarmUp ? IsWarmUpEnabled : sourceAcquisition.WarmUpEnabled,
            TransportStrategy = local.AlternateDirection != published.AlternateDirection
                ? IsAlternateMotorDirectionEnabled ? ScanFilmTransportStrategy.AlternateDirection : ScanFilmTransportStrategy.ReturnToStart
                : sourceAcquisition.TransportStrategy,
            MotorIntervalNs = pitchChanged ? intervalNs : sourceAcquisition.MotorIntervalNs,
            TargetLinePitchMicrometers = pitchChanged ? linePitch : sourceAcquisition.TargetLinePitchMicrometers
        } : current.AcquisitionSettings;
        var sourceRecipe = current.ScanRecipeSettings;
        var colorChanged = local.ColorManagement != published.ColorManagement || local.Red != published.Red
            || local.Green != published.Green || local.Blue != published.Blue || local.Gamma != published.Gamma
            || local.WhitePointMode != published.WhitePointMode || local.WhitePointTemperature != published.WhitePointTemperature;
        var recipe = sourceRecipe;
        if (colorChanged || local.AlignmentMode != published.AlignmentMode || local.DngMode != published.DngMode)
        {
            var sharedColor = sourceRecipe?.ColorManagement ?? color;
            // Patch only intentionally changed fields, preserving both a newer
            // tuning edit and any higher-precision values in an imported file.
            var mergedColor = sharedColor with
            {
                IsEnabled = local.ColorManagement != published.ColorManagement ? color.IsEnabled : sharedColor.IsEnabled,
                RedWavelengthNm = local.Red != published.Red ? color.RedWavelengthNm : sharedColor.RedWavelengthNm,
                GreenWavelengthNm = local.Green != published.Green ? color.GreenWavelengthNm : sharedColor.GreenWavelengthNm,
                BlueWavelengthNm = local.Blue != published.Blue ? color.BlueWavelengthNm : sharedColor.BlueWavelengthNm,
                OutputGamma = local.Gamma != published.Gamma ? color.OutputGamma : sharedColor.OutputGamma,
                TargetWhitePointMode = local.WhitePointMode != published.WhitePointMode ? color.TargetWhitePointMode : sharedColor.TargetWhitePointMode,
                ManualWhitePointColorTemperatureK = local.WhitePointTemperature != published.WhitePointTemperature
                    ? color.ManualWhitePointColorTemperatureK : sharedColor.ManualWhitePointColorTemperatureK
            };
            recipe = (sourceRecipe ?? new ScanFilmScanRecipeSettings()) with
            {
                ColorManagement = colorChanged ? mergedColor : sourceRecipe?.ColorManagement,
                AlignmentMode = local.AlignmentMode != published.AlignmentMode ? SelectedAlignmentMode : sourceRecipe?.AlignmentMode,
                DngExportMode = local.DngMode != published.DngMode ? SelectedDngExportMode : sourceRecipe?.DngExportMode
            };
        }
        var updated = new ScanFilmProfileDraft(current.ProfileName, current.SavedAtUtc, current.ChannelProfiles,
            current.SelectedCalibrationChannel, acquisition, recipe);
        SetUnpublishedScanInput(false);
        if (_isConfigProfileLoaded) SetWorkspaceReadiness(string.Empty);
        _publishedScanSettings = local;
        if (updated.HasSameContentAs(current))
        {
            if (externalChange) _ = SynchronizeWorkspaceDraftAsync();
            return;
        }
        _isWritingWorkspace = true;
        try
        {
            _projectedWorkspaceDraft = externalChange ? null : updated;
            _loadedConfigProfileDraft = updated;
            _selectedConfigAcquisitionSettings = acquisition;
            if (PublishEditedWorkspaceDraft is { } publish) publish(updated);
            else _filmProfileWorkspace.SetCurrentDraft(updated);
        }
        finally { _isWritingWorkspace = false; }
        if (_isConfigProfileLoaded && !_filmProfileWorkspace.BuildExportDocument().Document.CanApply)
            _isConfigProfileLoaded = false;
        if (externalChange || !_isConfigProfileLoaded) _ = SynchronizeWorkspaceDraftAsync();
    }

    private void SetUnpublishedScanInput(bool value)
    {
        if (HasUnpublishedScanInput == value) return;
        HasUnpublishedScanInput = value;
        OnPropertyChanged(nameof(HasUnpublishedScanInput));
        StartScanCommand.NotifyCanExecuteChanged();
        UseSavedFilmProfileCommand.NotifyCanExecuteChanged();
        RefreshPreparationSteps();
    }
}
