using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;

namespace PRISM_Utility.ViewModels;

public partial class ScanViewModel
{
    private const int MaximumRetainedResults = 3;
    private const long MaximumRetainedResultBytes = 256L * 1024 * 1024;
    private ScanCaptureRecord? _selectedCaptureResult;
    private ScanCaptureRecord? _outputOperationCapture;
    private WriteableBitmap? _resultPreviewImage;
    private string _selectedResultPreviewMode = string.Empty;
    private string _resultPreviewText = string.Empty;
    private string _resultHistoryNotice = string.Empty;
    private int _captureSequence;
    private int _currentPlanPass;
    private string _selectedPlanRole = string.Empty;
    private bool _resultsWorkspaceActive;
    private bool _scanWorkspaceActive = true;
    private bool _updatingResultSelection;
    private bool _deactivateAfterTask;

    public ObservableCollection<ScanCaptureRecord> CapturedResults { get; } = new();
    public ObservableCollection<ScanPreviewModeOption> ResultPreviewModes { get; } = new();
    public bool HasCapturedResults => CapturedResults.Count > 0;
    public bool HasNoCapturedResults => !HasCapturedResults;
    public string LatestCaptureSummary => CapturedResults.FirstOrDefault()?.SelectionSummary ?? string.Empty;
    public string CapturedResultsSummary => "Results_Count".GetLocalizedFormatOrFallback("{0} captures", CapturedResults.Count);
    public string ResultHistoryNotice => _resultHistoryNotice;
    public bool HasResultHistoryNotice => !string.IsNullOrEmpty(_resultHistoryNotice);
    public bool IsResultSelectionEnabled => !IsOutputOperationRunning;
    public bool IsResultProcessingEnabled => SelectedCaptureResult is not null && !IsOutputOperationRunning && !IsRunning;
    public bool HasSelectedResultRgb => SelectedCaptureResult is { } capture
        && HasRgbChannels(capture.Result.Passes.Select(pass => capture.Assignment.Roles[pass.LedChannelIndex]));
    public string SelectedResultWarningText => SelectedCaptureResult?.OutputWarningText ?? string.Empty;
    public bool HasSelectedResultWarning => !string.IsNullOrEmpty(SelectedResultWarningText);
    public bool IsResultPreviewPlaceholderVisible => ResultPreviewImage is null;
    public string ResultPreviewText { get => _resultPreviewText; private set => SetProperty(ref _resultPreviewText, value); }
    public WriteableBitmap? ResultPreviewImage
    {
        get => _resultPreviewImage;
        private set
        {
            if (SetProperty(ref _resultPreviewImage, value))
                OnPropertyChanged(nameof(IsResultPreviewPlaceholderVisible));
        }
    }

    public ScanCaptureRecord? SelectedCaptureResult
    {
        get => _selectedCaptureResult;
        set
        {
            if (ReferenceEquals(_selectedCaptureResult, value) || IsOutputOperationRunning
                || (value is not null && !CapturedResults.Contains(value)))
                return;
            if (_selectedCaptureResult is not null)
                _selectedCaptureResult.Processing.PropertyChanged -= OnResultProcessingChanged;
            if (!SetProperty(ref _selectedCaptureResult, value))
                return;
            if (value is not null)
                value.Processing.PropertyChanged += OnResultProcessingChanged;
            UpdateSelectedResultPresentation();
        }
    }

    public string SelectedResultPreviewMode
    {
        get => _selectedResultPreviewMode;
        set
        {
            if (SetProperty(ref _selectedResultPreviewMode, value) && !_updatingResultSelection)
                UpdateResultPreview();
        }
    }

    public IReadOnlyList<ScanDngExportMode> ResultDngModeOptions { get; private set; } = [];
    public bool CanChooseResultDngMode => ResultDngModeOptions.Count > 1;
    public bool HasSingleResultDngMode => ResultDngModeOptions.Count == 1;

