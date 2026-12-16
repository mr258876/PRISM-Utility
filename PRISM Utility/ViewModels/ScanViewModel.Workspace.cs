using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.ViewModels;

public partial class ScanViewModel
{
    private readonly SemaphoreSlim _workspaceProjectionGate = new(1, 1);
    private ScanFilmProfileDraft? _projectedWorkspaceDraft;
    private LoadedScanSettings? _publishedScanSettings;
    private LoadedScanSettings? _savedIncompleteInputs;
    private ScanInputEdits? _pendingScanEdits;
    private ScanInputEdits? _savedScanEdits;
    private bool _restoreScanEdits;
    private bool _isWorkspaceLinked;
    private bool _isProjectingWorkspace;
    private bool _isWritingWorkspace;
    private string _workspaceReadinessText = string.Empty;

    // The visual host supplies the existing tuning editor's pending-input guard.
    // Keeping the dependency outside this view model avoids creating a second editor.
    public Func<bool>? TryPublishWorkspaceDraft { private get; set; }
    internal Func<PendingRecipeInputs?>? ReadPendingRecipeInputs { private get; set; }
    public Action<ScanFilmProfileDraft>? PublishEditedWorkspaceDraft { private get; set; }
    public string WorkspaceReadinessText => _workspaceReadinessText;
    public bool HasWorkspaceReadinessMessage => !string.IsNullOrEmpty(_workspaceReadinessText);
    public bool HasUnpublishedScanInput => _pendingScanEdits is not null;
    internal bool HasUnsavedScanInputs => _pendingScanEdits != _savedScanEdits;

