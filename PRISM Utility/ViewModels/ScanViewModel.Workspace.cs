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
            if (TryPublishWorkspaceDraft?.Invoke() == false)
            {
                SetWorkspaceUnavailable("ScanWorkbench_UnpublishedTuningInput".GetLocalizedOrFallback(
                    "Complete the highlighted inputs in Tuning before scanning this configuration."));
                return;
            }
            await _filmProfileWorkspace.InitializeAsync(ct);
            EnsureCurrentConfigurationActivation(activationEpoch, ct);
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
        _projectedWorkspaceDraft = null;
        _loadedConfigProfileDraft = null;
        SelectedConfigProfileName = _filmProfileWorkspace.Snapshot.CurrentDraft.ProfileName;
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
            || _isConfigProfileLoading || _isRestoringLoadedSettings || _isApplyingDerivedMotorDistance || !_isConfigProfileLoaded
            || IsRunning || IsOutputOperationRunning)
            return;
        var current = _filmProfileWorkspace.Snapshot.CurrentDraft;
        if (_publishedScanSettings is not { } published)
            return;
        var externalChange = _projectedWorkspaceDraft?.HasSameContentAs(current) != true;
        var local = CaptureCurrentScanSettings();
        if (!int.TryParse(SelectedRows, out var rows) || rows <= 0
            || !ScanMotorIntervalText.TryParseMicroseconds(MotorIntervalUs, out var intervalNs)
            || intervalNs < ScanDebugConstants.MotionMinIntervalNs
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
        var roles = GetConfiguredChannelRoles();
        var assignment = new ScanChannelAssignment(roles[0], roles[1], roles[2], roles[3],
            IsChannel1Reversed, IsChannel2Reversed, IsChannel3Reversed, IsChannel4Reversed,
            roles.Length > 4 ? roles[4] : "Unused", _loadedChannel5Reversed);
        var sourceAcquisition = current.AcquisitionSettings ?? ScanFilmAcquisitionSettings.CreateDefault();
        var pitchChanged = local.LineDistance != published.LineDistance || local.LineDistanceUnit != published.LineDistanceUnit
            || local.MotorInterval != published.MotorInterval || local.DistanceDerivedFromInterval != published.DistanceDerivedFromInterval;
        var acquisition = sourceAcquisition with
        {
            Rows = !externalChange || local.Rows != published.Rows ? rows : sourceAcquisition.Rows,
            StartingDirectionPositive = !externalChange || local.StartingDirection != published.StartingDirection
                ? SelectedStartingDirection == ForwardDirection : sourceAcquisition.StartingDirectionPositive,
            WarmUpEnabled = !externalChange || local.WarmUp != published.WarmUp ? IsWarmUpEnabled : sourceAcquisition.WarmUpEnabled,
            TransportStrategy = !externalChange || local.AlternateDirection != published.AlternateDirection
                ? IsAlternateMotorDirectionEnabled ? ScanFilmTransportStrategy.AlternateDirection : ScanFilmTransportStrategy.ReturnToStart
                : sourceAcquisition.TransportStrategy,
            MotorIntervalNs = !externalChange || pitchChanged ? intervalNs : sourceAcquisition.MotorIntervalNs,
            TargetLinePitchMicrometers = !externalChange || pitchChanged ? linePitch : sourceAcquisition.TargetLinePitchMicrometers,
            AcquisitionChannelAssignment = externalChange ? sourceAcquisition.AcquisitionChannelAssignment : assignment
        };
        var sourceRecipe = current.ScanRecipeSettings ?? new ScanFilmScanRecipeSettings();
        var sharedColor = sourceRecipe.ColorManagement ?? color;
        if (externalChange)
        {
            // Merge only the fields edited on the scan page. A tuning change made
            // while a number was incomplete must retain its new channel data.
            color = sharedColor with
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
        }
        var recipe = sourceRecipe with
        {
            ChannelAssignment = externalChange ? sourceRecipe.ChannelAssignment : assignment,
            ColorManagement = color,
            AlignmentMode = !externalChange || local.AlignmentMode != published.AlignmentMode ? SelectedAlignmentMode : sourceRecipe.AlignmentMode,
            DngExportMode = !externalChange || local.DngMode != published.DngMode ? SelectedDngExportMode : sourceRecipe.DngExportMode
        };
        var updated = new ScanFilmProfileDraft(current.ProfileName, current.SavedAtUtc, current.ChannelProfiles,
            current.SelectedCalibrationChannel, acquisition, recipe);
        SetUnpublishedScanInput(false);
        SetWorkspaceReadiness(string.Empty);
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
            _filmProfileWorkspace.SetCurrentDraft(updated);
        }
        finally { _isWritingWorkspace = false; }
        if (externalChange) _ = SynchronizeWorkspaceDraftAsync();
    }

    private void SetUnpublishedScanInput(bool value)
    {
        if (HasUnpublishedScanInput == value) return;
        HasUnpublishedScanInput = value;
        OnPropertyChanged(nameof(HasUnpublishedScanInput));
        StartScanCommand.NotifyCanExecuteChanged();
    }
}