    private IReadOnlyList<ScanDngExportMode> GetResultDngModeOptions(ScanCaptureRecord? capture)
    {
        if (capture is null)
            return [];
        var slots = capture.Result.Passes.Select(pass => (int)pass.LedChannelIndex).ToArray();
        return DngExportModeOptions.Where(mode =>
        {
            try { _ = ScanDngOutputPlan.Build(capture.Assignment, slots, mode); return true; }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return false; }
        }).ToArray();
    }

    public string ResultOutputSummary
    {
        get
        {
            if (SelectedCaptureResult is not { } capture)
                return "Scan_Runtime_OutputActionNoResult".GetLocalizedOrFallback("No scan result is available yet.");
            try
            {
                var plan = ScanDngOutputPlan.Build(capture.Assignment,
                    capture.Result.Passes.Select(pass => (int)pass.LedChannelIndex).ToArray(), capture.Processing.DngMode);
                return "Results_OutputPlan".GetLocalizedFormatOrFallback("{0} DNG file(s) · {1}", plan.Count,
                    string.Join(" + ", plan.Select(part => part.PixelLayout == DngPixelLayout.LinearRgb ? "RGB"
                        : string.Join("/", part.PassIndexes.Select(index => ScanCapturedPassItem.CompactRole(
                            capture.Assignment.Roles[capture.Result.Passes[index].LedChannelIndex]))))));
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                return GetDngExportModeDisplayName(capture.Processing.DngMode);
            }
        }
    }

    public string SelectedPlanRole
    {
        get => _selectedPlanRole;
        set
        {
            if (!string.IsNullOrEmpty(value) && SetProperty(ref _selectedPlanRole, value))
                OnPropertyChanged(nameof(SelectedPlanPass));
        }
    }
    public ScanPassPlanItem? SelectedPlanPass => ScanPassPlan.FirstOrDefault(pass => pass.Role == SelectedPlanRole)
        ?? ScanPassPlan.FirstOrDefault();

    public IReadOnlyList<ScanPassPlanItem> ScanPassPlan
    {
        get
        {
            var roles = GetEffectiveDeviceChannelRoles();
            var result = new List<ScanPassPlanItem>();
            var selected = GetConfiguredChannelRoles().Where(ScanChannelRoleHelper.IsActiveRole).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var available = _deviceSettings.Settings.Normalize().ChannelRoles.Where(ScanChannelRoleHelper.IsActiveRole);
            // Keep unmapped selected roles visible so a user can remove them, and offer virtual White with RGB.
            var candidates = available.Concat(selected);
            if (GetConfiguredWhiteLightSource() == WhiteLightSource.RgbComposite)
                candidates = candidates.Append("White");
            var passIndex = 0;
            foreach (var role in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var exposure = "—";
                var clock = "—";
                if (TryGetConfiguredProfile(role, out var profile))
                {
                    // Profile clocks describe where the ticks came from. A connected
                    // scan submits those ticks against one verified device clock.
                    var khz = IsConnected ? _loadedSysClockKhz : profile.Parameters.SysClockKhz;
                    if (IsValidClock(khz))
                    {
                        exposure = $"{ScanTimingMath.ExposureTicksToMicroseconds(profile.Parameters.ExposureTicks, khz):N1} µs";
                        clock = IsConnected ? $"{khz / 1000d:N3} MHz"
                            : "ScanWorkbench_ProfileClock".GetLocalizedFormatOrFallback("Profile clock {0} MHz", (khz / 1000d).ToString("N3"));
                    }
                }
                var illumination = role == "White" ? GetWhiteSourceDisplayName(GetConfiguredWhiteLightSource())
                    : "Results_LedRole".GetLocalizedFormatOrFallback("{0} light", ScanCapturedPassItem.CompactRole(role));
                var included = selected.Contains(role);
                var mapped = roles.Contains(role, StringComparer.OrdinalIgnoreCase);
                var index = passIndex;
                if (included && mapped) passIndex++;
                var state = !included || !mapped ? "—" : IsRunning && index + 1 == _currentPlanPass
                    ? "Results_PassAcquiring".GetLocalizedOrFallback("Acquiring")
                    : IsRunning && index + 1 < _currentPlanPass
                        ? "Results_PassAcquired".GetLocalizedOrFallback("Captured")
                        : profile is null ? "ScanDebug_Runtime_ChannelStatusMissing".GetLocalizedOrFallback("Missing calibration")
                        : "Results_PassReady".GetLocalizedOrFallback("Ready");
                var component = _selectedConfigAcquisitionSettings is { } acquisition
                    ? WhiteChannelSettings.FindComponent(acquisition, role) : null;
                var lightLevel = component is not null ? component.Level.ToString() : "—";
                result.Add(new(role, ScanCapturedPassItem.CompactRole(role), illumination, exposure,
                    included && mapped ? GetDirectionDisplayName(GetDirectionForPass(index)) : "—", state,
                    profile?.Parameters.Adc1Offset.ToString() ?? "—", profile?.Parameters.Adc1Gain.ToString() ?? "—",
                    profile?.Parameters.Adc2Offset.ToString() ?? "—", profile?.Parameters.Adc2Gain.ToString() ?? "—",
                    $"{profile?.BlackLevel?.ToString() ?? "—"} / {profile?.WhiteLevel?.ToString() ?? "—"}",
                    clock, lightLevel,
                    included, IsSetupEditingEnabled && (!included || selected.Count > 1),
                    "ScanWorkbench_IncludeChannel".GetLocalizedFormatOrFallback("Include {0} in this scan", GetChannelRoleDisplayName(role))));
            }
            return result;
        }
    }

    public void SetScanWorkspaceActive(bool active)
    {
        _scanWorkspaceActive = active;
        if (active)
            UpdatePreviewState();
        else
            PreviewImage = null;
    }

    public void SetResultsWorkspaceActive(bool active)
    {
        _resultsWorkspaceActive = active;
        if (active)
        {
            Activate();
            UpdateSelectedResultPresentation();
        }
        else
        {
            // The raw acquisition remains owned by its record. Only the derived
            // bitmap is released when its viewer is not displayed.
            ResultPreviewImage = null;
        }
    }

    public void SelectLatestResult()
    {
        if (CapturedResults.Count > 0 && !IsOutputOperationRunning)
            SelectedCaptureResult = CapturedResults[0];
    }

    private void RememberCompletedCapture(ScanWorkflowResult result, ScanChannelAssignment assignment,
        WhiteLightSource whiteSource, IReadOnlyDictionary<string, ScanChannelCalibrationProfile> profiles,
        string profileName, DateTimeOffset capturedAt, ScanColorManagementOptions colorManagement,
        ScanChannelAlignmentMode alignmentMode, ScanDngExportMode dngMode,
        long maximumRetainedBytes = MaximumRetainedResultBytes)
    {
        var capture = new ScanCaptureRecord(++_captureSequence, capturedAt, profileName,
            result, assignment, whiteSource, profiles, colorManagement, alignmentMode, dngMode);
        CapturedResults.Insert(0, capture);
        if (SelectedCaptureResult is null)
            SelectedCaptureResult = capture;

        // Keep the current selection while inspecting an older acquisition.
        // Release other old buffers first, without duplicating any image bytes.
        var removed = false;
        while (CapturedResults.Count > 1 && (CapturedResults.Count > MaximumRetainedResults
            || CapturedResults.Sum(item => item.ByteCount) > maximumRetainedBytes))
        {
            var candidate = CapturedResults.LastOrDefault(item => !ReferenceEquals(item, capture)
                && !ReferenceEquals(item, SelectedCaptureResult));
            if (candidate is null)
                break; // A selected old acquisition must never change underneath the user.
            CapturedResults.Remove(candidate);
            removed = true;
        }
        if (removed)
        {
            _resultHistoryNotice = "Results_HistoryReleased".GetLocalizedOrFallback(
                "Older in-memory results were released. Exported files are unchanged.");
            OnPropertyChanged(nameof(ResultHistoryNotice));
            OnPropertyChanged(nameof(HasResultHistoryNotice));
        }
        OnPropertyChanged(nameof(HasCapturedResults));
        OnPropertyChanged(nameof(HasNoCapturedResults));
        OnPropertyChanged(nameof(CapturedResultsSummary));
        OnPropertyChanged(nameof(LatestCaptureSummary));
        NotifyResultInteractionState();
    }

    private void OnResultProcessingChanged(object? sender, PropertyChangedEventArgs args)
    {
        // A mode change already refreshed the preview. Its dependent control state
        // and the restored inactive temperature do not change the RGB transform.
        if (_updatingResultSelection || args.PropertyName == nameof(ScanResultProcessingSettings.IsManualWhitePoint)
            || (args.PropertyName == nameof(ScanResultProcessingSettings.ManualWhitePointColorTemperatureK)
                && sender is ScanResultProcessingSettings { IsManualWhitePoint: false }))
            return;

        OnPropertyChanged(nameof(ResultOutputSummary));
        if (args.PropertyName != nameof(ScanResultProcessingSettings.DngMode))
            UpdateResultPreview();
    }

    private void UpdateSelectedResultPresentation()
    {
        _updatingResultSelection = true;
        try
        {
            var capture = SelectedCaptureResult;
            var modes = GetResultDngModeOptions(capture);
            ResultDngModeOptions = modes;
            if (capture is not null && modes.Count > 0 && !modes.Contains(capture.Processing.DngMode))
                capture.Processing.DngMode = modes[0];
            OnPropertyChanged(nameof(ResultDngModeOptions));
            OnPropertyChanged(nameof(CanChooseResultDngMode));
            OnPropertyChanged(nameof(HasSingleResultDngMode));
            OnPropertyChanged(nameof(HasSelectedResultRgb));
            var slots = capture?.Result.Passes.Select(pass => (int)pass.LedChannelIndex).ToArray() ?? [];
            var keys = ScanPreviewModeOption.CreateKeys(slots, HasSelectedResultRgb);
            ScanPreviewModeOption.Synchronize(ResultPreviewModes, keys, key =>
            {
                if (key == ScanPreviewModeOption.RgbCompositeKey)
                    return "RGB";
                return capture is not null && ScanPreviewModeOption.TryGetRawChannelIndex(key, capture.Assignment.Roles.Count, out var slot)
                    ? ScanCapturedPassItem.CompactRole(capture.Assignment.Roles[slot]) : key;
            });
            if (!keys.Contains(SelectedResultPreviewMode))
                SelectedResultPreviewMode = keys.FirstOrDefault() ?? string.Empty;

            if (capture is not null && !IsOutputOperationRunning)
            {
                _outputFeedbackText = capture.OutputFeedback;
                _outputFeedbackSeverity = capture.OutputSeverity;
                _lastOutputPath = capture.OutputPath;
                _lastOutputIsFile = capture.OutputIsFile;
                _lastOutputSuccessText = capture.OutputSuccessText;
                OnPropertyChanged(nameof(OutputFeedbackText));
                OnPropertyChanged(nameof(OutputFeedbackSeverity));
                OnPropertyChanged(nameof(HasOutputFeedback));
                NotifyOutputLocationChanged();
            }
        }
        finally { _updatingResultSelection = false; }
        OnPropertyChanged(nameof(ResultOutputSummary));
        NotifyResultInteractionState();
        UpdateResultPreview();
    }

    private void UpdateResultPreview()
    {
        if (!_resultsWorkspaceActive)
            return;
        if (SelectedCaptureResult is not { } capture)
        {
            ResultPreviewImage = null;
            ResultPreviewText = "Results_EmptyDescription".GetLocalizedOrFallback("Complete a scan to inspect channels and export files.");
            return;
        }
        if (SelectedResultPreviewMode == ScanPreviewModeOption.RgbCompositeKey)
        {
            if (!capture.Processing.TryBuildColorManagement(out var color, out var validationError))
            {
                ResultPreviewImage = null;
                ResultPreviewText = validationError;
                return;
            }
            if (_channelImages.TryBuildRgbComposite(capture.Result, capture.Assignment, color,
                capture.Processing.AlignmentMode, ResultPreviewImage, out var frame, out var error, capture.ChannelProfiles, true)
                && frame is not null)
            {
                ResultPreviewImage = frame.Bitmap;
                ResultPreviewText = "Results_PreviewRgb".GetLocalizedOrFallback("RGB composite · captured calibration references");
            }
            else
            {
                ResultPreviewImage = null;
                ResultPreviewText = error;
            }
            return;
        }
        var validSlot = ScanPreviewModeOption.TryGetRawChannelIndex(SelectedResultPreviewMode, capture.Assignment.Roles.Count, out var slot);
        var index = validSlot ? capture.Result.Passes.ToList().FindIndex(pass => pass.LedChannelIndex == slot) : -1;
        if (index >= 0 && _channelImages.TryBuildRawPreview(capture.Result, capture.Assignment,
            capture.Processing.AlignmentMode, index, ResultPreviewImage, out var bitmap, out var rawError))
        {
            ResultPreviewImage = bitmap;
            ResultPreviewText = "Results_PreviewRaw".GetLocalizedFormatOrFallback("{0} · raw channel", ScanCapturedPassItem.CompactRole(capture.Assignment.Roles[slot]));
        }
        else
        {
            ResultPreviewImage = null;
            ResultPreviewText = "Scan_Runtime_PreviewRawUnavailable".GetLocalizedOrFallback("The selected raw channel is unavailable.");
        }
    }

    private CancellationTokenRegistration WatchOutputCancellation(CancellationToken token)
        => token.Register(() => _dispatcher.TryEnqueue(() =>
        {
            if (_isDisposed || !IsOutputOperationRunning) return;
            StatusText = "Results_OutputCancelRequested".GetLocalizedOrFallback(
                "Cancellation requested. Waiting for the current output step to finish.");
            SetOutputFeedback(StatusText, InfoBarSeverity.Informational);
        }));

    private void NotifyResultInteractionState()
    {
        OnPropertyChanged(nameof(IsResultSelectionEnabled));
        OnPropertyChanged(nameof(IsResultProcessingEnabled));
        OnPropertyChanged(nameof(SelectedResultWarningText));
        OnPropertyChanged(nameof(HasSelectedResultWarning));
        SaveRgbImageCommand.NotifyCanExecuteChanged();
        ExportDngChannelsCommand.NotifyCanExecuteChanged();
    }

    private sealed record CapturedOutputContext(ScanWorkflowResult Result, ScanChannelAssignment Assignment,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? Profiles,
        ScanColorManagementOptions Color, ScanChannelAlignmentMode Alignment, ScanDngExportMode DngMode,
        ScanCaptureRecord? Owner);

    private bool TryCaptureOutputContext(bool requireColor, out CapturedOutputContext? context, out string error)
    {
        context = null;
        error = string.Empty;
        if (SelectedCaptureResult is { } capture)
        {
            var color = capture.CapturedColorManagement;
            if (requireColor && !capture.Processing.TryBuildColorManagement(out color, out error))
                return false;
            context = new(capture.Result, capture.Assignment, capture.ChannelProfiles,
                color, capture.Processing.AlignmentMode, capture.Processing.DngMode, capture);
            return true;
        }
        if (_lastResult is null)
        {
            error = "Scan_Runtime_OutputActionNoResult".GetLocalizedOrFallback("No scan result is available yet.");
            return false;
        }
        var currentColor = ScanColorManagementOptions.CreateDefault();
        if (requireColor && !TryBuildColorManagementOptions(out currentColor, out error))
            return false;
        context = new(_lastResult, GetOutputChannelAssignment(), _lastResultChannelProfiles,
            currentColor, SelectedAlignmentMode, SelectedDngExportMode, null);
        return true;
    }

    private void SetResultOutputWarning(string message)
    {
        if ((_outputOperationCapture ?? SelectedCaptureResult) is not { } capture) return;
        capture.OutputWarningText = message;
        OnPropertyChanged(nameof(SelectedResultWarningText));
        OnPropertyChanged(nameof(HasSelectedResultWarning));
    }

    private void PersistOutputPresentation()
    {
        var capture = _outputOperationCapture ?? SelectedCaptureResult;
        if (capture is null)
            return;
        capture.OutputFeedback = _outputFeedbackText;
        capture.OutputSeverity = _outputFeedbackSeverity;
        capture.OutputPath = _lastOutputPath;
        capture.OutputIsFile = _lastOutputIsFile;
        capture.OutputSuccessText = _lastOutputSuccessText;
    }

    private void FinishDeferredDeactivation()
    {
        if (_deactivateAfterTask && !IsRunning && !IsOutputOperationRunning)
            Deactivate();
    }
}