    // Keep only local changes. While an input is invalid, the other fields can
    // still be edited in Tuning and must not be overwritten when reopening.
    private sealed record ScanInputEdits(
        ScanChannelAssignment? PlanChannels, string? Rows, string? StartingDirection,
        bool? AlternateDirection, bool? WarmUp, string? LineDistance, string? LineDistanceUnit, string? MotorInterval,
        ScanChannelAlignmentMode? AlignmentMode, ScanDngExportMode? DngMode, bool? ColorManagement,
        string? Red, string? Green, string? Blue, string? Gamma, string? WhitePointMode, string? WhitePointTemperature)
    {
        public static ScanInputEdits Capture(LoadedScanSettings local, LoadedScanSettings baseline)
        {
            // A text control can report null briefly while clearing its value.
            // Null in the file means "keep the shared value", so store an empty edit.
            static string? TextChange(string? value, string? previous) => value != previous ? value ?? "" : null;
            var changePitch = HasPitchChange(local, baseline);
            return new(
                local.PlanChannels != baseline.PlanChannels ? local.PlanChannels : null,
                TextChange(local.Rows, baseline.Rows),
                local.StartingDirection != baseline.StartingDirection ? local.StartingDirection : null,
                local.AlternateDirection != baseline.AlternateDirection ? local.AlternateDirection : null,
                local.WarmUp != baseline.WarmUp ? local.WarmUp : null,
                changePitch && !local.DistanceDerivedFromInterval ? local.LineDistance ?? "" : null,
                changePitch && !local.DistanceDerivedFromInterval ? local.LineDistanceUnit : null,
                changePitch && local.DistanceDerivedFromInterval ? local.MotorInterval ?? "" : null,
                local.AlignmentMode != baseline.AlignmentMode ? local.AlignmentMode : null,
                local.DngMode != baseline.DngMode ? local.DngMode : null,
                local.ColorManagement != baseline.ColorManagement ? local.ColorManagement : null,
                TextChange(local.Red, baseline.Red),
                TextChange(local.Green, baseline.Green),
                TextChange(local.Blue, baseline.Blue),
                TextChange(local.Gamma, baseline.Gamma),
                local.WhitePointMode != baseline.WhitePointMode ? local.WhitePointMode : null,
                TextChange(local.WhitePointTemperature, baseline.WhitePointTemperature));
        }

        public LoadedScanSettings Apply(LoadedScanSettings source) => source with
        {
            PlanChannels = PlanChannels ?? source.PlanChannels,
            Rows = Rows ?? source.Rows,
            StartingDirection = StartingDirection ?? source.StartingDirection,
            AlternateDirection = AlternateDirection ?? source.AlternateDirection,
            WarmUp = WarmUp ?? source.WarmUp,
            LineDistance = LineDistance ?? source.LineDistance,
            LineDistanceUnit = LineDistanceUnit ?? source.LineDistanceUnit,
            MotorInterval = MotorInterval ?? source.MotorInterval,
            DistanceDerivedFromInterval = MotorInterval is not null || LineDistance is null && source.DistanceDerivedFromInterval,
            AlignmentMode = AlignmentMode ?? source.AlignmentMode,
            DngMode = DngMode ?? source.DngMode,
            ColorManagement = ColorManagement ?? source.ColorManagement,
            Red = Red ?? source.Red,
            Green = Green ?? source.Green,
            Blue = Blue ?? source.Blue,
            Gamma = Gamma ?? source.Gamma,
            WhitePointMode = WhitePointMode ?? source.WhitePointMode,
            WhitePointTemperature = WhitePointTemperature ?? source.WhitePointTemperature
        };

        private static readonly JsonSerializerSettings Settings = new() { NullValueHandling = NullValueHandling.Ignore };
        public string Serialize() => JsonConvert.SerializeObject(this, Settings);

        public static ScanInputEdits? Parse(string? text)
        {
            if (text is null) return null;
            if (text.Length > ScanFilmProfileEditStateService.MaximumFieldTextLength)
                throw new JsonException();
            using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None, MaxDepth = 4 };
            var obj = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            var edits = obj.ToObject<ScanInputEdits>();
            // Round-trip equality rejects unknown keys, nulls and JSON.NET coercions
            // without requiring the editable numeric text itself to be valid yet.
            if (reader.Read() || !obj.HasValues || edits is null
                || !JToken.DeepEquals(obj, JObject.FromObject(edits, JsonSerializer.Create(Settings)))
                || edits.StartingDirection is not (null or ForwardDirection or ReverseDirection)
                || (edits.LineDistance is null) != (edits.LineDistanceUnit is null)
                || (edits.LineDistance is not null && edits.MotorInterval is not null)
                || (edits.LineDistanceUnit is { } unit && !MotorDistanceUnitLabels.Contains(unit))
                || (edits.AlignmentMode is { } alignment && !Enum.IsDefined(alignment))
                || (edits.DngMode is { } dng && !Enum.IsDefined(dng))
                || (edits.WhitePointMode is { } white && !Enum.GetNames<ScanTargetWhitePointMode>().Contains(white))
                || (edits.PlanChannels is { } plan && plan.Roles.Append(plan.Channel5Role)
                    .Any(role => role is not ("Red" or "Green" or "Blue" or "White" or "IR" or "Unused"))))
                throw new JsonException();
            return edits;
        }
    }

    internal string? CapturePendingScanInputs() => _pendingScanEdits?.Serialize();

    internal static bool ArePendingScanInputsValid(string? text)
    {
        try { ScanInputEdits.Parse(text); return true; }
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or OverflowException) { return false; }
    }

    internal void AcceptPendingScanInputs(string? text)
    {
        _savedScanEdits = ScanInputEdits.Parse(text);
        OnPropertyChanged(nameof(HasUnsavedScanInputs));
    }

    internal void RestorePendingScanInputs(string? text)
    {
        var edits = ScanInputEdits.Parse(text);
        // A previous document may still be waiting on settings initialization.
        // Invalidate its projection before exposing the replacement document.
        _configurationActivationEpoch++;
        _isConfigProfileLoading = false;
        _restoreScanEdits = edits is not null;
        _savedScanEdits = edits;
        _savedIncompleteInputs = null;
        _publishedScanSettings = null;
        _projectedWorkspaceDraft = null;
        _loadedSettingsBaseline = null;
        _isConfigProfileLoaded = false;
        LoadedFilmProfileEditRequest = null;
        IsRepairingDraftOutput = false;
        SetUnpublishedScanInput(edits, forceNotification: true);
        OnPropertyChanged(nameof(IsConfigProfileLoaded));
        OnPropertyChanged(nameof(NeedsConfigProfile));
        OnPropertyChanged(nameof(FilmProfileEditorActionText));
        RefreshInteractionState();
    }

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
            if (HasUnpublishedScanInput && !_restoreScanEdits)
            {
                SetWorkspaceReadiness("ScanWorkbench_UnpublishedScanInput".GetLocalizedOrFallback(
                    "Complete the current scan inputs before using the shared configuration. Your input is preserved."));
                return;
            }
            await _deviceSettingsInitializationTask;
            await _filmProfileWorkspace.InitializeAsync(ct);
            EnsureCurrentConfigurationActivation(activationEpoch, ct);
            if (ReadPendingRecipeInputs?.Invoke() is { } pending)
            {
                SetWorkspaceUnavailable(string.Empty);
                IsRepairingDraftOutput = true;
                SelectedAlignmentMode = pending.Alignment;
                SelectedDngExportMode = pending.Dng;
                IsColorManagementEnabled = pending.Enabled;
                RedWavelengthNm = pending.Red;
                GreenWavelengthNm = pending.Green;
                BlueWavelengthNm = pending.Blue;
                OutputGamma = pending.Gamma;
                SelectedTargetWhitePointMode = pending.WhitePoint;
                ManualWhitePointColorTemperatureK = pending.Temperature;
                RefreshLoadedScanRecipeSummary();
                // Tuning already tracks these raw values. Keep any additional
                // Scan edits separate, including when both pages need repair.
                _savedIncompleteInputs = CaptureCurrentScanSettings();
                ApplyRestoredScanEdits();
                UpdateReadinessSummaries();
                return;
            }
            if (_restoreScanEdits)
            {
                SetWorkspaceUnavailable("ScanWorkbench_UnpublishedScanInput".GetLocalizedOrFallback(
                    "Complete the current scan inputs before using the shared configuration. Your input is preserved."));
                ApplyRestoredScanEdits();
                return;
            }
            if (IsRepairingDraftOutput)
            {
                IsRepairingDraftOutput = false;
                _savedIncompleteInputs = null;
                _projectedWorkspaceDraft = null;
            }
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

    private void ApplyRestoredScanEdits()
    {
        if (!_restoreScanEdits || _pendingScanEdits is not { } edits) return;
        ApplyScanSettings(edits.Apply(CaptureCurrentScanSettings()));
        _restoreScanEdits = false;
    }

    private static bool HasPitchChange(LoadedScanSettings local, LoadedScanSettings published)
        => local.DistanceDerivedFromInterval != published.DistanceDerivedFromInterval
            || (local.DistanceDerivedFromInterval
                ? local.MotorInterval != published.MotorInterval
                : local.LineDistance != published.LineDistance || local.LineDistanceUnit != published.LineDistanceUnit);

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
        if (!_isWorkspaceLinked || _isProjectingWorkspace || _isWritingWorkspace || _isDisposed || _restoreScanEdits
            || _isConfigProfileLoading || _isRestoringLoadedSettings || _isApplyingDerivedMotorDistance
            || IsRunning || IsOutputOperationRunning)
            return;
        var current = _filmProfileWorkspace.Snapshot.CurrentDraft;
        if (_publishedScanSettings is not { } published)
            return;
        var externalChange = _projectedWorkspaceDraft?.HasSameContentAs(current) != true;
        var local = CaptureCurrentScanSettings();
        // Preview preferences and the device-derived pitch display are not file
        // edits. A change to either must not create an empty pending patch.
        if (_savedIncompleteInputs is { } saved && !HasPitchChange(local, saved)
            && (local with
            {
                PreviewEnabled = saved.PreviewEnabled, PreviewMode = saved.PreviewMode,
                LineDistance = saved.LineDistance, LineDistanceUnit = saved.LineDistanceUnit,
                MotorInterval = saved.MotorInterval
            }) == saved)
        {
            SetUnpublishedScanInput(null);
            return;
        }
        if (!IsRepairingDraftOutput && local == published && !HasUnpublishedScanInput)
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
            SetUnpublishedScanInput(ScanInputEdits.Capture(local, _savedIncompleteInputs ?? published));
            return;
        }
        if (!int.TryParse(SelectedRows, out var rows) || rows <= 0
            || !TryBuildColorManagementOptions(out var color, out _))
        {
            SetUnpublishedScanInput(ScanInputEdits.Capture(local, _savedIncompleteInputs ?? published));
            return;
        }
        double? linePitch = null;
        if (!_isMotorDistanceDerivedFromInterval)
        {
            if (!ScanMotorDistanceText.TryParseMillimeters(MotorDistancePerLineValue, MotorDistancePerLineUnit,
                GetCurrentMotorSettings(), out var millimeters) || !double.IsFinite(millimeters) || millimeters <= 0)
            {
                SetUnpublishedScanInput(ScanInputEdits.Capture(local, _savedIncompleteInputs ?? published));
                return;
            }
            linePitch = millimeters * 1000;
        }
        var pitchChanged = HasPitchChange(local, published);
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
        var colorChanged = IsRepairingDraftOutput || local.ColorManagement != published.ColorManagement || local.Red != published.Red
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
                RedWavelengthNm = local.Red != published.Red && ScanColorInputs.TryParseWavelength(local.Red, out var red)
                    ? red : sharedColor.RedWavelengthNm,
                GreenWavelengthNm = local.Green != published.Green && ScanColorInputs.TryParseWavelength(local.Green, out var green)
                    ? green : sharedColor.GreenWavelengthNm,
                BlueWavelengthNm = local.Blue != published.Blue && ScanColorInputs.TryParseWavelength(local.Blue, out var blue)
                    ? blue : sharedColor.BlueWavelengthNm,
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
        var repairedOutput = IsRepairingDraftOutput;
        _savedIncompleteInputs = null;
        IsRepairingDraftOutput = false;
        SetUnpublishedScanInput(null);
        if (_isConfigProfileLoaded) SetWorkspaceReadiness(string.Empty);
        _publishedScanSettings = local;
        if (!repairedOutput && updated.HasSameContentAs(current))
        {
            if (externalChange || !_isConfigProfileLoaded) _ = SynchronizeWorkspaceDraftAsync();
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

    private void SetUnpublishedScanInput(ScanInputEdits? edits, bool forceNotification = false)
    {
        if (!forceNotification && _pendingScanEdits == edits) return;
        var wasPending = HasUnpublishedScanInput;
        _pendingScanEdits = edits;
        OnPropertyChanged(nameof(HasUnsavedScanInputs));
        if (wasPending == HasUnpublishedScanInput) return;
        OnPropertyChanged(nameof(HasUnpublishedScanInput));
        StartScanCommand.NotifyCanExecuteChanged();
        UseSavedFilmProfileCommand.NotifyCanExecuteChanged();
        RefreshPreparationSteps();
    }
}
