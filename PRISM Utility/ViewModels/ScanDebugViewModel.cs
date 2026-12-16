using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;
using Windows.UI;

namespace PRISM_Utility.ViewModels;

public sealed class ScanCalibrationPromptRequest
{
    public ScanCalibrationPromptRequest(ScanCalibrationPrompt prompt)
    {
        Prompt = prompt;
        CompletionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public ScanCalibrationPrompt Prompt
    {
        get;
    }

    public TaskCompletionSource<bool> CompletionSource
    {
        get;
    }

    public CancellationToken HostCancellationToken { get; internal set; }
}

public sealed class ScanFilmProfileDiscardConfirmationRequest
{
    public ScanFilmProfileDiscardConfirmationRequest(
        string titleResourceKey = "ScanDebug_Runtime_FilmProfileDirtyConfirmationTitle",
        string messageResourceKey = "ScanDebug_Runtime_FilmProfileDirtyConfirmationMessage",
        string primaryButtonResourceKey = "ScanDebug_Runtime_FilmProfileDirtyConfirmationDiscardButton",
        string closeButtonResourceKey = "ScanDebug_Runtime_FilmProfileDirtyConfirmationStayButton")
    {
        TitleResourceKey = titleResourceKey;
        MessageResourceKey = messageResourceKey;
        PrimaryButtonResourceKey = primaryButtonResourceKey;
        CloseButtonResourceKey = closeButtonResourceKey;
    }

    public string TitleResourceKey { get; }

    public string MessageResourceKey { get; }

    public string PrimaryButtonResourceKey { get; }

    public string CloseButtonResourceKey { get; }

    public TaskCompletionSource<bool> CompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public CancellationToken HostCancellationToken { get; internal set; }
}

public sealed class ScanNoticeRequest
{
    public ScanNoticeRequest(string title, string content, string closeButtonText)
    {
        Title = title;
        Content = content;
        CloseButtonText = closeButtonText;
        CompletionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public string Title { get; }

    public string Content { get; }

    public string CloseButtonText { get; }

    public TaskCompletionSource CompletionSource { get; }

    public CancellationToken HostCancellationToken { get; internal set; }
}

public sealed record ScanDebugOperationNotice(Guid Id, string Message, InfoBarSeverity Severity, string Target,
    IRelayCommand<Guid> AcknowledgeCommand);

public sealed class ScanRoiValidationIssueDisplay
{
    public required ScanRoiValidationIssue Issue { get; init; }

    public required string Message { get; init; }

    public required string TechnicalPath { get; init; }

    public required string AutomationId { get; init; }

    public required string AutomationName { get; init; }
}

public sealed class ScanFilmProfileValidationIssueDisplay
{
    public required ScanFilmProfileIssueSource Source { get; init; }

    public required ScanFilmProfileValidationIssue Issue { get; init; }

    public required string FieldPath { get; init; }

    public string FieldDisplayName => FilmProfileValidationTextPresenter.GetFieldDisplayName(FieldPath);

    public required string Message { get; init; }

    public required string AutomationId { get; init; }

    public required string AutomationName { get; init; }

    public required bool CanNavigate { get; init; }
}

internal sealed record CalibrationChannelSelectionLoad(string Role, int LoadVersion, int ProjectionVersion, Task<bool> Completion);

internal sealed record CurrentFilmProfileIssueNavigationContext(
    ScanFilmProfileDraft CurrentDraft,
    CalibrationChannelSelectionLoad? SelectionLoad);

public enum CalibrationChannelStatusKind
{
    Saved,
    Modified,
    Invalid,
    Missing,
    CopiedUnverified
}

public enum ScanDebugCalibrationGuideStep
{
    None,
    ConnectDevice,
    PrepareDeviceClock,
    PrepareChannelParameters,
    ReviewAdcRoi,
    ShowCalibrationActions,
    ReviewCandidate,
    ReviewConfiguration,
    SaveConfiguration
}

public sealed class ScanDebugCalibrationChannelItemViewModel : ObservableObject
{
    private readonly ScanDebugViewModel _owner;
    private readonly string _role;

    public ScanDebugCalibrationChannelItemViewModel(ScanDebugViewModel owner, string role)
    {
        _owner = owner;
        _role = role;
    }

    public string Role => _role;

    public string DisplayName => ScanDebugViewModel.GetCalibrationChannelDisplayName(_role);

    public CalibrationChannelStatusKind StatusKind => _owner.GetCalibrationChannelStatusKind(_role);

    public string StatusText => _owner.GetCalibrationChannelStatusText(_role);

    public string StatusIconGlyph => StatusKind switch
    {
        CalibrationChannelStatusKind.Saved => "\uE930",
        CalibrationChannelStatusKind.Invalid => "\uE7BA",
        CalibrationChannelStatusKind.Modified => "\uE70F",
        CalibrationChannelStatusKind.CopiedUnverified => "\uE8C8",
        CalibrationChannelStatusKind.Missing => "\uE946",
        _ => "\uE946"
    };

    public string LedMappingText => "ScanDebug_ChannelLedBindingItem".GetLocalizedFormat(DisplayName, _owner.GetBoundLedName(_role));

    public bool IsSelected => string.Equals(_role, _owner.SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase);

    public string SelectionText => IsSelected
        ? "ScanDebug_Runtime_ChannelStatusSelected".GetLocalized()
        : "ScanDebug_Runtime_ChannelStatusNotSelected".GetLocalized();

    public string AccessibilityText => "ScanDebug_Runtime_ChannelStatusAccessibility".GetLocalizedFormat(
        DisplayName,
        StatusText,
        LedMappingText,
        SelectionText);

    public void Refresh()
    {
        OnPropertyChanged(nameof(StatusKind));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIconGlyph));
        OnPropertyChanged(nameof(LedMappingText));
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(AccessibilityText));
    }
}

public sealed class ScanDebugIlluminationChannelViewModel : ObservableObject
{
    private readonly ScanDebugViewModel _owner;
    private string _role;

    public ScanDebugIlluminationChannelViewModel(ScanDebugViewModel owner, int ledIndex, string role)
    {
        _owner = owner;
        LedIndex = ledIndex;
        _role = role;
    }

    public int LedIndex { get; }

    public int LedNumber => LedIndex + 1;

    public string Role => _role;

    public string DisplayName => $"{GetChannelRoleDisplayName(_role)} (LED{LedNumber})";

    public string LevelHeader => "ScanDebug_IlluminationLevelHeader".GetLocalized();

    public string LevelPlaceholder => "ScanDebug_IlluminationLevelPlaceholder".GetLocalized();

    public string PulseClockHeader => "ScanDebug_IlluminationPulseClockHeader".GetLocalized();

    public string PulseClockPlaceholder => "ScanDebug_IlluminationPulseClockPlaceholder".GetLocalized();

    public string SteadyLabel => "ScanDebug_IlluminationSteadyLabel".GetLocalized();

    public string SyncLabel => "ScanDebug_IlluminationSyncLabel".GetLocalized();

    public string WorkModeHeader => "ScanDebug_IlluminationWorkModeHeader".GetLocalized();

    public IReadOnlyList<string> WorkModeOptions => _owner.IlluminationWorkModeOptions;

    public string Level
    {
        get => _owner.GetIlluminationLevelInput(LedIndex);
        set
        {
            if (_owner.SetIlluminationLevelInput(LedIndex, value))
                OnPropertyChanged();
        }
    }

    public string PulseClock
    {
        get => _owner.GetIlluminationPulseClockInput(LedIndex);
        set
        {
            if (_owner.SetIlluminationPulseClockInput(LedIndex, value))
                OnPropertyChanged();
        }
    }

    public bool IsSteadyEnabled
    {
        get => _owner.GetIlluminationSteadyInput(LedIndex);
        set
        {
            if (_owner.SetIlluminationSteadyInput(LedIndex, value))
                OnPropertyChanged();
        }
    }

    public bool IsSyncEnabled
    {
        get => _owner.GetIlluminationSyncInput(LedIndex);
        set
        {
            if (_owner.SetIlluminationSyncInput(LedIndex, value))
                OnPropertyChanged();
        }
    }

    public string WorkMode
    {
        get => _owner.GetIlluminationWorkModeInput(LedIndex);
        set
        {
            if (_owner.SetIlluminationWorkModeInput(LedIndex, value))
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSteadyEnabled));
                OnPropertyChanged(nameof(IsSyncEnabled));
            }
        }
    }

    public void UpdateRole(string role)
    {
        if (string.Equals(_role, role, StringComparison.Ordinal))
            return;

        _role = role;
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(DisplayName));
    }

    public void RefreshInputBindings()
    {
        OnPropertyChanged(nameof(Level));
        OnPropertyChanged(nameof(PulseClock));
        OnPropertyChanged(nameof(IsSteadyEnabled));
        OnPropertyChanged(nameof(IsSyncEnabled));
        OnPropertyChanged(nameof(WorkMode));
    }

    private static string GetChannelRoleDisplayName(string role)
        => role switch
        {
            "Red" => "Scan_Runtime_ChannelRoleRed".GetLocalized(),
            "Green" => "Scan_Runtime_ChannelRoleGreen".GetLocalized(),
            "Blue" => "Scan_Runtime_ChannelRoleBlue".GetLocalized(),
            "White" => "Scan_Runtime_ChannelRoleWhite".GetLocalized(),
            "IR" => "Scan_Runtime_ChannelRoleIr".GetLocalized(),
            _ => role
        };
}

public sealed class ScanDebugAcquisitionChannelViewModel : ObservableObject
{
    private readonly ScanDebugViewModel _owner;
    private string _role;
    private bool _isSelected;

    public ScanDebugAcquisitionChannelViewModel(ScanDebugViewModel owner, int ledIndex, string role, bool isSelected)
    {
        _owner = owner;
        LedIndex = ledIndex;
        _role = role;
        _isSelected = isSelected;
        CalibrateCommand = new RelayCommand(() => _owner.RequestCalibrationForAcquisitionChannel(Role));
    }

    public int LedIndex { get; }

    public int LedNumber => LedIndex + 1;

    public string Role => _role;

    public string DisplayName => ScanDebugViewModel.GetCalibrationChannelDisplayName(_role);

    public string ChannelLedBindingText => "ScanDebug_ChannelLedBindingItem".GetLocalizedFormat(DisplayName, _owner.GetBoundLedName(Role));

    public string SelectionLabel => Role == "White" ? DisplayName : ChannelLedBindingText;

    public string CalibrationStatusText => _owner.GetAcquisitionChannelCalibrationStatusText(_role);

    public Visibility CalibrationStatusVisibility => IsSelected && _owner.AcquisitionCalibrationSummaryVisibility == Visibility.Visible
        ? Visibility.Collapsed : Visibility.Visible;

    public bool IsSelectionEditable => _owner.AreScanAcquisitionSettingsEditable;

    public IRelayCommand CalibrateCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
                _owner.SetAcquisitionChannelSelection(this, value);
        }
    }

    public void UpdateRole(string role)
    {
        if (string.Equals(_role, role, StringComparison.Ordinal))
            return;

        _role = role;
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(ChannelLedBindingText));
        OnPropertyChanged(nameof(SelectionLabel));
        OnPropertyChanged(nameof(CalibrationStatusText));
        OnPropertyChanged(nameof(CalibrationStatusVisibility));
    }

    public void SetSelectedFromOwner(bool isSelected)
        => SetProperty(ref _isSelected, isSelected, nameof(IsSelected));

    public void RefreshStatus()
    {
        OnPropertyChanged(nameof(CalibrationStatusText));
        OnPropertyChanged(nameof(CalibrationStatusVisibility));
        OnPropertyChanged(nameof(ChannelLedBindingText));
        OnPropertyChanged(nameof(SelectionLabel));
    }

    public void RefreshSelectionEditability()
        => OnPropertyChanged(nameof(IsSelectionEditable));
}

public partial class ScanDebugViewModel : ObservableRecipient
{
    private static readonly TimeSpan ParameterApplyDebounceWindow = TimeSpan.FromSeconds(1);
    private const double DefaultPreviewGamma = 2.2;
    private const string ForwardDirection = "Forward";
    private const string ReverseDirection = "Reverse";
    private const string IlluminationWorkModeOff = "Off";
    private const string IlluminationWorkModeSteady = "Steady";
    private const string IlluminationWorkModeSync = "Sync";
    private static readonly string[] IlluminationChannelLabels = { "LED1", "LED2", "LED3", "LED4" };
    private static readonly string[] DirectionLabels = { ForwardDirection, ReverseDirection };
    private static readonly string[] MotorDirectionLabels = { "Dir0", "Dir1" };
    private const string MotorUnitSteps = ScanMotorDistanceText.StepsUnit;
    private const string MotorUnitMicrometers = ScanMotorDistanceText.MicrometersUnit;
    private const string MotorUnitMillimeters = ScanMotorDistanceText.MillimetersUnit;
    private static readonly string[] MotorUnitLabels = { MotorUnitSteps, MotorUnitMicrometers, MotorUnitMillimeters };
    private static readonly string[] ScanMotorLabels = { "Motor1", "Motor2", "Motor3" };
    private static readonly string[] RoiSelectionLabels = { "BW Active", "BW Shield", "Focus Overall", "Focus Left", "Focus Right" };
    private static readonly string[] AdcRoiSelectionLabels = { "BW Active", "BW Shield" };
    private static readonly string[] FocusRoiSelectionLabels = { "Focus Overall", "Focus Left", "Focus Right" };
    private static readonly ScanAutofocusPresetKind[] AutofocusPresetKinds =
    {
        ScanAutofocusPresetKind.Quick,
        ScanAutofocusPresetKind.Standard,
        ScanAutofocusPresetKind.Fine,
        ScanAutofocusPresetKind.Custom
    };
    private const string RoiSelectionBwActive = "BW Active";
    private const string RoiSelectionBwShield = "BW Shield";
    private const string RoiSelectionFocusOverall = "Focus Overall";
    private const string RoiSelectionFocusLeft = "Focus Left";
    private const string RoiSelectionFocusRight = "Focus Right";
    private const int CalibrationOffsetMin = -255;
    private const int CalibrationOffsetMax = 255;
    private const int CalibrationGainMin = 0;
    private const int CalibrationGainMax = 63;
    private const int AutofocusRowsMin = 1;
    private const int ScanPreviewStreamThrottleMs = 100;
    private const int ManualFocusHoldRepeatDelayMs = 90;
    private const int ManualFocusMotionPollDelayMs = 75;
    private const int ManualFocusMotionTimeoutPaddingMs = 10000;
    private const double ManualFocusMotionTimeoutMultiplier = 2.0;
    private const double AutofocusDistanceMinMm = 0.001;
    private static readonly TimeSpan FilmProfileOperationAutoCloseDelay = TimeSpan.FromSeconds(4);
    private const double DefaultAutofocusTiltProbeMm = 0.5;
    private const double DefaultAutofocusZProbeMm = 1.0;
    private const double DefaultManualFocusDistanceMm = 0.05;
    private const double ManualFocusMaximumDistanceMm = 1.0;
    private const uint ManualFocusMaximumStepsPerMappedMotor = 1_000_000;
    private const double ManualFocusMaximumEstimatedOneWayTravelDurationMs = 30_000.0;
    private const double FocusMappingTestMoveMm = 0.01;
    private static readonly Lazy<Brush> LimitBlockNormalBrush = new(() => GetThemeBrush("SystemFillColorTransparentBrush", Colors.Transparent));
    private static readonly Lazy<Brush> LimitBlockAlertBrush = new(() => GetThemeBrush("SystemFillColorCriticalBrush", Colors.IndianRed));
    private static readonly Lazy<Brush> LimitBlockNormalTextBrush = new(() => GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray));
    private static readonly Lazy<Brush> LimitBlockAlertTextBrush = new(() => GetThemeBrush("TextOnAccentFillColorPrimaryBrush", Colors.White));

    private readonly IScanSessionService _discoverySession;
    private IScanSessionService _session;
    private readonly IScanParameterService _parameters;
    private readonly IScanImageDecoder _imageDecoder;
    private readonly IScanPreviewPresenter _previewPresenter;
    private readonly IScanChannelImageService _channelImages;
    private readonly IScanAutoCalibrationService _autoCalibration;
    private readonly IScanAutoFocusService _autoFocus;
    private readonly IScanIlluminationService _illumination;
    private readonly IScanTransferSettingsService _transferSettings;
    private readonly IScanWorkflowService _workflow;
    private readonly IScanDeviceSettingsService _deviceSettings;
    private readonly IScanCalibrationProfileRepository _calibrationProfiles;
    private readonly IScanFilmProfileWorkspace _filmProfileWorkspace;
    private readonly IScanFilmProfileFileCoordinator _filmProfileFiles;
    private readonly IPrismLogger _logger;
    private readonly IScanDebugSessionCoordinator _sessionCoordinator;
    private readonly IUiDispatcher _dispatcher;
    private readonly ScanDebugRuntimeOperationClaims _runtimeOperationClaims = new();
    private readonly ScanMotionRuntimeState _motionRuntimeState = new();
    private readonly CancellationTokenSource _terminalCleanupCts = new();
    private int _calibrationWorkspaceGeneration;
    private int _calibrationDeviceSessionGeneration;
    private int _deviceParameterCommandGeneration;
    private string? _calibrationDeviceSessionId;
    private readonly SemaphoreSlim _selectedCalibrationChannelPersistenceGate = new(1, 1);
    private readonly TimeProvider _operationTimeProvider;
    private readonly object _streamingPreviewLock = new();
    private readonly ObservableCollection<ScanDebugOperationNotice> _operationNotices = new();

    private CancellationTokenSource? _scanCts;
    private byte[] _lineBuffer = Array.Empty<byte>();
    private ScanWorkflowResult? _lastWorkflowResult;
    private ScanChannelAssignment? _lastWorkflowChannelAssignment;
    private IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? _lastWorkflowCalibrationProfiles;
    private ScanWorkflowResult? _streamingWorkflowPreviewResult;
    private ScanChannelAssignment? _streamingWorkflowPreviewAssignment;
    private Dictionary<int, int>? _streamingWorkflowPreviewCompletedRowsByPassIndex;
    private bool _hasValidScanBuffer;
    private DateTime _lastApplyParametersAtUtc = DateTime.MinValue;
    private bool _areRuntimeBindingsAttached;
    private object? _reservedPageOwner;
    private object? _attachedPageOwner;
    private bool _isCleanedUp;
    private bool _isFilmProfileWorkspaceSubscribed;
    private ScanFilmProfileDraft? _lastProjectedFilmProfileDraft;
    private ScanFilmProfileImportResult? _lastProjectedFilmProfileImportResult;
    private bool _isNewFilmProfilePendingExport;
    private bool _isMultiBufferedBulkInEnabled;
    private bool _suppressWarmUpToggleCommand;
    private bool _isUpdatingRoiInputs;
    private bool _isUpdatingColumnSampleInputs;
    private bool _isSynchronizingFilmProfileWorkspace;
    private int _motionInputBindingInitializationDepth;
    private bool _isSynchronizingTimingInputs;
    private ScanDeviceTimingState _deviceTimingState = ScanDeviceTimingState.Unknown;
    private uint? _confirmedDeviceClockKhz;
    private ScanIlluminationState? _deviceIlluminationSnapshot;
    private readonly Dictionary<string, ScanChannelCalibrationProfile> _copiedUnverifiedCalibrationProfiles = new(StringComparer.OrdinalIgnoreCase);
    private ScanChannelCalibrationProfile? _selectedCalibrationEditorReferenceProfile;
    private string? _selectedCalibrationEditorReferenceRole;
    private bool _hasInvalidFilmProfileInput;
    private bool _hasCurrentFilmProfileValidation;
    private long _filmProfileOperationPublicationId;
    private ITimer? _filmProfileOperationAutoCloseTimer;
    private string? _calibrationChannelBeforeSelectionChange;
    private CalibrationChannelSelectionLoad? _selectedCalibrationChannelLoad;
    private bool _isApplyingDerivedMotorSpeed;
    private bool _isMotor1SpeedDerivedFromInterval = true;
    private bool _isMotor2SpeedDerivedFromInterval = true;
    private bool _isMotor3SpeedDerivedFromInterval = true;
    private bool _isApplyingDerivedMotorDistance;
    private bool _isMotorDistanceDerivedFromInterval = true;
    private string _lastMotorDistancePerLineUnit = MotorUnitMillimeters;
    private int _previewRows;
    private int _previewFrameVersion;
    private int _profileLoadVersion;
    private int _calibrationProjectionVersion;
    private int _streamingPreviewSessionVersion;
    private bool _isStreamingPreviewActive;
    private ScanWorkflowProgress? _runWorkflowProgress;
    private int _streamingPreviewTargetRows;
    private int _pendingStreamingPreviewRows;
    private long _lastStreamingPreviewEnqueueTick;
    private bool _isStreamingPreviewQueued;
    private ScanWorkflowRequest? _streamingWorkflowPreviewRequest;
    private byte[][]? _streamingWorkflowPreviewPassBuffers;
    private int[]? _streamingWorkflowPreviewPassCompletedRows;
    private bool[]? _streamingWorkflowPreviewPassDirections;
    private uint[]? _streamingWorkflowPreviewPassMotorSteps;
    private uint[]? _streamingWorkflowPreviewPassMotorIntervals;
    private ScanFilmAcquisitionSettings? _selectedFilmAcquisitionSettings;
    private ScanCalibrationRoiSettings _roiSettings = ScanCalibrationRoiSettings.CreateDefault();
    private sealed record RoiNumericDraft(string Start, string End, ScanColumnRange AppliedRange);
    private readonly Dictionary<(string Channel, string Selection), RoiNumericDraft> _roiNumericDrafts = new();
    private ScanColumnRange _columnSampleRange = new(ScanDebugConstants.EffectivePixelStart, ScanDebugConstants.EffectivePixelEnd);
    private ushort? _columnSampleMean;
    private string? _columnSampleMeanChannelRole;
    private long _columnSampleMeanOwnerVersion = -1;
    private string? _columnSampleSourceChannelRole;
    private long _columnSampleSourceOwnerVersion = -1;
    private long _columnSampleOwnerVersion;
    private int _columnSampleFrameVersion = -1;
    private ScanColumnRange? _columnSampleMeanRange;
    private ScanFilmProfileWorkspaceSnapshot? _manualReferenceExpectedSnapshot;
    private string? _manualReferenceRole;
    private int _manualReferenceSelectionVersion;
    private bool _isManualReferencePatchPublishing;
    private bool _isLoadingManualReference;
    private bool _manualReferenceHasLocalEdit;
    private bool _manualReferenceActionFeedback;
    private int _manualReferenceEditVersion;
    private int _manualReferenceChangeRequestVersion;
    private int _filmProfileNavigationRequestVersion;
    private bool _isCommittingIssueNavigationChannel;
    private string? _manualReferenceSampleSource;
    private CaptureEvidence? _displayedCaptureEvidence;
    private CaptureEvidence? _pendingCaptureEvidence;
    private sealed record CaptureEvidence(Guid Id, string? DeviceId, int SessionGeneration, int WorkspaceGeneration, string Role,
        int RequestedRows, int CompletedRows, string Mode, string Parameters, string Stage)
    {
        public byte? LedChannelIndex { get; init; }
        public ushort? LedLevel { get; init; }
        public DateTimeOffset? RequestedAtUtc { get; init; }
        public Task<ScanDngGeometrySettings>? DngGeometry { get; init; }
        public DateTimeOffset? CompletedAtUtc { get; init; }
        public int? ResultVersion { get; init; }
        public string? ConfigurationIdentity { get; init; }
        public string? CalibrationIdentity { get; init; }
        // A completed workflow may supply a device-side capture ID. Keep the original
        // request identity so a retained frame can still be matched to its sampling attempt.
        public Guid RequestId { get; } = Id;
        public bool IsComposite { get; init; }
        public bool IlluminationUncontrolled { get; init; }
        public int DeviceParameterCommandGeneration { get; init; }
        public WhiteLightSource? WhiteLightSource { get; init; }
        public ScanChannelCalibrationProfile? SubmittedWhiteProfile { get; init; }
        public (string Role, ushort ExposureTicks, uint SysClockKhz, ScanChannelCalibrationProfile? Profile) MonochromeMetadata { get; init; }
    }
#if PRISM_VISUAL_QA
    private object _visualQaLastRoiEditAttempt = new { operation = "none" };
    private object _visualQaLastColumnSampleEditAttempt = new { operation = "none" };
#endif
    private readonly Task _deviceSettingsInitializationTask;
    private CancellationTokenSource? _manualFocusCts;
    private CancellationTokenSource? _manualFocusStopAllCts;
    private CancellationTokenSource? _focusMappingTestCts;
    private ScanDebugRuntimeOperationClaims.ScanDebugRuntimeOperationLease? _manualFocusRuntimeClaim;
    private Task? _manualFocusTask;
    private bool _manualFocusMoveInProgress;
    private CancellationTokenSource? _autoFocusCts;
    private CancellationTokenSource? _autoCalibrationCts;
    private ScanFocusMotorMapping? _activeAutoFocusMappingSnapshot;
    private ScanFocusMotorMapping? _activeManualFocusMappingSnapshot;
    private bool _isApplyingFocusMappingInputs;
    private bool _hasAppliedDeviceSettingsFocusMapping;

    public ObservableCollection<string> RowOptions { get; } = new() { "64", "128", "256", "512", "1024", "2048", "4096" };

    public ObservableCollection<ScanDebugIlluminationChannelViewModel> ActiveIlluminationChannels { get; } = new();

    public ObservableCollection<ScanDebugAcquisitionChannelViewModel> AcquisitionChannels { get; } = new();

    private readonly Dictionary<string, bool> _acquisitionRoleReversedInputs = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ScanDebugAcquisitionChannelViewModel> AcquisitionChannelsInDisplayOrder
        => AcquisitionChannels
            .OrderBy(channel =>
            {
                var index = CalibrationChannelOptions.IndexOf(channel.Role);
                return index >= 0 ? index : int.MaxValue;
            })
            .ThenBy(channel => channel.LedIndex)
            .ToArray();

    public ObservableCollection<ScanDebugCalibrationChannelItemViewModel> CalibrationChannelItems { get; } = new();

    public ObservableCollection<string> DirectionOptions { get; } = new(DirectionLabels);

    public ObservableCollection<string> MotorDirectionOptions { get; } = new(MotorDirectionLabels);
    public IReadOnlyList<ScanMotorDirectionOption> Motor1MoveDirectionOptions { get; } = [new("Dir0"), new("Dir1")];
    public IReadOnlyList<ScanMotorDirectionOption> Motor2MoveDirectionOptions { get; } = [new("Dir0"), new("Dir1")];
    public IReadOnlyList<ScanMotorDirectionOption> Motor3MoveDirectionOptions { get; } = [new("Dir0"), new("Dir1")];

    public ObservableCollection<string> MotorOptions { get; } = new(ScanMotorLabels);

    public ObservableCollection<string> MotorUnitOptions { get; } = new(MotorUnitLabels);

    public ObservableCollection<string> MotorDistancePerLineUnitOptions { get; } = new(MotorUnitLabels);

    public ObservableCollection<string> CalibrationChannelOptions { get; } = new() { "Red", "Green", "Blue", "White", "IR" };

    public IReadOnlyList<string> CalibrationCopySourceChannelOptions
        => CalibrationChannelOptions
            .Where(role => !string.Equals(role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
            .ToArray();

    public IReadOnlyList<string> IlluminationWorkModeOptions { get; } = new[]
    {
        "ScanDebug_IlluminationWorkModeOff".GetLocalized(),
        "ScanDebug_IlluminationWorkModeSteady".GetLocalized(),
        "ScanDebug_IlluminationWorkModeSync".GetLocalized()
    };

    public IReadOnlyList<string> AutofocusPresetOptions { get; } = new[]
    {
        "ScanDebug_Runtime_AutofocusPresetQuick".GetLocalized(),
        "ScanDebug_Runtime_AutofocusPresetStandard".GetLocalized(),
        "ScanDebug_Runtime_AutofocusPresetFine".GetLocalized(),
        "ScanDebug_Runtime_AutofocusPresetCustom".GetLocalized()
    };

    public ObservableCollection<ScanDngExportMode> DngExportModeOptions { get; } = new() { ScanDngExportMode.LinearRaw4, ScanDngExportMode.LinearRgbIrw };

    public ObservableCollection<ScanChannelAlignmentMode> AlignmentModeOptions { get; } = new() { ScanChannelAlignmentMode.Ecc, ScanChannelAlignmentMode.MutualInformation, ScanChannelAlignmentMode.EccThenMutualInformation };

    public ObservableCollection<ScanDebugCaptureMode> CaptureModeOptions { get; } = new() { ScanDebugCaptureMode.Single, ScanDebugCaptureMode.Continuous, ScanDebugCaptureMode.Transport };

    public ObservableCollection<string> RoiSelectionOptions { get; } = new(RoiSelectionLabels);

    public ObservableCollection<string> AdcRoiSelectionOptions { get; } = new(AdcRoiSelectionLabels);

    public ObservableCollection<string> FocusRoiSelectionOptions { get; } = new(FocusRoiSelectionLabels);

    public event Action<ScanRoiIssueNavigationRequest>? RoiIssueNavigationRequested;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    public partial string SelectedRows { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    public partial bool IsWarmUpEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsPreviewEnabled { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    public partial ScanDebugCaptureMode SelectedCaptureMode { get; set; }

    public bool IsContinuousScanEnabled => EffectiveCaptureMode == ScanDebugCaptureMode.Continuous;

    [ObservableProperty]
    public partial bool IsMultiChannelScanEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsAlternateMotorDirectionEnabled { get; set; }

    public bool IsScanMotorTransportEnabled => EffectiveCaptureMode == ScanDebugCaptureMode.Transport;

    [ObservableProperty]
    public partial string SelectedStartingDirection { get; set; }

    [ObservableProperty]
    public partial string SelectedScanMotor { get; set; }

    [ObservableProperty]
    public partial string MotorDistancePerLineValue { get; set; }

    [ObservableProperty]
    public partial string MotorDistancePerLineUnit { get; set; }

    [ObservableProperty]
    public partial string MotorIntervalUs { get; set; }

    [ObservableProperty]
    public partial string ComputedMotorSummaryText { get; set; }

    [ObservableProperty]
    public partial bool IsScanLedAutoControlEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsWaterfallEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsWaterfallCompressedEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsGammaCorrectionEnabled { get; set; }

    [ObservableProperty]
    public partial string PreviewGamma { get; set; }

    [ObservableProperty]
    public partial bool IsWhiteLevelPreviewEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsColumnSampleEditModeEnabled { get; set; }

    [ObservableProperty]
    public partial string ColumnSampleStatusText { get; set; }

    public string ColumnSampleMeanText => _columnSampleMean is ushort mean && HasCurrentColumnSample()
        ? "Prototype_SampleMean".GetLocalizedFormatOrFallback("Mean {0} ADU", mean)
        : string.Empty;

    [ObservableProperty]
    public partial string ColumnSampleStartInput { get; set; }

    [ObservableProperty]
    public partial string ColumnSampleEndInput { get; set; }

    [ObservableProperty]
    public partial string ManualBlackLevelInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ManualWhiteLevelInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ManualReferenceStatusText { get; set; } = string.Empty;

    public string ManualReferenceChannelText => "ScanDebug_ManualReferenceChannel".GetLocalizedFormat(
        GetCalibrationChannelDisplayName(SelectedCalibrationChannel), GetBoundLedName(SelectedCalibrationChannel));

    public string CurrentCalibrationLedName => GetBoundLedName(SelectedCalibrationChannel);

    public Visibility ManualReferenceLocalEditVisibility => _manualReferenceHasLocalEdit ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ManualReferenceFeedbackVisibility => _manualReferenceActionFeedback ? Visibility.Visible : Visibility.Collapsed;

    public Visibility MissingCalibrationProfileVisibility => !string.IsNullOrWhiteSpace(SelectedCalibrationChannel)
        && !_filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey(SelectedCalibrationChannel)
        ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ManualReferenceOtherDisabledReasonVisibility => PendingCalibrationResult is { State: PendingCalibrationResultState.Pending }
        || MissingCalibrationProfileVisibility == Visibility.Collapsed && !string.IsNullOrEmpty(ManualReferenceDisabledReasonText)
        ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ManualReferenceSampleSourceVisibility => _manualReferenceSampleSource is null ? Visibility.Collapsed : Visibility.Visible;

    public string ManualReferenceSourceText => _manualReferenceSampleSource
        ?? (_manualReferenceHasLocalEdit ? "ScanDebug_ManualReferenceManualSource".GetLocalized()
            : "ScanDebug_ManualReferenceUnknownSource".GetLocalized());

    public string ManualReferenceDisabledReasonText
    {
        get
        {
            if (PendingCalibrationResult is { State: PendingCalibrationResultState.Pending })
                return "ScanDebug_ManualReferencePendingCandidate".GetLocalized();
            if (!HasManualReferenceTarget())
                return "ScanDebug_ManualReferenceMissingTarget".GetLocalized();
            if (!ReferenceEquals(_manualReferenceExpectedSnapshot, _filmProfileWorkspace.Snapshot))
                return "ScanDebug_ManualReferenceConflict".GetLocalized();
            return CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplyManualReferenceLevels)
                ? string.Empty : "ScanDebug_ManualReferenceBusy".GetLocalized();
        }
    }

    public string ManualReferenceSampleDisabledReasonText => HasCurrentColumnSample()
        && _displayedCaptureEvidence is { CompletedRows: > 0 } evidence
        && string.Equals(evidence.Role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
        ? string.Empty : "ScanDebug_ManualReferenceSampleUnavailable".GetLocalized();

    private string BuildCaptureSourceText(CaptureEvidence? evidence) => evidence is { } capture
        ? "ScanDebug_CaptureSource".GetLocalizedFormatOrFallback("Capture {0}; logical channel {1}; mode {2}; completed/requested rows {3}/{4}; data stage {5}; parameter evidence: {6}.", capture.Id, capture.Role, capture.Mode,
            capture.CompletedRows, capture.RequestedRows, capture.Stage, capture.Parameters)
            + "ScanDebug_CaptureSourceDetails".GetLocalizedFormatOrFallback(
                "\nDevice ID: {0}; app session generation: {1}; submitted LED index: {2}; raw LED level: {3}.\nRequest prepared (UTC): {4}; result recorded (UTC): {5}.\nConfiguration ID: {6}; calibration ID: {7}; result version: {8}.",
                capture.DeviceId ?? "ScanDebug_CaptureUnknown".GetLocalized(), capture.SessionGeneration,
                capture.LedChannelIndex?.ToString(CultureInfo.InvariantCulture) ?? "ScanDebug_CaptureUnknown".GetLocalized(),
                capture.LedLevel?.ToString(CultureInfo.InvariantCulture) ?? "ScanDebug_CaptureUnknown".GetLocalized(),
                capture.RequestedAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "ScanDebug_CaptureUnknown".GetLocalized(),
                capture.CompletedAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? "ScanDebug_CaptureUnknown".GetLocalized(),
                capture.ConfigurationIdentity ?? "ScanDebug_CaptureUnknown".GetLocalized(),
                capture.CalibrationIdentity ?? "ScanDebug_CaptureUnknown".GetLocalized(),
                capture.ResultVersion?.ToString(CultureInfo.InvariantCulture) ?? "ScanDebug_CaptureUnknown".GetLocalized())
            + (capture.IlluminationUncontrolled ? $"\n{UncontrolledLightingText}" : string.Empty)
        : string.Empty;

    private void NotifyCaptureEvidenceChanged()
    {
        OnPropertyChanged(nameof(ObservationFooterText));
        NotifyManualReferenceAvailabilityChanged();
        NotifyObservationChanged();
    }

    private void BeginCapture(CaptureEvidence capture)
    {
        _pendingCaptureEvidence = capture;
        OnPropertyChanged(nameof(ObservationModeText));
        BeginRawCapture();
    }

    private CaptureEvidence CreateCaptureEvidence(int rows, string mode, string role, string parameters, bool illuminationUncontrolled = false)
    {
        var isWhite = !illuminationUncontrolled && string.Equals(role, "White", StringComparison.OrdinalIgnoreCase);
        var profile = isWhite && TryGetCalibrationProfile("White", out var whiteProfile) ? whiteProfile : null;
        return new(Guid.NewGuid(), _calibrationDeviceSessionId ?? _sessionCoordinator.Snapshot.DeviceId,
            _calibrationDeviceSessionGeneration, _calibrationWorkspaceGeneration, role, rows, 0, mode, parameters,
            "ScanDebug_CaptureRawStage".GetLocalized())
        {
            RequestedAtUtc = DateTimeOffset.UtcNow,
            DngGeometry = _channelImages.SnapshotDngGeometryAsync(),
            DeviceParameterCommandGeneration = _deviceParameterCommandGeneration,
            IlluminationUncontrolled = illuminationUncontrolled,
            WhiteLightSource = isWhite ? SelectedWhiteLightSource : null,
            SubmittedWhiteProfile = profile,
            MonochromeMetadata = CaptureMonochromeMetadata(role, profile)
        };
    }

    partial void OnManualBlackLevelInputChanged(string value) => OnManualReferenceInputChanged(value);
    partial void OnManualWhiteLevelInputChanged(string value) => OnManualReferenceInputChanged(value);

    private void OnManualReferenceInputChanged(string value)
    {
        if (_isLoadingManualReference)
            return;
        _manualReferenceEditVersion++;
        _manualReferenceHasLocalEdit = true;
        RefreshFilmProfileWorkspaceProjection();
        _manualReferenceSampleSource = null;
        _manualReferenceActionFeedback = false;
        ManualReferenceStatusText = "ScanDebug_ManualReferenceEdited".GetLocalized();
        OnPropertyChanged(nameof(ManualReferenceSourceText));
        OnPropertyChanged(nameof(ManualReferenceSampleSourceVisibility));
        OnPropertyChanged(nameof(ManualReferenceLocalEditVisibility));
        OnPropertyChanged(nameof(ManualReferenceFeedbackVisibility));
    }

    private void LoadManualReferenceFromCurrentTarget()
    {
        var snapshot = _filmProfileWorkspace.Snapshot;
        _manualReferenceExpectedSnapshot = snapshot;
        _manualReferenceRole = SelectedCalibrationChannel;
        _manualReferenceHasLocalEdit = false;
        _manualReferenceActionFeedback = false;
        _manualReferenceSampleSource = null;
        snapshot.CurrentDraft.ChannelProfiles.TryGetValue(SelectedCalibrationChannel, out var profile);
        _isLoadingManualReference = true;
        try
        {
            ManualBlackLevelInput = profile?.BlackLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            ManualWhiteLevelInput = profile?.WhiteLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        }
        finally
        {
            _isLoadingManualReference = false;
        }
        ManualReferenceStatusText = profile is null
            ? "ScanDebug_ManualReferenceMissingTarget".GetLocalized()
            : "ScanDebug_ManualReferenceLoaded".GetLocalized();
        OnPropertyChanged(nameof(ManualReferenceChannelText));
        OnPropertyChanged(nameof(ManualReferenceSourceText));
        OnPropertyChanged(nameof(ManualReferenceSampleSourceVisibility));
        OnPropertyChanged(nameof(ManualReferenceLocalEditVisibility));
        OnPropertyChanged(nameof(ManualReferenceFeedbackVisibility));
        NotifyManualReferenceAvailabilityChanged();
    }

    private void SetManualReferenceActionFeedback(string message)
    {
        ManualReferenceStatusText = message;
        _manualReferenceActionFeedback = true;
        OnPropertyChanged(nameof(ManualReferenceFeedbackVisibility));
    }

    private bool HasManualReferenceTarget()
        => _manualReferenceExpectedSnapshot is not null
            && string.Equals(_manualReferenceRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
            && _manualReferenceExpectedSnapshot.CurrentDraft.ChannelProfiles.ContainsKey(SelectedCalibrationChannel);

    private bool CanApplyManualReferenceLevels()
        => HasManualReferenceTarget()
            && ReferenceEquals(_manualReferenceExpectedSnapshot, _filmProfileWorkspace.Snapshot)
            && PendingCalibrationResult is not { State: PendingCalibrationResultState.Pending }
            && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplyManualReferenceLevels);

    private static bool TryParseManualReferenceLevel(string input, int minimum, out ushort? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(input))
            return true;
        if (!ushort.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < minimum)
            return false;
        value = parsed;
        return true;
    }

    private void NotifyManualReferenceAvailabilityChanged()
    {
        ApplyManualReferenceLevelsCommand.NotifyCanExecuteChanged();
        ClearManualReferenceLevelsCommand.NotifyCanExecuteChanged();
        UseColumnSampleAsManualBlackLevelCommand.NotifyCanExecuteChanged();
        UseColumnSampleAsManualWhiteLevelCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ManualReferenceDisabledReasonText));
        OnPropertyChanged(nameof(ManualReferenceSampleDisabledReasonText));
        OnPropertyChanged(nameof(MissingCalibrationProfileVisibility));
        OnPropertyChanged(nameof(ManualReferenceOtherDisabledReasonVisibility));
    }

    [RelayCommand(CanExecute = nameof(CanApplyManualReferenceLevels))]
    private void ApplyManualReferenceLevels()
    {
        if (!TryParseManualReferenceLevel(ManualBlackLevelInput, 0, out var black)
            || !TryParseManualReferenceLevel(ManualWhiteLevelInput, 1, out var white)
            || (black.HasValue && white.HasValue && black >= white))
        {
            SetManualReferenceActionFeedback("ScanDebug_ManualReferenceInvalidValues".GetLocalized());
            return;
        }
        CommitManualReferenceLevels(black, white);
    }

    private void CommitManualReferenceLevels(ushort? black, ushort? white)
    {
        if (!CanApplyManualReferenceLevels() || _manualReferenceExpectedSnapshot is not { } expected)
        {
            SetManualReferenceActionFeedback(ManualReferenceDisabledReasonText);
            return;
        }
        var role = SelectedCalibrationChannel;
        var selectionVersion = _manualReferenceSelectionVersion;
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplyManualReferenceLevels, out var claim))
        {
            SetManualReferenceActionFeedback("ScanDebug_ManualReferenceBusy".GetLocalized());
            return;
        }
        try
        {
            if (selectionVersion != _manualReferenceSelectionVersion
                || !string.Equals(role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
                || PendingCalibrationResult is { State: PendingCalibrationResultState.Pending })
            {
                SetManualReferenceActionFeedback("ScanDebug_ManualReferenceConflict".GetLocalized());
                return;
            }
            _isManualReferencePatchPublishing = true;
            var result = _filmProfileWorkspace.TryApplyReferenceLevels(expected, role, black, white);
            _isManualReferencePatchPublishing = false;
            if (result.Status == ScanFilmProfileReferenceLevelPatchStatus.Applied
                && selectionVersion == _manualReferenceSelectionVersion)
            {
                LoadManualReferenceFromCurrentTarget();
                RefreshFilmProfileWorkspaceProjection();
                SetManualReferenceActionFeedback("ScanDebug_ManualReferenceApplied".GetLocalized());
            }
            else if (selectionVersion == _manualReferenceSelectionVersion)
                SetManualReferenceActionFeedback((result.Status == ScanFilmProfileReferenceLevelPatchStatus.MissingTarget
                    ? "ScanDebug_ManualReferenceMissingTarget" : "ScanDebug_ManualReferenceConflict").GetLocalized());
        }
        finally
        {
            _isManualReferencePatchPublishing = false;
            claim?.Dispose();
        }
    }

    [RelayCommand]
    private void RevertManualReferenceLevels()
    {
        LoadManualReferenceFromCurrentTarget();
        RefreshFilmProfileWorkspaceProjection();
    }

    [RelayCommand(CanExecute = nameof(CanApplyManualReferenceLevels))]
    private async Task ClearManualReferenceLevels()
    {
        var expected = _manualReferenceExpectedSnapshot;
        var role = SelectedCalibrationChannel;
        var selectionVersion = _manualReferenceSelectionVersion;
        var pageOwner = _attachedPageOwner;
        try
        {
            if (!await RequestFilmProfileImportConfirmationAsync(new ScanFilmProfileDiscardConfirmationRequest(
                "ScanDebug_ManualReferenceClearTitle", "ScanDebug_ManualReferenceClearMessage",
                "ScanDebug_ManualReferenceClearConfirm", "ScanDebug_Runtime_FilmProfileDirtyConfirmationStayButton")))
                return;
        }
        catch (Exception ex)
        {
            if (!_isCleanedUp && (pageOwner is null || IsCurrentPageOwner(pageOwner)))
                SetManualReferenceActionFeedback("ScanDebug_FilmProfileWorkbenchOperationFailed".GetLocalizedFormat(ex.Message));
            return;
        }
        if (_isCleanedUp || (pageOwner is not null && !IsCurrentPageOwner(pageOwner)))
            return;
        if (!ReferenceEquals(expected, _manualReferenceExpectedSnapshot)
            || !ReferenceEquals(expected, _filmProfileWorkspace.Snapshot)
            || selectionVersion != _manualReferenceSelectionVersion
            || !string.Equals(role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
        {
            SetManualReferenceActionFeedback("ScanDebug_ManualReferenceConflict".GetLocalized());
            return;
        }
        CommitManualReferenceLevels(null, null);
    }

    private bool CanUseColumnSampleAsManualLevel()
        => HasManualReferenceTarget() && string.IsNullOrEmpty(ManualReferenceSampleDisabledReasonText);

    [RelayCommand(CanExecute = nameof(CanUseColumnSampleAsManualLevel))]
    private void UseColumnSampleAsManualBlackLevel() => FillManualReferenceFromSample(black: true);

    [RelayCommand(CanExecute = nameof(CanUseColumnSampleAsManualLevel))]
    private void UseColumnSampleAsManualWhiteLevel() => FillManualReferenceFromSample(black: false);

    private void FillManualReferenceFromSample(bool black)
    {
        if (!CanUseColumnSampleAsManualLevel() || !TryGetCurrentColumnSampleMean(out var mean, out _)
            || _displayedCaptureEvidence is not { } evidence)
        {
            SetManualReferenceActionFeedback("ScanDebug_ManualReferenceSampleUnavailable".GetLocalized());
            return;
        }
        if (black) ManualBlackLevelInput = mean.ToString(CultureInfo.InvariantCulture);
        else ManualWhiteLevelInput = mean.ToString(CultureInfo.InvariantCulture);
        _manualReferenceSampleSource = "ScanDebug_ManualReferenceSampleSource".GetLocalizedFormatOrFallback(
            "Input filled from capture {0}, logical channel {1}, columns {2}-{3}, processing stage {4}; no save or device write.",
            evidence.Id, evidence.Role, _columnSampleRange.Start, _columnSampleRange.EndInclusive,
            evidence.Stage);
        OnPropertyChanged(nameof(ManualReferenceSourceText));
        OnPropertyChanged(nameof(ManualReferenceSampleSourceVisibility));
    }

    [ObservableProperty]
    public partial int ColumnSampleOverlayVersion { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReverseCurrentChannel))]
    public partial string SelectedCalibrationChannel { get; set; }

    [ObservableProperty]
    public partial bool CanSelectCalibrationChannel { get; private set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyCalibrationProfileFromChannelCommand))]
    public partial string? SelectedCalibrationCopySourceChannel { get; set; }

    [ObservableProperty]
    public partial bool IsChannel1Reversed { get; set; }

    [ObservableProperty]
    public partial bool IsChannel2Reversed { get; set; }

    [ObservableProperty]
    public partial bool IsChannel3Reversed { get; set; }

    [ObservableProperty]
    public partial bool IsChannel4Reversed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScanRecipeManualWhitePointColorTemperatureEnabled))]
    public partial bool IsScanRecipeColorManagementEnabled { get; set; }

    [ObservableProperty]
    public partial string ScanRecipeRedWavelengthNm { get; set; }

    [ObservableProperty]
    public partial string ScanRecipeGreenWavelengthNm { get; set; }

    [ObservableProperty]
    public partial string ScanRecipeBlueWavelengthNm { get; set; }

    [ObservableProperty]
    public partial string ScanRecipeOutputGamma { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScanRecipeManualWhitePointColorTemperatureEnabled))]
    public partial string SelectedScanRecipeTargetWhitePointMode { get; set; }

    [ObservableProperty]
    public partial string ScanRecipeManualWhitePointColorTemperatureK { get; set; }

    public bool IsScanRecipeManualWhitePointColorTemperatureEnabled =>
        IsScanRecipeColorManagementEnabled
        && string.Equals(
            SelectedScanRecipeTargetWhitePointMode,
            nameof(ScanTargetWhitePointMode.ManualColorTemperature),
            StringComparison.Ordinal);

    [ObservableProperty]
    public partial ScanChannelAlignmentMode SelectedProfileAlignmentMode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedProfileDngExportModeAccessibleText))]
    public partial ScanDngExportMode SelectedProfileDngExportMode { get; set; }

    [ObservableProperty]
    public partial ScanDngExportMode SelectedDebugDngExportMode { get; set; }

    [ObservableProperty]
    public partial string CalibrationChannelStatusText { get; set; }

    public ScanDebugCalibrationChannelItemViewModel? SelectedCalibrationChannelItem
    {
        get => CalibrationChannelItems.FirstOrDefault(channel => string.Equals(channel.Role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value is null || string.Equals(value.Role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
                return;

            SelectedCalibrationChannel = value.Role;
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial string FilmProfileName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentProfileNameText))]
    [NotifyPropertyChangedFor(nameof(ProfileSaveStateText))]
    public partial string? FilmProfileFileName { get; set; }

    private string? _stagedFilmProfileFileName;
    private ScanFilmProfileFileWriter? _stagedFilmProfileSaveTarget;
    private ScanFilmProfileFileWriter? _filmProfileSaveTarget;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveFilmProfileJsonCommand))]
    public partial bool HasUnsavedProfileChanges { get; set; }

    [ObservableProperty]
    public partial string FilmProfileOperationMessage { get; set; } = "ScanDebug_FilmProfileWorkbenchOperationReady".GetLocalized();

    [ObservableProperty]
    public partial InfoBarSeverity FilmProfileOperationSeverity { get; set; } = InfoBarSeverity.Informational;

    [ObservableProperty]
    public partial bool FilmProfileOperationIsOpen { get; set; }

    [ObservableProperty]
    public partial Visibility FilmProfileOperationVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewFilmProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadFilmProfileJsonCommand))]
    [NotifyCanExecuteChangedFor(nameof(ValidateFilmProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveFilmProfileJsonCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyStagedFilmProfileImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscardStagedFilmProfileImportCommand))]
    [NotifyPropertyChangedFor(nameof(CanApplyStagedFilmProfileImport))]
    public partial bool IsFilmProfileOperationRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentFilmProfileValidationStateText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchValidationActionText))]
    [NotifyPropertyChangedFor(nameof(CurrentFilmProfileValidationSummary))]
    [NotifyPropertyChangedFor(nameof(CurrentFilmProfileValidationHeadline))]
    [NotifyPropertyChangedFor(nameof(CurrentFilmProfileValidationIssueCountText))]
    [NotifyPropertyChangedFor(nameof(IsCurrentFilmProfileValidationValid))]
    [NotifyPropertyChangedFor(nameof(CurrentFilmProfileValidationSeverity))]
    [NotifyPropertyChangedFor(nameof(CurrentFilmProfileValidationIssueDisplays))]
    [NotifyPropertyChangedFor(nameof(BasicCurrentFilmProfileValidationIssueDisplays))]
    [NotifyPropertyChangedFor(nameof(BasicCurrentFilmProfileValidationHeadline))]
    [NotifyPropertyChangedFor(nameof(BasicCurrentFilmProfileValidationIssueCountText))]
    [NotifyPropertyChangedFor(nameof(BasicCurrentFilmProfileValidationSeverity))]
    [NotifyPropertyChangedFor(nameof(AcquisitionCurrentFilmProfileValidationIssueDisplays))]
    [NotifyPropertyChangedFor(nameof(AcquisitionCurrentFilmProfileValidationHeadline))]
    [NotifyPropertyChangedFor(nameof(AcquisitionCurrentFilmProfileValidationIssueCountText))]
    [NotifyPropertyChangedFor(nameof(AcquisitionCurrentFilmProfileValidationSeverity))]
    [NotifyPropertyChangedFor(nameof(ChannelParameterValidationMessage))]
    [NotifyPropertyChangedFor(nameof(ChannelClockValidationMessage))]
    [NotifyCanExecuteChangedFor(nameof(SaveFilmProfileJsonCommand))]
    [NotifyCanExecuteChangedFor(nameof(NavigateToCurrentFilmProfileValidationIssueCommand))]
    public partial IReadOnlyList<ScanFilmProfileValidationIssue> CurrentFilmProfileValidationIssues { get; set; } = Array.Empty<ScanFilmProfileValidationIssue>();

    public string CurrentFilmProfileValidationStateText => !_hasCurrentFilmProfileValidation && CurrentFilmProfileValidationIssues.Count == 0
        ? "ScanDebug_FilmProfileWorkbenchValidationNotRun".GetLocalized()
        : CurrentFilmProfileValidationIssues.Count == 0
            ? "ScanDebug_FilmProfileWorkbenchValidationValid".GetLocalized()
            : CurrentFilmProfileValidationIssueCountText;

    public string WorkbenchValidationActionText => CurrentFilmProfileValidationIssues.Count > 0
        ? CurrentFilmProfileValidationIssues.All(FilmProfileValidationTextPresenter.IsPendingInput)
            ? "FilmProfile_Validation_CheckPendingAction".GetLocalizedFormatOrFallback("Check · {0} to fill in", CurrentFilmProfileValidationIssues.Count)
            : "ScanDebug_WorkbenchValidationWithIssues".GetLocalizedFormatOrFallback("Validate · {0}", CurrentFilmProfileValidationIssues.Count)
        : "ScanDebug_FilmProfileWorkbenchLifecycleValidateButton/Content".GetLocalized();

    public string CurrentFilmProfileValidationSummary => FormatFilmProfileValidationIssues(CurrentFilmProfileValidationIssues);

    public string CurrentFilmProfileValidationHeadline => FormatCurrentFilmProfileValidationCount(CurrentFilmProfileValidationIssues);

    public string CurrentFilmProfileValidationIssueCountText => CurrentFilmProfileValidationHeadline;

    public IReadOnlyList<ScanFilmProfileValidationIssueDisplay> CurrentFilmProfileValidationIssueDisplays => BuildFilmProfileValidationIssueDisplays(
        ScanFilmProfileIssueSource.CurrentDraft,
        CurrentFilmProfileValidationIssues);

    public IReadOnlyList<ScanFilmProfileValidationIssueDisplay> BasicCurrentFilmProfileValidationIssueDisplays => BuildCurrentFilmProfileValidationIssueDisplays(
        ScanFilmProfileIssueNavigationSection.BasicInfo);

    public string BasicCurrentFilmProfileValidationHeadline => FormatCurrentFilmProfileValidationCount(BasicCurrentFilmProfileValidationIssueDisplays.Select(display => display.Issue).ToArray());

    public string BasicCurrentFilmProfileValidationIssueCountText => BasicCurrentFilmProfileValidationHeadline;

    public InfoBarSeverity BasicCurrentFilmProfileValidationSeverity => GetCurrentFilmProfileValidationSeverity(
        ScanFilmProfileIssueNavigationSection.BasicInfo);

    public IReadOnlyList<ScanFilmProfileValidationIssueDisplay> AcquisitionCurrentFilmProfileValidationIssueDisplays => BuildCurrentFilmProfileValidationIssueDisplays(
        ScanFilmProfileIssueNavigationSection.AcquisitionPlan);

    public string AcquisitionCurrentFilmProfileValidationHeadline => FormatCurrentFilmProfileValidationCount(AcquisitionCurrentFilmProfileValidationIssueDisplays.Select(display => display.Issue).ToArray());

    public string AcquisitionCurrentFilmProfileValidationIssueCountText => AcquisitionCurrentFilmProfileValidationHeadline;

    public InfoBarSeverity AcquisitionCurrentFilmProfileValidationSeverity => GetCurrentFilmProfileValidationSeverity(
        ScanFilmProfileIssueNavigationSection.AcquisitionPlan);

    public string ChannelParameterValidationMessage => string.Join(Environment.NewLine,
        CurrentFilmProfileValidationIssues
            .Where(issue => issue.Code == ScanFilmProfileValidationCode.InvalidChannelParameters)
            .Where(issue => ScanFilmProfileIssueNavigation.Resolve(issue, ScanFilmProfileIssueSource.CurrentDraft, CalibrationChannelOptions) is { } request
                && (request.ChannelRole is null || string.Equals(request.ChannelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)))
            .Select(FilmProfileValidationTextPresenter.GetValidationIssueText));

    public string ChannelClockValidationMessage => string.Join(Environment.NewLine,
        CurrentFilmProfileValidationIssues
            .Where(issue => issue.Code == ScanFilmProfileValidationCode.InvalidChannelParameters
                && FilmProfileValidationTextPresenter.IsSystemClockInputIssue(issue))
            .Select(FilmProfileValidationTextPresenter.GetValidationIssueText));

    public ScanDebugCalibrationGuideStep CalibrationGuideStep => BuildCalibrationGuideState().Step;
    public string CalibrationGuideTitle => GetCalibrationGuideText("Title", BuildCalibrationGuideState().Variant);
    public string CalibrationGuideActionText => GetCalibrationGuideText("Action", BuildCalibrationGuideState().Variant);
    public bool CalibrationGuideActionEnabled => CalibrationGuideStep != ScanDebugCalibrationGuideStep.None;
    public string CalibrationGuideConnectionStatus => GetCalibrationGuideStatus(BuildCalibrationGuideState().Connection);
    public string CalibrationGuideParametersStatus => GetCalibrationGuideStatus(BuildCalibrationGuideState().Parameters);
    public string CalibrationGuideRoiStatus => GetCalibrationGuideStatus(BuildCalibrationGuideState().Roi);
    public string CalibrationGuideCalibrationStatus => GetCalibrationGuideStatus(BuildCalibrationGuideState().Calibration);
    public string CalibrationGuideReviewStatus => GetCalibrationGuideStatus(BuildCalibrationGuideState().Review);
    public string CalibrationGuideSaveStatus => GetCalibrationGuideStatus(BuildCalibrationGuideState().Save);

    public string CalibrationGuideDetail
    {
        get
        {
            var state = BuildCalibrationGuideState();
            var detail = GetCalibrationGuideText("Detail", state.Variant);
            return state.Step == ScanDebugCalibrationGuideStep.ShowCalibrationActions && !CanAutoCalibrate()
                ? $"{detail} {(_motionRuntimeState.RequiresRead
                    ? "ScanDebug_Runtime_MotionStateReadRequired".GetLocalizedOrFallback("Read device motion state before another calibration.")
                    : BuildRuntimeCommandDisabledReason(ScanDebugRuntimeCommandKind.AutoCalibrate))}"
                : detail;
        }
    }

    private sealed record CalibrationGuideState(
        ScanDebugCalibrationGuideStep Step, string Variant,
        string Connection, string Parameters, string Roi, string Calibration, string Review, string Save);

    private CalibrationGuideState BuildCalibrationGuideState()
    {
        var runtime = RuntimeOperationSnapshot;
        var pending = PendingCalibrationResult is { State: PendingCalibrationResultState.Pending };
        var hasDraftChannel = !string.IsNullOrWhiteSpace(SelectedCalibrationChannel)
            && _filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey(SelectedCalibrationChannel);
        var hasValidParameters = _parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain,
            Adc2Offset, Adc2Gain, SysClockMhz, out var parameters, out var parameterError);
        var parametersReady = hasDraftChannel && hasValidParameters;
        var unappliedRoi = HasUnappliedCalibrationGuideRoiInputs();
        var roiReady = !unappliedRoi && BuildAdcRoiValidationIssues().Count == 0
            && ScanAdcCalibrationRoi.TryCreate(_roiSettings, GetRoiEditingWidth()).IsValid;
        // Accept/AcceptAndSave is published before device I/O. Only retain accepted-result
        // evidence after the claim settles, and while its channel, device and inputs still match.
        var accepted = !runtime.HasActiveOperation && hasValidParameters
            && PendingCalibrationResult is { State: PendingCalibrationResultState.Accept or PendingCalibrationResultState.AcceptAndSave } result
            && string.Equals(result.SelectedChannel, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
            && string.Equals(result.Context.DeviceIdentity, CreateCalibrationCandidateContext().DeviceIdentity, StringComparison.Ordinal)
            && result.CandidateSnapshot == parameters
            && result.RoiSettings.Normalize() == _roiSettings.Normalize();
        var acceptedValuesInDraft = !accepted
            || _filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.TryGetValue(SelectedCalibrationChannel, out var currentDraftProfile)
                && currentDraftProfile.Parameters == PendingCalibrationResult!.CandidateSnapshot
                && currentDraftProfile.RoiSettings.Normalize() == PendingCalibrationResult.RoiSettings.Normalize();
        var needsFileSave = HasUnsavedProfileChanges || !acceptedValuesInDraft
            || HasSavedIncompleteProfile || string.IsNullOrWhiteSpace(FilmProfileFileName);
        var connectionStatus = IsConnecting ? "InProgress" : runtime.IsDeviceConnected ? "Ready" : "Required";
        var parameterStatus = parametersReady ? "Ready" : "Required";
        var roiStatus = unappliedRoi ? "NeedsApply" : roiReady ? "Ready" : "Required";
        var calibrationStatus = IsAutoCalibrating ? "InProgress" : pending ? "Pending"
            : accepted ? "Accepted" : CanAutoCalibrate() ? "Unverified" : "Blocked";
        var reviewStatus = pending ? "Pending" : accepted ? "Accepted" : "Unavailable";
        var saveStatus = HasUnsavedProfileChanges || !acceptedValuesInDraft ? "Unsaved" : needsFileSave ? "NotSaved" : "Saved";
        var step = pending ? ScanDebugCalibrationGuideStep.ReviewCandidate
            : runtime.HasActiveOperation || IsConnecting ? ScanDebugCalibrationGuideStep.None
            : !runtime.IsDeviceConnected ? ScanDebugCalibrationGuideStep.ConnectDevice
            : !hasValidParameters && parameterError.StartsWith("System Clock ", StringComparison.Ordinal) ? ScanDebugCalibrationGuideStep.PrepareDeviceClock
            : !parametersReady ? ScanDebugCalibrationGuideStep.PrepareChannelParameters
            : !roiReady ? ScanDebugCalibrationGuideStep.ReviewAdcRoi
            : HasUnsafeDeviceTimingForActiveRoles(GetActiveRoles(BuildDebugChannelAssignment())) ? ScanDebugCalibrationGuideStep.PrepareDeviceClock
            : accepted && needsFileSave && !CanSaveFilmProfileForScan ? ScanDebugCalibrationGuideStep.ReviewConfiguration
            : accepted && needsFileSave ? ScanDebugCalibrationGuideStep.SaveConfiguration
            : ScanDebugCalibrationGuideStep.ShowCalibrationActions;
        var variant = step == ScanDebugCalibrationGuideStep.None ? "Busy"
            : accepted && !needsFileSave && step == ScanDebugCalibrationGuideStep.ShowCalibrationActions ? "Saved"
            : step.ToString();
        return new(step, variant, connectionStatus, parameterStatus, roiStatus, calibrationStatus, reviewStatus, saveStatus);
    }

    private bool HasUnappliedCalibrationGuideRoiInputs()
        => AdcRoiSelectionLabels.Any(HasUnappliedRoiInput);

    private bool HasUnappliedRoiInput(string selection)
        => !string.IsNullOrWhiteSpace(SelectedCalibrationChannel)
           && _roiNumericDrafts.TryGetValue((SelectedCalibrationChannel.ToUpperInvariant(), selection), out var draft)
           && (draft.Start != draft.AppliedRange.Start.ToString(CultureInfo.InvariantCulture)
               || draft.End != draft.AppliedRange.EndInclusive.ToString(CultureInfo.InvariantCulture)
               || draft.AppliedRange != GetRoiRange(_roiSettings, selection));

    private string GetCalibrationGuideText(string kind, string variant)
    {
        var fallback = (kind, variant) switch
        {
            ("Title", "ConnectDevice") => "Connect the scanner",
            ("Title", "PrepareDeviceClock") => "Prepare the device clock",
            ("Title", "PrepareChannelParameters") => "Prepare {0} parameters",
            ("Title", "ReviewAdcRoi") => "Check the ADC ROI for {0}",
            ("Title", "ShowCalibrationActions") => "Open calibration for {0}",
            ("Title", "ReviewCandidate") => "Review the pending candidate",
            ("Title", "ReviewConfiguration") => "Check configuration issues",
            ("Title", "SaveConfiguration") => "Save the configuration file",
            ("Title", "Busy") => "Wait for the current operation",
            ("Title", "Saved") => "Configuration file saved",
            ("Detail", "ConnectDevice") => "Open the connection panel and connect a scanner before calibration.",
            ("Detail", "PrepareDeviceClock") => "Enter a valid system clock in device settings. Editing a clock value does not apply it to the device.",
            ("Detail", "PrepareChannelParameters") => "Choose a channel and prepare its draft parameters. Valid draft values do not mean they have been applied to the device.",
            ("Detail", "ReviewAdcRoi") => "Correct or apply the ADC ROI inputs. Automatic calibration uses the applied ranges.",
            ("Detail", "ShowCalibrationActions") => "Automatic calibration reads the device parameters and sends its result to candidate review. Open the existing controls to begin.",
            ("Detail", "ReviewCandidate") => "Inspect the candidate and restoration status before accepting it; the pending candidate is not part of the profile.",
            ("Detail", "ReviewConfiguration") => "Candidate accepted. Resolve the remaining issues before scanning.",
            ("Detail", "SaveConfiguration") => "The current candidate was accepted. Save the configuration JSON; saving the channel library does not save this file.",
            ("Detail", "Busy") => "The recommendation updates when the current operation ends.",
            ("Detail", "Saved") => "The current candidate was accepted and the configuration file has no unsaved changes. You can open the calibration controls again.",
            ("Action", "ConnectDevice") => "Open connection",
            ("Action", "PrepareDeviceClock") => "Open device clock",
            ("Action", "PrepareChannelParameters") => "Open parameters",
            ("Action", "ReviewAdcRoi") => "Open ADC ROI",
            ("Action", "ShowCalibrationActions") => "Open calibration",
            ("Action", "ReviewCandidate") => "Review candidate",
            ("Action", "ReviewConfiguration") => "View configuration issues",
            ("Action", "SaveConfiguration") => "Go to save",
            ("Action", "Busy") => "Processing",
            ("Action", "Saved") => "Open calibration",
            _ => string.Empty
        };
        return $"ScanDebug_CalibrationGuide{kind}_{variant}".GetLocalizedFormatOrFallback(fallback,
            GetCalibrationChannelDisplayName(SelectedCalibrationChannel));
    }

    private static string GetCalibrationGuideStatus(string status)
    {
        var fallback = status switch
        {
            "Required" => "Preparation needed",
            "Ready" => "Available",
            "InProgress" => "In progress",
            "NeedsApply" => "ROI inputs need applying",
            "Pending" => "Review pending",
            "Accepted" => "Current candidate accepted",
            "Unverified" => "Current calibration unconfirmed",
            "Blocked" => "Currently unavailable",
            "Unavailable" => "No candidate yet",
            "Unsaved" => "Unsaved changes",
            "Saved" => "Configuration file saved",
            "NotSaved" => "Configuration file not saved yet",
            _ => string.Empty
        };
        return $"ScanDebug_CalibrationGuideStatus_{status}".GetLocalizedOrFallback(fallback);
    }

    private void NotifyCalibrationGuideChanged()
    {
        OnPropertyChanged(nameof(CalibrationGuideStep));
        OnPropertyChanged(nameof(CalibrationGuideTitle));
        OnPropertyChanged(nameof(CalibrationGuideDetail));
        OnPropertyChanged(nameof(CalibrationGuideActionText));
        OnPropertyChanged(nameof(CalibrationGuideActionEnabled));
        OnPropertyChanged(nameof(CalibrationGuideActionVisibility));
        OnPropertyChanged(nameof(CalibrationGuideConnectionStatus));
        OnPropertyChanged(nameof(CalibrationGuideParametersStatus));
        OnPropertyChanged(nameof(CalibrationGuideRoiStatus));
        OnPropertyChanged(nameof(CalibrationGuideCalibrationStatus));
        OnPropertyChanged(nameof(CalibrationGuideReviewStatus));
        OnPropertyChanged(nameof(CalibrationGuideSaveStatus));
    }

    public bool IsCurrentFilmProfileValidationValid => new ScanFilmProfileValidationResult(CurrentFilmProfileValidationIssues).IsValid;

    public InfoBarSeverity CurrentFilmProfileValidationSeverity => !_hasCurrentFilmProfileValidation && CurrentFilmProfileValidationIssues.Count == 0
        ? InfoBarSeverity.Informational
        : GetFilmProfileValidationPresentationSeverity(CurrentFilmProfileValidationIssues);

    public string SelectedProfileDngExportModeAccessibleText => ScanSelectorDisplayNameConverter.GetDngExportModeDisplayName(SelectedProfileDngExportMode);

    public IReadOnlyList<ScanRoiValidationIssue> AdcRoiValidationIssues => BuildAdcRoiValidationIssues();

    public IReadOnlyList<ScanRoiValidationIssueDisplay> AdcRoiValidationIssueDisplays => BuildRoiValidationIssueDisplays(AdcRoiValidationIssues);

    public IReadOnlyList<ScanRoiValidationIssue> FocusRoiValidationIssues => BuildFocusRoiValidationIssues();

    public IReadOnlyList<ScanRoiValidationIssueDisplay> FocusRoiValidationIssueDisplays => BuildRoiValidationIssueDisplays(FocusRoiValidationIssues);

    public IReadOnlyList<ScanRoiValidationIssue> ImageReferenceRoiValidationIssues => BuildImageReferenceRoiValidationIssues();

    public IReadOnlyList<ScanRoiValidationIssueDisplay> ImageReferenceRoiValidationIssueDisplays => BuildRoiValidationIssueDisplays(ImageReferenceRoiValidationIssues);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyStagedFilmProfileImport))]
    [NotifyCanExecuteChangedFor(nameof(ApplyStagedFilmProfileImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscardStagedFilmProfileImportCommand))]
    public partial bool HasStagedFilmProfileImport { get; set; }

    [ObservableProperty]
    public partial string StagedFilmProfileImportSummary { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StagedFilmProfileImportValidationSummary))]
    [NotifyPropertyChangedFor(nameof(StagedFilmProfileImportValidationHeadline))]
    [NotifyPropertyChangedFor(nameof(StagedFilmProfileImportValidationIssueCountText))]
    [NotifyPropertyChangedFor(nameof(StagedFilmProfileImportValidationIssueDisplays))]
    [NotifyPropertyChangedFor(nameof(IsStagedFilmProfileImportValid))]
    [NotifyPropertyChangedFor(nameof(CanApplyStagedFilmProfileImport))]
    [NotifyCanExecuteChangedFor(nameof(ApplyStagedFilmProfileImportCommand))]
    public partial IReadOnlyList<ScanFilmProfileValidationIssue> StagedFilmProfileImportValidationIssues { get; set; } = Array.Empty<ScanFilmProfileValidationIssue>();

    public string StagedFilmProfileImportDisplayNameText => HasStagedFilmProfileImport
        ? _stagedFilmProfileFileName ?? GetFilmProfileDisplayName(StagedFilmProfileImportSummary)
        : _filmProfileWorkspace.Snapshot.ImportResult.State == ScanFilmProfileImportResultState.Error
            ? _stagedFilmProfileFileName ?? "ScanDebug_FilmProfileWorkbenchImportError".GetLocalized()
        : "ScanDebug_FilmProfileWorkbenchStagedImportNone".GetLocalized();

    public string StagedFilmProfileImportChannelCountText => _filmProfileWorkspace.Snapshot.StagedImport is { } staged
        ? "ScanDebug_FilmProfileWorkbenchStagedImportChannelCount".GetLocalizedFormat(staged.Draft.ChannelProfiles.Count)
        : "ScanDebug_FilmProfileWorkbenchImportResultNoChannels".GetLocalized();

    public string ResumeImportReviewText => !string.IsNullOrWhiteSpace(_stagedFilmProfileFileName)
        ? "PrototypeShell_ResumeImportFile".GetLocalizedFormatOrFallback("Continue reviewing {0}", StagedFilmProfileImportDisplayNameText)
        : "PrototypeShell_ResumeImport".GetLocalizedOrFallback("Continue import review");

    public string StagedFilmProfileImportCaption => HasStagedFilmProfileImport
        ? $"{StagedFilmProfileImportDisplayNameText} · {StagedFilmProfileImportChannelCountText}"
        : StagedFilmProfileImportDisplayNameText;

    public bool HasPendingFilmProfileImportResult => _filmProfileWorkspace.Snapshot.ImportResult.State != ScanFilmProfileImportResultState.None;

    public Visibility FilmProfileImportResultReviewVisibility => HasPendingFilmProfileImportResult
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility FilmProfileWorkbenchContentVisibility => HasPendingFilmProfileImportResult
        ? Visibility.Collapsed
        : Visibility.Visible;

    public Visibility StagedFilmProfileImportReviewVisibility => FilmProfileImportResultReviewVisibility;

    public InfoBarSeverity StagedFilmProfileImportSeverity => _filmProfileWorkspace.Snapshot.ImportResult.State == ScanFilmProfileImportResultState.Error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;

    public string StagedFilmProfileDirtyReplacementWarningText => HasStagedFilmProfileImport && HasUnsavedProfileChanges
        ? "ScanDebug_FilmProfileWorkbenchStagedImportDirtyWarning".GetLocalized()
        : string.Empty;

    public Visibility StagedFilmProfileDirtyReplacementWarningVisibility => string.IsNullOrWhiteSpace(StagedFilmProfileDirtyReplacementWarningText)
        ? Visibility.Collapsed
        : Visibility.Visible;

    public string StagedFilmProfileImportValidationSummary => StagedFilmProfileImportValidationIssues.Count == 0
        ? "ScanDebug_FilmProfileWorkbenchValidationValid".GetLocalized()
        : FormatFilmProfileValidationIssues(StagedFilmProfileImportValidationIssues);

    public string StagedFilmProfileImportValidationHeadline => FormatFilmProfileValidationCount(StagedFilmProfileImportValidationIssues.Count);

    public string StagedFilmProfileImportValidationIssueCountText => StagedFilmProfileImportValidationHeadline;

    public IReadOnlyList<ScanFilmProfileValidationIssueDisplay> StagedFilmProfileImportValidationIssueDisplays => BuildFilmProfileValidationIssueDisplays(
        ScanFilmProfileIssueSource.ImportReview,
        StagedFilmProfileImportValidationIssues);

    public bool IsStagedFilmProfileImportValid => new ScanFilmProfileValidationResult(StagedFilmProfileImportValidationIssues).IsValid;

    public bool CanApplyStagedFilmProfileImport => CanApplyStagedFilmProfileImportCommand();

    [ObservableProperty]
    public partial string SelectedRoiSelection { get; set; }

    [ObservableProperty]
    public partial string SelectedAdcRoiSelection { get; set; }

    [ObservableProperty]
    public partial string SelectedFocusRoiSelection { get; set; }

    [ObservableProperty]
    public partial bool IsBwActiveRoiOverlayVisible { get; set; }

    [ObservableProperty]
    public partial bool IsBwShieldRoiOverlayVisible { get; set; }

    [ObservableProperty]
    public partial bool IsFocusOverallRoiOverlayVisible { get; set; }

    [ObservableProperty]
    public partial bool IsFocusLeftRoiOverlayVisible { get; set; }

    [ObservableProperty]
    public partial bool IsFocusRightRoiOverlayVisible { get; set; }

    [ObservableProperty]
    public partial bool IsImageReferenceOverlayVisible { get; set; }

    [ObservableProperty]
    public partial bool IsAllRoiLabelsVisible { get; set; }

    [ObservableProperty]
    public partial bool IsRoiEditModeEnabled { get; set; }

    [ObservableProperty]
    public partial string RoiStatusText { get; set; }

    public string BwActiveRoiRangeText => FormatCurrentBwRoiRange(_roiSettings.EffectiveRange);

    public string BwShieldRoiRangeText => FormatCurrentBwRoiRange(_roiSettings.ShieldRange);

    public string FocusRoiSummaryText
    {
        get
        {
            if (_selectedCalibrationChannelLoad is { } load
                && IsCurrentCalibrationChannel(load.Role)
                && (!load.Completion.IsCompletedSuccessfully || !load.Completion.Result))
                return GetUnavailableRoiStatusText();

            var range = SelectedFocusRoiSelection switch
            {
                RoiSelectionFocusLeft => _roiSettings.FocusLeftRange,
                RoiSelectionFocusRight => _roiSettings.FocusRightRange,
                _ => _roiSettings.FocusOverallRange
            };
            return "ScanDebug_Runtime_RoiStatus".GetLocalizedFormatOrFallback("Selected focus ROI: {0}, {1}–{2} ({3} px); edit mode: {4}",
                GetRoiSelectionDisplayName(SelectedFocusRoiSelection), range.Start, range.EndInclusive, range.Width,
                IsRoiEditModeEnabled ? "ScanDebug_Runtime_RoiEditModeOn".GetLocalized() : "ScanDebug_Runtime_RoiEditModeOff".GetLocalized());
        }
    }

    private string FormatCurrentBwRoiRange(ScanColumnRange range)
        => _selectedCalibrationChannelLoad is { } load
            && IsCurrentCalibrationChannel(load.Role)
            && (!load.Completion.IsCompletedSuccessfully || !load.Completion.Result)
                ? GetUnavailableRoiStatusText()
                : FormatBwRoiRange(range);

    private string GetUnavailableRoiStatusText()
        => _selectedCalibrationChannelLoad?.Completion.IsCompleted == true
            ? "ScanDebug_BwRoiUnavailable".GetLocalized()
            : "ScanDebug_BwRoiUnknown".GetLocalizedOrFallback("Loading channel ROI…");

    private static string FormatBwRoiRange(ScanColumnRange range)
        => range.Width > 0
            ? "ScanDebug_BwRoiRange".GetLocalizedFormatOrFallback("{0}–{1} · {2}\u00a0px", range.Start, range.EndInclusive, range.Width)
            : "ScanDebug_BwRoiInvalidRange".GetLocalizedFormatOrFallback("{0}–{1} (invalid range)", range.Start, range.EndInclusive);

    [ObservableProperty]
    public partial string RoiStartInput { get; set; }

    [ObservableProperty]
    public partial string RoiEndInput { get; set; }

    [ObservableProperty]
    public partial string RoiInputStatusText { get; set; }

    public string AdcRoiStartInput
    {
        get => GetRoiNumericDraft(SelectedAdcRoiSelection)?.Start ?? string.Empty;
        set => SetRoiNumericDraft(SelectedAdcRoiSelection, value, true);
    }

    public string AdcRoiEndInput
    {
        get => GetRoiNumericDraft(SelectedAdcRoiSelection)?.End ?? string.Empty;
        set => SetRoiNumericDraft(SelectedAdcRoiSelection, value, false);
    }

    public string FocusRoiStartInput
    {
        get => GetRoiNumericDraft(SelectedFocusRoiSelection)?.Start ?? string.Empty;
        set => SetRoiNumericDraft(SelectedFocusRoiSelection, value, true);
    }

    public string FocusRoiEndInput
    {
        get => GetRoiNumericDraft(SelectedFocusRoiSelection)?.End ?? string.Empty;
        set => SetRoiNumericDraft(SelectedFocusRoiSelection, value, false);
    }

    public string AdcRoiTargetText => FormatRoiNumericTarget(SelectedAdcRoiSelection);
    public string FocusRoiTargetText => FormatRoiNumericTarget(SelectedFocusRoiSelection);
    public string AdcRoiInputStatusText => FormatRoiNumericStatus(SelectedAdcRoiSelection);
    public string FocusRoiInputStatusText => FormatRoiNumericStatus(SelectedFocusRoiSelection);
    public string? PendingFocusRoiSelection => FocusRoiSelectionLabels.FirstOrDefault(HasUnappliedRoiInput);
    public Visibility PendingFocusRoiVisibility => PendingFocusRoiSelection is null ? Visibility.Collapsed : Visibility.Visible;
    public string PendingFocusRoiText => PendingFocusRoiSelection is { } selection
        ? "ScanDebug_PendingFocusRoi".GetLocalizedFormat(GetRoiSelectionDisplayName(selection))
        : string.Empty;
    private bool IsFocusRoiDraftCurrent =>
        GetRoiNumericDraft(SelectedFocusRoiSelection) is { } draft
        && draft.AppliedRange == GetRoiRange(_roiSettings, SelectedFocusRoiSelection);
    public Visibility FocusRoiStatusVisibility => IsFocusRoiDraftCurrent ? Visibility.Collapsed : Visibility.Visible;
    public bool CanApplyFocusRoiInput => HasUnappliedRoiInput(SelectedFocusRoiSelection)
        && IsFocusRoiDraftCurrent && FocusRoiValidationIssues.Count == 0;
    public bool CanRevertFocusRoiInput => HasUnappliedRoiInput(SelectedFocusRoiSelection);

    [ObservableProperty]
    public partial int RoiOverlayVersion { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportDngCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportDngCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsOutputOperationRunning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectDevicesCommand))]
    public partial bool IsDevicesPresent { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsConnecting { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    public string CurrentDiagnosticText => StatusText;

    public ReadOnlyObservableCollection<ScanDebugOperationNotice> OperationNotices { get; }

    public string RunActivityText
    {
        get
        {
            if (IsRunning && _scanCts?.IsCancellationRequested == true)
                return "ScanDebug_Runtime_StatusStopRequested".GetLocalized();
            if (IsRunning)
                return _runWorkflowProgress is { } progress
                    ? "ScanDebug_RunActivityWorkflowProgress".GetLocalizedFormatOrFallback("Scanning · pass {0}/{1} · {2}",
                        progress.CurrentPass, progress.TotalPasses, ScanRuntimeMessageLocalizer.LocalizeScanWorkflowStage(progress.Stage))
                    : "ScanDebug_DisabledReasonScanRunning".GetLocalized();
            if (IsAutoFocusing)
                return "ScanDebug_RunActivityAutoFocus".GetLocalizedOrFallback("Auto focusing");
            if (IsManualFocusing)
                return "ScanDebug_RunActivityManualFocus".GetLocalizedOrFallback("Manual focusing");
            if (IsAutoCalibrating)
                return "ScanDebug_RunActivityAutoCalibration".GetLocalizedOrFallback("Auto calibrating");
            if (IsApplyingParameters)
                return "ScanDebug_RunActivityApplyingParameters".GetLocalizedOrFallback("Applying channel parameters");
            if (IsApplyingDeviceClock)
                return "ScanDebug_RunActivityApplyingDeviceClock".GetLocalizedOrFallback("Applying device clock");
            if (IsApplyingIllumination)
                return "ScanDebug_RunActivityApplyingIllumination".GetLocalizedOrFallback("Applying illumination");
            if (IsApplyingMotion)
                return "ScanDebug_RunActivityApplyingMotion".GetLocalizedOrFallback("Applying motion settings");
            if (IsUpdatingFocusMapping)
                return "ScanDebug_RunActivityUpdatingFocusMapping".GetLocalizedOrFallback("Updating focus mapping");
            if (IsOutputOperationRunning)
                return "ScanDebug_RunActivityOutputOperation".GetLocalizedOrFallback("Processing output");
            if (IsFilmProfileOperationRunning)
                return "ScanDebug_RunActivityFilmProfileOperation".GetLocalizedOrFallback("Working with film profile");
            if (IsCalibrationRepositoryOperationRunning)
                return "ScanDebug_RunActivityCalibrationRepositoryOperation".GetLocalizedOrFallback("Saving calibration profile");
            return string.Empty;
        }
    }

    public string OperationFeedbackActionText => _operationNotices.Count > 0
        ? "ScanDebug_OperationFeedbackWithCount".GetLocalizedFormatOrFallback("Pending · {0}", _operationNotices.Count)
        : string.Empty;

    private ScanDebugOperationNotice? LatestRuntimeOperationNotice => _operationNotices.LastOrDefault(
        notice => !string.Equals(notice.Target, "FilmProfile", StringComparison.Ordinal));

    public string RunPresentationText => LatestRuntimeOperationNotice is { } notice
        ? notice.Message
        : !string.IsNullOrEmpty(RunActivityText)
            ? RunActivityText
            : IsConnecting
                ? "ScanDebug_Runtime_DeviceStateConnecting".GetLocalized()
                : !IsConnected
                    ? DeviceStateText
                    : CanStartScan()
                        ? "ScanDebug_DisabledReasonReady".GetLocalized()
                        : BuildStartDisabledReason();

    public string RunContextText
    {
        get
        {
            var activity = RunActivityText;
            var hasNotice = LatestRuntimeOperationNotice is not null;
            if (!hasNotice && activity.Length == 0)
                return string.Empty;

            var device = !IsConnected && !IsConnecting ? DeviceStateText : string.Empty;
            return hasNotice && activity.Length > 0
                ? device.Length > 0 ? $"{activity} · {device}" : activity
                : device;
        }
    }

    public string ObservationFooterText => ObservationFrame is { Width: > 0, Height: > 0 } frame
        ? VisibleObservationEvidence is { } capture
            ? $"{frame.Width} × {frame.Height} · {GetCaptureRoleText(capture.IsComposite ? capture.Stage : GetCalibrationChannelDisplayName(capture.Role), capture.IlluminationUncontrolled)}"
            : $"{frame.Width} × {frame.Height}"
        : string.Empty;

    public Visibility ObservationFooterVisibility => ObservationFrame is { Width: > 0, Height: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    private void ReportOperationFailure(string target, string message)
    {
        _logger.TryLog(PrismLogLevel.Error, $"ScanDebug.{target}", message);
        if (_operationNotices.Any(notice => notice.Target == target && notice.Message == message))
            return;

        _operationNotices.Add(new ScanDebugOperationNotice(Guid.NewGuid(), message, InfoBarSeverity.Error, target, AcknowledgeOperationNoticeCommand));
        OnPropertyChanged(nameof(RunPresentationText));
        OnPropertyChanged(nameof(RunContextText));
        NotifyWorkbenchRuntimeStatusChanged();
        OnPropertyChanged(nameof(OperationFeedbackActionText));
    }

    [RelayCommand]
    private void AcknowledgeOperationNotice(Guid id)
    {
        var notice = _operationNotices.FirstOrDefault(item => item.Id == id);
        if (notice is null)
            return;

        _operationNotices.Remove(notice);
        OnPropertyChanged(nameof(RunPresentationText));
        OnPropertyChanged(nameof(RunContextText));
        NotifyWorkbenchRuntimeStatusChanged();
        OnPropertyChanged(nameof(OperationFeedbackActionText));
    }

    [ObservableProperty]
    public partial string DngAlignmentWarningMessage { get; set; }

    [ObservableProperty]
    public partial Visibility DngAlignmentWarningVisibility { get; set; } = Visibility.Collapsed;

    public string DeviceStateText => IsConnecting
        ? "ScanDebug_Runtime_DeviceStateConnecting".GetLocalized()
        : IsConnected
            ? "ScanDebug_Runtime_DeviceStateConnected".GetLocalized()
            : IsDevicesPresent
                ? "ScanDebug_Runtime_DeviceStateDetected".GetLocalized()
                : "ScanDebug_Runtime_DeviceStateWaiting".GetLocalized();

    public string FilmProfileDeviceStatusText => IsConnected
        ? "ScanDebug_FilmProfileWorkbenchDeviceConnected".GetLocalized()
        : "ScanDebug_FilmProfileWorkbenchDeviceDisconnected".GetLocalized();

    public string FilmProfileHardwareUnavailableReasonText => IsConnected
        ? string.Empty
        : "ScanDebug_DisabledReasonConnectDevice".GetLocalized();

    [ObservableProperty]
    public partial bool IsScanReadProgressVisible { get; set; }

    [ObservableProperty]
    public partial Visibility ScanReadProgressVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial double ScanReadProgressValue { get; set; }

    [ObservableProperty]
    public partial double ScanReadProgressMaximum { get; set; } = 1;

    partial void OnIsScanReadProgressVisibleChanged(bool value)
        => ScanReadProgressVisibility = value ? Visibility.Visible : Visibility.Collapsed;

    partial void OnStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(CurrentDiagnosticText));
    }

    partial void OnPendingCalibrationResultChanged(PendingCalibrationResult? value)
    {
        if (value is { State: PendingCalibrationResultState.Failed, Failure: { } failure })
            ReportOperationFailure("Calibration", failure.Detail);
        AcceptPendingCalibrationCommand.NotifyCanExecuteChanged();
        AcceptAndSavePendingCalibrationCommand.NotifyCanExecuteChanged();
        RestorePendingCalibrationCommand.NotifyCanExecuteChanged();
        CancelPendingCalibrationCommand.NotifyCanExecuteChanged();
        NotifyManualReferenceAvailabilityChanged();
        NotifyCalibrationGuideChanged();
    }

    partial void OnPreviewFrameChanged(ScanPreviewFrame? value)
    {
        NotifyObservationChanged();
        InvalidateColumnSampleCache();
        NotifyColumnSampleAvailabilityChanged();
        NotifyPreviewStatePropertiesChanged();
        NotifyManualReferenceAvailabilityChanged();
    }

    partial void OnMotor1StatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(Motor1DisplayStatusText));
    }

    partial void OnMotor2StatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(Motor2DisplayStatusText));
    }

    partial void OnMotor3StatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(Motor3DisplayStatusText));
    }

    partial void OnAutofocusSummaryTextChanged(string value)
    {
        OnPropertyChanged(nameof(AutofocusDisplayStatusText));
    }

    [ObservableProperty]
    public partial ScanPreviewFrame? PreviewFrame { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsApplyingParameters { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsApplyingDeviceClock { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsAutoCalibrating { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsAutoFocusing { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsManualFocusing { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsApplyingIllumination { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisconnectDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyParametersCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoFocusCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIlluminationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshMotionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopMotorCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyMotorConfigCommand))]
    public partial bool IsApplyingMotion { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestLeftFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestRightFocusMappingCommand))]
    public partial bool IsUpdatingFocusMapping { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveChannelProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearChannelProfileCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveColumnSampleAsBlackLevelCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveColumnSampleAsWhiteLevelCommand))]
    public partial bool IsCalibrationRepositoryOperationRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalibrationStartVisibility))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationCandidateReviewVisibility))]
    [NotifyCanExecuteChangedFor(nameof(AutoBlackAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoWhiteAdjustCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoCalibrateCommand))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationSelectedChannelText))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationAdcDifferenceText))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationBlackDeviationText))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationSaturationText))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationNoiseText))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationValidationText))]
    [NotifyPropertyChangedFor(nameof(PendingCalibrationValidationIssuesText))]
    public partial PendingCalibrationResult? PendingCalibrationResult { get; set; }

    private bool IsCalibrationAwaitingReview => PendingCalibrationResult is { State: PendingCalibrationResultState.Pending };
    public Visibility CalibrationStartVisibility => IsCalibrationAwaitingReview ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PendingCalibrationCandidateReviewVisibility => IsCalibrationAwaitingReview
        ? Visibility.Visible
        : Visibility.Collapsed;

    public string PendingCalibrationSelectedChannelText => PendingCalibrationResult is { State: PendingCalibrationResultState.Pending } pending
        ? GetCalibrationChannelDisplayName(pending.SelectedChannel)
        : string.Empty;

    public string PendingCalibrationAdcDifferenceText => FormatPendingCalibrationMetric(
        PendingCalibrationResult?.BeforeMetrics.AdcOutputDifferencePercent,
        PendingCalibrationResult?.AfterMetrics.AdcOutputDifferencePercent,
        "%");

    public string PendingCalibrationBlackDeviationText => FormatPendingCalibrationMetric(
        PendingCalibrationResult?.BeforeMetrics.BlackLevelDeviation,
        PendingCalibrationResult?.AfterMetrics.BlackLevelDeviation,
        string.Empty);

    public string PendingCalibrationSaturationText => FormatPendingCalibrationMetric(
        PendingCalibrationResult?.BeforeMetrics.SaturatedPixelPercent,
        PendingCalibrationResult?.AfterMetrics.SaturatedPixelPercent,
        "%");

    public string PendingCalibrationNoiseText => FormatPendingCalibrationMetric(
        PendingCalibrationResult?.BeforeMetrics.NoiseStandardDeviation,
        PendingCalibrationResult?.AfterMetrics.NoiseStandardDeviation,
        string.Empty);

    public string PendingCalibrationValidationText => PendingCalibrationResult is { State: PendingCalibrationResultState.Pending } pending
        ? pending.Validation.IsValid
            ? pending.Validation.Issues.Count == 0
                ? "ScanDebug_Runtime_PendingCalibrationValidationValid".GetLocalized()
                : "ScanDebug_Runtime_PendingCalibrationValidationWarning".GetLocalized()
            : "ScanDebug_Runtime_PendingCalibrationValidationInvalid".GetLocalized()
        : string.Empty;

    public string PendingCalibrationValidationIssuesText => PendingCalibrationResult is
        { State: PendingCalibrationResultState.Pending, Validation.Issues.Count: > 0 } pending
        ? "ScanDebug_Runtime_PendingCalibrationValidationIssues".GetLocalizedFormat(
            string.Join(Environment.NewLine, pending.Validation.Issues.Select(FormatPendingCalibrationValidationIssue)))
        : string.Empty;

    [ObservableProperty]
    public partial string ExposureTicks { get; set; }

    [ObservableProperty]
    public partial string ExposureMicroseconds { get; set; }

    [ObservableProperty]
    public partial string Adc1Offset { get; set; }

    [ObservableProperty]
    public partial string Adc1Gain { get; set; }

    [ObservableProperty]
    public partial string Adc2Offset { get; set; }

    [ObservableProperty]
    public partial string Adc2Gain { get; set; }

    [ObservableProperty]
    public partial string SysClockKhz { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyDeviceClockCommand))]
    public partial string SysClockMhz { get; set; }

    [ObservableProperty]
    public partial string SysClockMhzDisplay { get; set; }

    public string DeviceClockDisplay => !IsConnected
        ? "ScanDebug_Runtime_DeviceClockDisconnected".GetLocalizedOrFallback("Device clock: disconnected")
        : RequiresDeviceRead
            ? "ScanDebug_Runtime_DeviceClockReadRequired".GetLocalizedOrFallback("Device clock: read again to confirm")
            : _confirmedDeviceClockKhz is { } confirmedClock
                ? "ScanDebug_Runtime_DeviceClockFormat".GetLocalizedFormatOrFallback("Device clock: {0} MHz", (confirmedClock / 1000m).ToString("0.###", CultureInfo.InvariantCulture))
                : "ScanDebug_Runtime_DeviceClockUnknown".GetLocalizedOrFallback("Device clock: not read");

    public string ClockDraftStatusText => IsConnected
        && _deviceTimingState.StateKind == ScanDeviceClockStateKind.DeviceKnown
        && _confirmedDeviceClockKhz is { } confirmedClock
        && TryParseSysClockMhzText(SysClockMhz, out var draftClock)
        && confirmedClock == draftClock
            ? "ScanDebug_Runtime_ClockDraftApplied".GetLocalizedOrFallback("Configured value confirmed by device")
            : "ScanDebug_Runtime_ClockDraftNotApplied".GetLocalizedOrFallback("Configured value has not been applied to the device");

    public string ExposureInputRangeText
    {
        get
        {
            if (!TryParseSysClockMhzText(SysClockMhz, out var clockKhz))
                return "ScanDebug_Runtime_ExposureInputClockRequired".GetLocalizedOrFallback("Enter a valid clock to see the exposure range");

            // Round inward so both displayed endpoints are valid at the editor's microsecond precision.
            var minimum = Math.Ceiling(ScanTimingMath.ExposureTicksToMicroseconds(ScanDebugConstants.MinExposureTicks, clockKhz) * 1000d) / 1000d;
            var maximum = Math.Floor(ScanTimingMath.ExposureTicksToMicroseconds(ushort.MaxValue, clockKhz) * 1000d) / 1000d;
            return "ScanDebug_Runtime_ExposureInputRange".GetLocalizedFormatOrFallback("Exposure at this clock: {0}–{1} μs",
                minimum.ToString("0.###", CultureInfo.InvariantCulture), maximum.ToString("0.###", CultureInfo.InvariantCulture));
        }
    }

    public ScanDeviceTimingState DeviceTimingState => _deviceTimingState;

    public bool RequiresDeviceRead => _deviceTimingState.RequiresDeviceRead;

    [ObservableProperty]
    public partial string ExposureTimeDisplay { get; set; }

    [ObservableProperty]
    public partial string Adc1OffsetMvDisplay { get; set; }

    [ObservableProperty]
    public partial string Adc2OffsetMvDisplay { get; set; }

    [ObservableProperty]
    public partial string Adc1GainVvDisplay { get; set; }

    [ObservableProperty]
    public partial string Adc2GainVvDisplay { get; set; }

    [ObservableProperty]
    public partial string Led1Level { get; set; }

    [ObservableProperty]
    public partial string Led2Level { get; set; }

    [ObservableProperty]
    public partial string Led3Level { get; set; }

    [ObservableProperty]
    public partial string Led4Level { get; set; }

    [ObservableProperty]
    public partial bool IsLed1SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsLed2SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsLed3SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsLed4SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsLed1SyncEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsLed2SyncEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsLed3SyncEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsLed4SyncEnabled { get; set; }

    [ObservableProperty]
    public partial string Led1PulseClock { get; set; }

    [ObservableProperty]
    public partial string Led2PulseClock { get; set; }

    [ObservableProperty]
    public partial string Led3PulseClock { get; set; }

    [ObservableProperty]
    public partial string Led4PulseClock { get; set; }

    [ObservableProperty]
    public partial string RawLed1Level { get; set; }

    [ObservableProperty]
    public partial string RawLed2Level { get; set; }

    [ObservableProperty]
    public partial string RawLed3Level { get; set; }

    [ObservableProperty]
    public partial string RawLed4Level { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed1SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed2SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed3SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed4SteadyEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed1SyncEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed2SyncEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed3SyncEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsRawLed4SyncEnabled { get; set; }

    [ObservableProperty]
    public partial string RawLed1PulseClock { get; set; }

    [ObservableProperty]
    public partial string RawLed2PulseClock { get; set; }

    [ObservableProperty]
    public partial string RawLed3PulseClock { get; set; }

    [ObservableProperty]
    public partial string RawLed4PulseClock { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ScanIlluminationValidationIssue> RawIlluminationValidationIssues { get; set; } = Array.Empty<ScanIlluminationValidationIssue>();

    public ScanIlluminationState? DeviceIlluminationSnapshot => _deviceIlluminationSnapshot;

    // Only an explicit engineering write can arm the leave prompt. Reading a scanner
    // that already has lights on must not make Settings take ownership of them.
    [ObservableProperty]
    public partial bool HasPendingEngineeringIllumination { get; private set; }

    private int _engineeringIlluminationGeneration;

    public string DeviceLed1Level => _deviceIlluminationSnapshot?.Led1Level.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string DeviceLed2Level => _deviceIlluminationSnapshot?.Led2Level.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string DeviceLed3Level => _deviceIlluminationSnapshot?.Led3Level.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string DeviceLed4Level => _deviceIlluminationSnapshot?.Led4Level.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string DeviceLed1PulseClock => _deviceIlluminationSnapshot?.Led1PulseClock.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string DeviceLed2PulseClock => _deviceIlluminationSnapshot?.Led2PulseClock.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string DeviceLed3PulseClock => _deviceIlluminationSnapshot?.Led3PulseClock.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string DeviceLed4PulseClock => _deviceIlluminationSnapshot?.Led4PulseClock.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public bool IsDeviceLed1SteadyEnabled => (_deviceIlluminationSnapshot?.SteadyMask & 0x01) != 0;

    public bool IsDeviceLed2SteadyEnabled => (_deviceIlluminationSnapshot?.SteadyMask & 0x02) != 0;

    public bool IsDeviceLed3SteadyEnabled => (_deviceIlluminationSnapshot?.SteadyMask & 0x04) != 0;

    public bool IsDeviceLed4SteadyEnabled => (_deviceIlluminationSnapshot?.SteadyMask & 0x08) != 0;

    public bool IsDeviceLed1SyncEnabled => (_deviceIlluminationSnapshot?.SyncMask & 0x01) != 0;

    public bool IsDeviceLed2SyncEnabled => (_deviceIlluminationSnapshot?.SyncMask & 0x02) != 0;

    public bool IsDeviceLed3SyncEnabled => (_deviceIlluminationSnapshot?.SyncMask & 0x04) != 0;

    public bool IsDeviceLed4SyncEnabled => (_deviceIlluminationSnapshot?.SyncMask & 0x08) != 0;

    [ObservableProperty]
    public partial string SessionTestLedIndex { get; set; }

    [ObservableProperty]
    public partial string SessionTestLedLevel { get; set; }

    [ObservableProperty]
    public partial string SessionTestPulseClock { get; set; }

    [ObservableProperty]
    public partial string IlluminationSummaryText { get; set; }

    [ObservableProperty]
    public partial string MotionSummaryText { get; set; }

    [ObservableProperty]
    public partial string MotionStateReadRequiredText { get; set; }

    public bool IsMotionStateReadRequired => _motionRuntimeState.RequiresRead;

    public Visibility MotionStateReadRequiredVisibility => IsMotionStateReadRequired ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty]
    public partial string Motor1RoleText { get; set; }

    [ObservableProperty]
    public partial string Motor2RoleText { get; set; }

    [ObservableProperty]
    public partial string Motor3RoleText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Motor1MovePreviewText))]
    public partial string Motor1MoveSummaryText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Motor2MovePreviewText))]
    public partial string Motor2MoveSummaryText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Motor3MovePreviewText))]
    public partial string Motor3MoveSummaryText { get; set; }

    public string Motor1MovePreviewText => BuildMotorMoveSummary(0, Motor1RoleText, includeDetails: false);
    public string Motor2MovePreviewText => BuildMotorMoveSummary(1, Motor2RoleText, includeDetails: false);
    public string Motor3MovePreviewText => BuildMotorMoveSummary(2, Motor3RoleText, includeDetails: false);

    [ObservableProperty]
    public partial string Motor1ApplyConfigEffectText { get; set; }

    [ObservableProperty]
    public partial string Motor2ApplyConfigEffectText { get; set; }

    [ObservableProperty]
    public partial string Motor3ApplyConfigEffectText { get; set; }

    [ObservableProperty]
    public partial string Motor1StatusText { get; set; }

    [ObservableProperty]
    public partial string Motor2StatusText { get; set; }

    [ObservableProperty]
    public partial string Motor3StatusText { get; set; }

    [ObservableProperty]
    public partial string Motor1MoveDirection { get; set; }

    [ObservableProperty]
    public partial string Motor2MoveDirection { get; set; }

    [ObservableProperty]
    public partial string Motor3MoveDirection { get; set; }

    [ObservableProperty]
    public partial string Motor1MoveValue { get; set; }

    [ObservableProperty]
    public partial string Motor2MoveValue { get; set; }

    [ObservableProperty]
    public partial string Motor3MoveValue { get; set; }

    [ObservableProperty]
    public partial string Motor1MoveUnit { get; set; }

    [ObservableProperty]
    public partial string Motor2MoveUnit { get; set; }

    [ObservableProperty]
    public partial string Motor3MoveUnit { get; set; }

    [ObservableProperty]
    public partial string Motor1SpeedValue { get; set; }

    [ObservableProperty]
    public partial string Motor2SpeedValue { get; set; }

    [ObservableProperty]
    public partial string Motor3SpeedValue { get; set; }

    [ObservableProperty]
    public partial string Motor1SpeedUnit { get; set; }

    [ObservableProperty]
    public partial string Motor2SpeedUnit { get; set; }

    [ObservableProperty]
    public partial string Motor3SpeedUnit { get; set; }

    [ObservableProperty]
    public partial string Motor1MoveSteps { get; set; }

    [ObservableProperty]
    public partial string Motor2MoveSteps { get; set; }

    [ObservableProperty]
    public partial string Motor3MoveSteps { get; set; }

    [ObservableProperty]
    public partial string Motor1IntervalNs { get; set; }

    [ObservableProperty]
    public partial string Motor2IntervalNs { get; set; }

    [ObservableProperty]
    public partial string Motor3IntervalNs { get; set; }

    [ObservableProperty]
    public partial string AutofocusSampleRows { get; set; }

    [ObservableProperty]
    public partial string AutofocusTiltProbeSteps { get; set; }

    [ObservableProperty]
    public partial string AutofocusZProbeSteps { get; set; }

    [ObservableProperty]
    public partial string AutofocusMotorIntervalUs { get; set; }

    [ObservableProperty]
    public partial string AutofocusMaxTiltIterations { get; set; }

    [ObservableProperty]
    public partial string AutofocusMaxZIterations { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomAutofocusPresetSelected))]
    [NotifyPropertyChangedFor(nameof(SelectedAutofocusPresetKey))]
    [NotifyPropertyChangedFor(nameof(SelectedAutofocusPresetDisplayName))]
    public partial ScanAutofocusPresetKind SelectedAutofocusPreset { get; set; }

    public string SelectedAutofocusPresetKey
    {
        get => SelectedAutofocusPreset.ToString();
        set
        {
            if (Enum.TryParse<ScanAutofocusPresetKind>(value, out var preset))
                SelectedAutofocusPreset = preset;
        }
    }

    public string SelectedAutofocusPresetDisplayName
    {
        get => ScanSelectorDisplayNameConverter.GetAutofocusPresetDisplayName(SelectedAutofocusPreset);
        set
        {
            for (var index = 0; index < AutofocusPresetOptions.Count; index++)
            {
                if (string.Equals(value, AutofocusPresetOptions[index], StringComparison.Ordinal))
                {
                    SelectedAutofocusPreset = AutofocusPresetKinds[index];
                    return;
                }
            }
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestLeftFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestRightFocusMappingCommand))]
    public partial string FocusMappingLeftMotor { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestLeftFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestRightFocusMappingCommand))]
    public partial string FocusMappingRightMotor { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestLeftFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestRightFocusMappingCommand))]
    public partial string FocusMappingZPositiveDirection { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestLeftFocusMappingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestRightFocusMappingCommand))]
    public partial string FocusMappingTiltPositiveDirection { get; set; }

    [ObservableProperty]
    public partial string ManualFocusDistanceMm { get; set; }

    [ObservableProperty]
    public partial string AutofocusSummaryText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutofocusBoundsErrorVisibility))]
    public partial string AutofocusBoundsText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutofocusResolvedBoundsVisibility))]
    public partial string AutofocusResolutionLimitsText { get; set; }

    [ObservableProperty]
    public partial string AutofocusEstimatedCapturesText { get; set; }

    [ObservableProperty]
    public partial string AutofocusCumulativeTravelText { get; set; }

    [ObservableProperty]
    public partial string AutofocusEstimatedDurationText { get; set; }

    [ObservableProperty]
    public partial string FocusMappingStatusText { get; set; }

    [ObservableProperty]
    public partial Visibility FocusMappingValidationVisibility { get; set; } = Visibility.Collapsed;

    public bool IsCustomAutofocusPresetSelected => SelectedAutofocusPreset == ScanAutofocusPresetKind.Custom;

    public bool CanSaveFocusMappingAction => CanSaveFocusMapping();

    public bool CanTestFocusMappingAction => CanTestFocusMapping();

    public string Adc1OffsetLimitText => BuildBoundedLimitText(Adc1Offset, CalibrationOffsetMin, CalibrationOffsetMax, "ADC1 offset");

    public string Adc2OffsetLimitText => BuildBoundedLimitText(Adc2Offset, CalibrationOffsetMin, CalibrationOffsetMax, "ADC2 offset");

    public string Adc1GainLimitText => BuildBoundedLimitText(Adc1Gain, CalibrationGainMin, CalibrationGainMax, "ADC1 gain");

    public string Adc2GainLimitText => BuildBoundedLimitText(Adc2Gain, CalibrationGainMin, CalibrationGainMax, "ADC2 gain");

    public string AutofocusSampleRowsLimitText => BuildBoundedLimitText(AutofocusSampleRows, AutofocusRowsMin, _session.SingleTransferMaxRows, "Sample rows");

    public Visibility AutofocusSampleRowsLimitVisibility
        => int.TryParse(AutofocusSampleRows, out var rows) && rows >= AutofocusRowsMin && rows <= _session.SingleTransferMaxRows
            ? Visibility.Collapsed : Visibility.Visible;

    public string AutofocusTiltProbeStepsLimitText => BuildPositiveDistanceLimitText(AutofocusTiltProbeSteps, "Tilt probe distance");

    public Visibility AutofocusTiltProbeStepsLimitVisibility => ValidAutofocusDistance(AutofocusTiltProbeSteps)
        ? Visibility.Collapsed : Visibility.Visible;

    public string AutofocusZProbeStepsLimitText => BuildPositiveDistanceLimitText(AutofocusZProbeSteps, "Z probe distance");

    public Visibility AutofocusZProbeStepsLimitVisibility => ValidAutofocusDistance(AutofocusZProbeSteps)
        ? Visibility.Collapsed : Visibility.Visible;

    public string AutofocusMaxTiltIterationsLimitText => "ScanDebug_Runtime_AutofocusMaxTiltIterationsLimit".GetLocalized();

    public Visibility AutofocusMaxTiltIterationsLimitVisibility
        => int.TryParse(AutofocusMaxTiltIterations, out var iterations) && iterations > 0
            ? Visibility.Collapsed : Visibility.Visible;

    public string AutofocusMaxZIterationsLimitText => "ScanDebug_Runtime_AutofocusMaxZIterationsLimit".GetLocalized();

    public Visibility AutofocusMaxZIterationsLimitVisibility
        => int.TryParse(AutofocusMaxZIterations, out var iterations) && iterations > 0
            ? Visibility.Collapsed : Visibility.Visible;

    public string AutofocusInputLimitsText => "ScanDebug_Runtime_AutofocusInputLimits".GetLocalizedFormat(
        _session.SingleTransferMaxRows,
        AutofocusDistanceMinMm.ToString("0.###", CultureInfo.InvariantCulture),
        ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));

    public Visibility AutofocusResolvedBoundsVisibility => string.IsNullOrEmpty(AutofocusResolutionLimitsText)
        ? Visibility.Collapsed : Visibility.Visible;

    public Visibility AutofocusBoundsErrorVisibility => string.IsNullOrEmpty(AutofocusBoundsText)
        ? Visibility.Collapsed : Visibility.Visible;

    public string ManualFocusDistanceLimitText
    {
        get
        {
            if (double.TryParse(ManualFocusDistanceMm, NumberStyles.Float, CultureInfo.InvariantCulture, out var distanceMm))
            {
                if (!double.IsFinite(distanceMm))
                    return "ScanDebug_Runtime_ErrorManualFocusDistancePositive".GetLocalized();
                if (distanceMm > ManualFocusMaximumDistanceMm)
                    return "ScanDebug_Runtime_ErrorManualFocusDistanceMaximum".GetLocalizedFormat(
                        ManualFocusMaximumDistanceMm.ToString("0.0", CultureInfo.InvariantCulture));
            }

            return BuildPositiveDistanceLimitText(ManualFocusDistanceMm, "Manual focus distance");
        }
    }

    public Visibility ManualFocusDistanceLimitVisibility
        => !double.TryParse(ManualFocusDistanceMm, NumberStyles.Float, CultureInfo.InvariantCulture, out var distanceMm)
            || !double.IsFinite(distanceMm)
            || distanceMm < AutofocusDistanceMinMm
            || distanceMm > ManualFocusMaximumDistanceMm
            ? Visibility.Visible : Visibility.Collapsed;

    public string AutofocusMotorIntervalLimitText => "ScanDebug_Runtime_ErrorAutofocusIntervalMinimum".GetLocalizedFormat(
        ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));

    public Visibility AutofocusMotorIntervalLimitVisibility
        => ScanMotorIntervalText.TryParseMicroseconds(AutofocusMotorIntervalUs, out var intervalNs)
            && intervalNs >= ScanDebugConstants.MotionMinIntervalNs
            ? Visibility.Collapsed : Visibility.Visible;

    public Brush Adc1OffsetLimitBrush => BuildBoundedLimitBrush(Adc1Offset, CalibrationOffsetMin, CalibrationOffsetMax);

    public Brush Adc2OffsetLimitBrush => BuildBoundedLimitBrush(Adc2Offset, CalibrationOffsetMin, CalibrationOffsetMax);

    public Brush Adc1GainLimitBrush => BuildBoundedLimitBrush(Adc1Gain, CalibrationGainMin, CalibrationGainMax);

    public Brush Adc2GainLimitBrush => BuildBoundedLimitBrush(Adc2Gain, CalibrationGainMin, CalibrationGainMax);

    public Brush AutofocusSampleRowsLimitBrush => BuildBoundedLimitBrush(AutofocusSampleRows, AutofocusRowsMin, _session.SingleTransferMaxRows);

    public Brush AutofocusTiltProbeStepsLimitBrush => BuildPositiveDistanceLimitBrush(AutofocusTiltProbeSteps);

    public Brush AutofocusZProbeStepsLimitBrush => BuildPositiveDistanceLimitBrush(AutofocusZProbeSteps);

    public Brush ManualFocusDistanceLimitBrush => ManualFocusDistanceLimitVisibility == Visibility.Visible
        ? LimitBlockAlertBrush.Value : LimitBlockNormalBrush.Value;

    public Brush AutofocusMotorIntervalLimitBrush => BuildLowerBoundLimitBrush(AutofocusMotorIntervalUs, ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));

    public Brush Adc1OffsetLimitTextBrush => BuildBoundedLimitTextBrush(Adc1Offset, CalibrationOffsetMin, CalibrationOffsetMax);

    public Brush Adc2OffsetLimitTextBrush => BuildBoundedLimitTextBrush(Adc2Offset, CalibrationOffsetMin, CalibrationOffsetMax);

    public Brush Adc1GainLimitTextBrush => BuildBoundedLimitTextBrush(Adc1Gain, CalibrationGainMin, CalibrationGainMax);

    public Brush Adc2GainLimitTextBrush => BuildBoundedLimitTextBrush(Adc2Gain, CalibrationGainMin, CalibrationGainMax);

    public Brush AutofocusSampleRowsLimitTextBrush => BuildBoundedLimitTextBrush(AutofocusSampleRows, AutofocusRowsMin, _session.SingleTransferMaxRows);

    public Brush AutofocusTiltProbeStepsLimitTextBrush => BuildPositiveDistanceLimitTextBrush(AutofocusTiltProbeSteps);

    public Brush AutofocusZProbeStepsLimitTextBrush => BuildPositiveDistanceLimitTextBrush(AutofocusZProbeSteps);

    public Brush ManualFocusDistanceLimitTextBrush => ManualFocusDistanceLimitVisibility == Visibility.Visible
        ? LimitBlockAlertTextBrush.Value : LimitBlockNormalTextBrush.Value;

    public Brush AutofocusMotorIntervalLimitTextBrush => BuildLowerBoundLimitTextBrush(AutofocusMotorIntervalUs, ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));

    public event EventHandler<ScanCalibrationPromptRequest>? CalibrationPromptRequested;

    public event EventHandler<ScanFilmProfileDiscardConfirmationRequest>? FilmProfileDiscardConfirmationRequested;

    public event EventHandler<ScanNoticeRequest>? NoticeRequested;

    public event EventHandler? CalibrationSectionRequested;

    public event EventHandler? FilmProfileValidationReviewRequested;

    public event Action<ScanFilmProfileIssueNavigationRequest>? CurrentFilmProfileIssueNavigationRequested;

    public ScanDebugViewModel(IScanSessionService session, IScanParameterService parameters, IScanImageDecoder imageDecoder, IScanPreviewPresenter previewPresenter, IScanChannelImageService channelImages, IScanAutoCalibrationService autoCalibration, IScanAutoFocusService autoFocus, IScanIlluminationService illumination, IScanTransferSettingsService transferSettings, IScanWorkflowService workflow, IScanDeviceSettingsService deviceSettings, IScanCalibrationProfileRepository calibrationProfiles, IScanFilmProfileWorkspace filmProfileWorkspace, IScanFilmProfileFileCoordinator filmProfileFiles, IPrismLogger logger, IScanDebugSessionCoordinator sessionCoordinator, IUiDispatcher dispatcher, TimeProvider? operationTimeProvider = null)
    {
        var totalStopwatch = Stopwatch.StartNew();
        var stepStopwatch = Stopwatch.StartNew();
        _discoverySession = session;
        _session = session;
        _parameters = parameters;
        _imageDecoder = imageDecoder;
        _previewPresenter = previewPresenter;
        _channelImages = channelImages;
        _autoCalibration = autoCalibration;
        _autoFocus = autoFocus;
        _illumination = illumination;
        _transferSettings = transferSettings;
        _workflow = workflow;
        _deviceSettings = deviceSettings;
        _calibrationProfiles = calibrationProfiles;
        _filmProfileWorkspace = filmProfileWorkspace;
        _filmProfileFiles = filmProfileFiles;
        _logger = logger;
        _sessionCoordinator = sessionCoordinator;
        _sessionCoordinator.SnapshotChanged += OnSessionCoordinatorSnapshotChanged;
        _dispatcher = dispatcher;
        _operationTimeProvider = operationTimeProvider ?? TimeProvider.System;
        OperationNotices = new ReadOnlyObservableCollection<ScanDebugOperationNotice>(_operationNotices);
        _isSynchronizingFilmProfileWorkspace = true;
        _deviceSettingsInitializationTask = _deviceSettings.InitializeAsync();
        NavigationTimingLogger.Write($"ScanDebugViewModel.ctor dependencies={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        SelectedRows = "128";
        IsPreviewEnabled = true;
        IsAlternateMotorDirectionEnabled = true;
        SelectedCaptureMode = ScanDebugCaptureMode.Transport;
        IsScanLedAutoControlEnabled = true;
        IsWaterfallCompressedEnabled = true;
        IsGammaCorrectionEnabled = true;
        IsWhiteLevelPreviewEnabled = true;
        PreviewGamma = DefaultPreviewGamma.ToString("0.0");
        SelectedStartingDirection = DirectionOptions[0];
        SelectedScanMotor = MotorOptions[Math.Min(1, MotorOptions.Count - 1)];
        MotorDistancePerLineValue = string.Empty;
        MotorDistancePerLineUnit = MotorUnitMillimeters;
        MotorIntervalUs = FormatMotorIntervalInput(ScanDebugConstants.MotionDefaultIntervalNs);
        ComputedMotorSummaryText = "Scan_Runtime_ComputedMotorUnavailableUntilParametersLoaded".GetLocalized();
        SelectedCalibrationChannel = CalibrationChannelOptions[0];
        InitializeCalibrationChannelItems();
        IsScanRecipeColorManagementEnabled = true;
        ScanRecipeRedWavelengthNm = "680";
        ScanRecipeGreenWavelengthNm = "525";
        ScanRecipeBlueWavelengthNm = "450";
        ScanRecipeOutputGamma = "2.2";
        SelectedScanRecipeTargetWhitePointMode = nameof(ScanTargetWhitePointMode.D65);
        ScanRecipeManualWhitePointColorTemperatureK = "6504";
        SelectedProfileAlignmentMode = AlignmentModeOptions[0];
        SelectedProfileDngExportMode = DngExportModeOptions[0];
        SelectedDebugDngExportMode = DngExportModeOptions[0];
        CalibrationChannelStatusText = "ScanDebug_Runtime_CalibrationChannel_NoSavedProfileLoadedYet".GetLocalizedFormat(GetCalibrationChannelDisplayName(CalibrationChannelOptions[0]));
        FilmProfileName = string.Empty;
        SelectedAdcRoiSelection = AdcRoiSelectionOptions[0];
        SelectedFocusRoiSelection = FocusRoiSelectionOptions[0];
        SelectedRoiSelection = SelectedAdcRoiSelection;
        IsBwActiveRoiOverlayVisible = true;
        IsBwShieldRoiOverlayVisible = true;
        IsFocusOverallRoiOverlayVisible = true;
        IsFocusLeftRoiOverlayVisible = true;
        IsFocusRightRoiOverlayVisible = true;
        IsImageReferenceOverlayVisible = true;
        RoiStatusText = string.Empty;
        RoiStartInput = "0";
        RoiEndInput = "0";
        RoiInputStatusText = "ScanDebug_Runtime_RoiInputsSynchronized".GetLocalized();
        ColumnSampleStartInput = ScanDebugConstants.EffectivePixelStart.ToString(CultureInfo.InvariantCulture);
        ColumnSampleEndInput = ScanDebugConstants.EffectivePixelEnd.ToString(CultureInfo.InvariantCulture);
        ColumnSampleStatusText = "ScanDebug_Runtime_ColumnSampleUnavailable".GetLocalized();
        StatusText = "ScanDebug_Runtime_StatusWaitingForDevicesShort".GetLocalized();
        DngAlignmentWarningMessage = string.Empty;
        ExposureTicks = string.Empty;
        Adc1Offset = string.Empty;
        Adc1Gain = string.Empty;
        Adc2Offset = string.Empty;
        Adc2Gain = string.Empty;
        SysClockKhz = string.Empty;
        ExposureTimeDisplay = "ScanDebug_Runtime_ExposureTimeIdle".GetLocalized();
        Adc1OffsetMvDisplay = "ScanDebug_Runtime_OffsetAmplitudeIdle".GetLocalized();
        Adc2OffsetMvDisplay = "ScanDebug_Runtime_OffsetAmplitudeIdle".GetLocalized();
        Adc1GainVvDisplay = "ScanDebug_Runtime_GainIdle".GetLocalized();
        Adc2GainVvDisplay = "ScanDebug_Runtime_GainIdle".GetLocalized();
        SysClockMhzDisplay = LocalizeSysClockMhzDisplay("-");
        Led1Level = "0";
        Led2Level = "0";
        Led3Level = "0";
        Led4Level = "0";
        Led1PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        Led2PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        Led3PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        Led4PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        RawLed1Level = "0";
        RawLed2Level = "0";
        RawLed3Level = "0";
        RawLed4Level = "0";
        RawLed1PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        RawLed2PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        RawLed3PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        RawLed4PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        SessionTestLedIndex = "1";
        SessionTestLedLevel = "0";
        SessionTestPulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        NavigationTimingLogger.Write($"ScanDebugViewModel.ctor defaultProperties={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        RefreshActiveIlluminationChannels();
        NavigationTimingLogger.Write($"ScanDebugViewModel.ctor RefreshActiveIlluminationChannels={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        IlluminationSummaryText = "ScanDebug_Runtime_IlluminationSummaryIdle".GetLocalized();
        MotionSummaryText = "ScanDebug_Runtime_MotionSummaryIdle".GetLocalized();
        MotionStateReadRequiredText = string.Empty;
        Motor1RoleText = string.Empty;
        Motor2RoleText = string.Empty;
        Motor3RoleText = string.Empty;
        Motor1MoveSummaryText = string.Empty;
        Motor2MoveSummaryText = string.Empty;
        Motor3MoveSummaryText = string.Empty;
        Motor1ApplyConfigEffectText = string.Empty;
        Motor2ApplyConfigEffectText = string.Empty;
        Motor3ApplyConfigEffectText = string.Empty;
        Motor1StatusText = "ScanDebug_Runtime_MotorStatusIdle".GetLocalized();
        Motor2StatusText = "ScanDebug_Runtime_MotorStatusIdle".GetLocalized();
        Motor3StatusText = "ScanDebug_Runtime_MotorStatusIdle".GetLocalized();
        Motor1MoveDirection = MotorDirectionLabels[0];
        Motor2MoveDirection = MotorDirectionLabels[0];
        Motor3MoveDirection = MotorDirectionLabels[0];
        Motor1MoveValue = "200";
        Motor2MoveValue = "200";
        Motor3MoveValue = "200";
        Motor1MoveUnit = MotorUnitSteps;
        Motor2MoveUnit = MotorUnitSteps;
        Motor3MoveUnit = MotorUnitSteps;
        Motor1MoveSteps = "200";
        Motor2MoveSteps = "200";
        Motor3MoveSteps = "200";
        ApplyMotorSpeedFromIntervalNs(0, ScanDebugConstants.MotionDefaultIntervalNs);
        ApplyMotorSpeedFromIntervalNs(1, ScanDebugConstants.MotionDefaultIntervalNs);
        ApplyMotorSpeedFromIntervalNs(2, ScanDebugConstants.MotionDefaultIntervalNs);
        SelectedAutofocusPreset = ScanAutofocusPresetKind.Standard;
        ApplyAutofocusPresetToInputs(ScanAutofocusPresetCatalog.Get(ScanAutofocusPresetKind.Standard));
        ApplyFocusMappingInputs(_deviceSettings.DefaultSettings.FocusMotorMapping ?? new ScanFocusMotorMapping());
        ManualFocusDistanceMm = DefaultManualFocusDistanceMm.ToString("0.###", CultureInfo.InvariantCulture);
        AutofocusSummaryText = "ScanDebug_Runtime_AutofocusIdle".GetLocalized();
        FocusMappingStatusText = "ScanDebug_Runtime_FocusMappingDefaultStatus".GetLocalized();
        RefreshAutofocusBounds();
        RefreshRoiStatus();
        NavigationTimingLogger.Write($"ScanDebugViewModel.ctor hardwareDefaults={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        IsConnected = IsDeviceConnected;
        if (IsConnected)
        {
            _calibrationDeviceSessionId = _sessionCoordinator.Snapshot.DeviceId;
            _calibrationDeviceSessionGeneration++;
        }
        if (IsConnected && _sessionCoordinator.ConnectedSession is { } connectedSession)
        {
            _session = connectedSession;
        }
        NavigationTimingLogger.Write($"ScanDebugViewModel.ctor connectedSessionCheck={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        stepStopwatch.Restart();
        _session.RefreshTargets();
        UpdateComputedParameterDisplays();
        RefreshLimitBlockBindings();
        RefreshPreviewSelectionState();
        RefreshTargets();
        UpdateMotorSemanticProjection();
        AcceptFilmProfileEditorInputBaseline();
        _isSynchronizingFilmProfileWorkspace = false;
        RefreshFilmProfileWorkspaceProjection();
        LoadManualReferenceFromCurrentTarget();
        InitializePrototypeWorkbench();
        _ = InitializeTransferSettingsAsync();
        _ = InitializeDeviceSettingsProjectionAsync();
        NavigationTimingLogger.Write($"ScanDebugViewModel.ctor runtimeRefresh={stepStopwatch.Elapsed.TotalMilliseconds:0.0} ms");

        totalStopwatch.Stop();
        NavigationTimingLogger.Write($"ScanDebugViewModel.ctor total={totalStopwatch.Elapsed.TotalMilliseconds:0.0} ms");
    }

    partial void OnMotor1SpeedValueChanged(string value)
    {
        OnMotorSpeedInputChanged(0);
        UpdateMotorSemanticProjection();
    }

    partial void OnMotor2SpeedValueChanged(string value)
    {
        OnMotorSpeedInputChanged(1);
        UpdateMotorSemanticProjection();
    }

    partial void OnMotor3SpeedValueChanged(string value)
    {
        OnMotorSpeedInputChanged(2);
        UpdateMotorSemanticProjection();
    }

    partial void OnMotor1SpeedUnitChanged(string oldValue, string newValue) => ConvertMotorSpeedUnit(0, oldValue, newValue);
    partial void OnMotor2SpeedUnitChanged(string oldValue, string newValue) => ConvertMotorSpeedUnit(1, oldValue, newValue);
    partial void OnMotor3SpeedUnitChanged(string oldValue, string newValue) => ConvertMotorSpeedUnit(2, oldValue, newValue);

    partial void OnMotor1MoveDirectionChanged(string value) => UpdateMotorSemanticProjection();
    partial void OnMotor2MoveDirectionChanged(string value) => UpdateMotorSemanticProjection();
    partial void OnMotor3MoveDirectionChanged(string value) => UpdateMotorSemanticProjection();
    partial void OnMotor1MoveValueChanged(string value) => UpdateMotorSemanticProjection();
    partial void OnMotor2MoveValueChanged(string value) => UpdateMotorSemanticProjection();
    partial void OnMotor3MoveValueChanged(string value) => UpdateMotorSemanticProjection();
    partial void OnMotor1MoveUnitChanged(string oldValue, string newValue) => ConvertMotorMoveUnit(0, oldValue, newValue);
    partial void OnMotor2MoveUnitChanged(string oldValue, string newValue) => ConvertMotorMoveUnit(1, oldValue, newValue);
    partial void OnMotor3MoveUnitChanged(string oldValue, string newValue) => ConvertMotorMoveUnit(2, oldValue, newValue);

    partial void OnExposureTicksChanged(string value)
    {
        if (_isSynchronizingTimingInputs)
            return;

        UpdateComputedParameterDisplays();
        RefreshDerivedMotorDistanceFromCurrentInterval();
        UpdateComputedMotorSummary();
        RefreshCalibrationChannelItems();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnExposureMicrosecondsChanged(string value)
    {
        if (_isSynchronizingTimingInputs)
            return;

        UpdateTimingProjectionFromInputs(false);
    }

    partial void OnAdc1OffsetChanged(string value)
    {
        UpdateComputedParameterDisplays();
        RefreshLimitBlockBindings();
        RefreshCalibrationChannelItems();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnAdc2OffsetChanged(string value)
    {
        UpdateComputedParameterDisplays();
        RefreshLimitBlockBindings();
        RefreshCalibrationChannelItems();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnAdc1GainChanged(string value)
    {
        UpdateComputedParameterDisplays();
        RefreshLimitBlockBindings();
        RefreshCalibrationChannelItems();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnAdc2GainChanged(string value)
    {
        UpdateComputedParameterDisplays();
        RefreshLimitBlockBindings();
        RefreshCalibrationChannelItems();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnSysClockMhzChanged(string value)
    {
        if (_isSynchronizingTimingInputs)
            return;

        OnPropertyChanged(nameof(DeviceClockDisabledReasonText));
        UpdateTimingProjectionFromInputs(true);
    }

    partial void OnSysClockKhzChanged(string value)
    {
        if (_isSynchronizingTimingInputs)
            return;

        UpdateComputedParameterDisplays();
        RefreshDerivedMotorDistanceFromCurrentInterval();
        UpdateComputedMotorSummary();
        RefreshCalibrationChannelItems();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnAutofocusSampleRowsChanged(string value)
    {
        RefreshLimitBlockBindings();
        RefreshAutofocusBounds();
        NotifyAutofocusAvailabilityChanged();
    }

    partial void OnAutofocusTiltProbeStepsChanged(string value)
    {
        RefreshLimitBlockBindings();
        RefreshAutofocusBounds();
        NotifyAutofocusAvailabilityChanged();
    }

    partial void OnAutofocusZProbeStepsChanged(string value)
    {
        RefreshLimitBlockBindings();
        RefreshAutofocusBounds();
        NotifyAutofocusAvailabilityChanged();
    }

    partial void OnAutofocusMotorIntervalUsChanged(string value)
    {
        RefreshLimitBlockBindings();
        RefreshAutofocusBounds();
        NotifyAutofocusAvailabilityChanged();
    }

    partial void OnAutofocusMaxTiltIterationsChanged(string value)
    {
        RefreshLimitBlockBindings();
        RefreshAutofocusBounds();
        NotifyAutofocusAvailabilityChanged();
    }

    partial void OnAutofocusMaxZIterationsChanged(string value)
    {
        RefreshLimitBlockBindings();
        RefreshAutofocusBounds();
        NotifyAutofocusAvailabilityChanged();
    }

    // Keep the editor text, including an incomplete field, across temporary preset changes.
    private sealed record CustomAutofocusInputs(string Rows, string Tilt, string Z, string Interval,
        string TiltIterations, string ZIterations);
    private CustomAutofocusInputs? _customAutofocusInputs;

    partial void OnSelectedAutofocusPresetChanging(ScanAutofocusPresetKind value)
    {
        if (SelectedAutofocusPreset == ScanAutofocusPresetKind.Custom)
            _customAutofocusInputs = new(AutofocusSampleRows, AutofocusTiltProbeSteps, AutofocusZProbeSteps,
                AutofocusMotorIntervalUs, AutofocusMaxTiltIterations, AutofocusMaxZIterations);
    }

    partial void OnSelectedAutofocusPresetChanged(ScanAutofocusPresetKind value)
    {
        if (value != ScanAutofocusPresetKind.Custom)
            ApplyAutofocusPresetToInputs(ScanAutofocusPresetCatalog.Get(value));
        else if (_customAutofocusInputs is { } custom)
        {
            AutofocusSampleRows = custom.Rows;
            AutofocusTiltProbeSteps = custom.Tilt;
            AutofocusZProbeSteps = custom.Z;
            AutofocusMotorIntervalUs = custom.Interval;
            AutofocusMaxTiltIterations = custom.TiltIterations;
            AutofocusMaxZIterations = custom.ZIterations;
        }

        RefreshAutofocusBounds();
        OnPropertyChanged(nameof(IsCustomAutofocusPresetSelected));
        NotifyAutofocusAvailabilityChanged();
    }

    partial void OnFocusMappingLeftMotorChanged(string value)
        => OnFocusMappingInputChanged();

    partial void OnFocusMappingRightMotorChanged(string value)
        => OnFocusMappingInputChanged();

    partial void OnFocusMappingZPositiveDirectionChanged(string value)
        => OnFocusMappingInputChanged();

    partial void OnFocusMappingTiltPositiveDirectionChanged(string value)
    {
        OnFocusMappingInputChanged();
    }

    partial void OnManualFocusDistanceMmChanged(string value)
    {
        RefreshLimitBlockBindings();
        RefreshAutofocusBounds();
        OnPropertyChanged(nameof(CanStartManualFocusAction));
    }

    partial void OnIsWarmUpEnabledChanged(bool value)
    {
        SynchronizeFilmProfileDraftFromInputs();

        if (_suppressWarmUpToggleCommand)
            return;

        _ = HandleWarmUpToggleChangedAsync(value);
    }

    partial void OnSelectedRowsChanged(string value)
    {
        RefreshPreviewSelectionState();
        NotifyActionAvailabilityChanged();
        UpdateComputedMotorSummary();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnIsMultiChannelScanEnabledChanged(bool value)
    {
        NotifyScanWorkflowDependencyEditabilityChanged();
        NotifyAcquisitionPlanChanged();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnSelectedCaptureModeChanged(ScanDebugCaptureMode value)
    {
        OnPropertyChanged(nameof(IsContinuousScanEnabled));
        OnPropertyChanged(nameof(IsScanMotorTransportEnabled));
        NotifyCaptureModeAvailabilityChanged();
        NotifyScanWorkflowDependencyEditabilityChanged();
        RefreshFilmProfileWorkspaceProjection();
    }

    partial void OnIsScanLedAutoControlEnabledChanged(bool value)
    {
        if (!value)
            IsScanLedAutoControlEnabled = true;
    }

    partial void OnFilmProfileNameChanged(string value)
    {
        SynchronizeFilmProfileDraftFromInputs();
        NotifyProfileStateChanged();
    }

    partial void OnHasUnsavedProfileChangesChanged(bool value)
    {
        NotifyProfileStateChanged();
        NotifyStagedFilmProfileImportStateChanged();
        NotifyCalibrationGuideChanged();
    }

    partial void OnFilmProfileFileNameChanged(string? value)
        => NotifyCalibrationGuideChanged();

    partial void OnMotorDistancePerLineValueChanged(string value)
    {
        if (_isApplyingDerivedMotorDistance)
        {
            UpdateComputedMotorSummary();
            return;
        }

        _isMotorDistanceDerivedFromInterval = false;
        UpdateComputedMotorSummary();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnMotorDistancePerLineUnitChanged(string value)
    {
        var normalizedUnit = ScanMotorDistanceText.NormalizeUnit(value);
        var previousUnit = _lastMotorDistancePerLineUnit;
        _lastMotorDistancePerLineUnit = normalizedUnit;

        if (_isApplyingDerivedMotorDistance)
        {
            UpdateComputedMotorSummary();
            return;
        }

        if (_isMotorDistanceDerivedFromInterval)
        {
            RefreshDerivedMotorDistanceFromCurrentInterval();
            UpdateComputedMotorSummary();
            SynchronizeFilmProfileDraftFromInputs();
            return;
        }

        if (!string.Equals(previousUnit, normalizedUnit, StringComparison.Ordinal)
            && ScanMotorDistanceText.TryParseMillimeters(MotorDistancePerLineValue, previousUnit, GetCurrentScanMotorSettings(), out var lineDistanceMm)
            && ScanMotorDistanceText.TryFormatDisplayValue(lineDistanceMm, normalizedUnit, GetCurrentScanMotorSettings(), out var convertedValue))
        {
            ApplyDerivedMotorDistance(convertedValue);
        }

        UpdateComputedMotorSummary();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnMotorIntervalUsChanged(string value)
    {
        if (_isMotorDistanceDerivedFromInterval)
            RefreshDerivedMotorDistanceFromCurrentInterval();

        UpdateComputedMotorSummary();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnSelectedStartingDirectionChanged(string value)
    {
        NotifyAcquisitionPlanChanged();
        UpdateMotorSemanticProjection();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnSelectedScanMotorChanged(string value)
    {
        var configuredMotor = _deviceSettings.Settings.Normalize().DefaultScanMotorId!.Value;
        var mappedSelection = configuredMotor < MotorOptions.Count ? MotorOptions[configuredMotor] : string.Empty;
        if (!string.Equals(value, mappedSelection, StringComparison.Ordinal))
        {
            SelectedScanMotor = mappedSelection;
            return;
        }

        if (_isMotorDistanceDerivedFromInterval)
            RefreshDerivedMotorDistanceFromCurrentInterval();

        UpdateComputedMotorSummary();
        UpdateMotorSemanticProjection();
        SynchronizeFilmProfileDraftFromInputs();
    }

    partial void OnIsAlternateMotorDirectionEnabledChanged(bool value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnIsWhiteLevelPreviewEnabledChanged(bool value)
    {
        if (_hasValidScanBuffer && _previewRows > 0 && IsPreviewEnabled && !IsPreviewForcedOffForRows(_previewRows))
            RenderPreview(_previewRows);
    }

    partial void OnSelectedCalibrationChannelChanging(string value)
        => _calibrationChannelBeforeSelectionChange = SelectedCalibrationChannel;

    partial void OnSelectedCalibrationChannelChanged(string value)
    {
        IsRoiEditModeEnabled = false;
        IsColumnSampleEditModeEnabled = false;
        // Visiting another calibration tab does not replace the White source's
        // unfinished illumination input. Source/document changes rebuild it explicitly.
        RefreshWhiteChannelEditors(rebuildLighting: WhiteLightComponents.Count == 0);
        OnPropertyChanged(nameof(ChannelParameterValidationMessage));
        OnPropertyChanged(nameof(ChannelClockValidationMessage));
        _manualReferenceChangeRequestVersion++;
        if (!_isCommittingIssueNavigationChannel)
            _filmProfileNavigationRequestVersion++;
        ClearRawSignal(_pendingCaptureEvidence is null && _displayedCaptureEvidence is null
            ? "ScanDebug_RawSignalUnavailable" : "ScanDebug_RawSignalUnavailableChannel");
        if (_lastWorkflowResult is not null && PreviewFrame is not null && _displayedCaptureEvidence is { } displayed
            && _rawRenderedCaptureId == displayed.Id)
            PublishRawFinal(_lineBuffer, _previewRows, displayed.Id);
        if (_isSynchronizingFilmProfileWorkspace)
            return;

        _manualReferenceSelectionVersion++;
        InvalidateColumnSampleOwnership();
        ClearSelectedCalibrationEditorBaseline();
        SynchronizeFilmProfileDraftFromInputs(_calibrationChannelBeforeSelectionChange);
        _calibrationChannelBeforeSelectionChange = null;
        NotifyAcquisitionPlanChanged();
        OnPropertyChanged(nameof(CurrentCalibrationChannelSummaryText));
        OnPropertyChanged(nameof(CurrentCalibrationLedName));
        OnPropertyChanged(nameof(SelectedCalibrationChannelItem));
        OnPropertyChanged(nameof(CalibrationCopySourceChannelOptions));
        if (string.Equals(SelectedCalibrationCopySourceChannel, value, StringComparison.OrdinalIgnoreCase))
            SelectedCalibrationCopySourceChannel = CalibrationCopySourceChannelOptions.FirstOrDefault();
        CopyCalibrationProfileFromChannelCommand.NotifyCanExecuteChanged();
        RefreshCalibrationChannelItems();
        NotifyCurrentCalibrationIlluminationChannelChanged();
        OnPropertyChanged(nameof(CurrentCalibrationChannelReversed));
        NotifyPreviewStatePropertiesChanged();
        _ = HandleSelectedCalibrationChannelChangedAsync(value, Volatile.Read(ref _calibrationProjectionVersion));
        InvalidatePendingCalibrationIfStale();
        LoadManualReferenceFromCurrentTarget();
        NotifyCaptureEvidenceChanged();
    }

    partial void OnIsChannel1ReversedChanged(bool value)
    {
        SynchronizeFilmProfileDraftFromInputs();
        NotifyCurrentCalibrationChannelReversedChanged(0);
    }

    partial void OnIsChannel2ReversedChanged(bool value)
    {
        SynchronizeFilmProfileDraftFromInputs();
        NotifyCurrentCalibrationChannelReversedChanged(1);
    }

    partial void OnIsChannel3ReversedChanged(bool value)
    {
        SynchronizeFilmProfileDraftFromInputs();
        NotifyCurrentCalibrationChannelReversedChanged(2);
    }

    partial void OnIsChannel4ReversedChanged(bool value)
    {
        SynchronizeFilmProfileDraftFromInputs();
        NotifyCurrentCalibrationChannelReversedChanged(3);
    }

    partial void OnIsScanRecipeColorManagementEnabledChanged(bool value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnScanRecipeRedWavelengthNmChanged(string value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnScanRecipeGreenWavelengthNmChanged(string value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnScanRecipeBlueWavelengthNmChanged(string value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnScanRecipeOutputGammaChanged(string value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnSelectedScanRecipeTargetWhitePointModeChanged(string value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnScanRecipeManualWhitePointColorTemperatureKChanged(string value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnSelectedProfileAlignmentModeChanged(ScanChannelAlignmentMode value)
        => SynchronizeFilmProfileDraftFromInputs();

    partial void OnSelectedProfileDngExportModeChanged(ScanDngExportMode value)
        => SynchronizeFilmProfileDraftFromInputs();

    private ScanRoiOperationOwner? _previewRoiOwner;
    private string? ActivePreviewRoiTarget => _previewRoiOwner switch
    {
        ScanRoiOperationOwner.AdcCalibration => SelectedAdcRoiSelection,
        ScanRoiOperationOwner.AutoFocus => SelectedFocusRoiSelection,
        _ => null
    };

    public void SetPreviewRoiOwner(ScanRoiOperationOwner? owner)
    {
        IsRoiEditModeEnabled = false;
        IsColumnSampleEditModeEnabled = false;
        IsObservationSelectionEnabled = false;
        _previewRoiOwner = owner;
        if (ActivePreviewRoiTarget is { } target)
            SelectedRoiSelection = target;
    }

    partial void OnSelectedRoiSelectionChanged(string value)
    {
        if (ActivePreviewRoiTarget is { } target && target != value)
            IsRoiEditModeEnabled = false;
        RefreshRoiInputTexts();
        RefreshRoiStatus();
    }

    partial void OnSelectedAdcRoiSelectionChanged(string value)
    {
        NotifyRoiNumericDraftsChanged();
        if (value is not (RoiSelectionBwActive or RoiSelectionBwShield))
            return;

        SelectedRoiSelection = value;
    }

    partial void OnSelectedFocusRoiSelectionChanged(string value)
    {
        OnPropertyChanged(nameof(FocusRoiSummaryText));
        NotifyRoiNumericDraftsChanged();
        if (value is not (RoiSelectionFocusOverall or RoiSelectionFocusLeft or RoiSelectionFocusRight))
            return;

        SelectedRoiSelection = value;
    }

    partial void OnIsBwActiveRoiOverlayVisibleChanged(bool value)
        => RefreshRoiOverlayVisibility();

    partial void OnIsBwShieldRoiOverlayVisibleChanged(bool value)
        => RefreshRoiOverlayVisibility();

    partial void OnIsFocusOverallRoiOverlayVisibleChanged(bool value)
        => RefreshRoiOverlayVisibility();

    partial void OnIsFocusLeftRoiOverlayVisibleChanged(bool value)
        => RefreshRoiOverlayVisibility();

    partial void OnIsFocusRightRoiOverlayVisibleChanged(bool value)
        => RefreshRoiOverlayVisibility();

    partial void OnIsImageReferenceOverlayVisibleChanged(bool value)
        => RefreshRoiOverlayVisibility();

    partial void OnIsAllRoiLabelsVisibleChanged(bool value)
        => RefreshRoiOverlayVisibility();

    partial void OnIsRoiEditModeEnabledChanged(bool value)
    {
        if (value)
        {
            IsObservationSelectionEnabled = false;
            IsColumnSampleEditModeEnabled = false;
            if (ActivePreviewRoiTarget is { } target)
                SelectedRoiSelection = target;
        }
        OnPropertyChanged(nameof(FocusRoiSummaryText));
        if (value && !CanEditRoiSelection)
        {
            IsRoiEditModeEnabled = false;
            return;
        }

        RefreshRoiStatus();
    }

    partial void OnIsColumnSampleEditModeEnabledChanged(bool value)
    {
        if (value)
        {
            IsObservationSelectionEnabled = false;
            IsRoiEditModeEnabled = false;
        }
        if (value && !CanEditColumnSampleSelection)
        {
            IsColumnSampleEditModeEnabled = false;
            return;
        }

        RefreshColumnSampleStatus();
    }

    partial void OnHasStagedFilmProfileImportChanged(bool value)
        => NotifyStagedFilmProfileImportStateChanged();

    partial void OnStagedFilmProfileImportSummaryChanged(string value)
        => NotifyStagedFilmProfileImportStateChanged();

    partial void OnStagedFilmProfileImportValidationIssuesChanged(IReadOnlyList<ScanFilmProfileValidationIssue> value)
        => NotifyStagedFilmProfileImportStateChanged();

    partial void OnIsFilmProfileOperationRunningChanged(bool value)
    {
        NotifyStagedFilmProfileImportStateChanged();
        NotifyRuntimeOperationAvailabilityChanged();
    }

    partial void OnIsCalibrationRepositoryOperationRunningChanged(bool value)
        => NotifyRuntimeOperationAvailabilityChanged();

    partial void OnFilmProfileOperationIsOpenChanged(bool value)
    {
        FilmProfileOperationVisibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (!value)
            CancelFilmProfileOperationAutoCloseTimer();
    }

    partial void OnRoiStartInputChanged(string value)
    {
        if (!_isUpdatingRoiInputs)
        {
            RoiInputStatusText = "ScanDebug_Runtime_RoiRangeChanged".GetLocalized();
            RefreshCalibrationChannelItems();
            NotifyRoiEditCandidateAvailabilityChanged();
            NotifyRoiValidationIssuesChanged();
        }
    }

    partial void OnRoiEndInputChanged(string value)
    {
        if (!_isUpdatingRoiInputs)
        {
            RoiInputStatusText = "ScanDebug_Runtime_RoiRangeChanged".GetLocalized();
            RefreshCalibrationChannelItems();
            NotifyRoiEditCandidateAvailabilityChanged();
            NotifyRoiValidationIssuesChanged();
        }
    }

    partial void OnColumnSampleStartInputChanged(string value)
    {
        if (!_isUpdatingColumnSampleInputs)
            ApplyColumnSampleInputs();
    }

    partial void OnColumnSampleEndInputChanged(string value)
    {
        if (!_isUpdatingColumnSampleInputs)
            ApplyColumnSampleInputs();
    }

    partial void OnIsRunningChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        OnPropertyChanged(nameof(IsAcquisitionRunning));
        OnPropertyChanged(nameof(ObservationModeText));
        NotifyActionAvailabilityChanged();
        NotifyPreviewStatePropertiesChanged();
    }

    partial void OnIsOutputOperationRunningChanged(bool value)
        => NotifyDeviceActionAvailabilityChanged();

    partial void OnIsDevicesPresentChanged(bool value)
    {
        OnPropertyChanged(nameof(DeviceStateText));
        NotifyDeviceActionAvailabilityChanged();
        NotifyPreviewStatePropertiesChanged();
    }

    partial void OnIsConnectedChanged(bool value)
    {
        if (!value)
        {
            SetConfirmedDeviceClock(null);
            _deviceIlluminationSnapshot = null;
            OnPropertyChanged(nameof(DeviceIlluminationSnapshot));
        }
        OnPropertyChanged(nameof(DeviceClockDisplay));
        OnPropertyChanged(nameof(ClockDraftStatusText));
        OnPropertyChanged(nameof(DeviceStateText));
        OnPropertyChanged(nameof(FilmProfileDeviceStatusText));
        OnPropertyChanged(nameof(FilmProfileHardwareUnavailableReasonText));
        NotifyDeviceActionAvailabilityChanged();
        NotifyPreviewStatePropertiesChanged();
        NotifyCaptureEvidenceChanged();
    }

    partial void OnIsConnectingChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        OnPropertyChanged(nameof(DeviceStateText));
        NotifyDeviceActionAvailabilityChanged();
    }

    partial void OnIsApplyingParametersChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        NotifyActionAvailabilityChanged();
    }

    partial void OnIsApplyingDeviceClockChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        NotifyActionAvailabilityChanged();
    }

    partial void OnIsAutoCalibratingChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        NotifyActionAvailabilityChanged();
    }

    partial void OnIsAutoFocusingChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        NotifyDeviceActionAvailabilityChanged();
    }

    partial void OnIsManualFocusingChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        NotifyDeviceActionAvailabilityChanged();
    }

    partial void OnIsApplyingIlluminationChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        NotifyDeviceActionAvailabilityChanged();
    }

    partial void OnIsApplyingMotionChanged(bool value)
    {
        NotifyScanAcquisitionSettingsEditabilityChanged();
        NotifyDeviceActionAvailabilityChanged();
    }

    partial void OnIsUpdatingFocusMappingChanged(bool value)
    {
        NotifyDeviceActionAvailabilityChanged();
        OnPropertyChanged(nameof(CanSaveFocusMappingAction));
        OnPropertyChanged(nameof(CanTestFocusMappingAction));
    }

    partial void OnIsPreviewEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(IsPreviewToggleEnabled));
        OnPropertyChanged(nameof(IsPreviewEnabledForCurrentRows));
        OnPropertyChanged(nameof(CanEditRoiSelection));
        OnPropertyChanged(nameof(CanEditColumnSampleSelection));

        EnsureRoiEditModeAvailability();
        EnsureColumnSampleEditModeAvailability();

        if (!value)
            ClearPreview();
        else if (_hasValidScanBuffer && _previewRows > 0 && !IsPreviewForcedOffForRows(_previewRows))
            RenderPreview(_previewRows);
    }

    partial void OnIsWaterfallEnabledChanged(bool value)
    {
        if (value && GetSelectedAcquisitionChannelCount() > 1)
        {
            IsWaterfallEnabled = false;
            return;
        }

        OnPropertyChanged(nameof(WaterfallPreviewOptionsVisibility));
        OnPropertyChanged(nameof(CanEditRoiSelection));
        OnPropertyChanged(nameof(CanEditColumnSampleSelection));
        EnsureRoiEditModeAvailability();
        EnsureColumnSampleEditModeAvailability();
        _previewPresenter.Reset();

        if (!_hasValidScanBuffer || _previewRows <= 0 || !IsPreviewEnabled || IsPreviewForcedOffForRows(_previewRows))
            return;

        RenderPreview(_previewRows);
    }

    partial void OnIsWaterfallCompressedEnabledChanged(bool value)
    {
        _previewPresenter.Reset();

        if (!_hasValidScanBuffer || _previewRows <= 0 || !IsPreviewEnabled || !IsWaterfallEnabled || IsPreviewForcedOffForRows(_previewRows))
            return;

        RenderPreview(_previewRows);
    }

    partial void OnIsGammaCorrectionEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditObservationGamma));
        if (!_hasValidScanBuffer || _previewRows <= 0 || !IsPreviewEnabled || IsPreviewForcedOffForRows(_previewRows))
            return;

        RenderPreview(_previewRows);
    }

    partial void OnPreviewGammaChanged(string value)
    {
        if (!_hasValidScanBuffer || _previewRows <= 0 || !IsPreviewEnabled || IsPreviewForcedOffForRows(_previewRows))
            return;

        if (!IsGammaCorrectionEnabled)
            return;

        RenderPreview(_previewRows);
    }

    public bool IsPreviewToggleEnabled => !IsPreviewForcedOffForSelectedRows();

    public bool IsPreviewEnabledForCurrentRows => IsPreviewEnabled && !IsPreviewForcedOffForSelectedRows();

    public bool HasPreviewImage => PreviewFrame is { Width: > 0, Height: > 0 };

    public Visibility PreviewEmptyStateVisibility => HasPreviewImage ? Visibility.Collapsed : Visibility.Visible;

    public string PreviewEmptyStateTitleText => BuildPreviewEmptyStateTitle();

    public string PreviewEmptyStateDescriptionText => BuildPreviewEmptyStateDescription();

    public bool ShowPreviewEmptyStateDescription =>
        IsConnected && !IsRunning && (!HasSelectedCalibrationProfile() || _hasValidScanBuffer);

    public bool IsDeviceConnectActionAvailable => CanConnectDevices();

    public bool IsDeviceDisconnectActionAvailable => CanDisconnectDevices();

    public bool IsStartActionAvailable => CanStartScan();

    public bool IsStopActionAvailable => CanStopScan();

    public bool IsExportDngActionAvailable => CanExportDng();

    public bool CanStartManualFocusAction => CanUseManualFocusSurface() && TryBuildManualFocusRequest(positive: true, out _, out _);

    public bool CanRunAutoFocusAction => CanRunAutoFocus();

    public string CurrentProfileNameText => string.IsNullOrWhiteSpace(FilmProfileFileName)
        ? "ScanDebug_Runtime_FilmProfileUntitled".GetLocalized()
        : FilmProfileFileName;

    private static string GetFilmProfileDisplayName(string? profileName)
        => string.IsNullOrWhiteSpace(profileName)
            ? "ScanDebug_Runtime_FilmProfileUntitled".GetLocalized()
            : profileName.Trim();

    public string ProfileSaveStateText => string.IsNullOrWhiteSpace(FilmProfileFileName)
        ? "ScanDebug_ProfileStateNoProfile".GetLocalized()
        : (HasUnsavedProfileChanges ? "ScanDebug_ProfileStateUnsaved" : "ScanDebug_ProfileStateSaved").GetLocalized();

    public string AcquisitionPlanSummaryText
    {
        get
        {
            var selectedCount = GetSelectedAcquisitionChannelsForSummary().Length;
            if (selectedCount == 0)
                return "ScanDebug_AcquisitionPlanNoActiveChannels".GetLocalized();

            return selectedCount > 1
                ? "ScanDebug_AcquisitionPlanSelectedChannels".GetLocalizedFormat(selectedCount)
                : "ScanDebug_AcquisitionPlanCurrentChannel".GetLocalizedFormat(AcquisitionChannelOrderText);
        }
    }

    public string AcquisitionChannelOrderText
    {
        get
        {
            var roles = GetSelectedAcquisitionChannelsForSummary()
                .Select(channel => GetCalibrationChannelDisplayName(channel.Role))
                .ToArray();
            return roles.Length == 0
                ? "ScanDebug_AcquisitionPlanNoActiveChannels".GetLocalized()
                : string.Join(" -> ", roles);
        }
    }

    public string CurrentCalibrationChannelSummaryText => "ScanDebug_ChannelCalibrationCurrentSummary".GetLocalizedFormat(
        GetCalibrationChannelDisplayName(SelectedCalibrationChannel),
        GetBoundLedName(SelectedCalibrationChannel));

    public ScanDebugIlluminationChannelViewModel? CurrentCalibrationIlluminationChannel
        => ActiveIlluminationChannels.FirstOrDefault(channel => string.Equals(channel.Role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase));

    public bool HasCurrentCalibrationIlluminationChannel => IsWhiteCalibrationChannel
        ? IsWhiteSourceAvailable(SelectedWhiteLightSource) : CurrentCalibrationIlluminationChannel is not null;

    // Composite white has a logical scan direction even without a dedicated LED.
    public bool CanReverseCurrentChannel => IsWhiteCalibrationChannel || CurrentCalibrationIlluminationChannel is not null;

    private bool _isVirtualWhiteChannelReversed;

    public bool CurrentCalibrationChannelReversed
    {
        get => IsWhiteCalibrationChannel && CurrentCalibrationIlluminationChannel is null
            ? _isVirtualWhiteChannelReversed : CurrentCalibrationIlluminationChannel?.LedIndex switch
        {
            0 => IsChannel1Reversed,
            1 => IsChannel2Reversed,
            2 => IsChannel3Reversed,
            3 => IsChannel4Reversed,
            _ => false
        };
        set
        {
            if (IsWhiteCalibrationChannel && CurrentCalibrationIlluminationChannel is null)
            {
                if (_isVirtualWhiteChannelReversed == value) return;
                _isVirtualWhiteChannelReversed = value;
                OnPropertyChanged();
                SynchronizeFilmProfileDraftFromInputs();
                return;
            }
            switch (CurrentCalibrationIlluminationChannel?.LedIndex)
            {
                case 0:
                    IsChannel1Reversed = value;
                    break;
                case 1:
                    IsChannel2Reversed = value;
                    break;
                case 2:
                    IsChannel3Reversed = value;
                    break;
                case 3:
                    IsChannel4Reversed = value;
                    break;
                default:
                    return;
            }

            OnPropertyChanged();
        }
    }

    public IReadOnlyList<string> CurrentCalibrationIlluminationWorkModeOptions => IlluminationWorkModeOptions;

    public string CurrentCalibrationIlluminationLevel
    {
        get => CurrentCalibrationIlluminationChannel?.Level ?? string.Empty;
        set
        {
            var channel = CurrentCalibrationIlluminationChannel;
            if (channel is null)
                return;

            channel.Level = value;
            OnPropertyChanged();
        }
    }

    public string CurrentCalibrationIlluminationPulseClock
    {
        get => CurrentCalibrationIlluminationChannel?.PulseClock ?? string.Empty;
        set
        {
            var channel = CurrentCalibrationIlluminationChannel;
            if (channel is null)
                return;

            channel.PulseClock = value;
            OnPropertyChanged();
        }
    }

    public string CurrentCalibrationIlluminationWorkMode
    {
        get => CurrentCalibrationIlluminationChannel?.WorkMode ?? IlluminationWorkModeOptions[0];
        set
        {
            var channel = CurrentCalibrationIlluminationChannel;
            if (channel is null)
                return;

            channel.WorkMode = value;
            OnPropertyChanged();
        }
    }

    public string ChannelLedBindingSummaryText
    {
        get
        {
            var bindings = GetSelectedAcquisitionChannelsForSummary()
                .Select(channel => channel.ChannelLedBindingText);
            return string.Join(" / ", bindings);
        }
    }

    public string ProfileChannelOverviewText => BuildProfileChannelOverviewText();

    public string StartDisabledReasonText => CanStartScan()
        ? "ScanDebug_DisabledReasonReady".GetLocalized()
        : BuildStartDisabledReason();

    public string StopDisabledReasonText => CanStopScan()
        ? string.Empty
        : IsRunning
            ? BuildRuntimeCommandDisabledReason(ScanDebugRuntimeCommandKind.StopScan)
            : "ScanDebug_DisabledReasonNoActiveScan".GetLocalized();

    public string ExportDngDisabledReasonText => CanExportDng()
        ? string.Empty
        : BuildExportDngDisabledReason();

    public string DeviceClockDisabledReasonText => CanApplyDeviceClock()
        ? "ScanDebug_Runtime_DeviceClockReadyReason".GetLocalized()
        : BuildDeviceClockDisabledReason();

    public string ChannelParametersDisabledReasonText => CanApplyParameters()
        ? "ScanDebug_Runtime_ChannelParametersReadyReason".GetLocalized()
        : BuildChannelParametersDisabledReason();

    public string SessionIlluminationDisabledReasonText => CanApplyIllumination()
        ? "ScanDebug_Runtime_SessionIlluminationReadyReason".GetLocalized()
        : BuildSessionIlluminationDisabledReason();

    public string SaveProfileDisabledReasonText => "ScanDebug_DisabledReasonReady".GetLocalized();

    public bool IsAcquisitionRunning => IsRunning;

    public bool IsPreviewImageAvailable => HasPreviewImage;

    public bool AreScanAcquisitionSettingsEditable =>
        !IsRunning &&
        !IsConnecting &&
        !IsApplyingDeviceClock &&
        !IsApplyingParameters &&
        !IsAutoCalibrating &&
        !IsAutoFocusing &&
        !IsManualFocusing &&
        !IsApplyingIllumination &&
        !IsApplyingMotion;

    public bool CanEditCaptureMode => AreScanAcquisitionSettingsEditable;

    public bool CanEditScanLedAutoControl => false;

    public bool CanEditWaterfall => AreScanAcquisitionSettingsEditable && GetSelectedAcquisitionChannelCount() == 1;

    public Visibility WaterfallPreviewOptionsVisibility => IsWaterfallEnabled ? Visibility.Visible : Visibility.Collapsed;

    public string CaptureModeScopeText => "ScanDebug_CaptureModeScopeText".GetLocalized();

    public string CaptureModeUnavailableReasonText => BuildCaptureModeUnavailableReason();

    public bool CanEditRoiSelection => IsObservationLive && PreviewFrame is not null && !IsWaterfallEnabled && IsPreviewEnabled;

    public bool CanMutateRoiFromPreview => CanEditRoiSelection && IsRoiEditModeEnabled;

    public bool CanEditColumnSampleSelection => IsObservationLive && PreviewFrame is not null && !IsWaterfallEnabled && IsPreviewEnabled;

    public bool CanMutateColumnSampleFromPreview => CanEditColumnSampleSelection && IsColumnSampleEditModeEnabled;

    private void OnSessionTargetsChanged(object? sender, EventArgs e)
        => _dispatcher.TryEnqueue(RefreshTargets);

    private void OnTransferSettingsChanged(object? sender, EventArgs e)
        => _dispatcher.TryEnqueue(() =>
        {
            _isMultiBufferedBulkInEnabled = _transferSettings.Settings.ReadMode == ScanBulkInReadMode.MultiBuffered;
            StartScanCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(IsStartActionAvailable));
        });

    private void OnRuntimeOperationClaimsChanged(object? sender, EventArgs e)
        => _dispatcher.TryEnqueue(NotifyRuntimeOperationAvailabilityChanged);

    public void AttachRuntimeBindings()
    {
        if (_isCleanedUp)
            return;

        _attachedPageOwner = null;
        if (!_areRuntimeBindingsAttached)
            ActivateRawPage();
        SubscribeFilmProfileWorkspace();
        if (string.IsNullOrWhiteSpace(SelectedCalibrationChannel))
            SelectedCalibrationChannel = CalibrationChannelOptions[0];
        else if (_selectedCalibrationChannelLoad is not { } load
            || !IsCurrentCalibrationChannel(load.Role)
            || load.LoadVersion != _profileLoadVersion
            || IsCalibrationProjectionStale(load.ProjectionVersion))
            _ = HandleSelectedCalibrationChannelChangedAsync(SelectedCalibrationChannel, Volatile.Read(ref _calibrationProjectionVersion));
        if (_areRuntimeBindingsAttached)
            return;

        _session.TargetsChanged += OnSessionTargetsChanged;
        _transferSettings.BulkInReadModeChanged += OnTransferSettingsChanged;
        _runtimeOperationClaims.Changed += OnRuntimeOperationClaimsChanged;
        _areRuntimeBindingsAttached = true;
    }

    internal object ReservePageActivation()
    {
        var owner = new object();
        _reservedPageOwner = owner;
        return owner;
    }

    internal bool IsCurrentPageOwner(object owner)
        => !_isCleanedUp && ReferenceEquals(_reservedPageOwner, owner);

    internal void InvalidatePageActivation(object? owner)
    {
        if (ReferenceEquals(_reservedPageOwner, owner))
            _reservedPageOwner = null;
    }

    internal bool AttachRuntimeBindingsForPage(object owner)
    {
        if (_isCleanedUp || !IsCurrentPageOwner(owner))
            return false;

        AttachRuntimeBindings();
        _attachedPageOwner = owner;
        return true;
    }

    internal Task DeactivateForPageAsync(object owner)
    {
        // Page navigation retires only the visual host. The workbench owns capture,
        // observation copies and workspace projection until application cleanup.
        if (ReferenceEquals(_attachedPageOwner, owner)) _attachedPageOwner = null;
        return Task.CompletedTask;
    }

    private void DetachRuntimeBindings()
    {
        if (!_areRuntimeBindingsAttached)
            return;

        _session.TargetsChanged -= OnSessionTargetsChanged;
        _transferSettings.BulkInReadModeChanged -= OnTransferSettingsChanged;
        _runtimeOperationClaims.Changed -= OnRuntimeOperationClaimsChanged;
        _areRuntimeBindingsAttached = false;
    }

    private void SubscribeFilmProfileWorkspace()
    {
        if (_isFilmProfileWorkspaceSubscribed)
            return;

        _filmProfileWorkspace.SnapshotChanged += OnFilmProfileWorkspaceSnapshotChanged;
        _isFilmProfileWorkspaceSubscribed = true;
        OnFilmProfileWorkspaceSnapshotChanged(_filmProfileWorkspace.Snapshot);
    }

    private void UnsubscribeFilmProfileWorkspace()
    {
        if (!_isFilmProfileWorkspaceSubscribed)
            return;

        _filmProfileWorkspace.SnapshotChanged -= OnFilmProfileWorkspaceSnapshotChanged;
        _isFilmProfileWorkspaceSubscribed = false;
    }

    private void OnFilmProfileWorkspaceSnapshotChanged(ScanFilmProfileWorkspaceSnapshot snapshot)
    {
        Interlocked.Increment(ref _calibrationWorkspaceGeneration);
        if (_isManualReferencePatchPublishing)
        {
            _lastProjectedFilmProfileDraft = snapshot.CurrentDraft;
            _lastProjectedFilmProfileImportResult = snapshot.ImportResult;
            RefreshFilmProfileWorkspaceProjection();
            NotifyCaptureEvidenceChanged();
            NotifyManualReferenceAvailabilityChanged();
            return;
        }

        var previous = _manualReferenceExpectedSnapshot;
        ApplyExternalFilmProfileWorkspaceSnapshot(snapshot);
        if (_manualReferenceHasLocalEdit && previous is not null && !ReferenceEquals(previous, snapshot))
        {
            SetManualReferenceActionFeedback("ScanDebug_ManualReferenceConflict".GetLocalized());
            NotifyManualReferenceAvailabilityChanged();
        }
        else
            LoadManualReferenceFromCurrentTarget();
        InvalidatePendingCalibrationIfStale();
        NotifyCaptureEvidenceChanged();
    }

    public void CancelPendingCalibrationChannelSelection()
    {
        _manualReferenceChangeRequestVersion++;
        _filmProfileNavigationRequestVersion++;
    }

    public void CancelPendingCurrentFilmProfileIssueNavigation()
        => _filmProfileNavigationRequestVersion++;

    public async Task<bool> TrySelectCalibrationChannelAsync(string channelRole, bool fromIssueNavigation = false)
    {
        if (string.Equals(channelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!CanSelectCalibrationChannel)
            return false;

        var requestVersion = ++_manualReferenceChangeRequestVersion;
        var editVersion = _manualReferenceEditVersion;
        var previousRole = SelectedCalibrationChannel;
        var expectedSnapshot = _filmProfileWorkspace.Snapshot;
        var pageOwner = _attachedPageOwner;
        if (_manualReferenceHasLocalEdit)
        {
            try
            {
                if (!await RequestFilmProfileImportConfirmationAsync(new ScanFilmProfileDiscardConfirmationRequest(
                    "ScanDebug_BwDiscardInputTitle", "ScanDebug_BwDiscardInputMessage",
                    "ScanDebug_BwDiscardInputConfirm",
                    "ScanDebug_Runtime_FilmProfileDirtyConfirmationStayButton")))
                    return false;
            }
            catch (Exception ex)
            {
                if (!_isCleanedUp && (pageOwner is null || IsCurrentPageOwner(pageOwner)))
                    SetManualReferenceActionFeedback("ScanDebug_FilmProfileWorkbenchOperationFailed".GetLocalizedFormat(ex.Message));
                return false;
            }
        }

        if (_isCleanedUp || !CanSelectCalibrationChannel || requestVersion != _manualReferenceChangeRequestVersion
            || editVersion != _manualReferenceEditVersion
            || !string.Equals(previousRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
            || !ReferenceEquals(expectedSnapshot, _filmProfileWorkspace.Snapshot)
            || pageOwner is not null && !IsCurrentPageOwner(pageOwner))
            return false;

        _isCommittingIssueNavigationChannel = fromIssueNavigation;
        try
        {
            SelectedCalibrationChannel = channelRole;
        }
        finally
        {
            _isCommittingIssueNavigationChannel = false;
        }
        return true;
    }

    private void ApplyExternalFilmProfileWorkspaceSnapshot(ScanFilmProfileWorkspaceSnapshot snapshot)
    {
        var currentDraftChanged = !ReferenceEquals(snapshot.CurrentDraft, _lastProjectedFilmProfileDraft);
        var channelProfileDataChanged = !HaveSameNormalizedCalibrationChannelProfiles(
            _lastProjectedFilmProfileDraft?.ChannelProfiles,
            snapshot.CurrentDraft.ChannelProfiles);
        var importResultChanged = !ReferenceEquals(snapshot.ImportResult, _lastProjectedFilmProfileImportResult);
        _lastProjectedFilmProfileDraft = snapshot.CurrentDraft;
        _lastProjectedFilmProfileImportResult = snapshot.ImportResult;

        HasStagedFilmProfileImport = snapshot.StagedImport is not null;
        StagedFilmProfileImportSummary = snapshot.StagedImport?.Draft.ProfileName ?? string.Empty;

        if (importResultChanged)
            SetStagedFilmProfileImportValidation(snapshot.ImportResult.Validation);

        if (currentDraftChanged)
        {
            InvalidateColumnSampleOwnership();
            if (channelProfileDataChanged)
                _copiedUnverifiedCalibrationProfiles.Clear();
            ApplyDraftToFields(snapshot.CurrentDraft);
            var validation = _filmProfileWorkspace.BuildExportDocument().Document.Validation;
            if (snapshot.CurrentDraft.ChannelProfiles.Count == 0 && string.IsNullOrWhiteSpace(SysClockMhz))
            {
                // A new, empty editor has inputs to fill in. Use the same feedback
                // as an explicit check, while existing files retain document errors.
                TryBuildCurrentFilmProfileDraft(out _, out validation);
            }
            SetCurrentFilmProfileValidation(validation);
            return;
        }

        RefreshFilmProfileWorkspaceProjection();
    }

    private void SwitchOperationalSession(IScanSessionService session)
    {
        if (ReferenceEquals(_session, session))
            return;

        var reattachTargets = _areRuntimeBindingsAttached;
        if (reattachTargets)
            _session.TargetsChanged -= OnSessionTargetsChanged;

        _session = session;

        if (reattachTargets)
            _session.TargetsChanged += OnSessionTargetsChanged;

        _session.RefreshTargets();
        RefreshLimitBlockBindings();
        RefreshTargets();
    }

    private void SwitchToConnectedSession()
    {
        if (_sessionCoordinator.ConnectedSession is { } connectedSession)
            SwitchOperationalSession(connectedSession);
    }

    private void SwitchToDiscoverySession()
        => SwitchOperationalSession(_discoverySession);

    private void RefreshTargets()
    {
        IsDevicesPresent = _session.Targets.IsDevicesPresent;
        OnPropertyChanged(nameof(RunPresentationText));
        OnPropertyChanged(nameof(RunContextText));
        RefreshLimitBlockBindings();

        if (!IsConnected)
        {
            StatusText = IsDevicesPresent
                ? "ScanDebug_Runtime_StatusDevicesDetected".GetLocalized()
                : "ScanDebug_Runtime_StatusWaitingForDevices".GetLocalized();
        }

        ConnectDevicesCommand.NotifyCanExecuteChanged();
        DisconnectDevicesCommand.NotifyCanExecuteChanged();
        StartScanCommand.NotifyCanExecuteChanged();
        NotifyDeviceActionAvailabilityChanged();
    }

    public ScanDebugRuntimeOperationSnapshot RuntimeOperationSnapshot
        => _runtimeOperationClaims.CreateSnapshot(CreateDerivedRuntimeOperationSnapshot());

    public ScanDebugRuntimeOperationGateResult GetRuntimeOperationGateResult(ScanDebugRuntimeCommandKind command)
        => ScanDebugRuntimeOperationGate.Evaluate(RuntimeOperationSnapshot, command);

    private bool IsDeviceConnected
        => _sessionCoordinator.Snapshot.State is ScannerSessionState.Connected or ScannerSessionState.Running;

    private ScanDebugRuntimeOperationSnapshot CreateDerivedRuntimeOperationSnapshot()
    {
        var activeOperations = new HashSet<ScanDebugRuntimeOperation>();
        if (IsRunning)
            activeOperations.Add(ScanDebugRuntimeOperation.Scan);
        if (IsOutputOperationRunning)
            activeOperations.Add(ScanDebugRuntimeOperation.OutputCapture);
        if (IsApplyingParameters)
            activeOperations.Add(ScanDebugRuntimeOperation.ParameterApplication);
        if (IsApplyingDeviceClock)
            activeOperations.Add(ScanDebugRuntimeOperation.DeviceGlobal);
        if (IsAutoCalibrating)
            activeOperations.Add(ScanDebugRuntimeOperation.AutoCalibration);
        if (IsAutoFocusing)
            activeOperations.Add(ScanDebugRuntimeOperation.AutoFocus);
        if (IsManualFocusing)
            activeOperations.Add(ScanDebugRuntimeOperation.ManualFocus);
        if (IsApplyingIllumination)
            activeOperations.Add(ScanDebugRuntimeOperation.Illumination);
        if (IsApplyingMotion)
            activeOperations.Add(ScanDebugRuntimeOperation.Motor);
        if (IsUpdatingFocusMapping)
            activeOperations.Add(ScanDebugRuntimeOperation.DeviceGlobal);
        if (IsFilmProfileOperationRunning)
            activeOperations.Add(ScanDebugRuntimeOperation.ProfileLifecycle);
        if (IsCalibrationRepositoryOperationRunning)
            activeOperations.Add(ScanDebugRuntimeOperation.CalibrationRepository);
        var sessionOperation = ScanDebugRuntimeOperationGate.ProjectSessionOperation(_sessionCoordinator.Snapshot);
        if (sessionOperation != ScanDebugRuntimeOperation.None)
            activeOperations.Add(sessionOperation);

        return new ScanDebugRuntimeOperationSnapshot(
            IsDeviceConnected,
            activeOperations);
    }

    private bool CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind command, IEnumerable<string>? captureRoles = null, bool skipTrialMotor = false)
        => !_isCleanedUp
            && IsMotionStateReady(command, skipTrialMotor)
            && (!IsSelectedChannelParameterApplyCommand(command) || HasDeviceKnownTimingForSelectedChannelParameterApply())
            && !(IsTimingHazardousDeviceCommand(command) && HasUnsafeDeviceTimingForActiveRoles(captureRoles ?? GetActiveRoles(BuildDebugChannelAssignment())))
            && GetRuntimeOperationGateResult(command).CanExecute;

    private static bool IsSelectedChannelParameterApplyCommand(ScanDebugRuntimeCommandKind command)
        => command is ScanDebugRuntimeCommandKind.ApplyParameters;

    private bool HasDeviceKnownTimingForSelectedChannelParameterApply()
        => _deviceTimingState.StateKind is ScanDeviceClockStateKind.DeviceKnown;

    private bool IsMotionStateReady(ScanDebugRuntimeCommandKind command, bool skipTrialMotor)
        => command == ScanDebugRuntimeCommandKind.StartScan && skipTrialMotor
            ? _motionRuntimeState.CanSampleWithoutMotor
            : !IsMotionProducingCommand(command) || !_motionRuntimeState.RequiresRead;

    private static bool IsMotionProducingCommand(ScanDebugRuntimeCommandKind command)
        => command is ScanDebugRuntimeCommandKind.StartScan
            or ScanDebugRuntimeCommandKind.EnableMotor
            or ScanDebugRuntimeCommandKind.MoveMotor
            or ScanDebugRuntimeCommandKind.ApplyMotorConfig
            or ScanDebugRuntimeCommandKind.AutoBlackAdjust
            or ScanDebugRuntimeCommandKind.AutoWhiteAdjust
            or ScanDebugRuntimeCommandKind.AutoCalibrate
            or ScanDebugRuntimeCommandKind.AutoFocus
            or ScanDebugRuntimeCommandKind.StartManualFocus;

    private static bool IsTimingHazardousDeviceCommand(ScanDebugRuntimeCommandKind command)
        => command is ScanDebugRuntimeCommandKind.StartScan
            or ScanDebugRuntimeCommandKind.ApplyIllumination
            or ScanDebugRuntimeCommandKind.EnableMotor
            or ScanDebugRuntimeCommandKind.MoveMotor
            or ScanDebugRuntimeCommandKind.ApplyMotorConfig
            or ScanDebugRuntimeCommandKind.AutoBlackAdjust
            or ScanDebugRuntimeCommandKind.AutoWhiteAdjust
            or ScanDebugRuntimeCommandKind.AutoCalibrate
            or ScanDebugRuntimeCommandKind.AutoFocus
            or ScanDebugRuntimeCommandKind.StartManualFocus
            or ScanDebugRuntimeCommandKind.DeviceGlobalWrite;

    private bool HasUnsafeDeviceTimingForActiveRoles(IEnumerable<string> activeRoles)
        => _deviceTimingState.StateKind is ScanDeviceClockStateKind.Edited or ScanDeviceClockStateKind.ReadRequired
            || activeRoles.Any(_deviceTimingState.IsRevalidationRequired);

    private bool TryClaimRuntimeOperation(
        ScanDebugRuntimeCommandKind command,
        out ScanDebugRuntimeOperationClaims.ScanDebugRuntimeOperationLease? lease)
    {
        lease = null;
        if (_isCleanedUp)
            return false;

        if (!IsMotionStateReady(command, _trialCaptureContext?.SkipMotor == true))
            return false;
        if (IsSelectedChannelParameterApplyCommand(command) && !HasDeviceKnownTimingForSelectedChannelParameterApply())
            return false;
        if (IsTimingHazardousDeviceCommand(command) && HasUnsafeDeviceTimingForActiveRoles(GetActiveRoles(BuildDebugChannelAssignment())))
            return false;

        return _runtimeOperationClaims.TryClaim(CreateDerivedRuntimeOperationSnapshot(), command, out lease, out _);
    }

    private void ClearRuntimeOperationClaims()
        => _runtimeOperationClaims.ClearDeviceBoundClaims();

    private void OnSessionCoordinatorSnapshotChanged(object? sender, ScannerDeviceSessionSnapshot snapshot)
    {
        if (_isCleanedUp)
            return;

        _dispatcher.TryEnqueue(() =>
        {
            if (!_isCleanedUp && ReferenceEquals(snapshot, _sessionCoordinator.Snapshot))
                ApplySessionCoordinatorSnapshot(snapshot);
        });
    }

    private void ApplySessionCoordinatorSnapshot(ScannerDeviceSessionSnapshot snapshot)
    {
        if (snapshot.State == ScannerSessionState.Connecting)
        {
            IsConnecting = true;
            IsConnected = false;
            NotifyRuntimeOperationAvailabilityChanged();
            return;
        }

        if (snapshot.State is ScannerSessionState.Connected or ScannerSessionState.Running)
        {
            if (!string.Equals(_calibrationDeviceSessionId, snapshot.DeviceId, StringComparison.Ordinal))
            {
                _calibrationDeviceSessionId = snapshot.DeviceId;
                Interlocked.Increment(ref _calibrationDeviceSessionGeneration);
            }
            IsConnecting = false;
            IsConnected = true;
            SwitchToConnectedSession();
            NotifyRuntimeOperationAvailabilityChanged();
            NotifyCaptureEvidenceChanged();
            return;
        }

        _scanCts?.Cancel();
        _autoFocusCts?.Cancel();
        _autoCalibrationCts?.Cancel();
        Interlocked.Increment(ref _calibrationDeviceSessionGeneration);
        _calibrationDeviceSessionId = null;
        NotifyCaptureEvidenceChanged();
        InvalidatePendingCalibrationIfStale();
        _manualFocusCts?.Cancel();
        _focusMappingTestCts?.Cancel();
        _motionRuntimeState.AdvanceSession();
        NotifyMotionFreshnessChanged();
        ClearRuntimeOperationClaims();
        SwitchToDiscoverySession();
        IsConnecting = false;
        IsConnected = false;
        ResetIlluminationInputs();
        ResetMotionInputs();
        ClearDngAlignmentWarning();
        NotifyRuntimeOperationAvailabilityChanged();
    }

    private bool CanStartScan() =>
        CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.StartScan)
        && HasSelectedAcquisitionChannels()
        && !HasMissingAcquisitionChannelMapping()
        && IsCaptureModeCompatibleWithSelection()
        && TryParseRequestedRows(out _);

    private bool CanStopScan() => IsRunning && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.StopScan);

    private bool CanExportDng() =>
        CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ExportDng) && SelectedSampleOutput is not null;

    private IReadOnlyDictionary<string, ScanChannelCalibrationProfile> BuildCapturedDngProfiles(ScanWorkflowResult result, ScanChannelAssignment assignment)
    {
        if (ReferenceEquals(result, _lastWorkflowResult) && _lastWorkflowCalibrationProfiles is { } capturedProfiles)
            return capturedProfiles;

        var saved = _calibrationProfiles.Snapshot;
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile>(saved.Profiles, StringComparer.OrdinalIgnoreCase);
        foreach (var capture in result.Passes)
        {
            var role = capture.Provenance?.ChannelRole ?? (capture.LedChannelIndex < assignment.Roles.Count
                ? assignment.Roles[capture.LedChannelIndex] : ScanChannelRoleHelper.UnusedRole);
            if (string.Equals(role, "White", StringComparison.OrdinalIgnoreCase))
            {
                var source = capture.Provenance?.WhiteLightSource ?? WhiteLightSource.DedicatedLed;
                var sourceProfile = saved.WhiteChannelSettings?.GetSourceSettings(source)?.Profile;
                if (sourceProfile is not null)
                    profiles[role] = sourceProfile;
                else if (saved.WhiteChannelSettings is not null || source != WhiteLightSource.DedicatedLed)
                    profiles.Remove(role);
            }
            if (capture.Provenance?.SubmittedParameters is { } parameters && profiles.TryGetValue(role, out var profile))
                profiles[role] = profile with { Parameters = parameters };
        }
        return profiles;
    }

    private IReadOnlyDictionary<string, ScanChannelCalibrationProfile> CaptureWorkflowCalibrationProfiles(ScanWorkflowRequest request)
    {
        var saved = _calibrationProfiles.Snapshot;
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase);
        var whiteSource = request.AcquisitionSettings?.WhiteChannelSettings?.Source ?? WhiteLightSource.DedicatedLed;
        for (var index = 0; index < request.PassChannelRoles.Length; index++)
        {
            var role = request.PassChannelRoles[index];
            if (!ScanChannelRoleHelper.IsActiveRole(role)) continue;
            saved.Profiles.TryGetValue(role, out var profile);
            if (_trialCaptureContext is not null && TryGetCaptureProfile(role, out var trialProfile))
                profile = trialProfile;
            else if (string.Equals(role, "White", StringComparison.OrdinalIgnoreCase))
            {
                if (saved.WhiteChannelSettings is not null)
                    profile = saved.WhiteChannelSettings.GetSourceSettings(whiteSource)?.Profile;
                else if (whiteSource != WhiteLightSource.DedicatedLed)
                    profile = null;
            }
            if (profile is not null)
                profiles[role] = index < request.PassParameterProfiles.Length
                    ? profile with { Parameters = request.PassParameterProfiles[index] } : profile;
        }
        return profiles;
    }

    private (string Role, ushort ExposureTicks, uint SysClockKhz, ScanChannelCalibrationProfile? Profile) CaptureMonochromeMetadata(
        string role, ScanChannelCalibrationProfile? submittedWhiteProfile = null)
    {
        if (submittedWhiteProfile is not null)
            return (role, submittedWhiteProfile.Parameters.ExposureTicks, submittedWhiteProfile.Parameters.SysClockKhz, submittedWhiteProfile);

        ushort.TryParse(ExposureTicks, out var exposureTicks);
        uint.TryParse(SysClockKhz, out var sysClockKhz);
        var profile = TryGetCaptureProfile(role, out var selectedProfile) ? selectedProfile : null;
        return (role, exposureTicks, sysClockKhz, profile);
    }

    private (string Role, ushort ExposureTicks, uint SysClockKhz, ScanChannelCalibrationProfile? Profile) GetMonochromeDngExportMetadata()
        => _displayedCaptureEvidence?.MonochromeMetadata ?? CaptureMonochromeMetadata(SelectedCalibrationChannel);

    private async Task<ScanDngExportResult?> WriteSampleDngAsync(Windows.Storage.StorageFolder folder, SampleOutput source,
        ScanDngExportMode mode, CancellationToken cancellationToken)
    {
        var metadata = await source.Metadata.WaitAsync(cancellationToken);
        if (source is MonochromeSample mono)
        {
            await _channelImages.ExportMonochromeDngAsync(folder, mono.Pixels, mono.Rows, mono.ExposureTicks,
                mono.SysClockKhz, mono.Channels, mono.Profile, cancellationToken, metadata);
            return null;
        }

        var workflow = (WorkflowSample)source;
        return await _channelImages.ExportDngChannelsAsync(folder, workflow.Result, workflow.Assignment,
            ScanChannelAlignmentMode.Ecc, mode, workflow.Profiles, cancellationToken, metadata);
    }

    private bool CanConnectDevices()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ConnectDevices) && IsDevicesPresent && !IsDeviceConnected && !IsConnecting;

    private bool CanDisconnectDevices()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.DisconnectDevices) && IsDeviceConnected && !IsConnecting;

    private bool CanApplyParameters()
        => HasDeviceKnownTimingForSelectedChannelParameterApply()
            && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplyParameters);

    private bool CanApplyDeviceClock()
        => TryParseSysClockMhzText(SysClockMhz, out _)
            && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplyDeviceClock);

    private bool CanRefreshIllumination()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.RefreshIllumination);

    private bool CanApplyIllumination()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplyIllumination);

    // Turning off both masks neither programs pulse timing nor depends on the clock
    // editor. It still requires the normal connected, exclusive illumination claim.
    private bool CanTurnOffIllumination()
        => !_isCleanedUp && GetRuntimeOperationGateResult(ScanDebugRuntimeCommandKind.ApplyIllumination).CanExecute;

    private bool CanRefreshMotion()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.RefreshMotion);

    private bool CanEnableMotor()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.EnableMotor);

    private bool CanDisableMotor()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.DisableMotor);

    private bool CanMoveMotor(string? motorDisplayId)
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.MoveMotor)
            && TryParseMotorTarget(motorDisplayId, out var motorId, out _, out _)
            && TryBuildMotorMoveRequest(motorId, out _, out _);

    private bool CanStopMotor()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.StopMotor);

    private bool CanApplyMotorConfig()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplyMotorConfig);

    private bool CanAutoBlackAdjust()
        => !IsCalibrationAwaitingReview
            && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.AutoBlackAdjust)
            && IsRoiEditCandidateValid(ScanRoiOperationOwner.AdcCalibration);

    private bool CanAutoWhiteAdjust()
        => !IsCalibrationAwaitingReview
            && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.AutoWhiteAdjust)
            && IsRoiEditCandidateValid(ScanRoiOperationOwner.AdcCalibration);

    private bool CanAutoCalibrate()
        => !IsCalibrationAwaitingReview
            && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.AutoCalibrate)
            && IsRoiEditCandidateValid(ScanRoiOperationOwner.AdcCalibration);

    private bool CanRunAutoFocus()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.AutoFocus)
           && IsRoiEditCandidateValid(ScanRoiOperationOwner.AutoFocus)
           && TryBuildAutofocusRequest(out _, out _);

    private bool CanRunFilmProfileLifecycleOperation()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.NewFilmProfile);

    private bool CanSaveFilmProfile() => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.SaveFilmProfileJson);

    public bool CanSaveFilmProfileFile => CanSaveFilmProfile();
    public bool CanSaveFilmProfileForScan => CanSaveFilmProfile() && !RequiresIncompleteProfileSave;

    public long FilmProfileExportVersion { get; private set; }

    public async Task<bool> EnsureSavedFilmProfileForScanAsync()
    {
        if (!CanSaveFilmProfileForScan)
            return false;
        if (HasMatchingSavedFilmProfile())
            return true;

        var exportVersion = FilmProfileExportVersion;
        await SaveFilmProfileJsonCommand.ExecuteAsync(null);
        return FilmProfileExportVersion > exportVersion && HasMatchingSavedFilmProfile();
    }

    private bool HasMatchingSavedFilmProfile()
    {
        var snapshot = _filmProfileWorkspace.Snapshot;
        return !HasUnsavedWorkbenchEdits && !RequiresIncompleteProfileSave
            && !_isNewFilmProfilePendingExport
            && !HasFilmProfileEditorInputChanges()
            && _filmProfileWorkspace.LastSavedDocument is { } saved
            && snapshot.CurrentDraft.HasSameContentAs(ScanFilmProfileDraft.FromDocument(saved).Draft);
    }

    public string FilmProfileSaveHintText => !CanSaveFilmProfileFile
        ? "ScanDebug_SaveHintBusy".GetLocalizedOrFallback("Save after the current operation finishes.")
        : RequiresIncompleteProfileSave
            ? "ScanDebug_SaveHintIncomplete".GetLocalizedOrFallback("Save now and finish the remaining settings before scanning.")
            : "ScanDebug_SaveHintReady".GetLocalizedOrFallback("Save and continue to Scan.");

    private bool CanLoadFilmProfile()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.LoadFilmProfileJson);

    private bool CanApplyStagedFilmProfileImportCommand()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplyStagedFilmProfileImport)
            && HasStagedFilmProfileImport
            && IsStagedFilmProfileImportValid;

    private bool CanDiscardStagedFilmProfileImport()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.DiscardStagedFilmProfileImport)
            && HasPendingFilmProfileImportResult;

    private bool CanValidateFilmProfile()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ValidateFilmProfile);

    private bool CanSaveChannelProfile()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.SaveChannelProfile);

    private bool CanClearChannelProfile()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ClearChannelProfile)
            && HasSelectedCalibrationProfile();

    private bool CanSaveColumnSampleAsBlackLevel()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.SaveColumnSampleAsBlackLevel)
            && HasCurrentColumnSample();

    private bool CanSaveColumnSampleAsWhiteLevel()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.SaveColumnSampleAsWhiteLevel)
            && HasCurrentColumnSample();

    private bool CanEditProfileDraft()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.ApplySelectedRoiInputs);

    private bool CanEditAdcRoiDraft()
        => CanEditProfileDraft() && IsRoiNumericChannelReady() && IsAdcRoiSelection(SelectedAdcRoiSelection);

    private bool CanEditFocusRoiDraft()
        => CanEditProfileDraft() && IsRoiNumericChannelReady() && IsFocusRoiSelection(SelectedFocusRoiSelection);

    [RelayCommand(CanExecute = nameof(CanExportDng), IncludeCancelCommand = true)]
    private async Task ExportDng(CancellationToken cancellationToken)
    {
        var source = SelectedSampleOutput;
        if (source is null || !TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ExportDng, out var runtimeClaim))
            return;

        var mode = SelectedDebugDngExportMode;
        var view = _isShowingBaseline ? "baseline" : _frozenObservation is null ? "live" : "frozen";
        var latestId = _completedSampleOutput?.Id;
        _exportingSample = source;
        IsOutputOperationRunning = true;
        try
        {
            var folder = await _channelImages.PickDngExportFolderAsync();
            if (folder is null)
            {
                StatusText = "ScanDebug_Runtime_StatusExportCanceled".GetLocalized();
                ClearDngAlignmentWarning();
                return;
            }

            var exportResult = await WriteSampleDngAsync(folder, source, mode, cancellationToken);
            _logger.TryLog(PrismLogLevel.Info, "ScanDebug.DngExport", $"view={view}, capture={source.Id:N}, latest={latestId:N}, channels={source.Channels}, rows={source.Rows}");
            if (exportResult is null)
            {
                StatusText = "ScanDebug_Runtime_StatusMonochromeDngExported".GetLocalizedFormat(folder.Path);
                ClearDngAlignmentWarning();
                return;
            }

            if (exportResult.HasAlignmentWarning)
            {
                var affectedChannels = FormatDngAffectedChannelRoles(exportResult);
                StatusText = "Scan_Runtime_StatusDngExportedWithAlignmentWarning".GetLocalizedFormat(folder.Path, affectedChannels);
                SetDngAlignmentWarning("Scan_Runtime_DngAlignmentWarningText".GetLocalizedFormat(affectedChannels));
            }
            else
            {
                StatusText = "Scan_Runtime_StatusDngExported".GetLocalizedFormat(folder.Path);
                ClearDngAlignmentWarning();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StatusText = "ScanDebug_Runtime_StatusExportCanceled".GetLocalized();
            ClearDngAlignmentWarning();
        }
        catch (Exception ex)
        {
            StatusText = "ScanDebug_Runtime_StatusExportFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure("DngExport", StatusText);
            ClearDngAlignmentWarning();
        }
        finally
        {
            _exportingSample = null;
            runtimeClaim?.Dispose();
            IsOutputOperationRunning = false;
            NotifySampleOutputChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanConnectDevices))]
    private async Task ConnectDevices()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ConnectDevices, out var runtimeClaim))
            return;

        try
        {
            if (_sessionCoordinator.IsConnectBlockedByUsbDebug())
            {
                await RequestNoticeAsync(
                    "Shared_Dialog_UsbBusy/Title".GetLocalized(),
                    "Shared_Dialog_UsbBusy_ScanDebugBlockedByUsbDebug/Content".GetLocalized(),
                    "Shared_Dialog_Ok/CloseButtonText".GetLocalized());
                StatusText = "ScanDebug_Runtime_StatusUsbDebugActive".GetLocalized();
                ReportOperationFailure("Connection", StatusText);
                return;
            }

            IsConnecting = true;
            var result = await _sessionCoordinator.ConnectAsync(CancellationToken.None);
            if (!result.Success)
            {
                StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message);
                ReportOperationFailure("Connection", StatusText);
                return;
            }

            SwitchToConnectedSession();

            IsConnected = true;
            StatusText = "ScanDebug_Runtime_StatusLoadingParameters".GetLocalized();

            var statusNotes = new List<string>();

            await EnsureDeviceSettingsInitializedAsync();
            await _calibrationProfiles.InitializeAsync(CancellationToken.None);
            var selectedCalibrationChannel = await _calibrationProfiles.GetSelectedChannelAsync(CancellationToken.None);
            if (!string.IsNullOrWhiteSpace(selectedCalibrationChannel)
                && CalibrationChannelOptions.Contains(selectedCalibrationChannel, StringComparer.OrdinalIgnoreCase))
            {
                SelectedCalibrationChannel = selectedCalibrationChannel;
            }

            try
            {
                var snapshot = await _parameters.LoadAsync(_session, _session.ConnectionToken);
                ApplySnapshotToInputs(snapshot);
                SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
                statusNotes.Add("ScanDebug_Runtime_StatusParametersLoaded".GetLocalized());
            }
            catch (Exception ex)
            {
                statusNotes.Add("ScanDebug_Runtime_StatusParameterLoadUnavailable".GetLocalizedFormat(ex.Message));
                ReportOperationFailure("Parameters", statusNotes[^1]);
            }

            await HandleSelectedCalibrationChannelChangedAsync(SelectedCalibrationChannel, Volatile.Read(ref _calibrationProjectionVersion));

            try
            {
                await LoadIlluminationStateAsync(_session.ConnectionToken);
                statusNotes.Add("ScanDebug_Runtime_StatusIlluminationLoaded".GetLocalized());
            }
            catch (Exception ex)
            {
                ResetIlluminationInputs();
                statusNotes.Add("ScanDebug_Runtime_StatusIlluminationUnavailable".GetLocalizedFormat(ex.Message));
                ReportOperationFailure("Illumination", statusNotes[^1]);
            }

            try
            {
                await LoadMotionStateAsync(_session.ConnectionToken);
                statusNotes.Add("ScanDebug_Runtime_StatusMotionLoaded".GetLocalized());
            }
            catch (Exception ex)
            {
                ResetMotionInputs();
                statusNotes.Add("ScanDebug_Runtime_StatusMotionUnavailable".GetLocalizedFormat(ex.Message));
                ReportOperationFailure("Motion", statusNotes[^1]);
            }

            if (_selectedFilmAcquisitionSettings is not null)
                ApplyProfileAcquisitionSettings(_selectedFilmAcquisitionSettings);

            if (IsWarmUpEnabled)
            {
                var warmUpResult = await _sessionCoordinator.SetWarmUpAsync(true, _session.ConnectionToken);
                statusNotes.Add(warmUpResult.Success ? "ScanDebug_Runtime_StatusWarmUpEnabled".GetLocalized() : "ScanDebug_Runtime_StatusWarmUpFailed".GetLocalizedFormat(ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(warmUpResult.Message)));
                if (!warmUpResult.Success)
                    ReportOperationFailure("WarmUp", statusNotes[^1]);
            }

            StatusText = statusNotes.Count > 0
                ? "ScanDebug_Runtime_StatusConnectedWithNotes".GetLocalizedFormat(string.Join(". ", statusNotes))
                : "ScanDebug_Runtime_StatusConnected".GetLocalized();
        }
        catch (Exception ex)
        {
            await _sessionCoordinator.DisconnectAsync(CancellationToken.None);
            SwitchToDiscoverySession();
            IsConnected = false;
            StatusText = "ScanDebug_Runtime_StatusConnectFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure("Connection", StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsConnecting = false;
            ConnectDevicesCommand.NotifyCanExecuteChanged();
            DisconnectDevicesCommand.NotifyCanExecuteChanged();
            StartScanCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanDisconnectDevices))]
    private async Task DisconnectDevices()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.DisconnectDevices, out var runtimeClaim))
            return;

        IsConnecting = true;
        try
        {
            _scanCts?.Cancel();

            if (IsWarmUpEnabled)
            {
                var warmUpResult = await _sessionCoordinator.SetWarmUpAsync(false, _session.ConnectionToken);
                _suppressWarmUpToggleCommand = true;
                try
                {
                    IsWarmUpEnabled = false;
                }
                finally
                {
                    _suppressWarmUpToggleCommand = false;
                }

                if (!warmUpResult.Success)
                {
                    StatusText = "ScanDebug_Runtime_StatusWarmUpDisableBeforeDisconnectFailed".GetLocalizedFormat(ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(warmUpResult.Message));
                    ReportOperationFailure("WarmUp", StatusText);
                }
            }

            var result = await _sessionCoordinator.DisconnectAsync(CancellationToken.None);
            if (!result.Success)
            {
                StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message);
                ReportOperationFailure("Disconnect", StatusText);
                return;
            }

            SwitchToDiscoverySession();
            IsConnected = false;
            ResetIlluminationInputs();
            ResetMotionInputs();
            ClearDngAlignmentWarning();
            StatusText = IsDevicesPresent ? "ScanDebug_Runtime_StatusDisconnectedReconnect".GetLocalized() : "ScanDebug_Runtime_StatusDisconnected".GetLocalized();
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsConnecting = false;
            ConnectDevicesCommand.NotifyCanExecuteChanged();
            DisconnectDevicesCommand.NotifyCanExecuteChanged();
            StartScanCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyDeviceClock))]
    private async Task ApplyDeviceClock()
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryParseSysClockMhzText(SysClockMhz, out var sysClockKhz))
        {
            StatusText = "ScanDebug_Runtime_StatusDeviceClockInvalid".GetLocalized();
            ReportOperationFailure("DeviceClock", StatusText);
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplyDeviceClock, out var runtimeClaim))
            return;

        IsApplyingDeviceClock = true;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusApplyingDeviceClock".GetLocalized();
            await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, token) =>
                {
                    await _parameters.ApplyGlobalClockAsync(session, sysClockKhz, token);
                    return true;
                },
                CancellationToken.None);

            SetConfirmedDeviceClock(sysClockKhz);
            if (TryParseSysClockMhzText(SysClockMhz, out var currentSysClockKhz) && currentSysClockKhz == sysClockKhz)
                SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown, GetKnownCalibrationChannelRoles()));
            _deviceParameterCommandGeneration++;
            NotifyCaptureEvidenceChanged();
            StatusText = "ScanDebug_Runtime_StatusDeviceClockUpdated".GetLocalized();
        }
        catch (OperationCanceledException)
        {
            SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.ReadRequired, GetKnownCalibrationChannelRoles()));
            StatusText = "ScanDebug_Runtime_StatusDeviceClockUpdateCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.ReadRequired, GetKnownCalibrationChannelRoles()));
            StatusText = "ScanDebug_Runtime_StatusDeviceClockUpdateFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure("DeviceClock", StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingDeviceClock = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyParameters))]
    private async Task ApplyParameters()
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        var now = DateTime.UtcNow;
        if (now - _lastApplyParametersAtUtc < ParameterApplyDebounceWindow)
        {
            StatusText = "ScanDebug_Runtime_StatusApplyIgnoredDebounce".GetLocalized();
            return;
        }

        var appliedChannelRole = SelectedCalibrationChannel;
        var appliedTimingState = _deviceTimingState;
        if (!HasDeviceKnownTimingForSelectedChannelParameterApply())
            return;

        if (!_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var snapshot, out var parseError))
        {
            StatusText = parseError;
            ReportOperationFailure("Parameters", StatusText);
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplyParameters, out var runtimeClaim))
            return;

        if (!CanSubmitCapturedSelectedChannelParameters(appliedTimingState, snapshot.SysClockKhz, appliedChannelRole))
        {
            runtimeClaim?.Dispose();
            return;
        }

        _lastApplyParametersAtUtc = now;

        IsApplyingParameters = true;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusApplyingParameters".GetLocalized();
            await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, token) =>
                {
                    await _parameters.ApplyAsync(session, snapshot, token);
                    return true;
                },
                CancellationToken.None);
            if (HasCurrentChannelParameterApplyClockContext(snapshot.SysClockKhz))
            {
                var revalidationRequiredChannelRoles = _deviceTimingState.RevalidationRequiredChannelRoles
                    .Where(role => !string.Equals(role, appliedChannelRole, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                SetDeviceTimingState(new ScanDeviceTimingState(
                    ScanDeviceClockStateKind.DeviceKnown,
                    revalidationRequiredChannelRoles));
            }
            _deviceParameterCommandGeneration++;
            NotifyCaptureEvidenceChanged();
            StatusText = "ScanDebug_Runtime_StatusParametersUpdated".GetLocalized();
        }
        catch (OperationCanceledException)
        {
            SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.ReadRequired, GetKnownCalibrationChannelRoles()));
            StatusText = "ScanDebug_Runtime_StatusParameterUpdateCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.ReadRequired, GetKnownCalibrationChannelRoles()));
            StatusText = "ScanDebug_Runtime_StatusParameterUpdateFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure("Parameters", StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingParameters = false;
        }
    }

    private bool CanSubmitCapturedSelectedChannelParameters(
        ScanDeviceTimingState appliedTimingState,
        uint appliedSysClockKhz,
        string appliedChannelRole)
        => appliedTimingState.StateKind is ScanDeviceClockStateKind.DeviceKnown
            && HasCurrentChannelParameterApplyClockContext(appliedSysClockKhz)
            && string.Equals(SelectedCalibrationChannel, appliedChannelRole, StringComparison.OrdinalIgnoreCase);

    private bool HasCurrentChannelParameterApplyClockContext(uint appliedSysClockKhz)
        => _deviceTimingState.StateKind is ScanDeviceClockStateKind.DeviceKnown
            && TryParseSysClockMhzText(SysClockMhz, out var currentSysClockKhz)
            && currentSysClockKhz == appliedSysClockKhz;

    [RelayCommand(CanExecute = nameof(CanRefreshIllumination))]
    private async Task RefreshIllumination()
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.RefreshIllumination, out var runtimeClaim))
            return;

        IsApplyingIllumination = true;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusRefreshingIllumination".GetLocalized();
            await LoadIlluminationStateAsync(_session.ConnectionToken);
            StatusText = "ScanDebug_Runtime_StatusIlluminationRefreshed".GetLocalized();
        }
        catch (OperationCanceledException)
        {
            StatusText = "ScanDebug_Runtime_StatusIlluminationRefreshCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            StatusText = "ScanDebug_Runtime_StatusIlluminationRefreshFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure("Illumination", StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingIllumination = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyIllumination))]
    private async Task ApplyIllumination()
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplyIllumination, out var runtimeClaim))
            return;

        if (!TryBuildRawIlluminationState(out var state, out var error))
        {
            runtimeClaim?.Dispose();
            StatusText = error;
            ReportOperationFailure("Illumination", StatusText);
            return;
        }

        await WriteEngineeringIlluminationAsync(state, runtimeClaim, raw: true);
    }

    [RelayCommand(CanExecute = nameof(CanRefreshMotion))]
    private async Task RefreshMotion()
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.RefreshMotion, out var runtimeClaim))
            return;

        IsApplyingMotion = true;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusRefreshingMotion".GetLocalized();
            await LoadMotionStateAsync(_session.ConnectionToken);
            StatusText = "ScanDebug_Runtime_StatusMotionRefreshed".GetLocalized();
        }
        catch (OperationCanceledException)
        {
            StatusText = "ScanDebug_Runtime_StatusMotionRefreshCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            StatusText = "ScanDebug_Runtime_StatusMotionRefreshFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure("Motion", StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingMotion = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEnableMotor))]
    private async Task EnableMotor(string? motorDisplayId)
    {
        await SetMotorEnabledCoreAsync(motorDisplayId, true);
    }

    [RelayCommand(CanExecute = nameof(CanDisableMotor))]
    private async Task DisableMotor(string? motorDisplayId)
    {
        await SetMotorEnabledCoreAsync(motorDisplayId, false);
    }

    [RelayCommand(CanExecute = nameof(CanMoveMotor))]
    private async Task MoveMotor(string? motorDisplayId)
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryParseMotorTarget(motorDisplayId, out var motorId, out var motorName, out var targetError))
        {
            StatusText = targetError;
            ReportOperationFailure("MotorMove", StatusText);
            return;
        }

        var producer = _motionRuntimeState.CaptureProducer();
        await EnsureDeviceSettingsInitializedAsync();
        if (!_motionRuntimeState.IsCurrent(producer))
            return;

        if (!TryBuildMotorMoveRequest(motorId, out var request, out var error))
        {
            StatusText = error;
            ReportOperationFailure(motorName, StatusText);
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.MoveMotor, out var runtimeClaim))
            return;

        if (!_motionRuntimeState.IsCurrent(producer))
        {
            runtimeClaim?.Dispose();
            return;
        }

        IsApplyingMotion = true;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusMotorMoveStarting".GetLocalizedFormat(motorName);
            await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, token) =>
                {
                    producer.CancellationToken.ThrowIfCancellationRequested();
                    await session.MoveMotorStepsAndWaitForCompletionAsync(motorId, request.Direction, request.Steps, request.IntervalNs, token);
                    return true;
                },
                producer.CancellationToken);
            await LoadMotionStateAsync(_session.ConnectionToken);
            StatusText = "ScanDebug_Runtime_StatusMotorMoveCompleted".GetLocalizedFormat(motorName);
        }
        catch (OperationCanceledException)
        {
            MarkMotionStateReadRequired();
            StatusText = "ScanDebug_Runtime_StatusMotorMoveCanceled".GetLocalizedFormat(motorName);
        }
        catch (Exception ex)
        {
            MarkMotionStateReadRequired();
            StatusText = "ScanDebug_Runtime_StatusMotorMoveFailed".GetLocalizedFormat(motorName, ex.Message);
            ReportOperationFailure(motorName, StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingMotion = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStopMotor))]
    private async Task StopMotor(string? motorDisplayId)
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryParseMotorTarget(motorDisplayId, out var motorId, out var motorName, out var error))
        {
            StatusText = error;
            ReportOperationFailure("MotorStop", StatusText);
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.StopMotor, out var runtimeClaim))
            return;

        IsApplyingMotion = true;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusMotorStopping".GetLocalizedFormat(motorName);
            await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, token) =>
                {
                    await session.StopMotorAsync(motorId, token);
                    return true;
                },
                CancellationToken.None);
            await LoadMotionStateAsync(_session.ConnectionToken, requireIdleConfirmationOnFailure: true);
            StatusText = "ScanDebug_Runtime_StatusMotorStopSent".GetLocalizedFormat(motorName);
        }
        catch (OperationCanceledException)
        {
            MarkMotionStateReadRequired();
            StatusText = "ScanDebug_Runtime_StatusMotorStopCanceled".GetLocalizedFormat(motorName);
        }
        catch (Exception ex)
        {
            MarkMotionStateReadRequired();
            StatusText = "ScanDebug_Runtime_StatusMotorStopFailed".GetLocalizedFormat(motorName, ex.Message);
            ReportOperationFailure(motorName, StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingMotion = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyMotorConfig))]
    private async Task ApplyMotorConfig(string? motorDisplayId)
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryParseMotorTarget(motorDisplayId, out var motorId, out var motorName, out var error))
        {
            StatusText = error;
            ReportOperationFailure("MotorConfig", StatusText);
            return;
        }

        var producer = _motionRuntimeState.CaptureProducer();
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplyMotorConfig, out var runtimeClaim))
            return;

        IsApplyingMotion = true;
        try
        {
            if (!_motionRuntimeState.IsCurrent(producer))
                return;
            StatusText = "ScanDebug_Runtime_StatusMotorConfigApplying".GetLocalizedFormat(motorName);
            await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, token) =>
                {
                    producer.CancellationToken.ThrowIfCancellationRequested();
                    await session.ApplyMotorConfigAsync(motorId, token);
                    return true;
                },
                producer.CancellationToken);
            await LoadMotionStateAsync(_session.ConnectionToken);
            StatusText = "ScanDebug_Runtime_StatusMotorConfigApplied".GetLocalizedFormat(motorName);
        }
        catch (OperationCanceledException)
        {
            MarkMotionStateReadRequired();
            StatusText = "ScanDebug_Runtime_StatusMotorConfigCanceled".GetLocalizedFormat(motorName);
        }
        catch (Exception ex)
        {
            MarkMotionStateReadRequired();
            StatusText = "ScanDebug_Runtime_StatusMotorConfigFailed".GetLocalizedFormat(motorName, ex.Message);
            ReportOperationFailure(motorName, StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingMotion = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanAutoBlackAdjust))]
    private Task AutoBlackAdjust()
        => RunAutoCalibrationAsync((session, snapshot, roiSettings, prompt, status, applied, frame, ct) => _autoCalibration.AutoBlackAdjustCandidateAsync(session, snapshot, roiSettings, prompt, status, applied, frame, ct), "ScanDebug_Runtime_StatusAutoBlackCompleted".GetLocalized(), ScanDebugRuntimeCommandKind.AutoBlackAdjust);

    [RelayCommand(CanExecute = nameof(CanAutoWhiteAdjust))]
    private Task AutoWhiteAdjust()
        => RunAutoCalibrationAsync((session, snapshot, roiSettings, prompt, status, applied, frame, ct) => _autoCalibration.AutoWhiteAdjustCandidateAsync(session, snapshot, roiSettings, prompt, status, applied, frame, ct), "ScanDebug_Runtime_StatusAutoWhiteCompleted".GetLocalized(), ScanDebugRuntimeCommandKind.AutoWhiteAdjust);

    [RelayCommand(CanExecute = nameof(CanAutoCalibrate))]
    private Task AutoCalibrate()
        => RunAutoCalibrationAsync((session, snapshot, roiSettings, prompt, status, applied, frame, ct) => _autoCalibration.AutoCalibrateCandidateAsync(session, snapshot, roiSettings, prompt, status, applied, frame, ct), "ScanDebug_Runtime_StatusAutoCalibrationCompleted".GetLocalized(), ScanDebugRuntimeCommandKind.AutoCalibrate);

    private bool CanCopyCalibrationProfileFromChannel()
        => !string.IsNullOrWhiteSpace(SelectedCalibrationChannel)
           && !string.IsNullOrWhiteSpace(SelectedCalibrationCopySourceChannel)
           && !string.Equals(SelectedCalibrationChannel, SelectedCalibrationCopySourceChannel, StringComparison.OrdinalIgnoreCase)
           && TryGetCalibrationProfile(SelectedCalibrationCopySourceChannel, out _);

    [RelayCommand(CanExecute = nameof(CanCopyCalibrationProfileFromChannel))]
    private void CopyCalibrationProfileFromChannel()
    {
        if (!CanCopyCalibrationProfileFromChannel()
            || !TryGetCalibrationProfile(SelectedCalibrationCopySourceChannel!, out var sourceProfile))
        {
            return;
        }

        _copiedUnverifiedCalibrationProfiles[SelectedCalibrationChannel] = sourceProfile;
        var previousProjectionVersion = Volatile.Read(ref _calibrationProjectionVersion);
        AdvanceCalibrationProjectionVersion();
        ApplyCalibrationProfileProjection(sourceProfile);
        ReconcileSelectedCalibrationChannelProjection(SelectedCalibrationChannel, previousProjectionVersion);
        RefreshInvalidatedSelectedCalibrationChannelLoad(SelectedCalibrationChannel);
        RefreshCalibrationChannelItems();
        NotifyChannelProfileOverviewChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSaveChannelProfile))]
    private async Task SaveChannelProfile()
    {
        if (!_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var snapshot, out var error))
        {
            StatusText = error;
            ReportOperationFailure("ChannelProfile", StatusText);
            return;
        }

        var channelRole = SelectedCalibrationChannel;

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.SaveChannelProfile, out var runtimeClaim))
            return;

        IsCalibrationRepositoryOperationRunning = true;
        try
        {
            await SaveSelectedCalibrationProfileAsync(snapshot, channelRole);
            if (IsCurrentCalibrationChannel(channelRole))
                StatusText = "ScanDebug_Runtime_StatusCalibrationChannelProfileSaved".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole));
        }
        catch (Exception ex)
        {
            if (IsCurrentCalibrationChannel(channelRole))
            {
                StatusText = "ScanDebug_Runtime_StatusSaveChannelProfileFailed".GetLocalizedFormat(ex.Message);
                ReportOperationFailure("ChannelProfile", StatusText);
            }
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsCalibrationRepositoryOperationRunning = false;
            RefreshInvalidatedSelectedCalibrationChannelLoad(SelectedCalibrationChannel, preserveStatus: !IsCurrentCalibrationChannel(channelRole));
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearChannelProfile))]
    private async Task ClearChannelProfile()
    {
        var channelRole = SelectedCalibrationChannel;
        if (string.IsNullOrWhiteSpace(channelRole))
        {
            StatusText = "ScanDebug_Runtime_StatusCalibrationChannelEmpty".GetLocalized();
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ClearChannelProfile, out var runtimeClaim))
            return;

        IsCalibrationRepositoryOperationRunning = true;
        try
        {
            var channelDisplayName = GetCalibrationChannelDisplayName(channelRole);
            if (TryGetSavedCalibrationProfile(channelRole, out _)
                && !await RequestCalibrationPromptAsync(new ScanCalibrationPrompt(
                    "ScanDebug_ChannelCalibrationRemoveConfirmationTitle".GetLocalized(),
                    "ScanDebug_ChannelCalibrationRemoveConfirmationMessage".GetLocalizedFormat(channelDisplayName),
                    "ScanDebug_ChannelCalibrationRemoveConfirmationRemoveButton".GetLocalized(),
                    "ScanDebug_ChannelCalibrationRemoveConfirmationCancelButton".GetLocalized())))
            {
                if (IsCurrentCalibrationChannel(channelRole))
                    StatusText = "ScanDebug_Runtime_StatusCalibrationChannelRemoveCanceled".GetLocalizedFormat(channelDisplayName);
                return;
            }

            AdvanceCalibrationProjectionVersion();
            await PrepareWhitePresetWriteAsync(channelRole);
            var removed = await _calibrationProfiles.ClearProfileAsync(channelRole, CancellationToken.None);
            AdvanceCalibrationProjectionVersion();
            _copiedUnverifiedCalibrationProfiles.Remove(channelRole);
            if (string.Equals(channelRole, _selectedCalibrationEditorReferenceRole, StringComparison.OrdinalIgnoreCase))
                ClearSelectedCalibrationEditorBaseline();
            RefreshCalibrationChannelItems();
            NotifyChannelProfileOverviewChanged();
            if (!IsCurrentCalibrationChannel(channelRole))
                return;

            if (removed)
            {
                _roiSettings = ScanCalibrationRoiSettings.CreateDefault();
                RefreshRoiStatus();
            }
            RefreshColumnSampleStatus();
            RefreshPreviewIfPossible();
            CalibrationChannelStatusText = removed
                ? "ScanDebug_Runtime_CalibrationChannel_ProfileCleared".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole))
                : "ScanDebug_Runtime_CalibrationChannel_NoSavedProfile".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole));
            StatusText = removed
                ? "ScanDebug_Runtime_StatusCalibrationChannelProfileCleared".GetLocalizedFormat(channelDisplayName)
                : "ScanDebug_Runtime_StatusCalibrationChannelNoSavedProfile".GetLocalizedFormat(channelDisplayName);
        }
        catch (Exception ex)
        {
            if (IsCurrentCalibrationChannel(channelRole))
            {
                StatusText = "ScanDebug_Runtime_StatusClearChannelProfileFailed".GetLocalizedFormat(ex.Message);
                ReportOperationFailure("ChannelProfile", StatusText);
            }
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsCalibrationRepositoryOperationRunning = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveFilmProfile))]
    private async Task SaveFilmProfileJson(string? mode)
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.SaveFilmProfileJson, out var runtimeClaim))
            return;

        try
        {
            var target = mode == "SaveAs" ? null : _filmProfileSaveTarget;
            if (!SynchronizeFilmProfileDraftFromInputs() || RequiresIncompleteProfileSave)
            {
                await SaveIncompleteProfileAsync(target);
                return;
            }

            var export = _filmProfileWorkspace.BuildExportDocument();
            SetCurrentFilmProfileValidation(export.Document.Validation);
            if (!export.Document.CanApply)
            {
                _hasInvalidFilmProfileInput = true;
                await SaveIncompleteProfileAsync(target);
                return;
            }

            // Retain the imported film data during inspection. Only the saved copy
            // adopts the device-owned transport mapping, so canceling leaves it clean.
            var exportDocument = export.Document.Document!;
            if (exportDocument.AcquisitionSettings is { } acquisition)
                exportDocument = exportDocument with
                {
                    AcquisitionSettings = acquisition with
                    {
                        ScanMotorId = _deviceSettings.Settings.Normalize().DefaultScanMotorId!.Value
                    }
                };
            var sourceDraft = _filmProfileWorkspace.Snapshot.CurrentDraft;
            var sourceInputs = CaptureFilmProfileEditorInputs();
            var exported = await _filmProfileFiles.ExportAsync(exportDocument, _terminalCleanupCts.Token, target);

            if (_isCleanedUp) return;
            if (exported.WasCanceled)
            {
                RefreshFilmProfileWorkspaceProjection();
                return;
            }

            // An unfinished edit can change the text without publishing a new typed draft.
            if (exported.Profile is { } saved
                && (!ReferenceEquals(sourceDraft, _filmProfileWorkspace.Snapshot.CurrentDraft)
                    || !HaveIdenticalEditorInputs(sourceInputs, CaptureFilmProfileEditorInputs())))
                MarkExportedWithPendingEdits(saved, sourceDraft, sourceInputs);
            else
                _filmProfileWorkspace.MarkExported(exported.Profile ?? throw new InvalidOperationException("The saved configuration document was not returned."));
            _filmProfileSaveTarget = exported.SaveTarget;
            FilmProfileFileName = exported.FileName;
            _savedEditState = null;
            ScanEditor?.AcceptPendingScanInputs(null);
            _isNewFilmProfilePendingExport = false;
            FilmProfileExportVersion++;
            PublishProfileSaved();
        }
        catch (OperationCanceledException) when (_terminalCleanupCts.IsCancellationRequested) { }
        catch (Exception ex) when (!_isCleanedUp)
        {
            RefreshFilmProfileWorkspaceProjection();
            PublishFilmProfileOperation("ScanDebug_Runtime_StatusSaveFilmProfileFailed".GetLocalizedFormat(ex.Message), InfoBarSeverity.Error);
        }
        finally
        {
            runtimeClaim?.Dispose();
        }
    }

    private void MarkExportedWithPendingEdits(ScanFilmParameterProfileSet saved, ScanFilmProfileDraft source, ScanFilmProfileEditorInputs inputs)
    {
        // Adopt the file identity (including Save As) while leaving newer values and
        // validation in the editor. The saved file remains the baseline for undo.
        var current = _filmProfileWorkspace.Snapshot.CurrentDraft;
        var newerDraft = current.HasSameContentAs(source)
            ? ScanFilmProfileDraft.FromDocument(saved).Draft
            : new ScanFilmProfileDraft(current.ProfileName == source.ProfileName ? saved.ProfileName : current.ProfileName,
                saved.SavedAtUtc, current.ChannelProfiles, current.SelectedCalibrationChannel,
                current.AcquisitionSettings, current.ScanRecipeSettings);
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            if (FilmProfileName == inputs.GlobalInputs[nameof(FilmProfileName)])
                FilmProfileName = saved.ProfileName;
            _lastProjectedFilmProfileDraft = newerDraft;
            _lastEditorAuthoredFilmProfileDraft = newerDraft;
            _filmProfileWorkspace.MarkExported(saved, newerDraft);
            var global = new Dictionary<string, string>(inputs.GlobalInputs, StringComparer.Ordinal)
            {
                [nameof(FilmProfileName)] = saved.ProfileName
            };
            AcceptFilmProfileEditorInputBaseline(inputs with { GlobalInputs = global });
        }
        finally { _isSynchronizingFilmProfileWorkspace = wasSynchronizing; }
    }

    [RelayCommand(CanExecute = nameof(CanLoadFilmProfile))]
    private async Task LoadFilmProfileJson()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.LoadFilmProfileJson, out var runtimeClaim))
            return;

        IsFilmProfileOperationRunning = true;
        var workspaceSnapshot = _filmProfileWorkspace.Snapshot;
        try
        {
            if (_isCleanedUp
                || !ReferenceEquals(workspaceSnapshot, _filmProfileWorkspace.Snapshot))
                return;

            var originalInputs = CaptureFilmProfileEditorInputs();
            var originalScanInputs = ScanEditor?.CapturePendingScanInputs();
            bool CanReplace()
            {
                if (!IsWorkbenchHostCurrent) return false;
                if (ReferenceEquals(workspaceSnapshot, _filmProfileWorkspace.Snapshot)
                    && HaveIdenticalEditorInputs(originalInputs, CaptureFilmProfileEditorInputs())
                    && originalScanInputs == ScanEditor?.CapturePendingScanInputs())
                    return true;
                PublishFilmProfileOperation("ScanDebug_ProfileOpenSuperseded".GetLocalized(), InfoBarSeverity.Informational);
                return false;
            }

            var imported = await _filmProfileFiles.ImportAsync(_terminalCleanupCts.Token);
            if (imported.WasCanceled || !CanReplace()) return;
            if (imported.EditState is { } state)
            {
                await OpenIncompleteProfileAsync(state, imported.FileName, imported.SaveTarget, CanReplace);
                return;
            }

            if (imported.Profile is null)
            {
                _stagedFilmProfileSaveTarget = null;
                _stagedFilmProfileFileName = imported.FileName;
                SetFilmProfileImportError(imported.Validation ?? new ScanFilmProfileValidationResult());
                PublishFilmProfileOperation("ScanDebug_Runtime_StatusFilmProfileImportInvalid".GetLocalized(), InfoBarSeverity.Error, showNotification: false);
                return;
            }

            var staged = _filmProfileWorkspace.StageImport(imported.Profile);
            _stagedFilmProfileSaveTarget = staged.Staged ? imported.SaveTarget : null;
            _stagedFilmProfileFileName = imported.FileName;
            NotifyStagedFilmProfileImportStateChanged();
            if (!staged.Staged)
                SetFilmProfileImportError(staged.Validation);
            else
                _copiedUnverifiedCalibrationProfiles.Clear();
            PublishFilmProfileOperation(
                staged.Staged
                    ? "ScanDebug_Runtime_StatusFilmProfileStaged".GetLocalizedFormat(GetFilmProfileDisplayName(imported.Profile.ProfileName))
                    : "ScanDebug_Runtime_StatusFilmProfileImportInvalid".GetLocalized(),
                staged.Staged ? InfoBarSeverity.Success : InfoBarSeverity.Error, showNotification: false);
        }
        catch (Exception ex)
        {
            if (!_isCleanedUp)
                PublishFilmProfileOperation("ScanDebug_Runtime_StatusLoadFilmProfileFailed".GetLocalizedFormat(ex.Message), InfoBarSeverity.Error);
        }
        finally
        {
            if (!_isCleanedUp)
                RefreshFilmProfileWorkspaceProjection();
            runtimeClaim?.Dispose();
            IsFilmProfileOperationRunning = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyStagedFilmProfileImportCommand))]
    private async Task ApplyStagedFilmProfileImport()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplyStagedFilmProfileImport, out var runtimeClaim))
            return;

        IsFilmProfileOperationRunning = true;
        try
        {
            var result = await _filmProfileWorkspace.ApplyStagedImportAsync(_terminalCleanupCts.Token);
            if (_isCleanedUp) return;
            if (result.Status != ScanFilmProfileApplyStatus.Applied)
            {
                RefreshFilmProfileWorkspaceProjection();
                if (result.Status == ScanFilmProfileApplyStatus.Canceled)
                    return;
                PublishFilmProfileOperation(
                    result.Error is null
                            ? "ScanDebug_Runtime_StatusLoadFilmProfileFailed".GetLocalizedFormat("ScanDebug_Runtime_StatusFilmProfileInvalid".GetLocalizedOrFallback("Film profile settings are invalid."))
                            : "ScanDebug_Runtime_StatusLoadFilmProfileFailed".GetLocalizedFormat(result.Error.Message),
                    InfoBarSeverity.Error);
                return;
            }

            _copiedUnverifiedCalibrationProfiles.Clear();
            _isNewFilmProfilePendingExport = false;
            _filmProfileSaveTarget = _stagedFilmProfileSaveTarget;
            FilmProfileFileName = _stagedFilmProfileFileName;
            _savedEditState = null;
            ScanEditor?.RestorePendingScanInputs(null);
            _stagedFilmProfileSaveTarget = null;
            _stagedFilmProfileFileName = null;
            RefreshFilmProfileWorkspaceProjection();
            SetFilmProfileImportNone();
            PublishFilmProfileOperation("ScanDebug_Runtime_StatusFilmProfileApplied".GetLocalizedFormat(CurrentProfileNameText), InfoBarSeverity.Success);
        }
        catch (OperationCanceledException) when (_terminalCleanupCts.IsCancellationRequested) { }
        catch (Exception ex) when (!_isCleanedUp)
        {
            RefreshFilmProfileWorkspaceProjection();
            PublishFilmProfileOperation("ScanDebug_Runtime_StatusLoadFilmProfileFailed".GetLocalizedFormat(ex.Message), InfoBarSeverity.Error);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsFilmProfileOperationRunning = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanDiscardStagedFilmProfileImport))]
    private void DiscardStagedFilmProfileImport()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.DiscardStagedFilmProfileImport, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            _filmProfileWorkspace.DiscardStagedImport();
            _stagedFilmProfileSaveTarget = null;
            _stagedFilmProfileFileName = null;
            SetFilmProfileImportNone();
            RefreshFilmProfileWorkspaceProjection();
            PublishFilmProfileOperation("ScanDebug_FilmProfileWorkbenchOperationSucceeded".GetLocalized(), InfoBarSeverity.Success);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunFilmProfileLifecycleOperation))]
    private async Task NewFilmProfile()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.NewFilmProfile, out var runtimeClaim))
            return;

        IsFilmProfileOperationRunning = true;
        var workspaceSnapshot = _filmProfileWorkspace.Snapshot;
        try
        {
            if (HasPendingFilmProfileImportResult && !await RequestFilmProfileImportDiscardConfirmationAsync())
            {
                return;
            }
            if (_isCleanedUp
                || !ReferenceEquals(workspaceSnapshot, _filmProfileWorkspace.Snapshot))
                return;

            if (HasUnsavedProfileChanges && !await RequestFilmProfileDiscardConfirmationAsync())
            {
                return;
            }
            if (_isCleanedUp
                || !ReferenceEquals(workspaceSnapshot, _filmProfileWorkspace.Snapshot))
                return;

            _copiedUnverifiedCalibrationProfiles.Clear();
            ClearSelectedCalibrationEditorBaseline();
            _filmProfileWorkspace.ResetToDefaultDraft();
            _filmProfileSaveTarget = null;
            FilmProfileFileName = null;
            _savedEditState = null;
            ScanEditor?.RestorePendingScanInputs(null);
            _stagedFilmProfileSaveTarget = null;
            _stagedFilmProfileFileName = null;
            _isNewFilmProfilePendingExport = true;
            RefreshFilmProfileWorkspaceProjection();
            PublishFilmProfileOperation("ScanDebug_FilmProfileWorkbenchOperationSucceeded".GetLocalized(), InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            if (!_isCleanedUp)
                PublishFilmProfileOperation("ScanDebug_FilmProfileWorkbenchOperationFailed".GetLocalizedFormat(ex.Message), InfoBarSeverity.Error);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsFilmProfileOperationRunning = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanValidateFilmProfile))]
    private void ValidateFilmProfile()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ValidateFilmProfile, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            // Checking the current inputs must not author a draft or mark untouched inputs as edits.
            TryBuildCurrentFilmProfileDraft(out _, out var validation);
            SetCurrentFilmProfileValidation(validation);
            FilmProfileValidationReviewRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditProfileDraft))]
    private void ResetSelectedRoi()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ResetSelectedRoi, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            var defaults = ScanCalibrationRoiSettings.CreateDefault();
            _roiSettings = SelectedRoiSelection switch
            {
                RoiSelectionBwActive => _roiSettings with { EffectiveRange = defaults.EffectiveRange },
                RoiSelectionBwShield => _roiSettings with { ShieldRange = defaults.ShieldRange },
                RoiSelectionFocusOverall => _roiSettings with { FocusOverallRange = defaults.FocusOverallRange },
                RoiSelectionFocusLeft => _roiSettings with { FocusLeftRange = defaults.FocusLeftRange },
                RoiSelectionFocusRight => _roiSettings with { FocusRightRange = defaults.FocusRightRange },
                _ => _roiSettings
            };
            RefreshRoiStatus();
            SynchronizeFilmProfileDraftFromInputs();
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditProfileDraft))]
    private void ApplySelectedRoiInputs()
    {
        if (!TryBuildRoiEditCandidate(out var candidate, out var issue))
        {
            RoiInputStatusText = FormatRoiEditIssue(issue);
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplySelectedRoiInputs, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            _roiSettings = candidate;
            RefreshRoiStatus();
            SynchronizeFilmProfileDraftFromInputs();
            RoiInputStatusText = "ScanDebug_Runtime_RoiRangeApplied".GetLocalized();
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditProfileDraft))]
    private void ResetAllRois()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ResetAllRois, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            _roiSettings = ScanCalibrationRoiSettings.CreateDefault();
            RefreshRoiStatus();
            SynchronizeFilmProfileDraftFromInputs();
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditAdcRoiDraft))]
    private void ApplyAdcRoiInputs()
        => ApplyRoiNumericDraft(SelectedAdcRoiSelection);

    [RelayCommand(CanExecute = nameof(CanEditFocusRoiDraft))]
    private void ApplyFocusRoiInputs()
        => ApplyRoiNumericDraft(SelectedFocusRoiSelection);

    [RelayCommand(CanExecute = nameof(CanEditAdcRoiDraft))]
    private void ResetAdcRoi()
        => ResetRoiNumericDraft(SelectedAdcRoiSelection);

    [RelayCommand(CanExecute = nameof(CanEditFocusRoiDraft))]
    private void ResetFocusRoi()
        => ResetRoiNumericDraft(SelectedFocusRoiSelection);

    [RelayCommand(CanExecute = nameof(CanEditAdcRoiDraft))]
    private void ReloadAdcRoiInputs()
        => ReloadRoiNumericDraft(SelectedAdcRoiSelection);

    [RelayCommand(CanExecute = nameof(CanEditFocusRoiDraft))]
    private void ReloadFocusRoiInputs()
        => ReloadRoiNumericDraft(SelectedFocusRoiSelection);

    [RelayCommand(CanExecute = nameof(CanSaveFocusMapping))]
    private async Task SaveFocusMapping()
    {
        if (!TryBuildFocusMotorMappingFromInputs(out var mapping, out var error))
        {
            SetFocusMappingValidation(error);
            ReportOperationFailure("FocusMapping", FocusMappingStatusText);
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.UpdateFocusMapping, out var runtimeClaim))
            return;

        IsUpdatingFocusMapping = true;
        try
        {
            await EnsureDeviceSettingsInitializedAsync();
            var settings = _deviceSettings.Settings.Normalize() with { FocusMotorMapping = mapping };
            await _deviceSettings.SetSettingsAsync(settings);
            ApplyFocusMappingInputs(_deviceSettings.Settings.FocusMotorMapping ?? mapping);
            SetFocusMappingStatus("ScanDebug_Runtime_FocusMappingSavedStatus".GetLocalized());
            RefreshAutofocusBounds();
            UpdateMotorSemanticProjection();
        }
        catch (Exception ex)
        {
            SetFocusMappingValidation("ScanDebug_Runtime_FocusMappingSaveFailed".GetLocalizedFormat(ex.Message));
            ReportOperationFailure("FocusMapping", FocusMappingStatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsUpdatingFocusMapping = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanTestFocusMapping))]
    private Task TestLeftFocusMapping()
        => TestFocusMappingMotorAsync(left: true);

    [RelayCommand(CanExecute = nameof(CanTestFocusMapping))]
    private Task TestRightFocusMapping()
        => TestFocusMappingMotorAsync(left: false);

    private bool CanStopAllFocus()
        => IsAutoFocusing || IsManualFocusing
            || _autoFocusCts is not null || _manualFocusCts is not null
            || _manualFocusStopAllCts is not null || _focusMappingTestCts is not null;

    [RelayCommand(CanExecute = nameof(CanStopAllFocus))]
    private async Task StopAllFocus()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.StopAllFocus, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            var noticeOrigin = (_attachedPageOwner ?? _reservedPageOwner, _rawPageEpoch, Volatile.Read(ref _calibrationDeviceSessionGeneration));
            var mappings = new[] { _activeAutoFocusMappingSnapshot, _activeManualFocusMappingSnapshot }
                .Where(mapping => mapping is not null)
                .Cast<ScanFocusMotorMapping>()
                .ToArray();
            _autoFocusCts?.Cancel();
            _manualFocusCts?.Cancel();
            _manualFocusStopAllCts?.Cancel();
            _focusMappingTestCts?.Cancel();

            if (!IsDeviceConnected || mappings.Length == 0)
            {
                StatusText = "ScanDebug_Runtime_StatusStopAllFocusLocalCleanup".GetLocalized();
                return;
            }

            try
            {
                await _sessionCoordinator.UseConnectedSessionAsync(
                    async (session, _) =>
                    {
                        foreach (var motorId in mappings.SelectMany(mapping => new[] { mapping.LeftMotorId, mapping.RightMotorId }).Distinct())
                            await TryStopManualFocusMotorAsync(session, motorId, noticeOrigin);
                        return true;
                    },
                    CancellationToken.None);
                StatusText = "ScanDebug_Runtime_StatusStopAllFocusRequested".GetLocalized();
            }
            catch (Exception ex)
            {
                StatusText = "ScanDebug_Runtime_StatusStopAllFocusFailed".GetLocalizedFormat(ex.Message);
                ReportOperationFailure("FocusStop", StatusText);
            }
        }
    }

    private bool CanStopAllMotors()
        => CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.StopAllMotors);

    [RelayCommand(CanExecute = nameof(CanStopAllMotors))]
    private async Task StopAllMotors()
    {
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.StopAllMotors, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            MarkMotionStateReadRequired();
            _motionRuntimeState.BeginGlobalStop();
            _scanCts?.Cancel();
            _autoFocusCts?.Cancel();
            _manualFocusCts?.Cancel();
            _manualFocusStopAllCts?.Cancel();
            _focusMappingTestCts?.Cancel();
            _autoCalibrationCts?.Cancel();

            try
            {
                var result = await _sessionCoordinator.StopAllMotionAsync(CancellationToken.None);
                if (!result.Success)
                    MarkMotionStateReadRequired();

                StatusText = LocalizeGlobalMotorStopResult(result);
                if (!result.Success)
                    ReportOperationFailure("GlobalMotorStop", StatusText);
            }
            catch (Exception ex)
            {
                MarkMotionStateReadRequired();
                StatusText = GetTodo18LocalizedFormat("ScanDebug_Runtime_StatusStopAllMotorsFailed", "Stop all motors failed: {0}", ex.Message);
                ReportOperationFailure("GlobalMotorStop", StatusText);
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunAutoFocus))]
    private async Task QuickFocus()
    {
        SelectedAutofocusPreset = ScanAutofocusPresetKind.Quick;
        await AutoFocus();
    }

    [RelayCommand(CanExecute = nameof(CanRunAutoFocus))]
    private async Task FineFocus()
    {
        SelectedAutofocusPreset = ScanAutofocusPresetKind.Fine;
        await AutoFocus();
    }

    [RelayCommand(CanExecute = nameof(CanRunAutoFocus))]
    private async Task AutoFocus()
    {
        var focusRoi = ScanFocusRoi.TryCreate(_roiSettings, _imageDecoder.GetDecodedPixelsPerLine());
        if (!focusRoi.IsValid)
        {
            StatusText = FormatRoiEditIssue(focusRoi.Issues[0]);
            ReportOperationFailure("AutoFocus", StatusText);
            return;
        }

        var producer = _motionRuntimeState.CaptureProducer();
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.AutoFocus, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            if (!IsDeviceConnected)
                return;

            try
            {
                await EnsureDeviceSettingsInitializedAsync();
                if (!_motionRuntimeState.IsCurrent(producer))
                    return;
            }
            catch
            {
                throw;
            }

            if (!TryBuildAutofocusRequest(out var request, out var error))
            {
                StatusText = error;
                ReportOperationFailure("AutoFocus", StatusText);
                return;
            }

        IsAutoFocusing = true;
        using var autofocusCts = CancellationTokenSource.CreateLinkedTokenSource(_session.ConnectionToken, producer.CancellationToken);
        _autoFocusCts = autofocusCts;
        _activeAutoFocusMappingSnapshot = request.FocusMotorMapping;
        var restoreWarmUp = IsWarmUpEnabled;
        try
        {
            if (restoreWarmUp)
            {
                var disableWarmUpResult = await _sessionCoordinator.SetWarmUpAsync(false, autofocusCts.Token);
                if (!disableWarmUpResult.Success)
                    throw new IOException("ScanDebug_Runtime_ErrorAutofocusWarmUpOffRequired".GetLocalizedFormat(ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(disableWarmUpResult.Message)));

                _suppressWarmUpToggleCommand = true;
                try
                {
                    IsWarmUpEnabled = false;
                }
                finally
                {
                    _suppressWarmUpToggleCommand = false;
                }
            }

            StatusText = "ScanDebug_Runtime_StatusAutofocusStarted".GetLocalized();
            AutofocusSummaryText = $"Autofocus: sampling {request.SampleRows} rows, tilt {AutofocusTiltProbeSteps} mm ({request.TiltProbeSteps} steps), Z {AutofocusZProbeSteps} mm ({request.ZProbeSteps} steps).";

            var result = await _sessionCoordinator.RunConnectedSessionStateAsync(
                ScannerSessionState.Running,
                (session, token) => RunWithWhiteCaptureSourceAsync(session, SelectedCalibrationChannel, token, () => _autoFocus.AutoFocusAsync(
                    session,
                    request,
                    status => _dispatcher.TryEnqueue(() => StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(status)),
                    (imageBytes, rows, phase) => _dispatcher.TryEnqueue(() => ShowCalibrationFrame(imageBytes, rows, phase)),
                    token)),
                autofocusCts.Token);

            await LoadMotionStateAsync(_session.ConnectionToken);
            AutofocusSummaryText = BuildAutofocusSummary(result);
            StatusText = "ScanDebug_Runtime_StatusAutofocusCompleted".GetLocalized();
        }
        catch (OperationCanceledException)
        {
            MarkMotionStateReadRequired();
            AutofocusSummaryText = "ScanDebug_Runtime_AutofocusCanceled".GetLocalized();
            StatusText = "ScanDebug_Runtime_StatusAutofocusCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            MarkMotionStateReadRequired();
            AutofocusSummaryText = "ScanDebug_Runtime_AutofocusFailed".GetLocalizedFormat(ex.Message);
            StatusText = "ScanDebug_Runtime_StatusAutofocusFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure("AutoFocus", StatusText);
        }
        finally
        {
            if (restoreWarmUp && !_isCleanedUp && IsDeviceConnected)
            {
                try
                {
                    var restoreWarmUpResult = await _sessionCoordinator.SetWarmUpAsync(true, CancellationToken.None);
                    if (restoreWarmUpResult.Success)
                    {
                        _suppressWarmUpToggleCommand = true;
                        try
                        {
                            IsWarmUpEnabled = true;
                        }
                        finally
                        {
                            _suppressWarmUpToggleCommand = false;
                        }
                    }
                    else
                    {
                        StatusText = "ScanDebug_Runtime_StatusAutofocusWarmUpRestoreFailed".GetLocalizedFormat(ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(restoreWarmUpResult.Message));
                        ReportOperationFailure("WarmUp", StatusText);
                    }
                }
                catch (Exception ex)
                {
                    StatusText = "ScanDebug_Runtime_StatusAutofocusWarmUpRestoreFailed".GetLocalizedFormat(ex.Message);
                    ReportOperationFailure("WarmUp", StatusText);
                }
            }

            if (ReferenceEquals(_autoFocusCts, autofocusCts))
                _autoFocusCts = null;
            _activeAutoFocusMappingSnapshot = null;
            IsAutoFocusing = false;
        }
        }
    }

    public void BeginManualFocusHold(bool positive, bool singleStep = false)
    {
        var producer = _motionRuntimeState.CaptureProducer();
        if (_manualFocusCts is not null || IsManualFocusing)
            return;

        if (!CanUseManualFocusSurface())
        {
            StatusText = !IsConnected
                ? "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized()
                : "ScanDebug_Runtime_StatusManualFocusBusy".GetLocalized();
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.StartManualFocus, out var runtimeClaim))
            return;

        if (!_motionRuntimeState.IsCurrent(producer))
        {
            runtimeClaim?.Dispose();
            return;
        }

        var holdCts = CancellationTokenSource.CreateLinkedTokenSource(_session.ConnectionToken, producer.CancellationToken);
        var stopAllCts = CancellationTokenSource.CreateLinkedTokenSource(_session.ConnectionToken, producer.CancellationToken);
        _manualFocusCts = holdCts;
        _manualFocusStopAllCts = stopAllCts;
        _manualFocusRuntimeClaim = runtimeClaim;
        IsManualFocusing = true;
        NotifyManualFocusAvailabilityChanged();
        _manualFocusTask = RunManualFocusHoldLoopAsync(positive, holdCts, stopAllCts, singleStep);
    }

    public void EndManualFocusHold(bool abortCurrent = false)
    {
        var cts = _manualFocusCts;
        if (cts is null)
            return;

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.StopManualFocus, out var runtimeClaim))
            return;

        using (runtimeClaim)
        {
            if (abortCurrent)
                _manualFocusStopAllCts?.Cancel();
            if (!cts.IsCancellationRequested)
                cts.Cancel();

            if (_manualFocusMoveInProgress)
                _ = TryStopManualFocusMotorsAfterReleaseAsync();
        }
    }

    private async Task RunManualFocusHoldLoopAsync(
        bool positive,
        CancellationTokenSource holdCts,
        CancellationTokenSource stopAllCts,
        bool singleStep)
    {
        var noticeOrigin = (_attachedPageOwner ?? _reservedPageOwner, _rawPageEpoch, Volatile.Read(ref _calibrationDeviceSessionGeneration));
        var manualToken = holdCts.Token;
        var stopAllToken = stopAllCts.Token;
        ScanFocusMotorMapping? activeMapping = null;
        try
        {
            await EnsureDeviceSettingsInitializedAsync();
            stopAllToken.ThrowIfCancellationRequested();

            if (!TryBuildManualFocusRequest(positive, out var request, out var error))
            {
                StatusText = error;
                ReportOperationFailure("ManualFocus", StatusText);
                return;
            }

            activeMapping = request.FocusMotorMapping;
            _activeManualFocusMappingSnapshot = activeMapping;
            stopAllToken.ThrowIfCancellationRequested();
            StatusText = "ScanDebug_Runtime_StatusManualFocusStarted".GetLocalizedFormat(request.DirectionLabel, request.DistanceText, request.SampleRows);
            await _sessionCoordinator.RunConnectedSessionStateAsync(
                ScannerSessionState.Running,
                async (session, sessionToken) =>
                {
                    var completedFirstJog = false;
                    while (!completedFirstJog || !manualToken.IsCancellationRequested)
                    {
                        using var linkedStepCts = completedFirstJog
                            ? CancellationTokenSource.CreateLinkedTokenSource(sessionToken, stopAllToken, manualToken)
                            : CancellationTokenSource.CreateLinkedTokenSource(sessionToken, stopAllToken);
                        await ExecuteManualFocusJogAsync(session, request, linkedStepCts.Token, noticeOrigin);
                        completedFirstJog = true;

                        if (singleStep || manualToken.IsCancellationRequested)
                            break;

                        await Task.Delay(ManualFocusHoldRepeatDelayMs, manualToken);
                    }

                    return true;
                },
                stopAllToken,
                waitForAvailability: false);

            StatusText = manualToken.IsCancellationRequested
                ? "ScanDebug_Runtime_StatusManualFocusStopped".GetLocalized()
                : "ScanDebug_Runtime_StatusManualFocusCompleted".GetLocalized();
        }
        catch (OperationCanceledException)
        {
            StatusText = "ScanDebug_Runtime_StatusManualFocusStopped".GetLocalized();
        }
        catch (Exception ex)
        {
            if (IsCurrentManualFocusOrigin(noticeOrigin))
            {
                StatusText = "ScanDebug_Runtime_StatusManualFocusFailed".GetLocalizedFormat(ex.Message);
                ReportOperationFailure("ManualFocus", StatusText);
            }
        }
        finally
        {
            if (ReferenceEquals(_manualFocusCts, holdCts))
            {
                _manualFocusCts = null;
                _manualFocusTask = null;
            }

            if (ReferenceEquals(_manualFocusStopAllCts, stopAllCts))
                _manualFocusStopAllCts = null;

            _manualFocusMoveInProgress = false;
            if (activeMapping is not null && ReferenceEquals(_activeManualFocusMappingSnapshot, activeMapping))
                _activeManualFocusMappingSnapshot = null;
            _manualFocusRuntimeClaim?.Dispose();
            _manualFocusRuntimeClaim = null;
            IsManualFocusing = false;
            NotifyManualFocusAvailabilityChanged();
            holdCts.Dispose();
            stopAllCts.Dispose();

            if (!_isCleanedUp && IsConnected)
            {
                try
                {
                    await LoadMotionStateAsync(_session.ConnectionToken);
                }
                catch (Exception ex)
                {
                    _logger.TryLog(PrismLogLevel.Warning, "ScanDebug.Focus", "Manual focus motion refresh failed.", ex);
                    QueueManualFocusFailure("ManualFocusMotionRead", ex.Message, noticeOrigin);
                }
            }
        }
    }

    private async Task ExecuteManualFocusJogAsync(IScanSessionService session, ManualFocusRequest request, CancellationToken ct, (object? Owner, int PageEpoch, int SessionGeneration) noticeOrigin)
    {
        try
        {
            _manualFocusMoveInProgress = true;
            ct.ThrowIfCancellationRequested();
            await session.MoveMotorStepsAsync(request.LeftMotorId, request.ZDirection, request.LeftSteps, request.IntervalNs, ct);
            ct.ThrowIfCancellationRequested();
            await session.MoveMotorStepsAsync(request.RightMotorId, request.ZDirection, request.RightSteps, request.IntervalNs, ct);
            ct.ThrowIfCancellationRequested();
            await WaitForManualFocusMotorsAsync(session, request, ct);
        }
        catch (OperationCanceledException)
        {
            MarkMotionStateReadRequired();
            await TryStopManualFocusMotorsAsync(session, request.FocusMotorMapping, noticeOrigin);
            throw;
        }
        catch
        {
            MarkMotionStateReadRequired();
            throw;
        }
        finally
        {
            _manualFocusMoveInProgress = false;
        }

        ct.ThrowIfCancellationRequested();
        var result = await session.StartScanAsync(request.SampleRows, ct);
        ct.ThrowIfCancellationRequested();
        if (!result.Success || result.ImageBytes is null)
            throw new IOException("ScanDebug_Runtime_StatusManualFocusScanFailed".GetLocalizedFormat(ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message)));

        var phase = "ScanDebug_Runtime_ManualFocusPreviewPhase".GetLocalizedFormat(request.DirectionLabel, request.DistanceText);
        ct.ThrowIfCancellationRequested();
        await EnqueueOnUiAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            ShowCalibrationFrame(result.ImageBytes, request.SampleRows, phase);
        });
    }

    private async Task WaitForManualFocusMotorsAsync(IScanSessionService session, ManualFocusRequest request, CancellationToken ct)
    {
        try
        {
            await Task.WhenAll(
                session.WaitForMotorMotionCompleteAsync(request.LeftMotorId, request.LeftSteps, request.IntervalNs, ct),
                session.WaitForMotorMotionCompleteAsync(request.RightMotorId, request.RightSteps, request.IntervalNs, ct));
        }
        catch (IOException)
        {
            await WaitForManualFocusMotorsIdleAsync(session, request, ct);
        }
    }

    private static async Task WaitForManualFocusMotorsIdleAsync(IScanSessionService session, ManualFocusRequest request, CancellationToken ct)
    {
        var expectedTravelMs = Math.Ceiling((double)Math.Max(request.LeftSteps, request.RightSteps) * request.IntervalNs / 1000000.0);
        var maximumTimeoutMs = ManualFocusMaximumEstimatedOneWayTravelDurationMs * ManualFocusMotionTimeoutMultiplier + ManualFocusMotionTimeoutPaddingMs;
        var timeoutMs = Math.Min(maximumTimeoutMs, Math.Max(ScanDebugConstants.AckTimeoutMs, expectedTravelMs * ManualFocusMotionTimeoutMultiplier + ManualFocusMotionTimeoutPaddingMs));
        var timeout = TimeSpan.FromMilliseconds(timeoutMs);
        var timeoutWatch = Stopwatch.StartNew();

        while (timeoutWatch.Elapsed <= timeout)
        {
            ct.ThrowIfCancellationRequested();
            var states = await session.GetMotionStateAsync(ct);
            var focusStates = states.Where(state => state.MotorId == request.LeftMotorId || state.MotorId == request.RightMotorId).ToArray();
            if (focusStates.Length >= 2 && focusStates.All(state => !state.Running && state.RemainingSteps == 0))
                return;

            await Task.Delay(ManualFocusMotionPollDelayMs, ct);
        }

        throw new IOException("ScanDebug_Runtime_StatusManualFocusMotionTimeout".GetLocalized());
    }

    private async Task TryStopManualFocusMotorsAfterReleaseAsync()
    {
        var noticeOrigin = (_attachedPageOwner ?? _reservedPageOwner, _rawPageEpoch, Volatile.Read(ref _calibrationDeviceSessionGeneration));
        try
        {
            await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, _) =>
                {
                    await TryStopManualFocusMotorsAsync(session, noticeOrigin);
                    return true;
                },
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.TryLog(PrismLogLevel.Error, "ScanDebug.Focus", "Manual focus release stop failed.", ex);
            QueueManualFocusFailure("ManualFocusStop", ex.Message, noticeOrigin);
        }
    }

    private async Task TryStopManualFocusMotorsAsync(IScanSessionService session, (object? Owner, int PageEpoch, int SessionGeneration) noticeOrigin)
    {
        if (_activeManualFocusMappingSnapshot is { } activeMapping)
        {
            await TryStopManualFocusMotorsAsync(session, activeMapping, noticeOrigin);
            return;
        }

        if (TryGetValidatedFocusMotorMapping(_deviceSettings.Settings, out var mapping, out _))
            await TryStopManualFocusMotorsAsync(session, mapping, noticeOrigin);
    }

    private async Task TryStopManualFocusMotorsAsync(IScanSessionService session, ScanFocusMotorMapping mapping, (object? Owner, int PageEpoch, int SessionGeneration) noticeOrigin)
    {
        await TryStopManualFocusMotorAsync(session, mapping.LeftMotorId, noticeOrigin);
        await TryStopManualFocusMotorAsync(session, mapping.RightMotorId, noticeOrigin);
    }

    private async Task TryStopManualFocusMotorAsync(IScanSessionService session, byte motorId, (object? Owner, int PageEpoch, int SessionGeneration) noticeOrigin)
    {
        try
        {
            await session.StopMotorAsync(motorId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            MarkMotionStateReadRequired();
            _logger.TryLog(PrismLogLevel.Error, "ScanDebug.Focus", $"Manual focus stop motor {motorId} failed.", ex);
            QueueManualFocusFailure("ManualFocusStop", $"Motor {motorId}: {ex.Message}", noticeOrigin);
        }
    }

    private void QueueManualFocusFailure(string target, string message, (object? Owner, int PageEpoch, int SessionGeneration) origin)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (IsCurrentManualFocusOrigin(origin))
                ReportOperationFailure(target, message);
        });
    }

    private bool IsCurrentManualFocusOrigin((object? Owner, int PageEpoch, int SessionGeneration) origin)
        => !_isCleanedUp && origin.PageEpoch == _rawPageEpoch
            && origin.SessionGeneration == Volatile.Read(ref _calibrationDeviceSessionGeneration);

    [RelayCommand(CanExecute = nameof(CanStartScan))]
    private async Task StartScan()
    {
        var producer = _motionRuntimeState.CaptureProducer();
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.StartScan, out var runtimeClaim))
            return;

        try
        {
            if (!_motionRuntimeState.IsCurrent(producer))
                return;

            await Task.Yield();
            if (!_motionRuntimeState.IsCurrent(producer))
                return;

            if (!TryParseRequestedRows(out var rows))
            {
                var singleTransferMaxRows = _session.SingleTransferMaxRows;
                StatusText = IsWarmUpEnabled
                    ? "ScanDebug_Runtime_ErrorRowsWarmUpPositive".GetLocalized()
                    : "ScanDebug_Runtime_ErrorRowsRange".GetLocalizedFormat(singleTransferMaxRows);
                ReportOperationFailure("Scan", StatusText);
                return;
            }

            if (!IsConnected)
            {
                StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
                return;
            }

            if (!HasSelectedAcquisitionChannels())
            {
                StatusText = "ScanDebug_DisabledReasonNoAcquisitionChannels".GetLocalized();
                ReportOperationFailure("Scan", StatusText);
                return;
            }

            if (HasMissingAcquisitionChannelMapping())
            {
                StatusText = GetMissingAcquisitionChannelMappingText();
                ReportOperationFailure("Scan", StatusText);
                return;
            }

            if (!IsCaptureModeCompatibleWithSelection())
            {
                StatusText = BuildCaptureModeUnavailableReason();
                ReportOperationFailure("Scan", StatusText);
                return;
            }

            var shouldUseWorkflowScan = ShouldUseDebugWorkflowScan();
            if (shouldUseWorkflowScan && IsContinuousScanEnabled && _trialCaptureContext is null)
            {
                StatusText = "ScanDebug_Runtime_ErrorWorkflowContinuousUnsupported".GetLocalized();
                ReportOperationFailure("Scan", StatusText);
                return;
            }

            var activeChannelCount = Math.Max(1, GetSelectedAcquisitionChannelCount());
            var workflowProgressMaxRows = int.MaxValue / ScanDebugConstants.BytesPerLine / activeChannelCount;
            if (shouldUseWorkflowScan && rows > workflowProgressMaxRows)
            {
                StatusText = "ScanDebug_Runtime_ErrorRowsRange".GetLocalizedFormat(workflowProgressMaxRows);
                ReportOperationFailure("Scan", StatusText);
                return;
            }

            ScanWorkflowRequest? workflowRequest = null;
            if (shouldUseWorkflowScan)
                await EnsureDeviceSettingsInitializedAsync();

            if (!_motionRuntimeState.IsCurrent(producer))
                return;

            if (shouldUseWorkflowScan && !TryBuildDebugWorkflowRequest(rows, out workflowRequest, out var workflowError))
            {
                StatusText = workflowError;
                ReportOperationFailure("Scan", StatusText);
                return;
            }

            var workflowPassCount = workflowRequest is null ? 0 : CountActiveWorkflowPasses(workflowRequest);

            ClearDngAlignmentWarning();
            _scanCts = CancellationTokenSource.CreateLinkedTokenSource(producer.CancellationToken);
            IsRunning = true;
            IsScanReadProgressVisible = true;
            ScanReadProgressValue = 0;
            ScanReadProgressMaximum = Math.Max(1, (double)rows * ScanDebugConstants.BytesPerLine * Math.Max(1, workflowPassCount > 0 ? workflowPassCount : 1));
            StatusText = activeChannelCount > 1
                ? "ScanDebug_Runtime_StatusStartingMultiChannelScan".GetLocalized()
                : IsContinuousScanEnabled ? "ScanDebug_Runtime_StatusStartingContinuousScan".GetLocalized() : "ScanDebug_Runtime_StatusStartingScan".GetLocalized();

            try
            {
                if (workflowRequest is not null && IsContinuousScanEnabled && _trialCaptureContext is not null)
                {
                    while (!_scanCts.IsCancellationRequested && IsConnected)
                    {
                        if (!await RunWorkflowScanAsync(workflowRequest, _scanCts.Token))
                            break;
                    }
                }
                else if (workflowRequest is not null)
                    await RunWorkflowScanAsync(workflowRequest, _scanCts.Token);
                else if (IsContinuousScanEnabled)
                    await RunContinuousScanLoopAsync(rows, _scanCts.Token);
                else
                    await RunSingleScanAsync(rows, _scanCts.Token);
            }
            catch (OperationCanceledException) when (_scanCts.IsCancellationRequested)
            {
                StatusText = "ScanDebug_Runtime_StatusScanStopped".GetLocalized();
                _logger.TryLog(PrismLogLevel.Warning, "ScanDebug.Scan", "Scan stopped.");
            }
            catch (Exception ex)
            {
                _motionRuntimeState.MarkReadRequired(motionMayBeActive: workflowRequest?.EnableMotorTransport == true);
                NotifyMotionFreshnessChanged();
                StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(ex.Message);
                ReportOperationFailure("Scan", StatusText);
            }
            finally
            {
                IsRunning = false;
                IsScanReadProgressVisible = false;
                _scanCts?.Dispose();
                _scanCts = null;
            }
        }
        finally
        {
            runtimeClaim?.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(CanStopScan))]
    private async Task StopScan()
    {
        if (!IsRunning)
            return;

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.StopScan, out var runtimeClaim))
            return;

        _scanCts?.Cancel();
        OnPropertyChanged(nameof(RunActivityText));
        OnPropertyChanged(nameof(RunPresentationText));
        OnPropertyChanged(nameof(RunContextText));
        NotifyWorkbenchRuntimeStatusChanged();
        try
        {
            var result = await _sessionCoordinator.UseConnectedSessionAsync(
                (session, _) => session.StopScanAsync(CancellationToken.None),
                CancellationToken.None);
            StatusText = result.Success ? "ScanDebug_Runtime_StatusStopRequested".GetLocalized() : ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message);
            if (!result.Success)
                ReportOperationFailure("ScanStop", StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "ScanDebug_Runtime_StatusStopScanFailed".GetLocalizedFormatOrFallback("Stop scan failed: {0}", ex.Message);
            ReportOperationFailure("ScanStop", StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
        }
    }

    private bool TryParseRows(out int rows)
    {
        if (!int.TryParse(EffectiveCaptureRows, out rows))
            return false;

        if (CanRunExtendedScan())
            return rows > 0;

        return rows > 0 && rows <= _session.SingleTransferMaxRows;
    }

    private bool TryParseRequestedRows(out int rows)
    {
        if (!int.TryParse(EffectiveCaptureRows, out rows))
            return false;

        return rows > 0;
    }

    private async Task<ScanStartResult> RunScanAsync(int rows, CancellationToken ct)
    {
        if (CanRunExtendedScan() || rows <= _session.SingleTransferMaxRows)
        {
            return await _sessionCoordinator.RunConnectedSessionStateAsync(
                ScannerSessionState.Running,
                async (session, token) =>
                {
                    return await RunWithWhiteCaptureSourceAsync(session, GetSingleSelectedAcquisitionChannelRole() ?? SelectedCalibrationChannel, token, () => session.StartScanAsync(
                    rows,
                    token,
                    status => _dispatcher.TryEnqueue(() => StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(status)),
                    onDiagnostic: null,
                    ReportScanReadProgress));
                },
                ct,
                waitForAvailability: false);
        }

        return await _sessionCoordinator.RunConnectedSessionStateAsync(
            ScannerSessionState.Running,
            async (session, token) =>
            {
                return await RunWithWhiteCaptureSourceAsync(session, GetSingleSelectedAcquisitionChannelRole() ?? SelectedCalibrationChannel, token, () => session.StartSegmentedScanAsync(
                rows,
                token,
                status => _dispatcher.TryEnqueue(() => StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(status)),
                onDiagnostic: null,
                ReportScanReadProgress));
            },
            ct,
            waitForAvailability: false);
    }

    private async Task RunSingleScanAsync(int rows, CancellationToken ct)
    {
        var capture = CreateCaptureEvidence(rows, "ScanDebug_CaptureSingleMode".GetLocalized(),
            GetSingleSelectedAcquisitionChannelRole() ?? SelectedCalibrationChannel,
            "ScanDebug_CaptureParametersUnknown".GetLocalized());
        using var logScope = PrismLogContext.BeginRun(capture.Id.ToString("N"));
        BeginCapture(capture);
        ScanStartResult result;
        if (CanRunExtendedScan() || rows <= _session.SingleTransferMaxRows)
        {
            var previewSessionVersion = BeginStreamingScanPreview(rows);
            try
            {
                result = await _sessionCoordinator.RunConnectedSessionStateAsync(
                    ScannerSessionState.Running,
                    async (session, token) =>
                    {
                        return await RunWithWhiteCaptureSourceAsync(session, GetSingleSelectedAcquisitionChannelRole() ?? SelectedCalibrationChannel, token, () => session.StartScanAsync(
                        rows,
                        token,
                        status => _dispatcher.TryEnqueue(() => StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(status)),
                        onDiagnostic: null,
                        ReportScanReadProgress,
                        (imageBytes, completedRows) =>
                        {
                            CopyRawStreamingRow(previewSessionVersion, capture.Id, imageBytes, completedRows);
                            QueueStreamingPreviewFrame(previewSessionVersion, imageBytes, completedRows);
                        },
                        null));
                    },
                    ct,
                    waitForAvailability: false);
            }
            finally
            {
                EndStreamingScanPreview(previewSessionVersion);
            }
        }
        else
        {
            result = await RunScanAsync(rows, ct);
        }

        if (!IsRawPageCaptureCurrent())
            return;
        StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message);
        if (result.IsCanceled)
            return;
        if (!result.Success || result.ImageBytes is null)
        {
            ReportOperationFailure("Scan", StatusText);
            return;
        }

        _streamingWorkflowPreviewResult = null;
        _streamingWorkflowPreviewAssignment = null;
        _streamingWorkflowPreviewCompletedRowsByPassIndex = null;
        _lastWorkflowChannelAssignment = null;
        _lastWorkflowResult = null;
        _displayedCaptureEvidence = capture with { CompletedRows = rows, CompletedAtUtc = DateTimeOffset.UtcNow };
        NotifyCaptureEvidenceChanged();
        ApplyScanFrame(result.ImageBytes, rows, ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message), capture.Id);
    }

    private async Task RunContinuousScanLoopAsync(int rows, CancellationToken ct)
    {
        var frameCount = 0;
        while (!ct.IsCancellationRequested)
        {
            var capture = CreateCaptureEvidence(rows, "ScanDebug_CaptureContinuousMode".GetLocalized(),
                GetSingleSelectedAcquisitionChannelRole() ?? SelectedCalibrationChannel,
                "ScanDebug_CaptureParametersUnknown".GetLocalized());
            using var logScope = PrismLogContext.BeginRun(capture.Id.ToString("N"));
            BeginCapture(capture);
            var result = await RunScanAsync(rows, ct);
            if (!IsRawPageCaptureCurrent())
                return;
            if (!result.Success)
            {
                StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message);
                if (!result.IsCanceled)
                    ReportOperationFailure("ContinuousScan", StatusText);
                return;
            }

            if (result.ImageBytes is null)
            {
                StatusText = "ScanDebug_Runtime_StatusContinuousScanNoImageData".GetLocalized();
                ReportOperationFailure("ContinuousScan", StatusText);
                return;
            }

            frameCount++;
            _streamingWorkflowPreviewResult = null;
            _streamingWorkflowPreviewAssignment = null;
            _streamingWorkflowPreviewCompletedRowsByPassIndex = null;
            _lastWorkflowChannelAssignment = null;
            _lastWorkflowResult = null;
            _displayedCaptureEvidence = capture with { CompletedRows = rows, CompletedAtUtc = DateTimeOffset.UtcNow };
            NotifyCaptureEvidenceChanged();
            ApplyScanFrame(result.ImageBytes, rows, "ScanDebug_Runtime_StatusContinuousPreviewUpdated".GetLocalizedFormat(frameCount), capture.Id);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveColumnSampleAsBlackLevel))]
    private async Task SaveColumnSampleAsBlackLevel()
    {
        var channelRole = SelectedCalibrationChannel;
        if (!HasCurrentColumnSample())
        {
            StatusText = "ScanDebug_Runtime_ColumnSampleUnavailable".GetLocalized();
            ReportOperationFailure("ColumnSample", StatusText);
            return;
        }

        if (!TryGetCurrentColumnSampleMean(out var mean, out var error))
        {
            StatusText = error;
            ReportOperationFailure("ColumnSample", StatusText);
            return;
        }

        if (!TryResolveSnapshotForLevelSave(channelRole, out var snapshot, out error))
        {
            StatusText = error;
            ReportOperationFailure("ColumnSample", StatusText);
            return;
        }

        var existingProfile = TryGetCalibrationProfile(channelRole, out var profile) ? profile : null;
        var whiteLevel = existingProfile?.WhiteLevel;
        ushort? blackLevel = whiteLevel is not null ? (ushort)Math.Min(mean, Math.Max(0, whiteLevel.Value - 1)) : mean;

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.SaveColumnSampleAsBlackLevel, out var runtimeClaim))
            return;

        IsCalibrationRepositoryOperationRunning = true;
        try
        {
            try
            {
                await SaveCalibrationLevelsAsync(snapshot, blackLevel, whiteLevel, channelRole);
            }
            catch (Exception ex)
            {
                if (IsCurrentCalibrationChannel(channelRole))
                {
                    StatusText = "ScanDebug_Runtime_StatusSaveChannelProfileFailed".GetLocalizedFormatOrFallback("Save calibration levels failed: {0}", ex.Message);
                    ReportOperationFailure("ColumnSample", StatusText);
                }
                return;
            }
            if (IsCurrentCalibrationChannel(channelRole))
            {
                RefreshColumnSampleStatus();
                StatusText = $"Saved black level {blackLevel} for {GetCalibrationChannelDisplayName(channelRole)}.";
            }
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsCalibrationRepositoryOperationRunning = false;
            RefreshInvalidatedSelectedCalibrationChannelLoad(SelectedCalibrationChannel, preserveStatus: !IsCurrentCalibrationChannel(channelRole));
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveColumnSampleAsWhiteLevel))]
    private async Task SaveColumnSampleAsWhiteLevel()
    {
        var channelRole = SelectedCalibrationChannel;
        if (!HasCurrentColumnSample())
        {
            StatusText = "ScanDebug_Runtime_ColumnSampleUnavailable".GetLocalized();
            ReportOperationFailure("ColumnSample", StatusText);
            return;
        }

        if (!TryGetCurrentColumnSampleMean(out var mean, out var error))
        {
            StatusText = error;
            ReportOperationFailure("ColumnSample", StatusText);
            return;
        }

        if (!TryResolveSnapshotForLevelSave(channelRole, out var snapshot, out error))
        {
            StatusText = error;
            ReportOperationFailure("ColumnSample", StatusText);
            return;
        }

        var existingProfile = TryGetCalibrationProfile(channelRole, out var profile) ? profile : null;
        var blackLevel = existingProfile?.BlackLevel;
        ushort? whiteLevel = blackLevel is not null ? (ushort)Math.Min(ushort.MaxValue, Math.Max(mean, blackLevel.Value + 1)) : mean;

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.SaveColumnSampleAsWhiteLevel, out var runtimeClaim))
            return;

        IsCalibrationRepositoryOperationRunning = true;
        try
        {
            try
            {
                await SaveCalibrationLevelsAsync(snapshot, blackLevel, whiteLevel, channelRole);
            }
            catch (Exception ex)
            {
                if (IsCurrentCalibrationChannel(channelRole))
                {
                    StatusText = "ScanDebug_Runtime_StatusSaveChannelProfileFailed".GetLocalizedFormatOrFallback("Save calibration levels failed: {0}", ex.Message);
                    ReportOperationFailure("ColumnSample", StatusText);
                }
                return;
            }
            if (IsCurrentCalibrationChannel(channelRole))
            {
                RefreshColumnSampleStatus();
                RefreshPreviewIfPossible();
                StatusText = $"Saved white level {whiteLevel} for {GetCalibrationChannelDisplayName(channelRole)}.";
            }
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsCalibrationRepositoryOperationRunning = false;
            RefreshInvalidatedSelectedCalibrationChannelLoad(SelectedCalibrationChannel, preserveStatus: !IsCurrentCalibrationChannel(channelRole));
        }
    }

    private async Task<bool> RunWorkflowScanAsync(ScanWorkflowRequest request, CancellationToken ct)
    {
        var capturedProfiles = CaptureWorkflowCalibrationProfiles(request);
        var firstPassIndex = Array.FindIndex(request.PassChannelRoles, ScanChannelRoleHelper.IsActiveRole);
        var capture = CreateCaptureEvidence(request.Rows, "ScanDebug_CaptureWorkflowMode".GetLocalized(),
            firstPassIndex >= 0 ? request.PassChannelRoles[firstPassIndex] : "ScanDebug_CaptureUnknown".GetLocalized(),
            firstPassIndex >= 0 && firstPassIndex < request.PassParameterProfiles.Length
                ? "ScanDebug_CaptureSubmittedParameters".GetLocalizedFormatOrFallback("submitted parameters {0}", request.PassParameterProfiles[firstPassIndex])
                : "ScanDebug_CaptureParametersUnknown".GetLocalized(), illuminationUncontrolled: !request.EnableLedAutoControl);
        using var logScope = PrismLogContext.BeginRun(capture.Id.ToString("N"));
        BeginCapture(capture);
        var previewSessionVersion = BeginStreamingScanPreview(request.Rows);
        var pageEpoch = _rawPageEpoch;
        var requestAssignment = BuildResultChannelAssignment(request.PassChannelRoles);
        bool IsCurrentWorkflowPublication()
        {
            lock (_streamingPreviewLock)
                return !_isCleanedUp && _isStreamingPreviewActive
                    && _streamingPreviewSessionVersion == previewSessionVersion
                    && pageEpoch == _rawPageEpoch && IsRawPageCaptureCurrent();
        }
        try
        {
            var result = await _sessionCoordinator.RunConnectedSessionStateAsync(
                ScannerSessionState.Running,
                (session, token) => _workflow.ExecuteAsync(
                    session,
                    request,
                    token,
                    progress => _dispatcher.TryEnqueue(() =>
                    {
                        if (!IsCurrentWorkflowPublication())
                            return;
                        _runWorkflowProgress = progress;
                        StatusText = !request.EnableLedAutoControl
                            ? $"{UncontrolledLightingText} · {ScanRuntimeMessageLocalizer.LocalizeScanWorkflowStage(progress.Stage)}"
                            : string.Equals(progress.ChannelRole, "White", StringComparison.OrdinalIgnoreCase)
                            ? "ScanDebug_WhiteWorkflowProgress".GetLocalizedFormatOrFallback("Pass {0}/{1}: White ({2}) · {3}", progress.CurrentPass, progress.TotalPasses,
                                GetWhiteSourceName(progress.WhiteLightSource ?? WhiteLightSource.DedicatedLed), ScanRuntimeMessageLocalizer.LocalizeScanWorkflowStage(progress.Stage))
                            : "ScanDebug_Runtime_StatusMultiChannelProgress".GetLocalizedFormat(progress.CurrentPass, progress.TotalPasses, ScanRuntimeMessageLocalizer.LocalizeScanWorkflowStage(progress.Stage), progress.LedChannelIndex + 1);
                        OnPropertyChanged(nameof(RunActivityText));
                        OnPropertyChanged(nameof(RunPresentationText));
                        OnPropertyChanged(nameof(RunContextText));
                        NotifyWorkbenchRuntimeStatusChanged();
                    }),
                    status => _dispatcher.TryEnqueue(() =>
                    {
                        if (IsCurrentWorkflowPublication())
                            StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(status);
                    }),
                    onDiagnostic: null,
                    ReportScanReadProgress,
                    snapshot => QueueStreamingWorkflowPreviewFrame(previewSessionVersion, request, snapshot)),
                ct,
                waitForAvailability: false);

            if (!IsRawPageCaptureCurrent())
                return false;

            var singleActiveIndex = GetSingleActiveRoleIndex(requestAssignment);
            var previewPass = result.Passes.FirstOrDefault();
            if (previewPass is null || previewPass.ImageBytes.Length == 0)
            {
                EndStreamingScanPreview(previewSessionVersion);
                _streamingWorkflowPreviewResult = null;
                _streamingWorkflowPreviewAssignment = null;
                _streamingWorkflowPreviewCompletedRowsByPassIndex = null;
                StatusText = "ScanDebug_Runtime_StatusMultiChannelNoPassData".GetLocalized();
                ReportOperationFailure("WorkflowScan", StatusText);
                return false;
            }

            EndStreamingScanPreview(previewSessionVersion);
            _streamingWorkflowPreviewResult = null;
            _streamingWorkflowPreviewAssignment = null;
            _streamingWorkflowPreviewCompletedRowsByPassIndex = null;
            _lastWorkflowChannelAssignment = requestAssignment;
            _lastWorkflowResult = result;
            _lastWorkflowCalibrationProfiles = capturedProfiles;
            var provenance = previewPass.Provenance;
            _displayedCaptureEvidence = capture with
            {
                Id = provenance?.CaptureId ?? result.CaptureId ?? capture.Id,
                Role = provenance?.ChannelRole ?? capture.Role,
                CompletedRows = provenance?.CompletedRows ?? previewPass.Rows,
                Parameters = provenance?.DeviceReadbackParameters is { } readback
                    ? "ScanDebug_CaptureReadbackParameters".GetLocalizedFormatOrFallback("device readback {0}", readback)
                    : provenance is not null
                        ? "ScanDebug_CaptureSubmittedParameters".GetLocalizedFormatOrFallback("submitted parameters {0}", provenance.SubmittedParameters)
                        : capture.Parameters,
                LedChannelIndex = provenance?.SubmittedLedChannelIndex,
                LedLevel = provenance?.SubmittedLedLevel,
                RequestedAtUtc = provenance?.RequestedAtUtc ?? capture.RequestedAtUtc,
                CompletedAtUtc = provenance?.CompletedAtUtc ?? DateTimeOffset.UtcNow,
                ResultVersion = provenance?.CompletedResultVersion ?? result.CompletedResultVersion,
                DeviceId = provenance?.DeviceIdentity ?? capture.DeviceId,
                ConfigurationIdentity = provenance?.ConfigurationIdentity,
                CalibrationIdentity = provenance?.CalibrationIdentity,
                IsComposite = singleActiveIndex < 0,
                Stage = singleActiveIndex >= 0
                    ? "ScanDebug_CaptureRawStage".GetLocalized()
                    : "Scan_Runtime_PreviewModeRgbComposite".GetLocalized()
            };
            NotifyCaptureEvidenceChanged();
            ApplyScanFrame(
                previewPass.ImageBytes,
                previewPass.Rows,
                capture.IlluminationUncontrolled
                    ? "ScanDebug_Runtime_StatusScanCompleted".GetLocalized() + $" · {UncontrolledLightingText}"
                    : "ScanDebug_Runtime_StatusMultiChannelScanCompleted".GetLocalizedFormat(result.Passes.Count, previewPass.PassIndex),
                _displayedCaptureEvidence.Id);
            return true;
        }
        catch (OperationCanceledException)
        {
            EndStreamingScanPreview(previewSessionVersion);
            _streamingWorkflowPreviewResult = null;
            _streamingWorkflowPreviewAssignment = null;
            _streamingWorkflowPreviewCompletedRowsByPassIndex = null;
            StatusText = "ScanDebug_Runtime_StatusMultiChannelScanCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            if (ex is AggregateException aggregate && aggregate.Flatten().InnerExceptions.Any(error => error is ScanMotorIdleUnconfirmedException))
                MarkMotionStateReadRequired();
            EndStreamingScanPreview(previewSessionVersion);
            _streamingWorkflowPreviewResult = null;
            _streamingWorkflowPreviewAssignment = null;
            _streamingWorkflowPreviewCompletedRowsByPassIndex = null;
            StatusText = "ScanDebug_Runtime_StatusMultiChannelScanFailed".GetLocalizedFormat(ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(ex.Message));
            ReportOperationFailure("WorkflowScan", StatusText);
        }
        finally
        {
            EndStreamingScanPreview(previewSessionVersion);
        }
        return false;
    }

    private bool TryBuildDebugWorkflowRequest(int rows, out ScanWorkflowRequest request, out string error)
    {
        request = new ScanWorkflowRequest(0, false, Array.Empty<ushort>(), Array.Empty<string>(), Array.Empty<ScanParameterSnapshot>(), 0, 0, false, false, 0, 0);
        if (HasMissingAcquisitionChannelMapping())
        {
            error = GetMissingAcquisitionChannelMappingText();
            return false;
        }

        var led1 = (ushort)0;
        var led2 = (ushort)0;
        var led3 = (ushort)0;
        var led4 = (ushort)0;
        var controlIllumination = _trialCaptureContext?.SkipIllumination != true;
        if (controlIllumination && (!TryParseLedLevel(Led1Level, "ScanDebug_Runtime_FieldLed1Level".GetLocalized(), out led1, out error)
            || !TryParseLedLevel(Led2Level, "ScanDebug_Runtime_FieldLed2Level".GetLocalized(), out led2, out error)
            || !TryParseLedLevel(Led3Level, "ScanDebug_Runtime_FieldLed3Level".GetLocalized(), out led3, out error)
            || !TryParseLedLevel(Led4Level, "ScanDebug_Runtime_FieldLed4Level".GetLocalized(), out led4, out error)))
        {
            return false;
        }

        if (!_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var fallbackSnapshot, out error))
            return false;

        var motorIntervalNs = ScanDebugConstants.MotionDefaultIntervalNs;
        if (IsScanMotorTransportEnabled && !TryGetEffectiveScanMotorIntervalNs(fallbackSnapshot.ExposureTicks, fallbackSnapshot.SysClockKhz, out motorIntervalNs, out error, updateEditor: _trialCaptureContext is null))
            return false;

        var channelRoles = BuildDebugChannelAssignment().Roles.ToArray();
        var activeRoleCount = channelRoles.Count(role => !string.Equals(role, "Unused", StringComparison.OrdinalIgnoreCase));
        if (activeRoleCount == 0)
        {
            error = "ScanDebug_Runtime_ErrorNoActiveScanChannels".GetLocalized();
            return false;
        }

        if (HasUnsafeDeviceTimingForActiveRoles(channelRoles.Where(ScanChannelRoleHelper.IsActiveRole)))
        {
            error = "Scan_Runtime_ReadinessParametersMissing".GetLocalized();
            return false;
        }

        byte scanMotorId = 0;
        if (_trialCaptureContext?.SkipMotor != true && !TryParseSelectedScanMotor(out scanMotorId, out error))
            return false;

        ScanFilmAcquisitionSettings? acquisitionSettings = null;
        if (controlIllumination)
        {
            if (!TryBuildIlluminationRequest(out var illuminationRequest, out error, clearUnusedInputs: _trialCaptureContext is null))
                return false;

            var deviceSettings = _deviceSettings.Settings.Normalize();
            acquisitionSettings = new ScanFilmAcquisitionSettings(
                illuminationRequest.Led1Level,
                illuminationRequest.Led2Level,
                illuminationRequest.Led3Level,
                illuminationRequest.Led4Level,
                illuminationRequest.SteadyMask,
                illuminationRequest.SyncMask,
                illuminationRequest.Led1PulseClock,
                illuminationRequest.Led2PulseClock,
                illuminationRequest.Led3PulseClock,
                illuminationRequest.Led4PulseClock,
                motorIntervalNs,
                Led1ChannelColor: deviceSettings.Channel1Role,
                Led2ChannelColor: deviceSettings.Channel2Role,
                Led3ChannelColor: deviceSettings.Channel3Role,
                Led4ChannelColor: deviceSettings.Channel4Role,
                ScanMotorId: scanMotorId,
                WhiteChannelSettings: _whiteChannelSettings).Normalize();
        }

        var passProfiles = new ScanParameterSnapshot[channelRoles.Length];
        for (var passIndex = 0; passIndex < channelRoles.Length; passIndex++)
        {
            var channelRole = channelRoles[passIndex];
            if (string.Equals(channelRole, "Unused", StringComparison.OrdinalIgnoreCase))
            {
                passProfiles[passIndex] = fallbackSnapshot;
                continue;
            }

            if (!TryGetCaptureProfile(channelRole, out var profile))
            {
                error = "ScanDebug_Runtime_CalibrationChannel_NoSavedProfile".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole));
                return false;
            }

            passProfiles[passIndex] = profile.Parameters;
        }

        ScanWorkflowLinePitchInput? linePitchInput = null;
        ScanLinePitchPlanResult? linePitchPlan = null;
        if (IsScanMotorTransportEnabled)
        {
            var motorSettings = GetCurrentScanMotorSettings();
            double targetLinePitchMillimeters;
            if (_isMotorDistanceDerivedFromInterval)
            {
                targetLinePitchMillimeters = ScanTimingMath.ConvertMotorIntervalToLineDistanceMillimeters(
                    motorIntervalNs,
                    fallbackSnapshot.ExposureTicks,
                    fallbackSnapshot.SysClockKhz,
                    motorSettings);
            }
            else if (!ScanMotorDistanceText.TryParseMillimeters(
                MotorDistancePerLineValue,
                MotorDistancePerLineUnit,
                motorSettings,
                out targetLinePitchMillimeters))
            {
                error = "Scan_Runtime_ErrorMotorIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
                return false;
            }

            linePitchInput = new ScanWorkflowLinePitchInput(
                targetLinePitchMillimeters * 1_000.0,
                motorSettings,
                ScanDebugConstants.MotionMinIntervalNs,
                new uint?[channelRoles.Length]);
            linePitchPlan = ScanTimingMath.BuildLinePitchPlan(new ScanLinePitchPlanRequest(
                rows,
                linePitchInput.TargetLinePitchMicrometers,
                linePitchInput.MotorMechanics,
                linePitchInput.MinimumMotorIntervalNanoseconds,
                channelRoles.Select((channelRole, passIndex) => new ScanLinePitchPassInput(
                    passIndex,
                    channelRole,
                    ScanChannelRoleHelper.IsActiveRole(channelRole),
                    passProfiles[passIndex].ExposureTicks,
                    fallbackSnapshot.SysClockKhz,
                    ParameterProfile: passProfiles[passIndex])).ToArray()));
            if (!linePitchPlan.CanScan
                || (IsAlternateMotorDirectionEnabled && !linePitchPlan.CanUseAlternateDirection))
            {
                error = linePitchPlan.Issues.FirstOrDefault(issue => issue.Severity != ScanLinePitchIssueSeverity.Warning
                    && (issue.Scope == ScanLinePitchIssueScope.Plan
                        || (IsAlternateMotorDirectionEnabled && issue.Scope == ScanLinePitchIssueScope.AlternateDirection)))?.Message
                    ?? "Scan_Runtime_ErrorMotorIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
                return false;
            }
        }

        request = new ScanWorkflowRequest(
            rows,
            IsWarmUpEnabled,
            new[] { led1, led2, led3, led4 },
            channelRoles,
            passProfiles,
            scanMotorId,
            motorIntervalNs,
            string.Equals(SelectedStartingDirection, ForwardDirection, StringComparison.OrdinalIgnoreCase),
            IsAlternateMotorDirectionEnabled,
            fallbackSnapshot.ExposureTicks,
            fallbackSnapshot.SysClockKhz,
            acquisitionSettings,
            IsScanMotorTransportEnabled,
            controlIllumination,
            LinePitchInput: linePitchInput);

        error = string.Empty;
        return true;
    }

    private ScanChannelAssignment BuildDebugChannelAssignment(bool useTrialCapture = true)
    {
        // With external lighting the one workflow pass identifies the sensor profile only.
        if (useTrialCapture && _trialCaptureContext is { SkipIllumination: true } trial)
            return BuildDeviceIndexedChannelAssignment(trial.Roles);

        var roles = GetEffectiveDeviceChannelRoles();
        var selectedLedIndexes = CaptureChannels(useTrialCapture)
            .Select(channel => channel.LedIndex)
            .ToHashSet();

        return new(
            selectedLedIndexes.Contains(0) ? roles[0] : ScanChannelRoleHelper.UnusedRole,
            selectedLedIndexes.Contains(1) ? roles[1] : ScanChannelRoleHelper.UnusedRole,
            selectedLedIndexes.Contains(2) ? roles[2] : ScanChannelRoleHelper.UnusedRole,
            selectedLedIndexes.Contains(3) ? roles[3] : ScanChannelRoleHelper.UnusedRole,
            false,
            false,
            false,
            false,
            selectedLedIndexes.Contains(4) ? "White" : ScanChannelRoleHelper.UnusedRole);
    }

    private static ScanChannelAssignment BuildDeviceIndexedChannelAssignment(IReadOnlyList<string> roles)
        => new(
            roles.Count > 0 ? roles[0] : ScanChannelRoleHelper.UnusedRole,
            roles.Count > 1 ? roles[1] : ScanChannelRoleHelper.UnusedRole,
            roles.Count > 2 ? roles[2] : ScanChannelRoleHelper.UnusedRole,
            roles.Count > 3 ? roles[3] : ScanChannelRoleHelper.UnusedRole,
            false,
            false,
            false,
            false,
            roles.Count > 4 ? roles[4] : ScanChannelRoleHelper.UnusedRole);

    private static ScanChannelAssignment BuildResultChannelAssignment(IReadOnlyList<string> roles)
        => BuildDeviceIndexedChannelAssignment(roles);

    private ScanChannelAssignment BuildCapturedWorkflowChannelAssignment(ScanWorkflowResult result)
    {
        var roles = GetEffectiveDeviceChannelRoles();
        var capturedRoles = Enumerable.Repeat(ScanChannelRoleHelper.UnusedRole, 5).ToArray();
        foreach (var capture in result.Passes)
        {
            var slot = capture.LedChannelIndex;
            if (slot >= capturedRoles.Length)
                continue;
            capturedRoles[slot] = capture.Provenance?.ChannelRole ?? (slot == 4 ? "White"
                : slot < roles.Length ? roles[slot] : ScanChannelRoleHelper.UnusedRole);
        }
        return BuildResultChannelAssignment(capturedRoles);
    }

    private static IEnumerable<string> GetActiveRoles(ScanChannelAssignment assignment)
        => assignment.Roles.Where(ScanChannelRoleHelper.IsActiveRole);

    private static int GetSingleActiveRoleIndex(ScanChannelAssignment assignment)
    {
        var indexes = assignment.Roles
            .Select((role, index) => new { role, index })
            .Where(entry => ScanChannelRoleHelper.IsActiveRole(entry.role))
            .Take(2)
            .ToArray();
        return indexes.Length == 1 ? indexes[0].index : -1;
    }

    private static bool HasRgbRoles(ScanChannelAssignment assignment)
        => assignment.Roles.Any(role => string.Equals(role, "Red", StringComparison.OrdinalIgnoreCase))
            && assignment.Roles.Any(role => string.Equals(role, "Green", StringComparison.OrdinalIgnoreCase))
            && assignment.Roles.Any(role => string.Equals(role, "Blue", StringComparison.OrdinalIgnoreCase));

    private ScanChannelAssignment BuildAuthoredChannelAssignment()
    {
        var roles = GetEffectiveDeviceChannelRoles();
        return new(
            roles[0],
            roles[1],
            roles[2],
            roles[3],
            IsChannel1Reversed,
            IsChannel2Reversed,
            IsChannel3Reversed,
            IsChannel4Reversed,
            roles.Contains("White", StringComparer.OrdinalIgnoreCase) ? "Unused" : "White",
            _isVirtualWhiteChannelReversed);
    }

    private bool TryBuildScanRecipeSettings(out ScanFilmScanRecipeSettings settings, List<ScanFilmProfileValidationIssue> issues)
    {
        settings = new ScanFilmScanRecipeSettings();
        var issueCount = issues.Count;
        var redWavelength = ParseScanRecipeDouble(ScanRecipeRedWavelengthNm, "ScanRecipeSettings.ColorManagement.RedWavelengthNm", "Scan_Runtime_FieldRedWavelengthNm", issues);
        var greenWavelength = ParseScanRecipeDouble(ScanRecipeGreenWavelengthNm, "ScanRecipeSettings.ColorManagement.GreenWavelengthNm", "Scan_Runtime_FieldGreenWavelengthNm", issues);
        var blueWavelength = ParseScanRecipeDouble(ScanRecipeBlueWavelengthNm, "ScanRecipeSettings.ColorManagement.BlueWavelengthNm", "Scan_Runtime_FieldBlueWavelengthNm", issues);
        var outputGamma = ParseScanRecipeDouble(ScanRecipeOutputGamma, "ScanRecipeSettings.ColorManagement.OutputGamma", "Scan_Runtime_FieldOutputGamma", issues);
        var manualWhitePointColorTemperature = ParseScanRecipeDouble(ScanRecipeManualWhitePointColorTemperatureK, "ScanRecipeSettings.ColorManagement.ManualWhitePointColorTemperatureK", "Scan_Runtime_FieldManualWhitePointColorTemperatureK", issues);

        if (!TryParseTargetWhitePointMode(SelectedScanRecipeTargetWhitePointMode, out var targetWhitePointMode))
        {
            issues.Add(CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidColorManagement, "ScanRecipeSettings.ColorManagement.TargetWhitePointMode", "FilmProfile.Validation.ScanRecipeInputInvalid"));
            targetWhitePointMode = ScanTargetWhitePointMode.D65;
        }

        if (issues.Count != issueCount)
            return false;

        settings = new ScanFilmScanRecipeSettings(
            BuildAuthoredChannelAssignment(),
            new ScanColorManagementOptions(IsScanRecipeColorManagementEnabled, redWavelength, greenWavelength, blueWavelength, outputGamma, targetWhitePointMode, manualWhitePointColorTemperature),
            SelectedProfileAlignmentMode,
            SelectedProfileDngExportMode);
        return true;
    }

    private static double ParseScanRecipeDouble(string text, string fieldPath, string fieldNameResourceKey, List<ScanFilmProfileValidationIssue> issues)
    {
        if (TryParseColorDouble(text, fieldNameResourceKey.GetLocalized(), out var value, out _))
            return value;

        issues.Add(new ScanFilmProfileValidationIssue(
            ScanFilmProfileValidationCode.InvalidColorManagement,
            fieldPath,
            ScanFilmProfileValidationSeverity.Error,
            "FilmProfile.Validation.NumberInvalid",
            [fieldNameResourceKey.GetLocalized()]));
        return 0;
    }

    private void ApplyScanRecipeSettings(ScanFilmScanRecipeSettings? settings)
    {
        _acquisitionRoleReversedInputs.Clear();
        if (settings?.ChannelAssignment is { } assignment)
        {
            for (var index = 0; index < assignment.Roles.Count; index++)
                if (IsActiveIlluminationRole(assignment.Roles[index]))
                    _acquisitionRoleReversedInputs.TryAdd(assignment.Roles[index], assignment.ReversedFlags[index]);
            var roles = GetEffectiveDeviceChannelRoles();
            bool Reversed(string role)
            {
                var index = Array.FindIndex(assignment.Roles.ToArray(), candidate => string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase));
                return index >= 0 && assignment.ReversedFlags[index];
            }
            IsChannel1Reversed = Reversed(roles[0]);
            IsChannel2Reversed = Reversed(roles[1]);
            IsChannel3Reversed = Reversed(roles[2]);
            IsChannel4Reversed = Reversed(roles[3]);
            _isVirtualWhiteChannelReversed = Reversed("White");
            OnPropertyChanged(nameof(CurrentCalibrationChannelReversed));
        }

        if (settings?.ColorManagement is { } colorManagement)
        {
            IsScanRecipeColorManagementEnabled = colorManagement.IsEnabled;
            ScanRecipeRedWavelengthNm = FormatColorDouble(colorManagement.RedWavelengthNm);
            ScanRecipeGreenWavelengthNm = FormatColorDouble(colorManagement.GreenWavelengthNm);
            ScanRecipeBlueWavelengthNm = FormatColorDouble(colorManagement.BlueWavelengthNm);
            ScanRecipeOutputGamma = FormatColorDouble(colorManagement.OutputGamma);
            SelectedScanRecipeTargetWhitePointMode = colorManagement.TargetWhitePointMode.ToString();
            ScanRecipeManualWhitePointColorTemperatureK = FormatColorDouble(colorManagement.ManualWhitePointColorTemperatureK);
        }

        if (settings?.AlignmentMode is { } alignmentMode && AlignmentModeOptions.Contains(alignmentMode))
            SelectedProfileAlignmentMode = alignmentMode;

        if (settings?.DngExportMode is { } dngExportMode && DngExportModeOptions.Contains(dngExportMode))
            SelectedProfileDngExportMode = dngExportMode;
    }

    private static bool TryParseColorDouble(string text, string fieldName, out double value, out string error)
    {
        if (!InvariantNumericText.TryParseDouble(text, out value))
        {
            error = "Shared_Runtime_ErrorNumber".GetLocalizedFormat(fieldName);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static string FormatColorDouble(double value)
        => InvariantNumericText.FormatCompactDouble(value);

    private static bool TryParseTargetWhitePointMode(string value, out ScanTargetWhitePointMode mode)
        => Enum.TryParse(value, out mode)
            && mode is ScanTargetWhitePointMode.D65 or ScanTargetWhitePointMode.D50 or ScanTargetWhitePointMode.ManualColorTemperature;

    private static int CountActiveWorkflowPasses(ScanWorkflowRequest request)
        => ScanChannelRoleHelper.CountActiveRoles(request.PassChannelRoles);

    private void UpdateComputedMotorSummary()
    {
        if (!int.TryParse(SelectedRows, out var rows) || rows <= 0)
        {
            ComputedMotorSummaryText = "Scan_Runtime_ComputedMotorUnavailableUntilRowsValid".GetLocalized();
            return;
        }

        if (!TryParseSelectedScanMotor(out var motorId, out _))
        {
            ComputedMotorSummaryText = "Scan_Runtime_ComputedMotorUnavailableUntilParametersLoaded".GetLocalized();
            return;
        }

        if (!_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var snapshot, out _)
            || snapshot.SysClockKhz < ScanDebugConstants.MinSysClockKhz)
        {
            ComputedMotorSummaryText = "Scan_Runtime_ComputedMotorUnavailableUntilParametersLoaded".GetLocalized();
            return;
        }

        var motorSettings = _deviceSettings.Settings.GetMotorSettings(motorId);
        if (!TryGetEffectiveScanMotorIntervalNs(snapshot.ExposureTicks, snapshot.SysClockKhz, out var intervalNs, out _))
        {
            ComputedMotorSummaryText = "Scan_Runtime_ComputedMotorIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
            return;
        }

        var computedSteps = ScanTimingMath.ComputeMotorStepsPerPass(rows, snapshot.ExposureTicks, snapshot.SysClockKhz, intervalNs);
        var distanceMm = ScanTimingMath.ConvertMotorStepsToMillimeters(computedSteps, motorSettings);
        var speedMmPerSecond = ScanTimingMath.ConvertMotorIntervalToMillimetersPerSecond(intervalNs, motorSettings);
        ComputedMotorSummaryText = "Scan_Runtime_ComputedMotorSummary".GetLocalizedFormat(motorId + 1, computedSteps, FormatMotorIntervalInput(intervalNs), rows, distanceMm.ToString("0.###", CultureInfo.InvariantCulture), speedMmPerSecond.ToString("0.###", CultureInfo.InvariantCulture));
    }

    private bool TryParseSelectedScanMotor(out byte motorId, out string error)
    {
        // Film files retain ScanMotorId for compatibility, but transport wiring
        // is owned by device settings and is captured when a request is built.
        motorId = _deviceSettings.Settings.Normalize().DefaultScanMotorId!.Value;
        if (motorId >= ScanDebugConstants.MotionMotorCount)
        {
            error = "Scan_Runtime_ErrorScanMotorRange".GetLocalizedFormat(ScanDebugConstants.MotionMotorCount);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private bool TryGetEffectiveScanMotorIntervalNs(ushort exposureTicks, uint sysClockKhz, out uint intervalNs, out string error, bool updateEditor = true)
    {
        intervalNs = 0;

        if (_isMotorDistanceDerivedFromInterval)
        {
            if (ScanMotorIntervalText.TryParseMicroseconds(MotorIntervalUs, out intervalNs)
                && intervalNs >= ScanDebugConstants.MotionMinIntervalNs)
            {
                error = string.Empty;
                return true;
            }

            error = "Scan_Runtime_ErrorMotorIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
            return false;
        }

        if (!ScanMotorDistanceText.TryParseMillimeters(MotorDistancePerLineValue, MotorDistancePerLineUnit, GetCurrentScanMotorSettings(), out var lineDistanceMm)
            || !ScanTimingMath.TryConvertLineDistanceMillimetersToMotorIntervalNs(lineDistanceMm, exposureTicks, sysClockKhz, GetCurrentScanMotorSettings(), ScanDebugConstants.MotionMinIntervalNs, out intervalNs)
            || !ScanMotorIntervalText.TryFormatMicroseconds(intervalNs, out var intervalUs))
        {
            if (updateEditor) MotorIntervalUs = string.Empty;
            error = "Scan_Runtime_ErrorMotorIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
            return false;
        }

        if (updateEditor) MotorIntervalUs = intervalUs;
        error = string.Empty;
        return true;
    }

    private void RefreshDerivedMotorDistanceFromCurrentInterval()
    {
        if (!_isMotorDistanceDerivedFromInterval)
            return;

        if (!ScanMotorIntervalText.TryParseMicroseconds(MotorIntervalUs, out var intervalNs)
            || intervalNs < ScanDebugConstants.MotionMinIntervalNs
            || !_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var snapshot, out _)
            || snapshot.SysClockKhz < ScanDebugConstants.MinSysClockKhz)
        {
            ApplyDerivedMotorDistance(string.Empty);
            return;
        }

        var lineDistanceMm = ScanTimingMath.ConvertMotorIntervalToLineDistanceMillimeters(intervalNs, snapshot.ExposureTicks, snapshot.SysClockKhz, GetCurrentScanMotorSettings());
        if (!ScanMotorDistanceText.TryFormatDisplayValue(lineDistanceMm, MotorDistancePerLineUnit, GetCurrentScanMotorSettings(), out var displayValue))
        {
            ApplyDerivedMotorDistance(string.Empty);
            return;
        }

        ApplyDerivedMotorDistance(displayValue);
    }

    private void ApplyDerivedMotorDistance(string value)
    {
        _isApplyingDerivedMotorDistance = true;
        try
        {
            MotorDistancePerLineValue = value;
        }
        finally
        {
            _isApplyingDerivedMotorDistance = false;
        }
    }

    private ScanMotorMechanicalSettings GetCurrentScanMotorSettings()
        => TryParseSelectedScanMotor(out var motorId, out _) ? _deviceSettings.Settings.GetMotorSettings(motorId) : ScanMotorMechanicalSettings.CreateDefault();

    private ScanColorManagementOptions BuildDebugColorManagementOptions()
    {
        var defaults = ScanColorManagementOptions.CreateDefault();
        return new ScanColorManagementOptions(IsGammaCorrectionEnabled, defaults.RedWavelengthNm, defaults.GreenWavelengthNm, defaults.BlueWavelengthNm, TryParsePreviewGamma(out var gamma) ? gamma : defaults.OutputGamma, defaults.TargetWhitePointMode, defaults.ManualWhitePointColorTemperatureK);
    }

    private void ApplyScanFrame(byte[] imageBytes, int rows, string successStatus, Guid? captureId = null,
        ScanParameterSnapshot? frameParameters = null)
    {
        if (!IsRawPageCaptureCurrent())
            return;
        if (captureId is null || _displayedCaptureEvidence?.Id != captureId)
        {
            _displayedCaptureEvidence = null;
            NotifyCaptureEvidenceChanged();
        }
        _completedSampleOutput = CreateCompletedSampleOutput(imageBytes, rows, captureId, frameParameters);
        _lineBuffer = imageBytes;
        _previewRows = rows;
        _hasValidScanBuffer = true;
        ClearRawSignal("ScanDebug_RawSignalCalculating");
        MarkColumnSampleSourceCurrentOwner();
        NotifySampleOutputChanged();

        if (IsPreviewForcedOffForRows(rows))
        {
            ClearPreview();
            StatusText = "ScanDebug_Runtime_StatusPreviewSkippedAuto".GetLocalizedFormat(successStatus, ScanDebugConstants.MaxPreviewRows);
            return;
        }

        if (!IsPreviewEnabled)
        {
            ClearPreview();
            StatusText = "ScanDebug_Runtime_StatusPreviewSkipped".GetLocalizedFormat(successStatus);
            return;
        }

        if (!RenderPreview(rows))
        {
            // The completed RAW data is still exportable. Do not leave the previous image beside it.
            ClearPreview();
            return;
        }

        _rawRenderedCaptureId = captureId;
        PublishRawFinal(imageBytes, rows, captureId);
        StatusText = successStatus;
    }

    private async Task HandleWarmUpToggleChangedAsync(bool enabled)
    {
        if (!IsConnected)
        {
            StatusText = enabled
                ? "ScanDebug_Runtime_StatusWarmUpWillEnableAfterConnect".GetLocalized()
                : "ScanDebug_Runtime_StatusWarmUpDisabled".GetLocalized();
            return;
        }

        var runtimeCommand = enabled
            ? ScanDebugRuntimeCommandKind.DeviceGlobalWrite
            : ScanDebugRuntimeCommandKind.StopScan;
        if (!TryClaimRuntimeOperation(runtimeCommand, out var runtimeClaim))
            return;

        try
        {
            var result = await _sessionCoordinator.SetWarmUpAsync(enabled, _session.ConnectionToken);
            StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(result.Message);
            if (!result.Success)
                ReportOperationFailure("WarmUp", StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = enabled ? "ScanDebug_Runtime_StatusWarmUpEnableCanceled".GetLocalized() : "ScanDebug_Runtime_StatusWarmUpDisableCanceled".GetLocalized();
        }
        finally
        {
            runtimeClaim?.Dispose();
        }
    }

    private async Task RunAutoCalibrationAsync(Func<IScanSessionService, ScanParameterSnapshot, ScanCalibrationRoiSettings, Func<ScanCalibrationPrompt, Task<bool>>, Action<string>, Action<ScanParameterSnapshot>, Action<byte[], int, string>, CancellationToken, Task<ScanAutoCalibrationCandidateResult>> operation, string successMessage, ScanDebugRuntimeCommandKind command)
    {
        // Async commands may also be invoked directly, bypassing CanExecute.
        if (IsCalibrationAwaitingReview)
            return;

        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (HasUnappliedCalibrationGuideRoiInputs())
        {
            StatusText = WorkbenchAdcRangeStatusText;
            return;
        }

        var roiSettings = ScanAdcCalibrationRoi.TryCreate(_roiSettings, GetRoiEditingWidth());
        if (roiSettings.Value is null)
        {
            StatusText = FormatRoiEditIssue(roiSettings.Issues.FirstOrDefault());
            ReportOperationFailure("Calibration", StatusText);
            return;
        }

        var validatedRoiSettings = _roiSettings;
        var context = CreateCalibrationCandidateContext();
        var capturedProfile = TryGetCalibrationProfile(context.SelectedChannel, out var profile) ? profile : null;
        var persistedProfile = TryGetSavedCalibrationProfile(context.SelectedChannel, out var persisted) ? persisted : null;
        var capturedBlackLevel = capturedProfile?.BlackLevel ?? persistedProfile?.BlackLevel;
        var capturedWhiteLevel = capturedProfile?.WhiteLevel ?? persistedProfile?.WhiteLevel;
        var isWhiteCalibration = string.Equals(context.SelectedChannel, "White", StringComparison.OrdinalIgnoreCase);
        if (isWhiteCalibration && !IsWhiteSourceAvailable(SelectedWhiteLightSource))
        {
            StatusText = WhiteSourceAvailabilityText;
            ReportOperationFailure("Calibration", StatusText);
            return;
        }
        if (isWhiteCalibration && capturedProfile is null)
        {
            StatusText = "ScanDebug_WhiteSourceProfileRequired".GetLocalizedFormatOrFallback(
                "Configure the white channel exposure and calibration for {0} first.", GetWhiteSourceName(SelectedWhiteLightSource));
            ReportOperationFailure("Calibration", StatusText);
            return;
        }

        var producer = _motionRuntimeState.CaptureProducer();
        if (!TryClaimRuntimeOperation(command, out var runtimeClaim))
            return;

        if (!_motionRuntimeState.IsCurrent(producer) || !IsCurrentCalibrationContext(context)
            || IsCalibrationAwaitingReview || _roiSettings != validatedRoiSettings || HasUnappliedCalibrationGuideRoiInputs())
        {
            runtimeClaim?.Dispose();
            return;
        }

        IsAutoCalibrating = true;
        var calibrationCts = CancellationTokenSource.CreateLinkedTokenSource(producer.CancellationToken);
        _autoCalibrationCts = calibrationCts;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusAutoCalibrationStarted".GetLocalized();
            var captured = await _sessionCoordinator.RunConnectedSessionStateAsync(
                ScannerSessionState.Running,
                async (session, token) =>
                {
                    var originalSnapshot = await _parameters.LoadAsync(session, token);
                    var workingSnapshot = isWhiteCalibration
                        ? capturedProfile!.Parameters with { SysClockKhz = originalSnapshot.SysClockKhz }
                        : originalSnapshot;
                    ScanIlluminationState? originalIllumination = null;
                    try
                    {
                        originalIllumination = await _illumination.GetStateAsync(session, token);
                        if (isWhiteCalibration)
                            await _parameters.ApplyAsync(session, workingSnapshot, token);
                        await ApplyWhiteCaptureSourceAsync(session, context.SelectedChannel, token, applyParameters: false);
                        var appliedParameters = workingSnapshot;
                        var calibrated = await operation(
                            session,
                            workingSnapshot,
                            validatedRoiSettings,
                            RequestCalibrationPromptAsync,
                            status => _dispatcher.TryEnqueue(() =>
                            {
                                if (IsCurrentCalibrationContext(context))
                                    StatusText = ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(status);
                            }),
                            applied => appliedParameters = applied,
                            (imageBytes, rows, phase) =>
                            {
                                var frameParameters = appliedParameters;
                                _dispatcher.TryEnqueue(() =>
                                {
                                    if (IsCurrentCalibrationContext(context))
                                        ShowCalibrationFrame(imageBytes, rows, phase, frameParameters);
                                });
                            },
                            token);
                        return (originalSnapshot: workingSnapshot, calibrated);
                    }
                    finally
                    {
                        await RestoreCalibrationStateAsync(session, originalSnapshot, originalIllumination);
                    }
                },
                calibrationCts.Token);
            var published = PendingCalibrationResult.Create(
                    captured.originalSnapshot,
                    captured.calibrated.CandidateSnapshot,
                    captured.calibrated.BeforeMetrics,
                    captured.calibrated.AfterMetrics,
                    context,
                    captured.calibrated.Validation,
                    validatedRoiSettings,
                    capturedBlackLevel,
                    capturedWhiteLevel)
                .InvalidateIfStale(CreateCalibrationCandidateContext());
            PendingCalibrationResult = published;
            if (published.State == PendingCalibrationResultState.Pending)
            {
                StatusText = successMessage;
            }
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentCalibrationContext(context))
                StatusText = "ScanDebug_Runtime_StatusAutoCalibrationCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            if (IsCurrentCalibrationContext(context))
            {
                StatusText = "ScanDebug_Runtime_StatusAutoCalibrationFailed".GetLocalizedFormat(ex.Message);
                ReportOperationFailure("Calibration", StatusText);
            }
        }
        finally
        {
            if (ReferenceEquals(_autoCalibrationCts, calibrationCts))
                _autoCalibrationCts = null;
            calibrationCts.Dispose();
            runtimeClaim?.Dispose();
            IsAutoCalibrating = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanTurnOffIllumination))]
    private Task TestIlluminationOff()
        => TurnOffIlluminationAsync();

    public async Task<bool> TurnOffEngineeringIlluminationAsync()
    {
        // A navigation request may arrive while the original write is awaiting USB
        // completion. Never send a late shutoff to a newly connected scanner.
        if (!HasPendingEngineeringIllumination) return true;
        var generation = _engineeringIlluminationGeneration;
        if (!IsConnected || generation != Volatile.Read(ref _calibrationDeviceSessionGeneration)) return false;
        try
        {
            var operations = new[] { ApplyIlluminationCommand, TestIlluminationSteadyCommand,
                TestIlluminationAcquisitionSyncCommand, TestIlluminationOffCommand, RefreshIlluminationCommand };
            await Task.WhenAll(operations.Select(command => command.ExecutionTask).OfType<Task>().Where(task => !task.IsCompleted))
                .WaitAsync(TimeSpan.FromSeconds(5));
            if (!HasPendingEngineeringIllumination) return true;
            if (generation != Volatile.Read(ref _calibrationDeviceSessionGeneration)
                || !TestIlluminationOffCommand.CanExecute(null)) return false;
            await TestIlluminationOffCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
            return !HasPendingEngineeringIllumination;
        }
        catch (TimeoutException) { return false; }
        catch (OperationCanceledException) { return false; }
    }

    private async Task TurnOffIlluminationAsync()
    {
        if (!CanTurnOffIllumination() || !_runtimeOperationClaims.TryClaim(CreateDerivedRuntimeOperationSnapshot(),
                ScanDebugRuntimeCommandKind.ApplyIllumination, out var claim, out _)) return;
        await WriteEngineeringIlluminationAsync(null, claim, raw: false);
    }

    [RelayCommand(CanExecute = nameof(CanApplyIllumination))]
    private Task TestIlluminationSteady()
        => ApplySessionIlluminationTestAsync(SessionIlluminationTestKind.Steady);

    [RelayCommand(CanExecute = nameof(CanApplyIllumination))]
    private Task TestIlluminationAcquisitionSync()
        => ApplySessionIlluminationTestAsync(SessionIlluminationTestKind.AcquisitionSync);

    // Readback is independent of both the editor and the profile. Only this
    // explicit action replaces all four engineering inputs with the last read.
    internal bool TryFillRawFromSnapshot()
    {
        if (!IsConnected || DeviceIlluminationSnapshot is null || IsApplyingIllumination)
            return false;

        (RawLed1Level, RawLed2Level, RawLed3Level, RawLed4Level) =
            (DeviceLed1Level, DeviceLed2Level, DeviceLed3Level, DeviceLed4Level);
        (RawLed1PulseClock, RawLed2PulseClock, RawLed3PulseClock, RawLed4PulseClock) =
            (DeviceLed1PulseClock, DeviceLed2PulseClock, DeviceLed3PulseClock, DeviceLed4PulseClock);
        (IsRawLed1SteadyEnabled, IsRawLed2SteadyEnabled, IsRawLed3SteadyEnabled, IsRawLed4SteadyEnabled) =
            (IsDeviceLed1SteadyEnabled, IsDeviceLed2SteadyEnabled, IsDeviceLed3SteadyEnabled, IsDeviceLed4SteadyEnabled);
        (IsRawLed1SyncEnabled, IsRawLed2SyncEnabled, IsRawLed3SyncEnabled, IsRawLed4SyncEnabled) =
            (IsDeviceLed1SyncEnabled, IsDeviceLed2SyncEnabled, IsDeviceLed3SyncEnabled, IsDeviceLed4SyncEnabled);
        RawIlluminationValidationIssues = Array.Empty<ScanIlluminationValidationIssue>();
        return true;
    }

    [RelayCommand]
    private void CopyRawIlluminationToDraft()
    {
        if (!TryBuildRawIlluminationState(out var state, out var error))
        {
            StatusText = error;
            ReportOperationFailure("IlluminationTest", StatusText);
            return;
        }

        ApplyDraftIlluminationStateToInputs(state);
        SynchronizeFilmProfileDraftFromInputs();
    }

    private async Task RestoreCalibrationStateAsync(IScanSessionService session, ScanParameterSnapshot originalSnapshot, ScanIlluminationState? originalIllumination)
    {
        Exception? parameterFailure = null;
        try
        {
            await _parameters.ApplyAsync(session, originalSnapshot, CancellationToken.None);
        }
        catch (Exception ex)
        {
            parameterFailure = ex;
        }

        Exception? illuminationFailure = null;
        if (originalIllumination is not null)
        {
            try
            {
                await _illumination.RestoreStateAsync(session, originalIllumination, CancellationToken.None);
            }
            catch (Exception ex)
            {
                illuminationFailure = ex;
            }
        }

        if (parameterFailure is null && illuminationFailure is null)
            return;

        throw new InvalidOperationException(
            "Calibration completed but original device state could not be restored.",
            parameterFailure ?? illuminationFailure);
    }

    private CalibrationCandidateContext CreateCalibrationCandidateContext()
        => new(
            string.IsNullOrWhiteSpace(SelectedCalibrationChannel) ? "NONE" : SelectedCalibrationChannel,
            $"WORKSPACE-{Volatile.Read(ref _calibrationWorkspaceGeneration)}{(IsWhiteCalibrationChannel ? $"-WHITE-{SelectedWhiteLightSource}-{Newtonsoft.Json.JsonConvert.SerializeObject(_whiteChannelSettings?.ActiveSettings?.Lighting)}" : string.Empty)}",
            $"{_sessionCoordinator.Snapshot.DeviceId ?? "UNKNOWN"}:{Volatile.Read(ref _calibrationDeviceSessionGeneration)}");

    private bool IsCurrentCalibrationContext(CalibrationCandidateContext context)
        => context.GetStaleness(CreateCalibrationCandidateContext()) == CalibrationCandidateStaleness.None;

    private void InvalidatePendingCalibrationIfStale()
    {
        if (PendingCalibrationResult is { State: PendingCalibrationResultState.Pending } pending)
            PendingCalibrationResult = pending.InvalidateIfStale(CreateCalibrationCandidateContext());
    }

    private bool CanAcceptPendingCalibration() => PendingCalibrationResult?.CanAccept == true;
    private bool CanCancelPendingCalibration() => IsCalibrationAwaitingReview;

    private static string FormatPendingCalibrationMetric(decimal? before, decimal? after, string suffix)
    {
        if (before is null || after is null)
            return string.Empty;

        return "ScanDebug_Runtime_PendingCalibrationMetric".GetLocalizedFormat(
            FormatPendingCalibrationMetricValue(before.Value, suffix),
            FormatPendingCalibrationMetricValue(after.Value, suffix));
    }

    private static string FormatPendingCalibrationMetricValue(decimal value, string suffix)
        => string.IsNullOrEmpty(suffix)
            ? value.ToString("0.###", CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.###}{suffix}");

    private static string FormatPendingCalibrationValidationIssue(ScanCalibrationCandidateValidationIssue issue)
        => $"{issue.Severity}: {issue.Detail}";

    [RelayCommand(CanExecute = nameof(CanAcceptPendingCalibration))]
    private Task AcceptPendingCalibration() => ExecutePendingCalibrationAsync(false);

    [RelayCommand(CanExecute = nameof(CanAcceptPendingCalibration))]
    private Task AcceptAndSavePendingCalibration() => ExecutePendingCalibrationAsync(true);

    [RelayCommand(CanExecute = nameof(CanCancelPendingCalibration))]
    private void CancelPendingCalibration()
    {
        if (PendingCalibrationResult is { State: PendingCalibrationResultState.Pending } pending)
            PendingCalibrationResult = pending.Cancel();
    }

    [RelayCommand(CanExecute = nameof(CanCancelPendingCalibration))]
    private void RestorePendingCalibration()
    {
        if (PendingCalibrationResult is { State: PendingCalibrationResultState.Pending } pending)
            PendingCalibrationResult = pending.Restore(CreateCalibrationCandidateContext());
    }

    private async Task ExecutePendingCalibrationAsync(bool save)
    {
        if (PendingCalibrationResult is not { State: PendingCalibrationResultState.Pending } pending)
            return;

        var command = save ? ScanDebugRuntimeCommandKind.AcceptAndSaveCalibrationCandidate : ScanDebugRuntimeCommandKind.AcceptCalibrationCandidate;
        if (!TryClaimRuntimeOperation(command, out var claim))
            return;

        using (claim)
        {
            var transitioned = save ? pending.AcceptAndSave(CreateCalibrationCandidateContext()) : pending.Accept(CreateCalibrationCandidateContext());
            if (transitioned.State == PendingCalibrationResultState.Invalidated)
            {
                PendingCalibrationResult = transitioned;
                return;
            }

            CanSelectCalibrationChannel = false;
            var deviceApplied = false;
            try
            {
                PendingCalibrationResult = transitioned;
                await _sessionCoordinator.RunConnectedSessionStateAsync(ScannerSessionState.Running, async (session, token) =>
                {
                    await _parameters.ApplyAsync(session, transitioned.CandidateSnapshot, token);
                    return 0;
                    }, CancellationToken.None);
                deviceApplied = true;
                if (save)
                    await SaveSelectedCalibrationProfileAsync(
                        transitioned.CandidateSnapshot,
                        transitioned.SelectedChannel,
                        transitioned.RoiSettings,
                        transitioned.BlackLevel,
                        transitioned.WhiteLevel,
                        useCapturedLevels: true);
                // A programmatic channel or workspace change can still replace the editor
                // while the device or preset write is pending.
                if (_isCleanedUp || !IsCurrentCalibrationContext(transitioned.Context))
                    return;
                ApplyCalibrationSnapshotProjection(transitioned.CandidateSnapshot);
                SynchronizeFilmProfileDraftFromInputs();
            }
            catch (Exception ex)
            {
                Exception? rollbackFailure = null;
                try
                {
                    await _sessionCoordinator.RunConnectedSessionStateAsync(ScannerSessionState.Running, async (session, _) =>
                    {
                        await _parameters.ApplyAsync(session, transitioned.OriginalSnapshot, CancellationToken.None);
                        return 0;
                    }, CancellationToken.None);
                }
                catch (Exception rollbackException)
                {
                    rollbackFailure = rollbackException;
                    SetDeviceTimingState(ScanDeviceTimingState.Unknown);
                }

                var failure = rollbackFailure is null
                    ? new ScanCalibrationCandidateFailure(
                        deviceApplied && save ? "persistence.failed-after-device-apply" : "device-apply.failed",
                        ex.Message)
                    : new ScanCalibrationCandidateFailure(
                        "device-state.unknown-after-rollback-failure",
                        $"{ex.Message} Original parameter rollback failed: {rollbackFailure.Message}");
                PendingCalibrationResult = PendingCalibrationResult.Create(
                    transitioned.OriginalSnapshot,
                    transitioned.CandidateSnapshot,
                    transitioned.BeforeMetrics,
                    transitioned.AfterMetrics,
                    transitioned.Context,
                    transitioned.Validation,
                    transitioned.RoiSettings,
                    transitioned.BlackLevel,
                    transitioned.WhiteLevel)
                    .Fail(failure);
            }
            finally
            {
                CanSelectCalibrationChannel = true;
                if (save && !_isCleanedUp)
                    RefreshInvalidatedSelectedCalibrationChannelLoad(SelectedCalibrationChannel, preserveStatus: true);
            }
        }
    }

    private async Task<bool> LoadSelectedCalibrationProfileAsync(string channelRole, int loadVersion, int projectionVersion, bool preserveStatus)
    {
        if (string.IsNullOrWhiteSpace(channelRole))
            return false;

        await _selectedCalibrationChannelPersistenceGate.WaitAsync();
        try
        {
            if (!IsCurrentCalibrationChannel(channelRole, loadVersion) || IsCalibrationProjectionStale(projectionVersion))
                return false;

            await _calibrationProfiles.SetSelectedChannelAsync(channelRole, CancellationToken.None);
            if (!IsCurrentCalibrationChannel(channelRole, loadVersion) || IsCalibrationProjectionStale(projectionVersion))
                return false;
        }
        finally
        {
            _selectedCalibrationChannelPersistenceGate.Release();
        }

        if (!IsCurrentCalibrationChannel(channelRole, loadVersion) || IsCalibrationProjectionStale(projectionVersion))
            return false;

        if (TryRestoreFilmProfileChannelInputs(channelRole))
        {
            if (!preserveStatus)
                CalibrationChannelStatusText = GetLoadedCalibrationChannelStatusText(channelRole);
            RefreshCalibrationChannelItems();
            NotifyChannelProfileOverviewChanged();
            return true;
        }

        if (_copiedUnverifiedCalibrationProfiles.TryGetValue(channelRole, out var copiedProfile))
        {
            if (!CanApplyCalibrationProfileProjection(loadVersion, projectionVersion))
                return false;
            _filmProfileDisplayedEditorChannel = channelRole;
            ApplyCalibrationProfileProjection(copiedProfile);
            TrackFilmProfileChannelProjection(channelRole);
            if (!preserveStatus)
                CalibrationChannelStatusText = GetLoadedCalibrationChannelStatusText(channelRole);
            if (!preserveStatus)
                RefreshPreviewIfPossible();
            RefreshCalibrationChannelItems();
            NotifyChannelProfileOverviewChanged();
            return true;
        }

        if (_filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.TryGetValue(channelRole, out var draftProfile))
        {
            if (!CanApplyCalibrationProfileProjection(loadVersion, projectionVersion))
                return false;
            _filmProfileDisplayedEditorChannel = channelRole;
            ApplyCalibrationProfileProjection(draftProfile);
            TrackFilmProfileChannelProjection(channelRole);
            if (!preserveStatus)
                CalibrationChannelStatusText = GetLoadedCalibrationChannelStatusText(channelRole);
            if (!preserveStatus)
                RefreshPreviewIfPossible();
            RefreshCalibrationChannelItems();
            NotifyChannelProfileOverviewChanged();
            return true;
        }

        if (TryGetSavedCalibrationProfile(channelRole, out var profile))
        {
            if (!CanApplyCalibrationProfileProjection(loadVersion, projectionVersion))
                return false;
            _filmProfileDisplayedEditorChannel = channelRole;
            ApplyCalibrationProfileProjection(profile);
            if (!CanApplyCalibrationProfileProjection(loadVersion, projectionVersion)
                || !IsCurrentCalibrationChannel(channelRole, loadVersion))
            {
                return false;
            }
            _selectedCalibrationEditorReferenceRole = channelRole;
            _selectedCalibrationEditorReferenceProfile = profile;
            TrackFilmProfileChannelProjection(channelRole);
            if (!preserveStatus)
                CalibrationChannelStatusText = "ScanDebug_Runtime_CalibrationChannel_SavedProfileLoaded".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole));
            if (!preserveStatus)
                RefreshPreviewIfPossible();
            RefreshCalibrationChannelItems();
            NotifyChannelProfileOverviewChanged();
            return true;
        }

        _filmProfileDisplayedEditorChannel = channelRole;
        ClearSelectedCalibrationEditorBaseline();
        _roiSettings = ScanCalibrationRoiSettings.CreateDefault();
        RefreshRoiStatus();
        RefreshColumnSampleStatus();
        TrackFilmProfileChannelProjection(channelRole);
        if (!preserveStatus)
            CalibrationChannelStatusText = "ScanDebug_Runtime_CalibrationChannel_NoSavedProfile".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole));
        if (!preserveStatus)
            RefreshPreviewIfPossible();
        RefreshCalibrationChannelItems();
        NotifyChannelProfileOverviewChanged();
        if (!preserveStatus)
            RefreshPreviewIfPossible();
        RefreshCalibrationChannelItems();
        NotifyChannelProfileOverviewChanged();
        return true;
    }

    private string GetLoadedCalibrationChannelStatusText(string channelRole)
    {
        var displayName = GetCalibrationChannelDisplayName(channelRole);
        if (_filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey(channelRole))
            return "ScanDebug_Runtime_CalibrationChannel_DraftProfileLoaded".GetLocalizedFormatOrFallback(
                "{0}: Loaded channel parameters from the current configuration.", displayName);
        return (TryGetSavedCalibrationProfile(channelRole, out _)
            ? "ScanDebug_Runtime_CalibrationChannel_SavedProfileLoaded"
            : "ScanDebug_Runtime_CalibrationChannel_NoSavedProfile").GetLocalizedFormat(displayName);
    }

    private bool IsCurrentCalibrationChannel(string channelRole)
        => string.Equals(channelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase);

    private bool IsCurrentCalibrationChannel(string channelRole, int loadVersion)
        => loadVersion == _profileLoadVersion && IsCurrentCalibrationChannel(channelRole);

    private void AdvanceCalibrationProjectionVersion()
        => Interlocked.Increment(ref _calibrationProjectionVersion);

    private void ReconcileSelectedCalibrationChannelProjection(string channelRole, int previousProjectionVersion)
    {
        if (!IsCurrentCalibrationChannel(channelRole)
            || _selectedCalibrationChannelLoad is not { } load
            || !IsCurrentCalibrationChannel(channelRole, load.LoadVersion)
            || load.ProjectionVersion != previousProjectionVersion
            || !load.Completion.IsCompletedSuccessfully
            || !load.Completion.Result)
            return;

        _selectedCalibrationChannelLoad = load with { ProjectionVersion = Volatile.Read(ref _calibrationProjectionVersion) };
        ReconcileRoiNumericDrafts();
    }

    private void RefreshInvalidatedSelectedCalibrationChannelLoad(string channelRole, bool preserveStatus = false)
    {
        if (string.IsNullOrWhiteSpace(channelRole)
            || !IsCurrentCalibrationChannel(channelRole)
            || _selectedCalibrationChannelLoad is not { } load
            || !string.Equals(load.Role, channelRole, StringComparison.OrdinalIgnoreCase)
            || load.LoadVersion != _profileLoadVersion
            || (!IsCalibrationProjectionStale(load.ProjectionVersion) && load.Completion.IsCompletedSuccessfully && load.Completion.Result))
            return;

        _ = HandleSelectedCalibrationChannelChangedAsync(channelRole, Volatile.Read(ref _calibrationProjectionVersion), preserveStatus);
    }

    private bool IsCalibrationProjectionStale(int projectionVersion)
        => projectionVersion != Volatile.Read(ref _calibrationProjectionVersion);

    private bool CanApplyCalibrationProfileProjection(int loadVersion, int projectionVersion)
        => !IsCalibrationRepositoryOperationRunning
            && loadVersion == _profileLoadVersion
            && !IsCalibrationProjectionStale(projectionVersion);

    private async Task<bool> HandleSelectedCalibrationChannelChangedAsync(string channelRole, int projectionVersion, bool preserveStatus = false)
    {
        var loadVersion = ++_profileLoadVersion;
        var loadTask = CompleteSelectedCalibrationChannelLoadAsync(channelRole, loadVersion, projectionVersion, preserveStatus);
        var load = new CalibrationChannelSelectionLoad(channelRole, loadVersion, projectionVersion, loadTask);
        _selectedCalibrationChannelLoad = load;
        NotifyRoiNumericDraftsChanged();
        OnPropertyChanged(nameof(FocusRoiSummaryText));
        OnPropertyChanged(nameof(BwActiveRoiRangeText));
        OnPropertyChanged(nameof(BwShieldRoiRangeText));
        var loaded = await loadTask;
        if (ReferenceEquals(_selectedCalibrationChannelLoad, load))
        {
            ReconcileRoiNumericDrafts();
            OnPropertyChanged(nameof(FocusRoiSummaryText));
            OnPropertyChanged(nameof(BwActiveRoiRangeText));
            OnPropertyChanged(nameof(BwShieldRoiRangeText));
        }
        return loaded;
    }

    private async Task<bool> CompleteSelectedCalibrationChannelLoadAsync(string channelRole, int loadVersion, int projectionVersion, bool preserveStatus)
    {
        try
        {
            return await LoadSelectedCalibrationProfileAsync(channelRole, loadVersion, projectionVersion, preserveStatus);
        }
        catch (Exception ex)
        {
            if (loadVersion == _profileLoadVersion && string.Equals(channelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
            {
                CalibrationChannelStatusText = "ScanDebug_Runtime_CalibrationChannel_LoadFailed".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole), ex.Message);
                ReportOperationFailure("ChannelProfile", CalibrationChannelStatusText);
            }
            return false;
        }
    }

    private Task SaveSelectedCalibrationProfileAsync(ScanParameterSnapshot snapshot)
        => SaveSelectedCalibrationProfileAsync(
            snapshot,
            SelectedCalibrationChannel,
            _roiSettings);

    private Task SaveSelectedCalibrationProfileAsync(ScanParameterSnapshot snapshot, string channelRole)
        => SaveSelectedCalibrationProfileAsync(snapshot, channelRole, _roiSettings);

    private async Task SaveSelectedCalibrationProfileAsync(
        ScanParameterSnapshot snapshot,
        string channelRole,
        ScanCalibrationRoiSettings roiSettings,
        ushort? blackLevel = null,
        ushort? whiteLevel = null,
        bool useCapturedLevels = false)
    {
        if (string.IsNullOrWhiteSpace(channelRole))
            return;

        var existingProfile = TryGetCalibrationProfile(channelRole, out var profile) ? profile : null;
        var previousProjectionVersion = Volatile.Read(ref _calibrationProjectionVersion);
        AdvanceCalibrationProjectionVersion();
        await PrepareWhitePresetWriteAsync(channelRole);
        await _calibrationProfiles.SaveProfileAsync(
            channelRole,
            new ScanChannelCalibrationProfile(
                snapshot,
                roiSettings,
                useCapturedLevels ? blackLevel : existingProfile?.BlackLevel,
                useCapturedLevels ? whiteLevel : existingProfile?.WhiteLevel),
            CancellationToken.None);
        _copiedUnverifiedCalibrationProfiles.Remove(channelRole);
        if (IsCurrentCalibrationChannel(channelRole))
        {
            ReconcileSelectedCalibrationChannelProjection(channelRole, previousProjectionVersion);
            CalibrationChannelStatusText = "ScanDebug_Runtime_CalibrationChannel_SavedAt".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole), DateTime.Now.ToString("HH:mm:ss"));
            RefreshColumnSampleStatus();
        }
        RefreshCalibrationChannelItems();
        NotifyChannelProfileOverviewChanged();
    }

    private async Task SaveCalibrationLevelsAsync(ScanParameterSnapshot snapshot, ushort? blackLevel, ushort? whiteLevel, string channelRole)
    {
        if (string.IsNullOrWhiteSpace(channelRole))
            return;

        var previousProjectionVersion = Volatile.Read(ref _calibrationProjectionVersion);
        AdvanceCalibrationProjectionVersion();
        try
        {
            await PrepareWhitePresetWriteAsync(channelRole);
            await _calibrationProfiles.SaveProfileAsync(
                channelRole,
                new ScanChannelCalibrationProfile(
                    snapshot,
                    _roiSettings,
                    blackLevel,
                    whiteLevel),
                CancellationToken.None);
        }
        finally
        {
            AdvanceCalibrationProjectionVersion();
        }
        _copiedUnverifiedCalibrationProfiles.Remove(channelRole);
        if (IsCurrentCalibrationChannel(channelRole))
        {
            ReconcileSelectedCalibrationChannelProjection(channelRole, previousProjectionVersion);
            CalibrationChannelStatusText = "ScanDebug_Runtime_CalibrationChannel_SavedAt".GetLocalizedFormat(GetCalibrationChannelDisplayName(channelRole), DateTime.Now.ToString("HH:mm:ss"));
        }
        RefreshCalibrationChannelItems();
        NotifyChannelProfileOverviewChanged();
    }

    private bool TryResolveSnapshotForLevelSave(string channelRole, out ScanParameterSnapshot snapshot, out string error)
    {
        if (_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out snapshot, out error))
            return true;

        if (TryGetCalibrationProfile(channelRole, out var existingProfile))
        {
            snapshot = existingProfile.Parameters;
            error = string.Empty;
            return true;
        }

        snapshot = new ScanParameterSnapshot(ScanDebugConstants.MinExposureTicks, 0, 0, 0, 0, ScanDebugConstants.MinSysClockKhz);
        return false;
    }

    private string ResolveProfileChannelToLoad(ScanFilmParameterProfileSet imported)
    {
        var selectedChannel = CalibrationChannelOptions.FirstOrDefault(role =>
            !string.IsNullOrWhiteSpace(imported.SelectedCalibrationChannel)
            && string.Equals(role, imported.SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(selectedChannel))
        {
            return selectedChannel;
        }

        var firstKnown = CalibrationChannelOptions.FirstOrDefault(option => imported.ChannelProfiles.Keys.Any(role =>
            string.Equals(role, option, StringComparison.OrdinalIgnoreCase)));
        if (!string.IsNullOrWhiteSpace(firstKnown))
            return firstKnown;

        return string.Empty;
    }

    private bool TryBuildFilmAcquisitionSettings(out ScanFilmAcquisitionSettings settings, out ScanFilmProfileValidationIssue? issue)
    {
        settings = ScanFilmAcquisitionSettings.CreateDefault();

        if (HasMissingAcquisitionChannelMapping(useTrialCapture: false))
        {
            issue = CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput,
                "AcquisitionSettings.ChannelAssignment", "FilmProfile.Validation.AcquisitionInputInvalid");
            return false;
        }

        if (!TryBuildIlluminationRequest(out var illuminationRequest, out var error, clearUnusedInputs: false))
        {
            issue = CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "AcquisitionSettings.Illumination", "FilmProfile.Validation.AcquisitionInputInvalid");
            return false;
        }

        if (!TryParseConfigurationRows(out var rows))
        {
            issue = CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "AcquisitionSettings.Rows", "FilmProfile.Validation.AcquisitionInputInvalid");
            return false;
        }

        if (!TryParseSelectedScanMotor(out var motorId, out error))
        {
            issue = CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "AcquisitionSettings.ScanMotor", "FilmProfile.Validation.AcquisitionInputInvalid");
            return false;
        }

        var motorSettings = _deviceSettings.Settings.GetMotorSettings(motorId);
        uint motorIntervalNs;
        if (!_isMotorDistanceDerivedFromInterval && !string.IsNullOrWhiteSpace(MotorDistancePerLineValue))
        {
            if (!ScanMotorDistanceText.TryParseMillimeters(MotorDistancePerLineValue, MotorDistancePerLineUnit, motorSettings, out var lineDistanceMm)
                || !_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var snapshot, out _)
                || !ScanTimingMath.TryConvertLineDistanceMillimetersToMotorIntervalNs(lineDistanceMm, snapshot.ExposureTicks, snapshot.SysClockKhz, motorSettings, ScanDebugConstants.MotionMinIntervalNs, out motorIntervalNs))
            {
                issue = CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "AcquisitionSettings.TargetLinePitchMicrometers", "FilmProfile.Validation.AcquisitionInputInvalid");
                return false;
            }
        }
        else
        {
            var (_, _, _, speedValueText, speedUnitText) = GetMotorMoveInputs(motorId);
            if (!TryBuildMotorIntervalFromInputs(motorId, speedValueText, speedUnitText, out motorIntervalNs, out error))
            {
                issue = CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "AcquisitionSettings.MotorIntervalNs", "FilmProfile.Validation.AcquisitionInputInvalid");
                return false;
            }
        }

        double? targetLinePitchMicrometers = null;
        if (!_isMotorDistanceDerivedFromInterval
            && !string.IsNullOrWhiteSpace(MotorDistancePerLineValue)
            && ScanMotorDistanceText.TryParseMillimeters(MotorDistancePerLineValue, MotorDistancePerLineUnit, motorSettings, out var targetLinePitchMm))
        {
            targetLinePitchMicrometers = targetLinePitchMm * 1000.0;
        }

        var acquisitionDevice = _deviceSettings.Settings.Normalize();
        settings = new ScanFilmAcquisitionSettings(
            illuminationRequest.Led1Level,
            illuminationRequest.Led2Level,
            illuminationRequest.Led3Level,
            illuminationRequest.Led4Level,
            illuminationRequest.SteadyMask,
            illuminationRequest.SyncMask,
            illuminationRequest.Led1PulseClock,
            illuminationRequest.Led2PulseClock,
            illuminationRequest.Led3PulseClock,
            illuminationRequest.Led4PulseClock,
            motorIntervalNs,
            acquisitionDevice.Channel1Role,
            acquisitionDevice.Channel2Role,
            acquisitionDevice.Channel3Role,
            acquisitionDevice.Channel4Role,
            Rows: rows,
            ScanMotorId: motorId,
            TargetLinePitchMicrometers: targetLinePitchMicrometers,
            StartingDirectionPositive: string.Equals(SelectedStartingDirection, ForwardDirection, StringComparison.OrdinalIgnoreCase),
            WarmUpEnabled: IsWarmUpEnabled,
            TransportStrategy: IsAlternateMotorDirectionEnabled ? ScanFilmTransportStrategy.AlternateDirection : ScanFilmTransportStrategy.ReturnToStart,
            AcquisitionChannelAssignment: BuildDebugChannelAssignment(useTrialCapture: false),
            WhiteChannelSettings: _whiteChannelSettings).Normalize();
        issue = null;
        return true;
    }

    private bool IsSystemClockInputUnset()
        => string.IsNullOrWhiteSpace(SysClockMhz)
            && (!_filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.TryGetValue(SelectedCalibrationChannel, out var profile)
                || profile.Parameters.SysClockKhz is >= ScanDebugConstants.MinSysClockKhz and <= ScanDebugConstants.MaxSysClockKhz);

    private bool TryBuildCurrentFilmProfileDraft(out ScanFilmProfileDraft draft, out ScanFilmProfileValidationResult validation, string? channelToPatch = null)
    {
        var issues = new List<ScanFilmProfileValidationIssue>();
        var profileName = FilmProfileName.Trim();
        var patchChannel = channelToPatch ?? SelectedCalibrationChannel;
        // Choosing or adjusting an unconfigured White light source does not make
        // the previously displayed channel parameters a White calibration profile.
        var retainUnconfiguredWhite = string.Equals(patchChannel, "White", StringComparison.OrdinalIgnoreCase)
            && !_filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey("White")
            && _filmProfileEditorInputBaseline?.ChannelInputs.TryGetValue("White", out var whiteBaseline) == true
            && HaveSameFilmProfileInputValues(CaptureCurrentFilmProfileChannelInputs("White"), whiteBaseline!);

        if (!_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var snapshot, out var parameterError)
            && !retainUnconfiguredWhite)
            issues.AddRange(FilmProfileValidationTextPresenter.CreateChannelParameterInputIssues(
                parameterError, GetCalibrationChannelDisplayName(SelectedCalibrationChannel),
                new Dictionary<string, string>
                {
                    [nameof(SysClockMhz)] = SysClockMhz,
                    [nameof(ExposureMicroseconds)] = ExposureMicroseconds,
                    [nameof(Adc1Offset)] = Adc1Offset,
                    [nameof(Adc1Gain)] = Adc1Gain,
                    [nameof(Adc2Offset)] = Adc2Offset,
                    [nameof(Adc2Gain)] = Adc2Gain
                }, IsSystemClockInputUnset(), ExposureInputRangeText));

        var hasAcquisition = TryBuildFilmAcquisitionSettings(out var acquisitionSettings, out var acquisitionIssue);
        if (!hasAcquisition && acquisitionIssue is not null)
            issues.Add(acquisitionIssue);

        if (!HasSelectedAcquisitionChannels(useTrialCapture: false))
            issues.Add(CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "AcquisitionSettings.ChannelAssignment", "FilmProfile.Validation.AcquisitionInputInvalid"));

        if (!string.IsNullOrEmpty(_whiteLightingValidation))
            issues.Add(CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidAcquisitionInput, "AcquisitionSettings.WhiteChannelSettings.Lighting", "FilmProfile.Validation.AcquisitionInputInvalid"));

        if (!TryValidateRoiInputs())
            issues.Add(CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode.InvalidRoiInput, "ChannelProfiles.Selected.RoiSettings", "FilmProfile.Validation.RoiInputInvalid"));

        TryBuildScanRecipeSettings(out var recipeSettings, issues);

        validation = new ScanFilmProfileValidationResult(issues);
        if (!validation.IsValid)
        {
            draft = _filmProfileWorkspace.Snapshot.CurrentDraft;
            return false;
        }

        var current = _filmProfileWorkspace.Snapshot.CurrentDraft;
        var profiles = current.ChannelProfiles.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(patchChannel) && !retainUnconfiguredWhite)
            profiles[patchChannel] = BuildCurrentChannelPatch(snapshot, patchChannel);

        draft = new ScanFilmProfileDraft(profileName, current.SavedAtUtc, profiles, SelectedCalibrationChannel, acquisitionSettings, recipeSettings);
        return true;
    }

    private ScanChannelCalibrationProfile BuildCurrentChannelPatch(ScanParameterSnapshot snapshot, string channelRole)
    {
        if (!string.Equals(channelRole, _selectedCalibrationEditorReferenceRole, StringComparison.OrdinalIgnoreCase))
            ClearSelectedCalibrationEditorBaseline();

        ScanChannelCalibrationProfile? existing = null;
        if (_copiedUnverifiedCalibrationProfiles.TryGetValue(channelRole, out var copiedProfile))
            existing = copiedProfile;
        else if (_filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.TryGetValue(channelRole, out var draftProfile))
            existing = draftProfile;
        else if (string.Equals(channelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
            && string.Equals(channelRole, _selectedCalibrationEditorReferenceRole, StringComparison.OrdinalIgnoreCase))
            existing = _selectedCalibrationEditorReferenceProfile;
        else
            ClearSelectedCalibrationEditorBaseline();

        return new ScanChannelCalibrationProfile(snapshot, _roiSettings, existing?.BlackLevel, existing?.WhiteLevel);
    }

    private void ClearSelectedCalibrationEditorBaseline()
    {
        _selectedCalibrationEditorReferenceProfile = null;
        _selectedCalibrationEditorReferenceRole = null;
    }

    private bool SynchronizeFilmProfileDraftFromInputs(string? channelToPatch = null)
    {
        if (_isSynchronizingFilmProfileWorkspace)
            return false;

        RememberCurrentFilmProfileChannelInputs(channelToPatch ?? SelectedCalibrationChannel);
        var isValid = TryBuildCurrentFilmProfileDraft(out var draft, out var validation, channelToPatch);
        if (isValid)
        {
            _hasInvalidFilmProfileInput = false;
            if (HasFilmProfileEditorInputChanges())
            {
                _selectedFilmAcquisitionSettings = draft.AcquisitionSettings?.Normalize();
                _lastProjectedFilmProfileDraft = draft;
                _lastEditorAuthoredFilmProfileDraft = draft;
                _filmProfileWorkspace.SetCurrentDraft(draft);
            }
            else
            {
                // The displayed text may be a lossy projection of an imported file
                // (device role mapping, timing, or omitted optional settings).
                // Undoing an edit must recover its original typed content as well.
                TryRestoreFilmProfileEditorInputBaselineDraft();
            }
        }
        else
        {
            _hasInvalidFilmProfileInput = true;
            TryRestoreFilmProfileEditorInputBaselineDraft();
        }

        SetCurrentFilmProfileValidation(validation);
        RefreshFilmProfileWorkspaceProjection();
        SaveFilmProfileJsonCommand.NotifyCanExecuteChanged();
        return isValid;
    }

    private void PublishFilmProfileOperation(string message, InfoBarSeverity severity, bool showNotification = true)
    {
        if (severity == InfoBarSeverity.Error)
            ReportOperationFailure("FilmProfile", message);
        else
            _logger.TryLog(severity == InfoBarSeverity.Warning ? PrismLogLevel.Warning : PrismLogLevel.Info, "ScanDebug.FilmProfile", message);
        var publicationId = Interlocked.Increment(ref _filmProfileOperationPublicationId);
        CancelFilmProfileOperationAutoCloseTimer();
        FilmProfileOperationMessage = message;
        FilmProfileOperationSeverity = severity;
        FilmProfileOperationIsOpen = showNotification;
        FilmProfileOperationVisibility = showNotification ? Visibility.Visible : Visibility.Collapsed;
        if (showNotification && ShouldAutoCloseFilmProfileOperation(severity))
            ScheduleFilmProfileOperationAutoCloseTimer(publicationId);
    }

    private void ScheduleFilmProfileOperationAutoCloseTimer(long publicationId)
        => _filmProfileOperationAutoCloseTimer = _operationTimeProvider.CreateTimer(
            _ => _dispatcher.TryEnqueue(() => CloseFilmProfileOperation(publicationId)),
            null,
            FilmProfileOperationAutoCloseDelay,
            Timeout.InfiniteTimeSpan);

    private void CloseFilmProfileOperation(long publicationId)
    {
        if (publicationId != Volatile.Read(ref _filmProfileOperationPublicationId))
            return;

        CancelFilmProfileOperationAutoCloseTimer();
        FilmProfileOperationIsOpen = false;
    }

    private void CancelFilmProfileOperationAutoCloseTimer()
    {
        _filmProfileOperationAutoCloseTimer?.Dispose();
        _filmProfileOperationAutoCloseTimer = null;
    }

    private static bool ShouldAutoCloseFilmProfileOperation(InfoBarSeverity severity)
        => severity is InfoBarSeverity.Success or InfoBarSeverity.Informational;

    private void RefreshFilmProfileWorkspaceProjection()
    {
        if (_isSynchronizingFilmProfileWorkspace)
            return;

        OnPropertyChanged(nameof(HasUnpublishedWorkbenchInput));
        HasUnsavedProfileChanges = _isNewFilmProfilePendingExport || HasUnsavedWorkbenchEdits;
        RefreshCalibrationChannelItems();
        NotifyAcquisitionCalibrationPresentation();
        SaveFilmProfileJsonCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanSaveFilmProfileFile));
        OnPropertyChanged(nameof(CanSaveFilmProfileForScan));
        OnPropertyChanged(nameof(FilmProfileSaveHintText));
        NotifyCalibrationGuideChanged();
        NotifyWorkflowGuideChanged();
    }

    private void InitializeCalibrationChannelItems()
    {
        foreach (var role in CalibrationChannelOptions)
            CalibrationChannelItems.Add(new ScanDebugCalibrationChannelItemViewModel(this, role));

        OnPropertyChanged(nameof(SelectedCalibrationChannelItem));
    }

    private void RefreshCalibrationChannelItems()
    {
        foreach (var channel in CalibrationChannelItems)
            channel.Refresh();

        OnPropertyChanged(nameof(CurrentCalibrationLedName));
        OnPropertyChanged(nameof(ManualReferenceChannelText));
        OnPropertyChanged(nameof(SelectedCalibrationChannelItem));
        CopyCalibrationProfileFromChannelCommand.NotifyCanExecuteChanged();
    }

    internal CalibrationChannelStatusKind GetCalibrationChannelStatusKind(string channelRole)
    {
        var isSelected = string.Equals(channelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase);
        var persistedProfile = TryGetSavedCalibrationProfile(channelRole, out var persisted) ? persisted : null;
        var draftProfile = _filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.TryGetValue(channelRole, out var draft)
            ? draft
            : null;
        var hasState = persistedProfile is not null
            || draftProfile is not null
            || _copiedUnverifiedCalibrationProfiles.ContainsKey(channelRole);
        ScanChannelCalibrationProfile? profile = null;
        var hasCurrentEditorProfile = isSelected && TryBuildCurrentCalibrationProfile(out profile!);
        var hasInvalidEditorValues = isSelected && hasState && !hasCurrentEditorProfile;
        var editorProfile = isSelected
            ? hasCurrentEditorProfile && profile is not null
                ? draftProfile is null ? profile : profile with
                {
                    BlackLevel = draftProfile.BlackLevel,
                    WhiteLevel = draftProfile.WhiteLevel
                }
                : null
            : draftProfile;
        return ResolveCalibrationChannelStatus(
            persistedProfile,
            editorProfile,
            hasInvalidEditorValues,
            _copiedUnverifiedCalibrationProfiles.ContainsKey(channelRole));
    }

    private static CalibrationChannelStatusKind ResolveCalibrationChannelStatus(
        ScanChannelCalibrationProfile? persistedProfile,
        ScanChannelCalibrationProfile? editorProfile,
        bool hasInvalidEditorValues,
        bool isCopiedUnverified)
    {
        if (isCopiedUnverified)
            return CalibrationChannelStatusKind.CopiedUnverified;

        if (hasInvalidEditorValues)
            return CalibrationChannelStatusKind.Invalid;

        if (persistedProfile is null)
            return editorProfile is null
                ? CalibrationChannelStatusKind.Missing
                : CalibrationChannelStatusKind.Modified;

        if (editorProfile is null)
            return CalibrationChannelStatusKind.Saved;

        return NormalizeCalibrationProfile(persistedProfile) == NormalizeCalibrationProfile(editorProfile)
            ? CalibrationChannelStatusKind.Saved
            : CalibrationChannelStatusKind.Modified;
    }

    internal string GetCalibrationChannelStatusText(string channelRole)
        => GetCalibrationChannelStatusKind(channelRole) switch
        {
            CalibrationChannelStatusKind.Saved => "ScanDebug_Runtime_ChannelStatusSaved".GetLocalized(),
            CalibrationChannelStatusKind.Invalid => "ScanDebug_Runtime_ChannelStatusInvalid".GetLocalized(),
            CalibrationChannelStatusKind.Modified => "ScanDebug_Runtime_ChannelStatusModified".GetLocalized(),
            CalibrationChannelStatusKind.CopiedUnverified => "ScanDebug_Runtime_ChannelStatusCopiedUnverified".GetLocalized(),
            CalibrationChannelStatusKind.Missing => "ScanDebug_Runtime_ChannelStatusMissing".GetLocalized(),
            _ => "ScanDebug_Runtime_ChannelStatusMissing".GetLocalized()
        };

    private bool TryBuildCurrentCalibrationProfile(out ScanChannelCalibrationProfile profile)
    {
        if (_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var snapshot, out _)
            && TryValidateRoiInputs())
        {
            var existingProfile = TryGetCalibrationProfile(SelectedCalibrationChannel, out var persisted) ? persisted : null;
            profile = new ScanChannelCalibrationProfile(
                snapshot,
                _roiSettings,
                existingProfile?.BlackLevel,
                existingProfile?.WhiteLevel);
            return true;
        }

        profile = null!;
        return false;
    }

    private bool TryGetCalibrationProfile(string channelRole, out ScanChannelCalibrationProfile profile)
        => _copiedUnverifiedCalibrationProfiles.TryGetValue(channelRole, out profile!)
           || _filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.TryGetValue(channelRole, out profile!)
           || TryGetSavedCalibrationProfile(channelRole, out profile!);

    private static ScanChannelCalibrationProfile NormalizeCalibrationProfile(ScanChannelCalibrationProfile profile)
    {
        ScanDebugValidation.TryNormalizeSnapshot(profile.Parameters, out var parameters);
        return new ScanChannelCalibrationProfile(
            parameters,
            profile.RoiSettings.Normalize(),
            profile.BlackLevel,
            profile.WhiteLevel is > 0 ? profile.WhiteLevel : null);
    }

    private static bool HaveSameNormalizedCalibrationChannelProfiles(
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile>? previous,
        IReadOnlyDictionary<string, ScanChannelCalibrationProfile> current)
    {
        if (previous is null || previous.Count != current.Count)
            return false;

        foreach (var pair in current)
        {
            if (!previous.TryGetValue(pair.Key, out var previousProfile)
                || NormalizeCalibrationProfile(previousProfile) != NormalizeCalibrationProfile(pair.Value))
            {
                return false;
            }
        }

        return true;
    }

    private bool HasCurrentCalibrationEditorValues()
        => !string.IsNullOrWhiteSpace(ExposureTicks)
           || !string.IsNullOrWhiteSpace(Adc1Offset)
           || !string.IsNullOrWhiteSpace(Adc1Gain)
           || !string.IsNullOrWhiteSpace(Adc2Offset)
           || !string.IsNullOrWhiteSpace(Adc2Gain)
           || !string.IsNullOrWhiteSpace(SysClockKhz)
           || !string.IsNullOrWhiteSpace(RoiStartInput)
           || !string.IsNullOrWhiteSpace(RoiEndInput);

    private static ScanFilmProfileValidationIssue CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode code, string fieldPath, string messageKey)
        => CreateFilmProfileValidationIssue(code, fieldPath, messageKey, ScanFilmProfileValidationSeverity.Error);

    private static ScanFilmProfileValidationIssue CreateFilmProfileValidationIssue(ScanFilmProfileValidationCode code, string fieldPath, string messageKey, ScanFilmProfileValidationSeverity severity)
        => new(code, fieldPath, severity, messageKey);

    private bool TryValidateRoiInputs()
    {
        return int.TryParse(RoiStartInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            && int.TryParse(RoiEndInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            && ScanAdcCalibrationRoi.TryCreate(_roiSettings, GetRoiEditingWidth()).IsValid
            && ScanFocusRoi.TryCreate(_roiSettings, GetRoiEditingWidth()).IsValid;
    }

    private void SetCurrentFilmProfileValidation(ScanFilmProfileValidationResult validation)
    {
        if (!_hasCurrentFilmProfileValidation)
        {
            _hasCurrentFilmProfileValidation = true;
            OnPropertyChanged(nameof(CurrentFilmProfileValidationStateText));
            OnPropertyChanged(nameof(CurrentFilmProfileValidationHeadline));
            OnPropertyChanged(nameof(CurrentFilmProfileValidationIssueCountText));
            OnPropertyChanged(nameof(BasicCurrentFilmProfileValidationHeadline));
            OnPropertyChanged(nameof(BasicCurrentFilmProfileValidationIssueCountText));
            OnPropertyChanged(nameof(AcquisitionCurrentFilmProfileValidationHeadline));
            OnPropertyChanged(nameof(AcquisitionCurrentFilmProfileValidationIssueCountText));
        }
        CurrentFilmProfileValidationIssues = validation.Issues;
        SaveFilmProfileJsonCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanSaveFilmProfileFile));
        OnPropertyChanged(nameof(CanSaveFilmProfileForScan));
        OnPropertyChanged(nameof(FilmProfileSaveHintText));
    }

    partial void OnCurrentFilmProfileValidationIssuesChanged(IReadOnlyList<ScanFilmProfileValidationIssue> value)
    {
        _hasCurrentFilmProfileValidation = true;
        NotifyWorkflowGuideChanged();
    }

    private void SetStagedFilmProfileImportValidation(ScanFilmProfileValidationResult validation)
        => StagedFilmProfileImportValidationIssues = validation.Issues;

    private void ClearStagedFilmProfileImportValidation()
        => SetStagedFilmProfileImportValidation(new ScanFilmProfileValidationResult());

    private void SetFilmProfileImportError(ScanFilmProfileValidationResult validation)
    {
        _filmProfileWorkspace.SetImportError(validation);
        SetStagedFilmProfileImportValidation(validation);
        RefreshFilmProfileWorkspaceProjection();
    }

    private void SetFilmProfileImportNone()
        => ClearStagedFilmProfileImportValidation();

    private static string FormatFilmProfileValidationIssues(IReadOnlyList<ScanFilmProfileValidationIssue> issues)
        => string.Join(Environment.NewLine, issues.Select(issue => string.IsNullOrWhiteSpace(issue.FieldPath)
            ? FilmProfileValidationTextPresenter.GetValidationIssueText(issue)
            : $"{FilmProfileValidationTextPresenter.GetFieldDisplayName(issue.FieldPath)}: {FilmProfileValidationTextPresenter.GetValidationIssueText(issue)}"));

    private static string FormatFilmProfileValidationCount(int count)
        => count == 0
            ? "ScanDebug_FilmProfileWorkbenchValidationValid".GetLocalized()
            : "ScanDebug_FilmProfileWorkbenchValidationIssues".GetLocalizedFormat(count);

    private string FormatCurrentFilmProfileValidationCount(IReadOnlyList<ScanFilmProfileValidationIssue> issues)
        => !_hasCurrentFilmProfileValidation && CurrentFilmProfileValidationIssues.Count == 0
            ? "ScanDebug_FilmProfileWorkbenchValidationNotRun".GetLocalizedOrFallback("Not validated")
            : issues.Count > 0 && issues.All(FilmProfileValidationTextPresenter.IsPendingInput)
                ? "FilmProfile_Validation_PendingCount".GetLocalizedFormatOrFallback("{0} to fill in", issues.Count)
                : FormatFilmProfileValidationCount(issues.Count);

    private IReadOnlyList<ScanFilmProfileValidationIssueDisplay> BuildCurrentFilmProfileValidationIssueDisplays(ScanFilmProfileIssueNavigationSection section)
        => OrderParameterInputsForDisplay(CurrentFilmProfileValidationIssues)
            .Select(issue => new
            {
                Issue = issue,
                Request = ScanFilmProfileIssueNavigation.Resolve(issue, ScanFilmProfileIssueSource.CurrentDraft, CalibrationChannelOptions)
            })
            .Where(row => row.Request?.Section == section)
            .Select(row => BuildFilmProfileValidationIssueDisplay(ScanFilmProfileIssueSource.CurrentDraft, row.Issue, row.Request))
            .ToArray();

    private InfoBarSeverity GetCurrentFilmProfileValidationSeverity(ScanFilmProfileIssueNavigationSection section)
    {
        if (!_hasCurrentFilmProfileValidation && CurrentFilmProfileValidationIssues.Count == 0)
            return InfoBarSeverity.Informational;

        var sectionIssues = BuildCurrentFilmProfileValidationIssueDisplays(section)
            .Select(display => display.Issue)
            .ToArray();
        return GetFilmProfileValidationPresentationSeverity(sectionIssues);
    }

    private static InfoBarSeverity GetFilmProfileValidationPresentationSeverity(IReadOnlyList<ScanFilmProfileValidationIssue> issues)
        => issues.Any(issue => issue.Severity == ScanFilmProfileValidationSeverity.Error && !FilmProfileValidationTextPresenter.IsPendingInput(issue))
            ? InfoBarSeverity.Error
            : issues.Any(issue => !FilmProfileValidationTextPresenter.IsPendingInput(issue))
                ? InfoBarSeverity.Warning
                : issues.Count > 0
                    ? InfoBarSeverity.Informational
                    : InfoBarSeverity.Success;

    private IReadOnlyList<ScanFilmProfileValidationIssueDisplay> BuildFilmProfileValidationIssueDisplays(
        ScanFilmProfileIssueSource source,
        IReadOnlyList<ScanFilmProfileValidationIssue> issues)
        => (source == ScanFilmProfileIssueSource.CurrentDraft ? OrderParameterInputsForDisplay(issues) : issues)
            .Select(issue => BuildFilmProfileValidationIssueDisplay(
            source,
            issue,
            ScanFilmProfileIssueNavigation.Resolve(issue, source, CalibrationChannelOptions))).ToArray();

    private static ScanFilmProfileValidationIssueDisplay BuildFilmProfileValidationIssueDisplay(
        ScanFilmProfileIssueSource source,
        ScanFilmProfileValidationIssue issue,
        ScanFilmProfileIssueNavigationRequest? request)
    {
        var message = FilmProfileValidationTextPresenter.GetValidationIssueText(issue);
        var fieldPath = issue.FieldPath;
        var fieldDisplayName = FilmProfileValidationTextPresenter.GetFieldDisplayName(fieldPath);
        return new ScanFilmProfileValidationIssueDisplay
        {
            Source = source,
            Issue = issue,
            FieldPath = fieldPath,
            Message = message,
            AutomationId = FormatFilmProfileIssueAutomationId(source, issue),
            AutomationName = string.IsNullOrWhiteSpace(fieldPath)
                ? message
                : $"{fieldDisplayName}: {message}",
            CanNavigate = source == ScanFilmProfileIssueSource.CurrentDraft && request is not null
        };
    }

    private static string FormatFilmProfileIssueAutomationId(ScanFilmProfileIssueSource source, ScanFilmProfileValidationIssue issue)
    {
        var path = string.IsNullOrWhiteSpace(issue.FieldPath) ? "Document" : issue.FieldPath.Replace('.', '_');
        return $"FilmProfileIssue_{source}_{issue.Code}_{path}";
    }

    private void ApplyDraftToFields(ScanFilmProfileDraft draft)
    {
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            ResetProfileEditorFields();
            FilmProfileName = draft.ProfileName;
            var useDeviceDefaults = UsesDeviceDefaults(draft);
            _selectedFilmAcquisitionSettings = useDeviceDefaults
                ? CreateDeviceDefaultAcquisitionSettings()
                : draft.AcquisitionSettings?.Normalize();
            if (_selectedFilmAcquisitionSettings is not null)
                ApplyProfileAcquisitionSettings(_selectedFilmAcquisitionSettings);
            _whiteChannelSettings = useDeviceDefaults
                ? _selectedFilmAcquisitionSettings?.WhiteChannelSettings
                : draft.WhiteChannelSettings;
            RefreshWhiteChannelEditors(rebuildLighting: true);
            ApplyScanRecipeSettings(draft.ScanRecipeSettings);

            var channel = ResolveProfileChannelToLoad(new ScanFilmParameterProfileSet(
                ScanFilmProfileDocumentService.CurrentSchemaVersionValue,
                draft.ProfileName,
                draft.SavedAtUtc,
                draft.ChannelProfiles.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
                draft.SelectedCalibrationChannel,
                draft.AcquisitionSettings,
                draft.ScanRecipeSettings));
            if (string.IsNullOrWhiteSpace(channel) && draft.ChannelProfiles.Count > 0)
                channel = draft.ChannelProfiles.Keys.First();
            if (string.IsNullOrWhiteSpace(channel))
                channel = !string.IsNullOrWhiteSpace(draft.SelectedCalibrationChannel)
                    && CalibrationChannelOptions.Contains(draft.SelectedCalibrationChannel, StringComparer.OrdinalIgnoreCase)
                    ? draft.SelectedCalibrationChannel
                    : CalibrationChannelOptions[0];
            SelectedCalibrationChannel = channel;
            CalibrationChannelStatusText = GetLoadedCalibrationChannelStatusText(channel);
            RefreshCalibrationChannelItems();
            if (!string.IsNullOrWhiteSpace(channel))
            {
                if (draft.ChannelProfiles.TryGetValue(channel, out var profile))
                {
                    ApplyCalibrationSnapshotProjection(profile.Parameters);
                    _roiSettings = profile.RoiSettings.Normalize();
                }
            }

            if (_isMotorDistanceDerivedFromInterval)
                RefreshDerivedMotorDistanceFromCurrentInterval();

            RefreshRoiStatus();
            RefreshColumnSampleStatus();
            NotifyChannelProfileOverviewChanged();
        }
        finally
        {
            _isSynchronizingFilmProfileWorkspace = wasSynchronizing;
            _hasInvalidFilmProfileInput = false;
            ResetFilmProfileEditorInputBaseline();
            RefreshFilmProfileWorkspaceProjection();
        }
        if (_areRuntimeBindingsAttached && !wasSynchronizing && !IsFilmProfileOperationRunning)
            _ = HandleSelectedCalibrationChannelChangedAsync(SelectedCalibrationChannel, Volatile.Read(ref _calibrationProjectionVersion));
    }

    private void ResetProfileEditorFields()
    {
        _roiNumericDrafts.Clear();
        ClearSelectedCalibrationEditorBaseline();
        FilmProfileName = string.Empty;
        SelectedCalibrationChannel = string.Empty;
        ExposureTicks = string.Empty;
        Adc1Offset = string.Empty;
        Adc1Gain = string.Empty;
        Adc2Offset = string.Empty;
        Adc2Gain = string.Empty;
        SysClockKhz = string.Empty;
        _roiSettings = ScanCalibrationRoiSettings.CreateDefault();

        var defaultAcquisitionSettings = CreateDeviceDefaultAcquisitionSettings();
        _selectedFilmAcquisitionSettings = defaultAcquisitionSettings;
        ApplyProfileAcquisitionSettings(defaultAcquisitionSettings);

        IsChannel1Reversed = false;
        IsChannel2Reversed = false;
        IsChannel3Reversed = false;
        IsChannel4Reversed = false;
        _isVirtualWhiteChannelReversed = false;

        var defaultColorManagement = ScanColorManagementOptions.CreateDefault();
        IsScanRecipeColorManagementEnabled = defaultColorManagement.IsEnabled;
        ScanRecipeRedWavelengthNm = FormatColorDouble(defaultColorManagement.RedWavelengthNm);
        ScanRecipeGreenWavelengthNm = FormatColorDouble(defaultColorManagement.GreenWavelengthNm);
        ScanRecipeBlueWavelengthNm = FormatColorDouble(defaultColorManagement.BlueWavelengthNm);
        ScanRecipeOutputGamma = FormatColorDouble(defaultColorManagement.OutputGamma);
        SelectedScanRecipeTargetWhitePointMode = defaultColorManagement.TargetWhitePointMode.ToString();
        ScanRecipeManualWhitePointColorTemperatureK = FormatColorDouble(defaultColorManagement.ManualWhitePointColorTemperatureK);
        SelectedProfileAlignmentMode = AlignmentModeOptions[0];
        SelectedProfileDngExportMode = DngExportModeOptions[0];
    }

    private async Task<bool> RequestCalibrationPromptAsync(ScanCalibrationPrompt prompt)
    {
        if (_terminalCleanupCts.IsCancellationRequested)
            return false;
        var handler = CalibrationPromptRequested;
        if (handler is null)
            return false;

        using var promptLifetime = CancellationTokenSource.CreateLinkedTokenSource(
            _terminalCleanupCts.Token, _autoCalibrationCts?.Token ?? CancellationToken.None);
        var request = new ScanCalibrationPromptRequest(prompt) { HostCancellationToken = promptLifetime.Token };
        using var registration = request.HostCancellationToken.Register(() => request.CompletionSource.TrySetResult(false));
        if (request.HostCancellationToken.IsCancellationRequested)
            return false;
        handler(this, request);
        var confirmed = await request.CompletionSource.Task;
        request.HostCancellationToken.ThrowIfCancellationRequested();
        return confirmed;
    }

    private Task<bool> RequestFilmProfileDiscardConfirmationAsync()
    {
        return RequestFilmProfileImportConfirmationAsync(new ScanFilmProfileDiscardConfirmationRequest());
    }

    private Task<bool> RequestFilmProfileImportDiscardConfirmationAsync()
        => RequestFilmProfileImportConfirmationAsync(new ScanFilmProfileDiscardConfirmationRequest(
            "ScanDebug_Runtime_FilmProfileImportDiscardConfirmationTitle",
            "ScanDebug_Runtime_FilmProfileImportDiscardConfirmationMessage",
            "ScanDebug_Runtime_FilmProfileDirtyConfirmationDiscardButton",
            "ScanDebug_Runtime_FilmProfileDirtyConfirmationStayButton"));

    private async Task<bool> RequestFilmProfileImportConfirmationAsync(ScanFilmProfileDiscardConfirmationRequest request)
    {
        if (_terminalCleanupCts.IsCancellationRequested)
            return false;
        var handler = FilmProfileDiscardConfirmationRequested;
        if (handler is null)
            return false;

        request.HostCancellationToken = _terminalCleanupCts.Token;
        using var registration = request.HostCancellationToken.Register(() => request.CompletionSource.TrySetResult(false));
        if (request.HostCancellationToken.IsCancellationRequested)
            return false;
        handler(this, request);
        return await request.CompletionSource.Task;
    }

    private async Task RequestNoticeAsync(string title, string content, string closeButtonText)
    {
        _terminalCleanupCts.Token.ThrowIfCancellationRequested();
        var handler = NoticeRequested;
        if (handler is null)
            return;

        var request = new ScanNoticeRequest(title, content, closeButtonText) { HostCancellationToken = _terminalCleanupCts.Token };
        using var registration = request.HostCancellationToken.Register(() => request.CompletionSource.TrySetCanceled(request.HostCancellationToken));
        request.HostCancellationToken.ThrowIfCancellationRequested();
        handler(this, request);
        await request.CompletionSource.Task;
        request.HostCancellationToken.ThrowIfCancellationRequested();
    }

    private bool CanRunExtendedScan() =>
        _transferSettings.Settings.ReadMode == ScanBulkInReadMode.MultiBuffered &&
        _transferSettings.Settings.RawIoEnabled;

    private void ReportScanReadProgress(int transferredBytes, int totalBytes)
        => _dispatcher.TryEnqueue(() =>
        {
            IsScanReadProgressVisible = true;
            ScanReadProgressMaximum = Math.Max(1, totalBytes);
            ScanReadProgressValue = Math.Clamp(transferredBytes, 0, totalBytes);
        });

    private int BeginStreamingScanPreview(int targetRows)
    {
        lock (_streamingPreviewLock)
        {
            _runWorkflowProgress = null;
            _streamingPreviewSessionVersion++;
            _isStreamingPreviewActive = true;
            _streamingPreviewTargetRows = targetRows;
            _pendingStreamingPreviewRows = 0;
            _isStreamingPreviewQueued = false;
            _lastStreamingPreviewEnqueueTick = 0;
            _streamingWorkflowPreviewRequest = null;
            _streamingWorkflowPreviewPassBuffers = null;
            _streamingWorkflowPreviewPassCompletedRows = null;
            _streamingWorkflowPreviewPassDirections = null;
            _streamingWorkflowPreviewPassMotorSteps = null;
            _streamingWorkflowPreviewPassMotorIntervals = null;
            return _streamingPreviewSessionVersion;
        }
    }

    private void EndStreamingScanPreview(int previewSessionVersion)
    {
        var hadRunWorkflowProgress = false;
        lock (_streamingPreviewLock)
        {
            if (!_isStreamingPreviewActive || _streamingPreviewSessionVersion != previewSessionVersion)
                return;

            hadRunWorkflowProgress = _runWorkflowProgress is not null;
            _runWorkflowProgress = null;
            _isStreamingPreviewActive = false;
            _streamingPreviewSessionVersion++;
            _pendingStreamingPreviewRows = 0;
            _isStreamingPreviewQueued = false;
            _streamingWorkflowPreviewRequest = null;
            _streamingWorkflowPreviewPassBuffers = null;
            _streamingWorkflowPreviewPassCompletedRows = null;
            _streamingWorkflowPreviewPassDirections = null;
            _streamingWorkflowPreviewPassMotorSteps = null;
            _streamingWorkflowPreviewPassMotorIntervals = null;
        }
        if (hadRunWorkflowProgress)
        {
            OnPropertyChanged(nameof(RunActivityText));
            OnPropertyChanged(nameof(RunPresentationText));
            OnPropertyChanged(nameof(RunContextText));
            NotifyWorkbenchRuntimeStatusChanged();
        }
    }

    private void QueueStreamingWorkflowPreviewFrame(int previewSessionVersion, ScanWorkflowRequest request, ScanWorkflowRowsAvailable snapshot)
    {
        if (snapshot.CompletedRows <= 0)
            return;

        var shouldQueue = false;
        var delayMs = 0;
        lock (_streamingPreviewLock)
        {
            if (!_isStreamingPreviewActive
                || _streamingPreviewSessionVersion != previewSessionVersion
                || snapshot.CompletedRows > _streamingPreviewTargetRows
                || IsPreviewForcedOffForRows(_streamingPreviewTargetRows)
                || !IsPreviewEnabled)
            {
                return;
            }

            var passCount = request.PassChannelRoles.Length;
            _streamingWorkflowPreviewRequest = request;
            _streamingWorkflowPreviewPassBuffers ??= CreateWorkflowPreviewPassBuffers(request.Rows, passCount);
            _streamingWorkflowPreviewPassCompletedRows ??= new int[passCount];
            _streamingWorkflowPreviewPassDirections ??= new bool[passCount];
            _streamingWorkflowPreviewPassMotorSteps ??= new uint[passCount];
            _streamingWorkflowPreviewPassMotorIntervals ??= new uint[passCount];

            if (snapshot.PassIndex < 0 || snapshot.PassIndex >= _streamingWorkflowPreviewPassBuffers.Length)
                return;

            var passBuffer = _streamingWorkflowPreviewPassBuffers[snapshot.PassIndex];
            var currentRows = _streamingWorkflowPreviewPassCompletedRows[snapshot.PassIndex];
            int destinationOffset;
            int copyLength;
            try
            {
                if (snapshot.RowCount >= 0)
                {
                    if (snapshot.StartRow != currentRows
                        || checked(snapshot.StartRow + snapshot.RowCount) != snapshot.CompletedRows
                        || snapshot.CompletedRows > _streamingPreviewTargetRows
                        || snapshot.ImageBytes.Length != checked(snapshot.RowCount * ScanDebugConstants.BytesPerLine))
                        return;

                    destinationOffset = checked(snapshot.StartRow * ScanDebugConstants.BytesPerLine);
                    copyLength = snapshot.ImageBytes.Length;
                }
                else
                {
                    if (snapshot.CompletedRows <= currentRows || snapshot.CompletedRows > _streamingPreviewTargetRows)
                        return;

                    copyLength = checked(snapshot.CompletedRows * ScanDebugConstants.BytesPerLine);
                    if (snapshot.ImageBytes.Length < copyLength)
                        return;

                    destinationOffset = 0;
                }
            }
            catch (OverflowException)
            {
                return;
            }

            if (destinationOffset < 0 || copyLength < 0 || destinationOffset > passBuffer.Length - copyLength)
                return;

            Buffer.BlockCopy(snapshot.ImageBytes, 0, passBuffer, destinationOffset, copyLength);
            _streamingWorkflowPreviewPassCompletedRows[snapshot.PassIndex] = snapshot.CompletedRows;
            _streamingWorkflowPreviewPassDirections[snapshot.PassIndex] = snapshot.DirectionPositive;
            _streamingWorkflowPreviewPassMotorSteps[snapshot.PassIndex] = snapshot.MotorSteps;
            _streamingWorkflowPreviewPassMotorIntervals[snapshot.PassIndex] = snapshot.MotorIntervalNanoseconds;
            _pendingStreamingPreviewRows = _streamingPreviewTargetRows;

            if (_isStreamingPreviewQueued)
                return;

            var now = Environment.TickCount64;
            if (_lastStreamingPreviewEnqueueTick != 0 && now - _lastStreamingPreviewEnqueueTick < ScanPreviewStreamThrottleMs)
                delayMs = (int)Math.Max(1, ScanPreviewStreamThrottleMs - (now - _lastStreamingPreviewEnqueueTick));

            _isStreamingPreviewQueued = true;
            if (delayMs == 0)
                _lastStreamingPreviewEnqueueTick = now;

            shouldQueue = true;
        }

        if (shouldQueue)
        {
            if (delayMs > 0)
                _ = QueueDelayedStreamingPreviewFrameAsync(previewSessionVersion, delayMs);
            else if (!_dispatcher.TryEnqueue(() => ApplyStreamingPreviewFrame(previewSessionVersion)))
                ResetRejectedStreamingPreviewEnqueue(previewSessionVersion);
        }
    }

    private void QueueStreamingPreviewFrame(int previewSessionVersion, byte[] imageBytes, int completedRows)
    {
        if (completedRows <= 0)
            return;

        var shouldQueue = false;
        var delayMs = 0;
        lock (_streamingPreviewLock)
        {
            if (!_isStreamingPreviewActive
                || _streamingPreviewSessionVersion != previewSessionVersion
                || completedRows > _streamingPreviewTargetRows
                || IsPreviewForcedOffForRows(_streamingPreviewTargetRows)
                || !IsPreviewEnabled)
            {
                return;
            }

            _lineBuffer = imageBytes;
            _pendingStreamingPreviewRows = Math.Max(_pendingStreamingPreviewRows, completedRows);
            if (_isStreamingPreviewQueued)
                return;

            var now = Environment.TickCount64;
            if (_lastStreamingPreviewEnqueueTick != 0 && now - _lastStreamingPreviewEnqueueTick < ScanPreviewStreamThrottleMs)
                delayMs = (int)Math.Max(1, ScanPreviewStreamThrottleMs - (now - _lastStreamingPreviewEnqueueTick));

            _isStreamingPreviewQueued = true;
            if (delayMs == 0)
                _lastStreamingPreviewEnqueueTick = now;

            shouldQueue = true;
        }

        if (shouldQueue)
        {
            if (delayMs > 0)
                _ = QueueDelayedStreamingPreviewFrameAsync(previewSessionVersion, delayMs);
            else if (!_dispatcher.TryEnqueue(() => ApplyStreamingPreviewFrame(previewSessionVersion)))
                ResetRejectedStreamingPreviewEnqueue(previewSessionVersion);
        }
    }

    private async Task QueueDelayedStreamingPreviewFrameAsync(int previewSessionVersion, int delayMs)
    {
        await Task.Delay(delayMs);
        lock (_streamingPreviewLock)
        {
            if (!_isStreamingPreviewActive || _streamingPreviewSessionVersion != previewSessionVersion)
                return;

            _lastStreamingPreviewEnqueueTick = Environment.TickCount64;
        }

        if (!_dispatcher.TryEnqueue(() => ApplyStreamingPreviewFrame(previewSessionVersion)))
            ResetRejectedStreamingPreviewEnqueue(previewSessionVersion);
    }

    private void ResetRejectedStreamingPreviewEnqueue(int previewSessionVersion)
    {
        lock (_streamingPreviewLock)
        {
            if (_isStreamingPreviewActive && _streamingPreviewSessionVersion == previewSessionVersion)
                _isStreamingPreviewQueued = false;
        }
    }

    private void ApplyStreamingPreviewFrame(int previewSessionVersion)
    {
        if (!IsRawPageCaptureCurrent())
            return;
        int completedRows;
        int targetRows;
        ScanWorkflowRequest? workflowRequest;
        byte[][]? workflowPassBuffers;
        int[]? workflowCompletedRows;
        bool[]? workflowPassDirections;
        uint[]? workflowPassMotorSteps;
        uint[]? workflowPassMotorIntervals;
        lock (_streamingPreviewLock)
        {
            if (!IsRawPageCaptureCurrent() || !_isStreamingPreviewActive || _streamingPreviewSessionVersion != previewSessionVersion)
                return;

            completedRows = _pendingStreamingPreviewRows;
            targetRows = _streamingPreviewTargetRows;
            _isStreamingPreviewQueued = false;
            workflowRequest = _streamingWorkflowPreviewRequest;
            workflowPassBuffers = _streamingWorkflowPreviewPassBuffers?.Select(buffer => (byte[])buffer.Clone()).ToArray();
            workflowCompletedRows = _streamingWorkflowPreviewPassCompletedRows is null ? null : (int[])_streamingWorkflowPreviewPassCompletedRows.Clone();
            workflowPassDirections = _streamingWorkflowPreviewPassDirections is null ? null : (bool[])_streamingWorkflowPreviewPassDirections.Clone();
            workflowPassMotorSteps = _streamingWorkflowPreviewPassMotorSteps is null ? null : (uint[])_streamingWorkflowPreviewPassMotorSteps.Clone();
            workflowPassMotorIntervals = _streamingWorkflowPreviewPassMotorIntervals is null ? null : (uint[])_streamingWorkflowPreviewPassMotorIntervals.Clone();
        }

        if (completedRows <= 0 || completedRows > targetRows || !IsPreviewEnabled || IsPreviewForcedOffForRows(targetRows))
            return;

        ScanChannelAssignment? workflowAssignment = null;
        ScanWorkflowResult? workflowPreviewResult = null;
        Dictionary<int, int>? workflowCompletedRowsByPassIndex = null;
        if (workflowRequest is not null
            && workflowPassBuffers is not null
            && workflowCompletedRows is not null
            && workflowPassDirections is not null
            && workflowPassMotorSteps is not null
            && workflowPassMotorIntervals is not null)
        {
            workflowAssignment = BuildDeviceIndexedChannelAssignment(workflowRequest.PassChannelRoles);
            workflowPreviewResult = BuildStreamingWorkflowPreviewResult(
                workflowRequest,
                workflowPassBuffers,
                workflowCompletedRows,
                workflowPassDirections,
                workflowPassMotorSteps,
                workflowPassMotorIntervals);
            workflowCompletedRowsByPassIndex = workflowCompletedRows
                .Select((rows, index) => new KeyValuePair<int, int>(index, rows))
                .ToDictionary(entry => entry.Key, entry => entry.Value);
        }

        lock (_streamingPreviewLock)
        {
            if (!IsRawPageCaptureCurrent() || !_isStreamingPreviewActive || _streamingPreviewSessionVersion != previewSessionVersion)
                return;

            if (workflowPreviewResult is not null)
            {
                _streamingWorkflowPreviewAssignment = workflowAssignment;
                _streamingWorkflowPreviewResult = workflowPreviewResult;
                _streamingWorkflowPreviewCompletedRowsByPassIndex = workflowCompletedRowsByPassIndex;
                _previewRows = targetRows;
            }
            else
            {
                _streamingWorkflowPreviewAssignment = null;
                _previewRows = completedRows;
            }

            _lastWorkflowChannelAssignment = null;
            _lastWorkflowResult = null;
        }

        if (!IsRawPageCaptureCurrent())
            return;
        // A streaming preview may show a different acquisition before all raw passes exist.
        // Never offer the preceding complete acquisition as the source of this image.
        if (_completedSampleOutput is not null)
        {
            _completedSampleOutput = null;
            NotifySampleOutputChanged();
        }
        var rendered = RenderPreview(workflowPreviewResult is null ? completedRows : targetRows);
        if (!rendered)
            return;
        if (workflowPreviewResult is not null)
            ClearRawSignal("ScanDebug_RawSignalUnavailableWorkflowStream");
        else
            ApplyRawStreamingPublication(previewSessionVersion, completedRows);
        if (_pendingCaptureEvidence is { } capture)
        {
            var passIndex = workflowCompletedRows is null ? 0 : Array.FindIndex(workflowCompletedRows, rows => rows > 0);
            var availableRows = workflowCompletedRows is null ? completedRows
                : passIndex >= 0 ? workflowCompletedRows[passIndex] : 0;
            if (availableRows > 0)
            {
                var role = workflowRequest is not null && passIndex >= 0 && passIndex < workflowRequest.PassChannelRoles.Length
                    ? workflowRequest.PassChannelRoles[passIndex] : capture.Role;
                _displayedCaptureEvidence = capture with
                {
                    Role = role,
                    CompletedRows = availableRows,
                    Parameters = workflowRequest is not null && passIndex >= 0
                        && passIndex < workflowRequest.PassParameterProfiles.Length
                        ? "ScanDebug_CaptureSubmittedParameters".GetLocalizedFormatOrFallback("submitted parameters {0}", workflowRequest.PassParameterProfiles[passIndex])
                        : capture.Parameters,
                    IsComposite = workflowRequest is not null && workflowAssignment is not null
                        && GetSingleActiveRoleIndex(workflowAssignment) < 0,
                    Stage = workflowRequest is null || workflowAssignment is null
                        ? capture.Stage
                        : GetSingleActiveRoleIndex(workflowAssignment) >= 0
                            ? "ScanDebug_CaptureRawStage".GetLocalized()
                            : "Scan_Runtime_PreviewModeRgbComposite".GetLocalized()
                };
                NotifyCaptureEvidenceChanged();
            }
        }
    }

    private async Task InitializeTransferSettingsAsync()
    {
        await _transferSettings.InitializeAsync();
        await EnqueueOnUiAsync(() =>
        {
            _isMultiBufferedBulkInEnabled = _transferSettings.Settings.ReadMode == ScanBulkInReadMode.MultiBuffered;
            StartScanCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(IsStartActionAvailable));
        });
    }

    private Task EnqueueOnUiAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryEnqueue(() =>
            {
                try
                {
                    action();
                    completion.SetResult();
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            }))
        {
            completion.SetException(new InvalidOperationException("ScanDebug_Runtime_DispatchFailed".GetLocalized()));
        }

        return completion.Task;
    }

    private void ApplySnapshotToInputs(ScanParameterSnapshot snapshot)
    {
        var wasSynchronizing = _isSynchronizingTimingInputs;
        _isSynchronizingTimingInputs = true;
        try
        {
            ExposureTicks = snapshot.ExposureTicks.ToString(CultureInfo.InvariantCulture);
            ExposureMicroseconds = ScanTimingMath.ExposureTicksToMicroseconds(snapshot.ExposureTicks, snapshot.SysClockKhz).ToString("0.###", CultureInfo.InvariantCulture);
            Adc1Offset = _parameters.FormatOffsetForInput(snapshot.Adc1Offset);
            Adc1Gain = snapshot.Adc1Gain.ToString(CultureInfo.InvariantCulture);
            Adc2Offset = _parameters.FormatOffsetForInput(snapshot.Adc2Offset);
            Adc2Gain = snapshot.Adc2Gain.ToString(CultureInfo.InvariantCulture);
            SysClockKhz = snapshot.SysClockKhz.ToString(CultureInfo.InvariantCulture);
            if (snapshot.SysClockKhz >= ScanDebugConstants.MinSysClockKhz && snapshot.SysClockKhz <= ScanDebugConstants.MaxSysClockKhz)
                SysClockMhz = (snapshot.SysClockKhz / 1000m).ToString("0.###", CultureInfo.InvariantCulture);
        }
        finally
        {
            _isSynchronizingTimingInputs = wasSynchronizing;
        }

        if (snapshot.SysClockKhz >= ScanDebugConstants.MinSysClockKhz && snapshot.SysClockKhz <= ScanDebugConstants.MaxSysClockKhz)
        {
            UpdateTimingProjectionFromInputs(false);
            SetConfirmedDeviceClock(snapshot.SysClockKhz);
        }
        SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.DeviceKnown));
    }

    private void ApplyCalibrationSnapshotProjection(ScanParameterSnapshot snapshot)
    {
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            var exposureMicroseconds = ScanTimingMath.ExposureTicksToMicroseconds(snapshot.ExposureTicks, snapshot.SysClockKhz).ToString("0.###", CultureInfo.InvariantCulture);
            var hasLiveClock = TryParseSysClockMhzText(SysClockMhz, out _);
            _isSynchronizingTimingInputs = true;
            try
            {
                ExposureMicroseconds = exposureMicroseconds;
                Adc1Offset = _parameters.FormatOffsetForInput(snapshot.Adc1Offset);
                Adc1Gain = snapshot.Adc1Gain.ToString(CultureInfo.InvariantCulture);
                Adc2Offset = _parameters.FormatOffsetForInput(snapshot.Adc2Offset);
                Adc2Gain = snapshot.Adc2Gain.ToString(CultureInfo.InvariantCulture);
                if (!hasLiveClock && snapshot.SysClockKhz >= ScanDebugConstants.MinSysClockKhz && snapshot.SysClockKhz <= ScanDebugConstants.MaxSysClockKhz)
                    SysClockMhz = (snapshot.SysClockKhz / 1000m).ToString("0.###", CultureInfo.InvariantCulture);

                if (TryParseTimingProjectionInputs(ExposureMicroseconds, SysClockMhz, out var exposureTicks, out var sysClockKhz))
                {
                    ExposureTicks = exposureTicks.ToString(CultureInfo.InvariantCulture);
                    SysClockKhz = sysClockKhz.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    ExposureTicks = string.Empty;
                    if (!hasLiveClock)
                        SysClockKhz = string.Empty;
                }
            }
            finally
            {
                _isSynchronizingTimingInputs = false;
            }
        }
        finally
        {
            _isSynchronizingFilmProfileWorkspace = wasSynchronizing;
            RefreshFilmProfileWorkspaceProjection();
        }

        UpdateComputedParameterDisplays();
    }

    private void ApplyCalibrationProfileProjection(ScanChannelCalibrationProfile profile)
    {
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            ApplyCalibrationSnapshotProjection(profile.Parameters);
            _roiSettings = profile.RoiSettings;
            RefreshRoiStatus();
            RefreshColumnSampleStatus();
        }
        finally
        {
            _isSynchronizingFilmProfileWorkspace = wasSynchronizing;
            RefreshFilmProfileWorkspaceProjection();
        }
    }

    private void ShowCalibrationFrame(byte[] imageBytes, int rows, string phase, ScanParameterSnapshot? frameParameters = null)
    {
        _lastWorkflowResult = null;
        _lastWorkflowChannelAssignment = null;
        _lastWorkflowCalibrationProfiles = null;
        _displayedCaptureEvidence = null;
        _pendingCaptureEvidence = null;
        NotifyCaptureEvidenceChanged();
        ApplyScanFrame(imageBytes, rows, "ScanDebug_Runtime_StatusPhasePreviewUpdated".GetLocalizedFormat(phase), frameParameters: frameParameters);
    }

    public bool TryGetPreviewSample16(int x, int y, out ushort sample)
    {
        sample = 0;

        if (!IsObservationLive || !_hasValidScanBuffer || PreviewFrame is null || _lineBuffer.Length == 0 || !IsPreviewEnabled || IsWaterfallEnabled)
            return false;

        if (x < 0 || y < 0 || x >= PreviewFrame.Width || y >= PreviewFrame.Height)
            return false;

        return _imageDecoder.TryGetSample16(_lineBuffer, _previewRows, x, y, out sample);
    }

    public IReadOnlyList<(string Key, string Label, ScanColumnRange Range, bool IsSelected)> GetPreviewRoiOverlays(int imageWidth)
    {
        var clamped = _roiSettings.Clamp(imageWidth);
        return new[]
        {
            (Key: RoiSelectionBwActive, Label: GetRoiSelectionDisplayName(RoiSelectionBwActive), Range: clamped.EffectiveRange, IsSelected: SelectedRoiSelection == RoiSelectionBwActive),
            (Key: RoiSelectionBwShield, Label: GetRoiSelectionDisplayName(RoiSelectionBwShield), Range: clamped.ShieldRange, IsSelected: SelectedRoiSelection == RoiSelectionBwShield),
            (Key: RoiSelectionFocusOverall, Label: GetRoiSelectionDisplayName(RoiSelectionFocusOverall), Range: clamped.FocusOverallRange, IsSelected: SelectedRoiSelection == RoiSelectionFocusOverall),
            (Key: RoiSelectionFocusLeft, Label: GetRoiSelectionDisplayName(RoiSelectionFocusLeft), Range: clamped.FocusLeftRange, IsSelected: SelectedRoiSelection == RoiSelectionFocusLeft),
            (Key: RoiSelectionFocusRight, Label: GetRoiSelectionDisplayName(RoiSelectionFocusRight), Range: clamped.FocusRightRange, IsSelected: SelectedRoiSelection == RoiSelectionFocusRight)
        }
        .Where(overlay => IsRoiOverlayVisible(overlay.Key))
        .ToArray();
    }

    public bool TryGetSelectedRoiRange(int imageWidth, out ScanColumnRange range)
    {
        _ = imageWidth;
        switch (SelectedRoiSelection)
        {
            case RoiSelectionBwActive:
                range = _roiSettings.EffectiveRange;
                return true;
            case RoiSelectionBwShield:
                range = _roiSettings.ShieldRange;
                return true;
            case RoiSelectionFocusOverall:
                range = _roiSettings.FocusOverallRange;
                return true;
            case RoiSelectionFocusLeft:
                range = _roiSettings.FocusLeftRange;
                return true;
            case RoiSelectionFocusRight:
                range = _roiSettings.FocusRightRange;
                return true;
            default:
                range = new ScanColumnRange(0, -1);
                return false;
        }
    }

    public void UpdateSelectedRoiRange(int start, int endInclusive, int imageWidth)
    {
        var requestedRange = new ScanColumnRange(start, endInclusive);
        if (!TryBuildRoiEditCandidate(requestedRange, imageWidth, out var candidate, out var issue))
        {
#if PRISM_VISUAL_QA
            RecordVisualQaRoiEditAttempt("updateSelected", requestedRange, imageWidth, candidate, issue);
#endif
            RoiInputStatusText = FormatRoiEditIssue(issue);
            return;
        }

#if PRISM_VISUAL_QA
        RecordVisualQaRoiEditAttempt("updateSelected", requestedRange, imageWidth, candidate, issue);
#endif
        _roiSettings = candidate;
        RefreshRoiStatus();
        SynchronizeFilmProfileDraftFromInputs();
    }

    public void ShiftSelectedRoiRange(int deltaColumns, int imageWidth)
    {
        if (!TryGetSelectedRoiRange(imageWidth, out var range))
            return;

        var width = range.Width;
        if (width <= 0)
            return;

        var start = Math.Clamp(range.Start + deltaColumns, 0, Math.Max(0, imageWidth - width));
        UpdateSelectedRoiRange(start, start + width - 1, imageWidth);
    }

    public bool TryGetColumnSampleRange(int imageWidth, out ScanColumnRange range)
    {
        if (imageWidth <= 0)
        {
            range = new ScanColumnRange(0, 0);
            return false;
        }

        if (ScanImageReferenceColumnRange.TryCreate(_columnSampleRange, imageWidth).Value is not { } referenceRange)
        {
            range = new ScanColumnRange(0, -1);
            return false;
        }

        range = referenceRange.ColumnRange;
        return true;
    }

    public void UpdateColumnSampleRange(int start, int endInclusive, int imageWidth)
    {
        _columnSampleRange = new ScanColumnRange(start, endInclusive);
#if PRISM_VISUAL_QA
        RecordVisualQaColumnSampleEditAttempt("updateColumnSample", _columnSampleRange, imageWidth);
#endif
        InvalidateColumnSampleCache();
        // An explicit selection replaces both fields, including a partially typed range.
        RefreshColumnSampleInputTexts();
        RefreshColumnSampleStatus();
    }

    private void ApplyColumnSampleInputs()
    {
        if (!int.TryParse(ColumnSampleStartInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(ColumnSampleEndInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endInclusive))
        {
            RefreshColumnSampleStatus();
            return;
        }

        UpdateColumnSampleRange(start, endInclusive, GetRoiEditingWidth());
    }

    public void ShiftColumnSampleRange(int deltaColumns, int imageWidth)
    {
        if (!TryGetColumnSampleRange(imageWidth, out var range))
            return;

        var width = range.Width;
        if (width <= 0)
            return;

        var start = Math.Clamp(range.Start + deltaColumns, 0, Math.Max(0, imageWidth - width));
        UpdateColumnSampleRange(start, start + width - 1, imageWidth);
    }

    private int GetRoiEditingWidth()
        => PreviewFrame?.Width > 0 ? PreviewFrame.Width : ScanDebugConstants.DecodedPixelsPerLine;

    private bool IsRoiOverlayVisible(string roiKey)
        => roiKey switch
        {
            RoiSelectionBwActive => IsBwActiveRoiOverlayVisible,
            RoiSelectionBwShield => IsBwShieldRoiOverlayVisible,
            RoiSelectionFocusOverall => IsFocusOverallRoiOverlayVisible,
            RoiSelectionFocusLeft => IsFocusLeftRoiOverlayVisible,
            RoiSelectionFocusRight => IsFocusRightRoiOverlayVisible,
            _ => true
        };

    private void EnsureRoiEditModeAvailability()
    {
        if (!CanEditRoiSelection && IsRoiEditModeEnabled)
            IsRoiEditModeEnabled = false;
    }

    private void EnsureColumnSampleEditModeAvailability()
    {
        if (!CanEditColumnSampleSelection && IsColumnSampleEditModeEnabled)
            IsColumnSampleEditModeEnabled = false;
    }

    private void RefreshRoiOverlayVisibility()
        => RoiOverlayVersion++;

    private void RefreshRoiStatus()
    {
        ReconcileRoiNumericDrafts();
        OnPropertyChanged(nameof(FocusRoiSummaryText));
        RefreshRawRoiIfChanged();
        EnsureRoiEditModeAvailability();
        EnsureColumnSampleEditModeAvailability();
        RefreshRoiInputTexts();
        RoiStatusText = BuildRoiStatusText();
        OnPropertyChanged(nameof(BwActiveRoiRangeText));
        OnPropertyChanged(nameof(BwShieldRoiRangeText));
        RoiOverlayVersion++;
        NotifyRoiValidationIssuesChanged();
    }

    private void RefreshColumnSampleStatus()
    {
        // A new frame must not reactivate the last valid range during an unfinished edit.
        if (!AreColumnSampleInputsParseable())
        {
            InvalidateColumnSampleCache();
            ColumnSampleStatusText = "ScanDebug_Runtime_ColumnSampleInvalidInput".GetLocalized();
            ColumnSampleOverlayVersion++;
            NotifyColumnSampleAvailabilityChanged();
            NotifyRoiValidationIssuesChanged();
            return;
        }

        NotifyRoiValidationIssuesChanged();

        if (PreviewFrame is null || PreviewFrame.Width <= 0 || !_hasValidScanBuffer || _previewRows <= 0)
        {
            InvalidateColumnSampleCache();
            ColumnSampleStatusText = "ScanDebug_Runtime_ColumnSampleUnavailable".GetLocalized();
            ColumnSampleOverlayVersion++;
            NotifyColumnSampleAvailabilityChanged();
            return;
        }

        if (!IsColumnSampleSourceCurrentOwner())
        {
            InvalidateColumnSampleCache();
            ColumnSampleStatusText = "ScanDebug_Runtime_ColumnSampleUnavailable".GetLocalized();
            ColumnSampleOverlayVersion++;
            NotifyColumnSampleAvailabilityChanged();
            return;
        }

        if (ScanImageReferenceColumnRange.TryCreate(_columnSampleRange, PreviewFrame.Width).Value is not { } referenceRange)
        {
            InvalidateColumnSampleCache();
            ColumnSampleStatusText = "ScanDebug_Runtime_ColumnSampleUnavailable".GetLocalized();
            ColumnSampleOverlayVersion++;
            NotifyColumnSampleAvailabilityChanged();
            return;
        }

        if (!TryGetCurrentColumnSampleMean(out var mean, out var error))
        {
            InvalidateColumnSampleCache();
            ColumnSampleStatusText = "ScanDebug_Runtime_ColumnSampleUnavailableWithError".GetLocalizedFormat(_columnSampleRange.Start, _columnSampleRange.EndInclusive, error);
            ColumnSampleOverlayVersion++;
            NotifyColumnSampleAvailabilityChanged();
            return;
        }

        _columnSampleMean = mean;
        _columnSampleFrameVersion = PreviewFrame.Version;
        _columnSampleMeanRange = referenceRange.ColumnRange;
        _columnSampleMeanChannelRole = SelectedCalibrationChannel;
        _columnSampleMeanOwnerVersion = _columnSampleOwnerVersion;
        var savedLevels = TryGetSavedCalibrationProfile(SelectedCalibrationChannel, out var profile)
            ? "ScanDebug_Runtime_ColumnSampleSavedLevels".GetLocalizedFormat(FormatOptionalLevel(profile.BlackLevel), FormatOptionalLevel(profile.WhiteLevel))
            : string.Empty;
        ColumnSampleStatusText = "ScanDebug_Runtime_ColumnSampleSummary".GetLocalizedFormat(_columnSampleRange.Start, _columnSampleRange.EndInclusive, _columnSampleRange.Width, mean, savedLevels);
        ColumnSampleOverlayVersion++;
        NotifyColumnSampleAvailabilityChanged();
    }

    private void RefreshColumnSampleInputTexts()
    {
        _isUpdatingColumnSampleInputs = true;
        try
        {
            ColumnSampleStartInput = _columnSampleRange.Start.ToString(CultureInfo.InvariantCulture);
            ColumnSampleEndInput = _columnSampleRange.EndInclusive.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _isUpdatingColumnSampleInputs = false;
        }
    }

    private bool AreColumnSampleInputsParseable()
        => int.TryParse(ColumnSampleStartInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            && int.TryParse(ColumnSampleEndInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

    private static string FormatOptionalLevel(ushort? level)
        => level?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private void RefreshPreviewIfPossible()
    {
        if (!_hasValidScanBuffer || _previewRows <= 0 || !IsPreviewEnabled || IsPreviewForcedOffForRows(_previewRows))
            return;

        RenderPreview(_previewRows);
    }

    private bool TryGetCurrentColumnSampleMean(out ushort mean, out string error)
    {
        if (_lastWorkflowResult is not null)
        {
            var assignment = _lastWorkflowChannelAssignment ?? BuildCapturedWorkflowChannelAssignment(_lastWorkflowResult);
            return _channelImages.TryComputeAlignedChannelColumnAverage(_lastWorkflowResult, assignment, ScanChannelAlignmentMode.Ecc, SelectedCalibrationChannel, _columnSampleRange, out mean, out error);
        }

        return TryComputeMonochromeColumnSampleMean(_columnSampleRange, out mean, out error);
    }

    private bool TryComputeMonochromeColumnSampleMean(ScanColumnRange range, out ushort mean, out string error)
    {
        mean = 0;
        error = string.Empty;

        var width = PreviewFrame?.Width ?? _imageDecoder.GetDecodedPixelsPerLine();
        if (width <= 0 || _previewRows <= 0)
        {
            error = "ScanDebug_Runtime_ColumnSampleNoPreviewSamples".GetLocalized();
            return false;
        }

        if (ScanImageReferenceColumnRange.TryCreate(range, width).Value is not { } referenceRange)
        {
            error = "ScanDebug_Runtime_ColumnSampleNoPreviewSamples".GetLocalized();
            return false;
        }

        var validatedRange = referenceRange.ColumnRange;
        ulong sum = 0;
        long count = 0;
        for (var y = 0; y < _previewRows; y++)
        {
            for (var x = validatedRange.Start; x <= validatedRange.EndInclusive; x++)
            {
                if (!_imageDecoder.TryGetSample16(_lineBuffer, _previewRows, x, y, out var sample))
                    continue;

                sum += sample;
                count++;
            }
        }

        if (count == 0)
        {
            error = "ScanDebug_Runtime_ColumnSampleNoValidPixels".GetLocalized();
            return false;
        }

        mean = (ushort)Math.Clamp((int)Math.Round(sum / (double)count), 0, ushort.MaxValue);
        return true;
    }

    private void RefreshRoiInputTexts()
    {
        var width = GetRoiEditingWidth();
        if (!TryGetSelectedRoiRange(width, out var range))
            return;

        _isUpdatingRoiInputs = true;
        try
        {
            RoiStartInput = range.Start.ToString();
            RoiEndInput = range.EndInclusive.ToString();
        }
        finally
        {
            _isUpdatingRoiInputs = false;
        }

        RoiInputStatusText = "ScanDebug_Runtime_RoiNumericMirror".GetLocalizedFormat(GetRoiSelectionDisplayName(SelectedRoiSelection), range.Start, range.EndInclusive);
    }

    private static bool IsAdcRoiSelection(string selection)
        => selection is RoiSelectionBwActive or RoiSelectionBwShield;

    private static bool IsFocusRoiSelection(string selection)
        => selection is RoiSelectionFocusOverall or RoiSelectionFocusLeft or RoiSelectionFocusRight;

    private bool IsRoiNumericChannelReady()
        => !string.IsNullOrWhiteSpace(SelectedCalibrationChannel)
            && _selectedCalibrationChannelLoad is { } load
            && IsCurrentCalibrationChannel(load.Role)
            && load.LoadVersion == _profileLoadVersion
            && !IsCalibrationProjectionStale(load.ProjectionVersion)
            && load.Completion.IsCompletedSuccessfully
            && load.Completion.Result;

    private static ScanColumnRange GetRoiRange(ScanCalibrationRoiSettings settings, string selection)
        => selection switch
        {
            RoiSelectionBwActive => settings.EffectiveRange,
            RoiSelectionBwShield => settings.ShieldRange,
            RoiSelectionFocusOverall => settings.FocusOverallRange,
            RoiSelectionFocusLeft => settings.FocusLeftRange,
            RoiSelectionFocusRight => settings.FocusRightRange,
            _ => new ScanColumnRange(0, -1)
        };

    private RoiNumericDraft? GetRoiNumericDraft(string selection)
    {
        if (!IsRoiNumericChannelReady() || !(IsAdcRoiSelection(selection) || IsFocusRoiSelection(selection)))
            return null;

        var key = (SelectedCalibrationChannel.ToUpperInvariant(), selection);
        if (!_roiNumericDrafts.TryGetValue(key, out var draft))
        {
            var range = GetRoiRange(_roiSettings, selection);
            draft = new RoiNumericDraft(range.Start.ToString(CultureInfo.InvariantCulture),
                range.EndInclusive.ToString(CultureInfo.InvariantCulture), range);
            _roiNumericDrafts.Add(key, draft);
        }
        return draft;
    }

    private void SetRoiNumericDraft(string selection, string value, bool isStart)
    {
        var draft = GetRoiNumericDraft(selection);
        if (draft is null)
            return;

        var updated = isStart ? draft with { Start = value } : draft with { End = value };
        _roiNumericDrafts[(SelectedCalibrationChannel.ToUpperInvariant(), selection)] = updated;
        NotifyRoiNumericDraftsChanged();
        RefreshFilmProfileWorkspaceProjection();
    }

    private string FormatRoiNumericTarget(string selection)
        => $"{GetCalibrationChannelDisplayName(SelectedCalibrationChannel)} · {GetRoiSelectionDisplayName(selection)}";

    private string FormatRoiNumericStatus(string selection)
    {
        var draft = GetRoiNumericDraft(selection);
        if (draft is null)
            return GetUnavailableRoiStatusText();

        var current = GetRoiRange(_roiSettings, selection);
        if (current != draft.AppliedRange)
            return "ScanDebug_Runtime_RoiNumericConflict".GetLocalizedFormat(FormatRoiNumericTarget(selection));
        if (draft.Start != current.Start.ToString(CultureInfo.InvariantCulture)
            || draft.End != current.EndInclusive.ToString(CultureInfo.InvariantCulture))
            return "ScanDebug_Runtime_RoiNumericPendingInput".GetLocalizedFormat(FormatRoiNumericTarget(selection));
        return "ScanDebug_Runtime_RoiNumericMirror".GetLocalizedFormat(GetRoiSelectionDisplayName(selection), current.Start, current.EndInclusive);
    }

    private void NotifyRoiNumericDraftsChanged()
    {
        NotifyCalibrationGuideChanged();
        OnPropertyChanged(nameof(AdcActiveStartInput));
        OnPropertyChanged(nameof(AdcActiveEndInput));
        OnPropertyChanged(nameof(AdcShieldStartInput));
        OnPropertyChanged(nameof(AdcShieldEndInput));
        OnPropertyChanged(nameof(WorkbenchAdcRangeStatusText));
        OnPropertyChanged(nameof(AdcRoiStartInput));
        OnPropertyChanged(nameof(AdcRoiEndInput));
        OnPropertyChanged(nameof(FocusRoiStartInput));
        OnPropertyChanged(nameof(FocusRoiEndInput));
        OnPropertyChanged(nameof(AdcRoiTargetText));
        OnPropertyChanged(nameof(FocusRoiTargetText));
        OnPropertyChanged(nameof(AdcRoiInputStatusText));
        OnPropertyChanged(nameof(FocusRoiInputStatusText));
        OnPropertyChanged(nameof(PendingFocusRoiSelection));
        OnPropertyChanged(nameof(PendingFocusRoiVisibility));
        OnPropertyChanged(nameof(PendingFocusRoiText));
        OnPropertyChanged(nameof(FocusRoiStatusVisibility));
        OnPropertyChanged(nameof(CanApplyFocusRoiInput));
        OnPropertyChanged(nameof(CanRevertFocusRoiInput));
        ApplyAdcRoiInputsCommand.NotifyCanExecuteChanged();
        ApplyWorkbenchAdcRangesCommand.NotifyCanExecuteChanged();
        ReloadWorkbenchAdcRangesCommand.NotifyCanExecuteChanged();
        ResetWorkbenchAdcRangesCommand.NotifyCanExecuteChanged();
        ResetAdcRoiCommand.NotifyCanExecuteChanged();
        ReloadAdcRoiInputsCommand.NotifyCanExecuteChanged();
        ApplyFocusRoiInputsCommand.NotifyCanExecuteChanged();
        ResetFocusRoiCommand.NotifyCanExecuteChanged();
        ReloadFocusRoiInputsCommand.NotifyCanExecuteChanged();
        NotifyRoiEditCandidateAvailabilityChanged();
        NotifyRoiValidationIssuesChanged();
    }

    private void ReconcileRoiNumericDrafts()
    {
        if (IsRoiNumericChannelReady())
        {
            foreach (var selection in RoiSelectionLabels)
            {
                var key = (SelectedCalibrationChannel.ToUpperInvariant(), selection);
                if (!_roiNumericDrafts.TryGetValue(key, out var draft))
                    continue;
                var current = GetRoiRange(_roiSettings, selection);
                if (draft.AppliedRange == current)
                    continue;
                if (draft.Start == draft.AppliedRange.Start.ToString(CultureInfo.InvariantCulture)
                    && draft.End == draft.AppliedRange.EndInclusive.ToString(CultureInfo.InvariantCulture))
                    _roiNumericDrafts[key] = new RoiNumericDraft(current.Start.ToString(CultureInfo.InvariantCulture),
                        current.EndInclusive.ToString(CultureInfo.InvariantCulture), current);
            }
        }
        NotifyRoiNumericDraftsChanged();
    }

    private void ApplyRoiNumericDraft(string selection)
    {
        if (!IsRoiNumericChannelReady())
            return;
        var draft = GetRoiNumericDraft(selection);
        if (draft is null || GetRoiRange(_roiSettings, selection) != draft.AppliedRange)
        {
            NotifyRoiNumericDraftsChanged();
            return;
        }
        if (!int.TryParse(draft.Start, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(draft.End, NumberStyles.Integer, CultureInfo.InvariantCulture, out var end)
            || !TryBuildRoiEditCandidate(selection, new ScanColumnRange(start, end), GetRoiEditingWidth(), out var candidate, out _))
        {
            NotifyRoiNumericDraftsChanged();
            return;
        }
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplySelectedRoiInputs, out var runtimeClaim))
            return;
        using (runtimeClaim)
        {
            if (!IsRoiNumericChannelReady() || GetRoiRange(_roiSettings, selection) != draft.AppliedRange
                || !TryBuildRoiEditCandidate(selection, new ScanColumnRange(start, end), GetRoiEditingWidth(), out candidate, out _))
                return;
            _roiSettings = candidate;
            _roiNumericDrafts[(SelectedCalibrationChannel.ToUpperInvariant(), selection)] = new RoiNumericDraft(
                start.ToString(CultureInfo.InvariantCulture), end.ToString(CultureInfo.InvariantCulture), new ScanColumnRange(start, end));
            RefreshRoiStatus();
            SynchronizeFilmProfileDraftFromInputs();
        }
    }

    private void ResetRoiNumericDraft(string selection)
    {
        if (!IsRoiNumericChannelReady() || GetRoiNumericDraft(selection) is null)
            return;
        var defaults = ScanCalibrationRoiSettings.CreateDefault();
        var range = GetRoiRange(defaults, selection);
        if (!TryBuildRoiEditCandidate(selection, range, GetRoiEditingWidth(), out var candidate, out _))
            return;
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ResetSelectedRoi, out var runtimeClaim))
            return;
        using (runtimeClaim)
        {
            if (!IsRoiNumericChannelReady())
                return;
            if (!TryBuildRoiEditCandidate(selection, range, GetRoiEditingWidth(), out candidate, out _))
                return;
            _roiSettings = candidate;
            _roiNumericDrafts[(SelectedCalibrationChannel.ToUpperInvariant(), selection)] = new RoiNumericDraft(
                range.Start.ToString(CultureInfo.InvariantCulture), range.EndInclusive.ToString(CultureInfo.InvariantCulture), range);
            RefreshRoiStatus();
            SynchronizeFilmProfileDraftFromInputs();
        }
    }

    private void ReloadRoiNumericDraft(string selection)
    {
        if (!IsRoiNumericChannelReady() || GetRoiNumericDraft(selection) is null)
            return;

        var range = GetRoiRange(_roiSettings, selection);
        _roiNumericDrafts[(SelectedCalibrationChannel.ToUpperInvariant(), selection)] = new RoiNumericDraft(
            range.Start.ToString(CultureInfo.InvariantCulture), range.EndInclusive.ToString(CultureInfo.InvariantCulture), range);
        NotifyRoiNumericDraftsChanged();
        RefreshFilmProfileWorkspaceProjection();
    }

    public bool TryNavigateToRoiIssue(ScanRoiValidationIssue issue)
    {
        if (issue is { Owner: ScanRoiOperationOwner.ImageReferenceSampling, FieldPath: "ColumnRange" })
        {
            RoiIssueNavigationRequested?.Invoke(new ScanRoiIssueNavigationRequest(issue.Owner, ScanRoiEditorTarget.ImageReferenceColumn, issue.FieldPath));
            return true;
        }

        if (!TryResolveRoiEditorTarget(issue, out var target, out var selection))
            return false;

        if (issue.Owner == ScanRoiOperationOwner.AdcCalibration)
            SelectedAdcRoiSelection = selection;
        else
            SelectedFocusRoiSelection = selection;
        SelectedRoiSelection = selection;
        RoiIssueNavigationRequested?.Invoke(new ScanRoiIssueNavigationRequest(issue.Owner, target, issue.FieldPath));
        return true;
    }

    [RelayCommand]
    private void NavigateToRoiIssue(ScanRoiValidationIssue issue)
        => TryNavigateToRoiIssue(issue);

    public async Task<bool> TryRequestCurrentFilmProfileIssueNavigationAsync(ScanFilmProfileValidationIssueDisplay? display)
    {
        if (!TryResolveCurrentFilmProfileNavigation(display, out var request))
            return false;

        var navigationVersion = ++_filmProfileNavigationRequestVersion;
        var context = await EnsureCurrentFilmProfileNavigationRoleReadyAsync(request.ChannelRole);
        if (context is null || navigationVersion != _filmProfileNavigationRequestVersion)
            return false;

        var currentIssue = CurrentFilmProfileValidationIssues.FirstOrDefault(issue => AreStructurallyEquivalentIssues(issue, display!.Issue));
        if (currentIssue is null
            || !TryResolveCurrentFilmProfileNavigation(currentIssue, out var refreshedRequest)
            || refreshedRequest != request
            || !IsCurrentFilmProfileNavigationContext(context, refreshedRequest.ChannelRole))
        {
            return false;
        }

        CurrentFilmProfileIssueNavigationRequested?.Invoke(refreshedRequest);
        return true;
    }

    [RelayCommand]
    private async Task NavigateToCurrentFilmProfileValidationIssue(ScanFilmProfileValidationIssueDisplay display)
        => await TryRequestCurrentFilmProfileIssueNavigationAsync(display);

    private bool TryResolveCurrentFilmProfileNavigation(
        ScanFilmProfileValidationIssueDisplay? display,
        out ScanFilmProfileIssueNavigationRequest request)
    {
        request = default!;
        if (display is null
            || display.Source != ScanFilmProfileIssueSource.CurrentDraft)
            return false;

        return TryResolveCurrentFilmProfileNavigation(display.Issue, out request);
    }

    private bool TryResolveCurrentFilmProfileNavigation(
        ScanFilmProfileValidationIssue issue,
        out ScanFilmProfileIssueNavigationRequest request)
    {
        request = default!;
        if (HasPendingFilmProfileImportResult
            || !ContainsStructurallyEquivalentIssue(CurrentFilmProfileValidationIssues, issue))
        {
            return false;
        }

        var resolved = ScanFilmProfileIssueNavigation.Resolve(issue, ScanFilmProfileIssueSource.CurrentDraft, CalibrationChannelOptions);
        if (resolved is null)
            return false;

        request = resolved;
        return true;
    }

    private async Task<CurrentFilmProfileIssueNavigationContext?> EnsureCurrentFilmProfileNavigationRoleReadyAsync(string? channelRole)
    {
        if (channelRole is null)
            return new CurrentFilmProfileIssueNavigationContext(_filmProfileWorkspace.Snapshot.CurrentDraft, null);

        if (!await TrySelectCalibrationChannelAsync(channelRole, fromIssueNavigation: true))
            return null;

        var load = _selectedCalibrationChannelLoad;
        var currentDraft = _filmProfileWorkspace.Snapshot.CurrentDraft;
        if (load is null || !string.Equals(load.Role, channelRole, StringComparison.OrdinalIgnoreCase))
        {
            return IsCurrentCalibrationChannel(channelRole)
                ? new CurrentFilmProfileIssueNavigationContext(currentDraft, null)
                : null;
        }

        return await load.Completion
            ? new CurrentFilmProfileIssueNavigationContext(currentDraft, load)
            : null;
    }

    private bool IsCurrentFilmProfileNavigationContext(
        CurrentFilmProfileIssueNavigationContext context,
        string? channelRole)
    {
        if (!ReferenceEquals(context.CurrentDraft, _filmProfileWorkspace.Snapshot.CurrentDraft))
            return false;

        if (channelRole is null)
            return true;

        if (!IsCurrentCalibrationChannel(channelRole))
            return false;

        if (context.SelectionLoad is not { } load)
            return true;

        return ReferenceEquals(load, _selectedCalibrationChannelLoad)
            && load.LoadVersion == _profileLoadVersion
            && !IsCalibrationProjectionStale(load.ProjectionVersion);
    }

    private static bool ContainsStructurallyEquivalentIssue(
        IReadOnlyList<ScanFilmProfileValidationIssue> issues,
        ScanFilmProfileValidationIssue expected)
        => issues.Any(issue => AreStructurallyEquivalentIssues(issue, expected));

    private static bool AreStructurallyEquivalentIssues(
        ScanFilmProfileValidationIssue left,
        ScanFilmProfileValidationIssue right)
        => left.Code == right.Code
            && string.Equals(left.FieldPath, right.FieldPath, StringComparison.Ordinal)
            && left.Severity == right.Severity
            && string.Equals(left.MessageKey, right.MessageKey, StringComparison.Ordinal)
            && left.MessageArguments.SequenceEqual(right.MessageArguments, StringComparer.Ordinal);

    private static bool TryResolveRoiEditorTarget(ScanRoiValidationIssue issue, out ScanRoiEditorTarget target, out string selection)
    {
        (target, selection) = (issue.Owner, issue.FieldPath) switch
        {
            (ScanRoiOperationOwner.AdcCalibration, "EffectiveRange") => (ScanRoiEditorTarget.AdcEffective, RoiSelectionBwActive),
            (ScanRoiOperationOwner.AdcCalibration, "ShieldRange") => (ScanRoiEditorTarget.AdcShield, RoiSelectionBwShield),
            (ScanRoiOperationOwner.AutoFocus, "FocusLeftRange") => (ScanRoiEditorTarget.FocusLeft, RoiSelectionFocusLeft),
            (ScanRoiOperationOwner.AutoFocus, "FocusRightRange") => (ScanRoiEditorTarget.FocusRight, RoiSelectionFocusRight),
            (ScanRoiOperationOwner.AutoFocus, "FocusOverallRange") => (ScanRoiEditorTarget.FocusOverall, RoiSelectionFocusOverall),
            _ => default
        };
        return !string.IsNullOrEmpty(selection);
    }

    private bool TryBuildRoiEditCandidate(out ScanCalibrationRoiSettings candidate, out ScanRoiValidationIssue? issue)
    {
        candidate = _roiSettings;
        issue = null;
        if (!int.TryParse(RoiStartInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(RoiEndInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endInclusive))
        {
            issue = new ScanRoiValidationIssue(GetSelectedRoiOwner(), ScanRoiValidationCode.Missing, GetSelectedRoiFieldPath());
            return false;
        }

        return TryBuildRoiEditCandidate(new ScanColumnRange(start, endInclusive), GetRoiEditingWidth(), out candidate, out issue);
    }

    private bool TryBuildRoiEditCandidate(ScanColumnRange range, int imageWidth, out ScanCalibrationRoiSettings candidate, out ScanRoiValidationIssue? issue)
        => TryBuildRoiEditCandidate(SelectedRoiSelection, range, imageWidth, out candidate, out issue);

    private bool TryBuildRoiEditCandidate(string selection, ScanColumnRange range, int imageWidth, out ScanCalibrationRoiSettings candidate, out ScanRoiValidationIssue? issue)
    {
        candidate = selection switch
        {
            RoiSelectionBwActive => _roiSettings with { EffectiveRange = range },
            RoiSelectionBwShield => _roiSettings with { ShieldRange = range },
            RoiSelectionFocusOverall => _roiSettings with { FocusOverallRange = range },
            RoiSelectionFocusLeft => _roiSettings with { FocusLeftRange = range },
            RoiSelectionFocusRight => _roiSettings with { FocusRightRange = range },
            _ => _roiSettings
        };

        if (selection is not (RoiSelectionBwActive or RoiSelectionBwShield or RoiSelectionFocusOverall or RoiSelectionFocusLeft or RoiSelectionFocusRight))
        {
            issue = new ScanRoiValidationIssue(ScanRoiOperationOwner.AdcCalibration, ScanRoiValidationCode.Missing, "RoiSelection");
            return false;
        }

        return TryValidateRoiOperation(candidate, imageWidth,
            IsAdcRoiSelection(selection) ? ScanRoiOperationOwner.AdcCalibration : ScanRoiOperationOwner.AutoFocus, out issue);
    }

    private IReadOnlyList<ScanRoiValidationIssue> BuildAdcRoiValidationIssues()
    {
        if (HasUnappliedCalibrationGuideRoiInputs())
            return BuildWorkbenchAdcRoiValidationIssues();
        if (GetRoiNumericDraft(SelectedAdcRoiSelection) is { } adcDraft
            && (adcDraft.Start != adcDraft.AppliedRange.Start.ToString(CultureInfo.InvariantCulture)
                || adcDraft.End != adcDraft.AppliedRange.EndInclusive.ToString(CultureInfo.InvariantCulture)))
            return BuildRoiNumericValidationIssues(SelectedAdcRoiSelection, adcDraft);

        if (GetSelectedRoiOwner() == ScanRoiOperationOwner.AdcCalibration)
        {
            if (!TryBuildRoiEditCandidate(out var candidate, out var issue))
                return issue is null ? [] : [issue];

            return ScanAdcCalibrationRoi.TryCreate(candidate, GetRoiEditingWidth()).Issues;
        }

        var settings = _roiSettings;
        return ScanAdcCalibrationRoi.TryCreate(settings, GetRoiEditingWidth()).Issues;
    }

    private IReadOnlyList<ScanRoiValidationIssue> BuildFocusRoiValidationIssues()
    {
        if (GetRoiNumericDraft(SelectedFocusRoiSelection) is { } focusDraft
            && (focusDraft.Start != focusDraft.AppliedRange.Start.ToString(CultureInfo.InvariantCulture)
                || focusDraft.End != focusDraft.AppliedRange.EndInclusive.ToString(CultureInfo.InvariantCulture)))
            return BuildRoiNumericValidationIssues(SelectedFocusRoiSelection, focusDraft);

        if (GetSelectedRoiOwner() == ScanRoiOperationOwner.AutoFocus)
        {
            if (!TryBuildRoiEditCandidate(out var candidate, out var issue))
                return issue is null ? [] : [issue];

            return ScanFocusRoi.TryCreate(candidate, GetRoiEditingWidth()).Issues;
        }

        var settings = _roiSettings;
        return ScanFocusRoi.TryCreate(settings, GetRoiEditingWidth()).Issues;
    }

    private IReadOnlyList<ScanRoiValidationIssue> BuildImageReferenceRoiValidationIssues()
    {
        if (!AreColumnSampleInputsParseable())
            return [new ScanRoiValidationIssue(ScanRoiOperationOwner.ImageReferenceSampling, ScanRoiValidationCode.Missing, "ColumnRange")];

        return ScanImageReferenceColumnRange.TryCreate(_columnSampleRange, GetRoiEditingWidth()).Issues;
    }

    private bool IsRoiEditCandidateValid(ScanRoiOperationOwner owner)
    {
        if (owner == ScanRoiOperationOwner.AdcCalibration && HasUnappliedCalibrationGuideRoiInputs())
            return false;
        var selection = owner == ScanRoiOperationOwner.AdcCalibration ? SelectedAdcRoiSelection : SelectedFocusRoiSelection;
        if (GetRoiNumericDraft(selection) is { } draft
            && (draft.Start != draft.AppliedRange.Start.ToString(CultureInfo.InvariantCulture)
                || draft.End != draft.AppliedRange.EndInclusive.ToString(CultureInfo.InvariantCulture)))
            return BuildRoiNumericValidationIssues(selection, draft).Count == 0;
        return GetSelectedRoiOwner() == owner
            ? TryBuildRoiEditCandidate(out _, out _)
            : TryValidateRoiOperation(_roiSettings, GetRoiEditingWidth(), owner, out _);
    }

    private IReadOnlyList<ScanRoiValidationIssue> BuildRoiNumericValidationIssues(string selection, RoiNumericDraft draft)
    {
        var owner = IsAdcRoiSelection(selection) ? ScanRoiOperationOwner.AdcCalibration : ScanRoiOperationOwner.AutoFocus;
        var fieldPath = selection switch
        {
            RoiSelectionBwActive => "EffectiveRange",
            RoiSelectionBwShield => "ShieldRange",
            RoiSelectionFocusOverall => "FocusOverallRange",
            RoiSelectionFocusLeft => "FocusLeftRange",
            _ => "FocusRightRange"
        };
        if (!int.TryParse(draft.Start, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start)
            || !int.TryParse(draft.End, NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
            return [new ScanRoiValidationIssue(owner, ScanRoiValidationCode.Missing, fieldPath)];
        if (!TryBuildRoiEditCandidate(selection, new ScanColumnRange(start, end), GetRoiEditingWidth(), out _, out var issue))
            return issue is null ? [] : [issue];
        return [];
    }

    private static bool TryValidateRoiOperation(ScanCalibrationRoiSettings settings, int imageWidth, ScanRoiOperationOwner owner, out ScanRoiValidationIssue? issue)
    {
        IReadOnlyList<ScanRoiValidationIssue> issues = owner switch
        {
            ScanRoiOperationOwner.AdcCalibration => ScanAdcCalibrationRoi.TryCreate(settings, imageWidth).Issues,
            ScanRoiOperationOwner.AutoFocus => ScanFocusRoi.TryCreate(settings, imageWidth).Issues,
            _ => []
        };
        issue = issues.FirstOrDefault();
        return issue is null;
    }

#if PRISM_VISUAL_QA
    internal object GetVisualQaRoiDiagnostics(int imageWidth)
    {
        var adcResult = ScanAdcCalibrationRoi.TryCreate(_roiSettings, imageWidth);
        var focusResult = ScanFocusRoi.TryCreate(_roiSettings, imageWidth);
        var referenceResult = ScanImageReferenceColumnRange.TryCreate(_columnSampleRange, imageWidth);
        return new
        {
            imageWidth,
            settings = ToVisualQaRoiSettings(_roiSettings),
            columnSampleRange = ToVisualQaRange(_columnSampleRange),
            validation = new
            {
                adcIssues = adcResult.Issues.Select(ToVisualQaIssue).ToArray(),
                focusIssues = focusResult.Issues.Select(ToVisualQaIssue).ToArray(),
                imageReferenceIssues = referenceResult.Issues.Select(ToVisualQaIssue).ToArray()
            },
            lastRoiEditAttempt = _visualQaLastRoiEditAttempt,
            lastColumnSampleEditAttempt = _visualQaLastColumnSampleEditAttempt
        };
    }

    private void RecordVisualQaRoiEditAttempt(string operation, ScanColumnRange requestedRange, int imageWidth, ScanCalibrationRoiSettings candidate, ScanRoiValidationIssue? issue)
    {
        _visualQaLastRoiEditAttempt = new
        {
            operation,
            selectedRoiSelection = SelectedRoiSelection,
            owner = GetSelectedRoiOwner().ToString(),
            requestedRange = ToVisualQaRange(requestedRange),
            imageWidth,
            candidate = ToVisualQaRoiSettings(candidate),
            accepted = issue is null,
            issue = issue is null ? null : ToVisualQaIssue(issue)
        };
    }

    private void RecordVisualQaColumnSampleEditAttempt(string operation, ScanColumnRange requestedRange, int imageWidth)
    {
        var result = ScanImageReferenceColumnRange.TryCreate(requestedRange, imageWidth);
        _visualQaLastColumnSampleEditAttempt = new
        {
            operation,
            requestedRange = ToVisualQaRange(requestedRange),
            imageWidth,
            accepted = result.IsValid,
            issues = result.Issues.Select(ToVisualQaIssue).ToArray()
        };
    }

    private static object ToVisualQaRoiSettings(ScanCalibrationRoiSettings settings)
        => new
        {
            effectiveRange = ToVisualQaRange(settings.EffectiveRange),
            shieldRange = ToVisualQaRange(settings.ShieldRange),
            focusLeftRange = ToVisualQaRange(settings.FocusLeftRange),
            focusRightRange = ToVisualQaRange(settings.FocusRightRange),
            focusOverallRange = ToVisualQaRange(settings.FocusOverallRange)
        };

    private static object ToVisualQaRange(ScanColumnRange range)
        => new { start = range.Start, endInclusive = range.EndInclusive, width = range.Width };

    private static object ToVisualQaIssue(ScanRoiValidationIssue issue)
        => new { owner = issue.Owner.ToString(), code = issue.Code.ToString(), issue.FieldPath };
#endif

    private ScanRoiOperationOwner GetSelectedRoiOwner()
        => SelectedRoiSelection is RoiSelectionBwActive or RoiSelectionBwShield
            ? ScanRoiOperationOwner.AdcCalibration
            : ScanRoiOperationOwner.AutoFocus;

    private string GetSelectedRoiFieldPath()
        => SelectedRoiSelection switch
        {
            RoiSelectionBwActive => "EffectiveRange",
            RoiSelectionBwShield => "ShieldRange",
            RoiSelectionFocusLeft => "FocusLeftRange",
            RoiSelectionFocusRight => "FocusRightRange",
            RoiSelectionFocusOverall => "FocusOverallRange",
            _ => "RoiSelection"
        };

    private static string FormatRoiEditIssue(ScanRoiValidationIssue? issue)
        => issue is null
            ? "ScanDebug_Runtime_RoiRangeChanged".GetLocalized()
            : "ScanDebug_Runtime_RoiIssueStatusFormat".GetLocalizedFormat(FormatRoiIssueMessage(issue), FormatRoiIssueTechnicalPath(issue));

    private static IReadOnlyList<ScanRoiValidationIssueDisplay> BuildRoiValidationIssueDisplays(IReadOnlyList<ScanRoiValidationIssue> issues)
        => issues.Select(issue => new ScanRoiValidationIssueDisplay
        {
            Issue = issue,
            Message = FormatRoiIssueMessage(issue),
            TechnicalPath = FormatRoiIssueTechnicalPath(issue),
            AutomationId = FormatRoiIssueAutomationId(issue),
            AutomationName = "ScanDebug_Runtime_RoiIssueAutomationName".GetLocalizedFormat(FormatRoiIssueMessage(issue), FormatRoiIssueTechnicalPath(issue))
        }).ToArray();

    private static string FormatRoiIssueMessage(ScanRoiValidationIssue issue)
        => "ScanDebug_Runtime_RoiIssueMessage".GetLocalizedFormat(
            GetRoiIssueOwnerDisplayName(issue.Owner),
            GetRoiIssueFieldDisplayName(issue.FieldPath),
            GetRoiIssueCodeDisplayName(issue.Code));

    private static string FormatRoiIssueTechnicalPath(ScanRoiValidationIssue issue)
        => "ScanDebug_Runtime_RoiIssueTechnicalPath".GetLocalizedFormat(issue.Owner, issue.FieldPath, issue.Code);

    private static string FormatRoiIssueAutomationId(ScanRoiValidationIssue issue)
        => $"RoiIssue_{issue.Owner}_{issue.Code}_{issue.FieldPath}";

    private static string GetRoiIssueOwnerDisplayName(ScanRoiOperationOwner owner)
        => owner switch
        {
            ScanRoiOperationOwner.AdcCalibration => "ScanDebug_Runtime_RoiIssueOwner_AdcCalibration".GetLocalized(),
            ScanRoiOperationOwner.AutoFocus => "ScanDebug_Runtime_RoiIssueOwner_AutoFocus".GetLocalized(),
            ScanRoiOperationOwner.ImageReferenceSampling => "ScanDebug_Runtime_RoiIssueOwner_ImageReferenceSampling".GetLocalized(),
            _ => "ScanDebug_Runtime_RoiIssueOwner_Unknown".GetLocalized()
        };

    private static string GetRoiIssueFieldDisplayName(string fieldPath)
        => fieldPath switch
        {
            "EffectiveRange" => "ScanDebug_Runtime_RoiIssueField_EffectiveRange".GetLocalized(),
            "ShieldRange" => "ScanDebug_Runtime_RoiIssueField_ShieldRange".GetLocalized(),
            "FocusLeftRange" => "ScanDebug_Runtime_RoiIssueField_FocusLeftRange".GetLocalized(),
            "FocusRightRange" => "ScanDebug_Runtime_RoiIssueField_FocusRightRange".GetLocalized(),
            "FocusOverallRange" => "ScanDebug_Runtime_RoiIssueField_FocusOverallRange".GetLocalized(),
            "ColumnRange" => "ScanDebug_Runtime_RoiIssueField_ColumnRange".GetLocalized(),
            "RoiSelection" => "ScanDebug_Runtime_RoiIssueField_RoiSelection".GetLocalized(),
            "RoiSettings" => "ScanDebug_Runtime_RoiIssueField_RoiSettings".GetLocalized(),
            _ => "ScanDebug_Runtime_RoiIssueField_Unknown".GetLocalizedFormat(fieldPath)
        };

    private static string GetRoiIssueCodeDisplayName(ScanRoiValidationCode code)
        => code switch
        {
            ScanRoiValidationCode.Missing => "ScanDebug_Runtime_RoiIssueCode_Missing".GetLocalized(),
            ScanRoiValidationCode.Empty => "ScanDebug_Runtime_RoiIssueCode_Empty".GetLocalized(),
            ScanRoiValidationCode.Inverted => "ScanDebug_Runtime_RoiIssueCode_Inverted".GetLocalized(),
            ScanRoiValidationCode.OutOfBounds => "ScanDebug_Runtime_RoiIssueCode_OutOfBounds".GetLocalized(),
            ScanRoiValidationCode.TooNarrow => "ScanDebug_Runtime_RoiIssueCode_TooNarrow".GetLocalized(),
            ScanRoiValidationCode.Overlap => "ScanDebug_Runtime_RoiIssueCode_Overlap".GetLocalized(),
            ScanRoiValidationCode.DoesNotContain => "ScanDebug_Runtime_RoiIssueCode_DoesNotContain".GetLocalized(),
            _ => "ScanDebug_Runtime_RoiIssueCode_Unknown".GetLocalized()
        };

    private void NotifyRoiEditCandidateAvailabilityChanged()
    {
        AutoBlackAdjustCommand.NotifyCanExecuteChanged();
        AutoWhiteAdjustCommand.NotifyCanExecuteChanged();
        AutoCalibrateCommand.NotifyCanExecuteChanged();
        AutoFocusCommand.NotifyCanExecuteChanged();
        QuickFocusCommand.NotifyCanExecuteChanged();
        FineFocusCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanRunAutoFocusAction));
    }

    private void NotifyRoiValidationIssuesChanged()
    {
        NotifyCalibrationGuideChanged();
        OnPropertyChanged(nameof(AdcRoiValidationIssues));
        OnPropertyChanged(nameof(AdcRoiValidationIssueDisplays));
        OnPropertyChanged(nameof(WorkbenchAdcRoiValidationIssueDisplays));
        OnPropertyChanged(nameof(FocusRoiValidationIssues));
        OnPropertyChanged(nameof(FocusRoiValidationIssueDisplays));
        OnPropertyChanged(nameof(ImageReferenceRoiValidationIssues));
        OnPropertyChanged(nameof(ImageReferenceRoiValidationIssueDisplays));
    }

    private bool HasCurrentColumnSample()
        => IsObservationLive && _columnSampleMean is not null
            && PreviewFrame is { } previewFrame
            && _columnSampleFrameVersion == previewFrame.Version
            && _columnSampleMeanRange == _columnSampleRange
            && string.Equals(_columnSampleMeanChannelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
            && _columnSampleMeanOwnerVersion == _columnSampleOwnerVersion
            && IsColumnSampleSourceCurrentOwner()
            && ScanImageReferenceColumnRange.TryCreate(_columnSampleRange, previewFrame.Width).IsValid;

    private void InvalidateColumnSampleCache()
    {
        _columnSampleMean = null;
        _columnSampleFrameVersion = -1;
        _columnSampleMeanRange = null;
        _columnSampleMeanChannelRole = null;
        _columnSampleMeanOwnerVersion = -1;
    }

    private void InvalidateColumnSampleOwnership()
    {
        unchecked
        {
            _columnSampleOwnerVersion++;
        }

        InvalidateColumnSampleCache();
        NotifyColumnSampleAvailabilityChanged();
    }

    private void MarkColumnSampleSourceCurrentOwner()
    {
        _columnSampleSourceChannelRole = SelectedCalibrationChannel;
        _columnSampleSourceOwnerVersion = _columnSampleOwnerVersion;
    }

    private bool IsColumnSampleSourceCurrentOwner()
        => string.Equals(_columnSampleSourceChannelRole, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase)
            && _columnSampleSourceOwnerVersion == _columnSampleOwnerVersion;

    private void NotifyColumnSampleAvailabilityChanged()
    {
        OnPropertyChanged(nameof(ColumnSampleMeanText));
        SaveColumnSampleAsBlackLevelCommand.NotifyCanExecuteChanged();
        SaveColumnSampleAsWhiteLevelCommand.NotifyCanExecuteChanged();
        NotifyManualReferenceAvailabilityChanged();
    }

    private string BuildRoiStatusText()
    {
        var range = SelectedRoiSelection switch
        {
            RoiSelectionBwActive => _roiSettings.EffectiveRange,
            RoiSelectionBwShield => _roiSettings.ShieldRange,
            RoiSelectionFocusOverall => _roiSettings.FocusOverallRange,
            RoiSelectionFocusLeft => _roiSettings.FocusLeftRange,
            RoiSelectionFocusRight => _roiSettings.FocusRightRange,
            _ => _roiSettings.EffectiveRange
        };

        var editState = IsRoiEditModeEnabled ? "ScanDebug_Runtime_RoiEditModeOn".GetLocalized() : "ScanDebug_Runtime_RoiEditModeOff".GetLocalized();
        return "ScanDebug_Runtime_RoiStatus".GetLocalizedFormat(GetRoiSelectionDisplayName(SelectedRoiSelection), range.Start, range.EndInclusive, range.Width, editState);
    }

    private void UpdateTimingProjectionFromInputs(bool markEdited)
    {
        var clockIsValid = TryParseSysClockMhzText(SysClockMhz, out var parsedClockKhz);
        if (markEdited && _deviceTimingState.StateKind != ScanDeviceClockStateKind.ReadRequired)
            SetDeviceTimingState(new ScanDeviceTimingState(ScanDeviceClockStateKind.Edited, GetKnownCalibrationChannelRoles()));

        if (!TryParseTimingProjectionInputs(ExposureMicroseconds, SysClockMhz, out var exposureTicks, out var sysClockKhz))
        {
            _isSynchronizingTimingInputs = true;
            try
            {
                ExposureTicks = string.Empty;
                SysClockKhz = clockIsValid ? parsedClockKhz.ToString(CultureInfo.InvariantCulture) : string.Empty;
            }
            finally
            {
                _isSynchronizingTimingInputs = false;
            }

            UpdateComputedParameterDisplays();
            RefreshDerivedMotorDistanceFromCurrentInterval();
            UpdateComputedMotorSummary();
            RefreshCalibrationChannelItems();
            SynchronizeFilmProfileDraftFromInputs();
            return;
        }

        _isSynchronizingTimingInputs = true;
        try
        {
            SysClockKhz = sysClockKhz.ToString(CultureInfo.InvariantCulture);
            ExposureTicks = exposureTicks.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _isSynchronizingTimingInputs = false;
        }

        UpdateComputedParameterDisplays();
        RefreshDerivedMotorDistanceFromCurrentInterval();
        UpdateComputedMotorSummary();
        RefreshCalibrationChannelItems();
        SynchronizeFilmProfileDraftFromInputs();
    }

    private static bool TryParseTimingProjectionInputs(string exposureMicrosecondsText, string sysClockMhzText, out ushort exposureTicks, out uint sysClockKhz)
    {
        exposureTicks = 0;
        sysClockKhz = 0;

        if (!TryParseSysClockMhzText(sysClockMhzText, out sysClockKhz))
            return false;

        if (string.IsNullOrWhiteSpace(exposureMicrosecondsText)
            || !double.TryParse(exposureMicrosecondsText, NumberStyles.Number, CultureInfo.InvariantCulture, out var exposureMicroseconds)
            || !ScanTimingMath.TryConvertMicrosecondsToExposureTicks(exposureMicroseconds, sysClockKhz, out exposureTicks))
        {
            return false;
        }

        return true;
    }

    private static bool TryParseSysClockMhzText(string text, out uint sysClockKhz)
    {
        sysClockKhz = 0;
        var trimmed = text?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || GetFractionalDigits(trimmed).Length > 3
            || !decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var sysClockMhz)
            || sysClockMhz < 30m
            || sysClockMhz > 200m)
        {
            return false;
        }

        var khz = sysClockMhz * 1000m;
        if (decimal.Truncate(khz) != khz
            || khz < ScanDebugConstants.MinSysClockKhz
            || khz > ScanDebugConstants.MaxSysClockKhz)
        {
            return false;
        }

        sysClockKhz = (uint)khz;
        return true;
    }

    private static string GetFractionalDigits(string text)
    {
        var decimalSeparatorIndex = text.IndexOf('.');
        if (decimalSeparatorIndex < 0 || decimalSeparatorIndex == text.Length - 1)
            return string.Empty;

        return text[(decimalSeparatorIndex + 1)..];
    }

    private void SetDeviceTimingState(ScanDeviceTimingState timingState)
    {
        _deviceTimingState = timingState;
        if (timingState.StateKind is ScanDeviceClockStateKind.Unknown or ScanDeviceClockStateKind.ReadRequired)
            SetConfirmedDeviceClock(null);
        OnPropertyChanged(nameof(DeviceTimingState));
        OnPropertyChanged(nameof(RequiresDeviceRead));
        OnPropertyChanged(nameof(DeviceClockDisplay));
        OnPropertyChanged(nameof(ClockDraftStatusText));
        OnPropertyChanged(nameof(DeviceClockDisabledReasonText));
        OnPropertyChanged(nameof(ChannelParametersDisabledReasonText));
        OnPropertyChanged(nameof(SessionIlluminationDisabledReasonText));
        NotifyDeviceActionAvailabilityChanged();
        NotifyRuntimeOperationAvailabilityChanged();
        NotifyCaptureEvidenceChanged();
    }

    private void SetConfirmedDeviceClock(uint? sysClockKhz)
    {
        _confirmedDeviceClockKhz = sysClockKhz;
        OnPropertyChanged(nameof(DeviceClockDisplay));
        OnPropertyChanged(nameof(ClockDraftStatusText));
    }

    private IReadOnlyList<string> GetKnownCalibrationChannelRoles()
        => CalibrationChannelOptions.ToArray();

    private void UpdateComputedParameterDisplays()
    {
        var displays = _parameters.BuildDisplays(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz);
        ExposureTimeDisplay = LocalizeExposureTimeDisplay(displays.ExposureTimeDisplay);
        Adc1OffsetMvDisplay = LocalizeOffsetAmplitudeDisplay(displays.Adc1OffsetMvDisplay);
        Adc2OffsetMvDisplay = LocalizeOffsetAmplitudeDisplay(displays.Adc2OffsetMvDisplay);
        Adc1GainVvDisplay = LocalizeGainDisplay(displays.Adc1GainVvDisplay);
        Adc2GainVvDisplay = LocalizeGainDisplay(displays.Adc2GainVvDisplay);
        SysClockMhzDisplay = LocalizeSysClockMhzDisplay(displays.SysClockMhzDisplay);
        OnPropertyChanged(nameof(ClockDraftStatusText));
        OnPropertyChanged(nameof(ExposureInputRangeText));
        OnPropertyChanged(nameof(ExposureInputRangeVisibility));
        OnPropertyChanged(nameof(ExposureClockEntryVisibility));
        OnPropertyChanged(nameof(ExposureTimeDisplayVisibility));
    }

    private static string LocalizeExposureTimeDisplay(string exposurePayload)
        => string.Equals(exposurePayload, "-", StringComparison.Ordinal)
            ? "ScanDebug_Runtime_ExposureTimeIdle".GetLocalized()
            : "ScanDebug_Runtime_ExposureTimeFormat".GetLocalizedFormat(exposurePayload);

    private static string LocalizeSysClockMhzDisplay(string sysClockPayload)
        => string.Equals(sysClockPayload, "-", StringComparison.Ordinal)
            ? "ScanDebug_Runtime_ClockDraftIdle".GetLocalizedOrFallback("Configured clock: not entered")
            : "ScanDebug_Runtime_ClockDraftFormat".GetLocalizedFormatOrFallback("Configured clock: {0}", sysClockPayload);

    private static string LocalizeOffsetAmplitudeDisplay(string offsetPayload)
        => string.Equals(offsetPayload, "-", StringComparison.Ordinal)
            ? "ScanDebug_Runtime_OffsetAmplitudeIdle".GetLocalized()
            : "ScanDebug_Runtime_OffsetAmplitudeFormat".GetLocalizedFormat(offsetPayload);

    private static string LocalizeGainDisplay(string gainPayload)
        => string.Equals(gainPayload, "-", StringComparison.Ordinal)
            ? "ScanDebug_Runtime_GainIdle".GetLocalized()
            : "ScanDebug_Runtime_GainFormat".GetLocalizedFormat(gainPayload);

    private static string BuildBoundedLimitText(string text, int min, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "ScanDebug_Runtime_LimitBounded".GetLocalizedFormat(GetLimitLabelDisplayName(label), min, max);

        if (!int.TryParse(text, out var value))
            return "ScanDebug_Runtime_LimitBoundedInvalidInteger".GetLocalizedFormat(GetLimitLabelDisplayName(label), min, max);

        return value < min || value > max
            ? "ScanDebug_Runtime_LimitBoundedCurrentOutOfRange".GetLocalizedFormat(GetLimitLabelDisplayName(label), min, max, value)
            : "ScanDebug_Runtime_LimitBoundedCurrent".GetLocalizedFormat(GetLimitLabelDisplayName(label), min, max, value);
    }

    private static string BuildLowerBoundLimitText(string text, uint min, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "ScanDebug_Runtime_LimitLowerBound".GetLocalizedFormat(GetLimitLabelDisplayName(label), min);

        if (!uint.TryParse(text, out var value))
            return "ScanDebug_Runtime_LimitLowerBoundInvalidInteger".GetLocalizedFormat(GetLimitLabelDisplayName(label), min);

        return value < min
            ? "ScanDebug_Runtime_LimitLowerBoundCurrentBelowMinimum".GetLocalizedFormat(GetLimitLabelDisplayName(label), min, value)
            : "ScanDebug_Runtime_LimitLowerBoundCurrent".GetLocalizedFormat(GetLimitLabelDisplayName(label), min, value);
    }

    private static string BuildPositiveDistanceLimitText(string text, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "ScanDebug_Runtime_LimitDistanceMinimum".GetLocalizedFormat(GetLimitLabelDisplayName(label), AutofocusDistanceMinMm);

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            return "ScanDebug_Runtime_LimitDistanceInvalidNumber".GetLocalizedFormat(GetLimitLabelDisplayName(label));

        return value < AutofocusDistanceMinMm
            ? "ScanDebug_Runtime_LimitDistanceCurrentBelowMinimum".GetLocalizedFormat(GetLimitLabelDisplayName(label), AutofocusDistanceMinMm, value)
            : "ScanDebug_Runtime_LimitDistanceCurrent".GetLocalizedFormat(GetLimitLabelDisplayName(label), value);
    }

    private static Brush BuildBoundedLimitBrush(string text, int min, int max)
        => string.IsNullOrWhiteSpace(text) || int.TryParse(text, out var value) && value >= min && value <= max
            ? LimitBlockNormalBrush.Value
            : LimitBlockAlertBrush.Value;

    private static Brush BuildBoundedLimitTextBrush(string text, int min, int max)
        => string.IsNullOrWhiteSpace(text) || int.TryParse(text, out var value) && value >= min && value <= max
            ? LimitBlockNormalTextBrush.Value
            : LimitBlockAlertTextBrush.Value;

    private static Brush BuildLowerBoundLimitBrush(string text, uint min)
        => string.IsNullOrWhiteSpace(text) || uint.TryParse(text, out var value) && value >= min
            ? LimitBlockNormalBrush.Value
            : LimitBlockAlertBrush.Value;

    private static Brush BuildLowerBoundLimitTextBrush(string text, uint min)
        => string.IsNullOrWhiteSpace(text) || uint.TryParse(text, out var value) && value >= min
            ? LimitBlockNormalTextBrush.Value
            : LimitBlockAlertTextBrush.Value;

    private static Brush BuildPositiveDistanceLimitBrush(string text)
        => string.IsNullOrWhiteSpace(text) || ValidAutofocusDistance(text)
            ? LimitBlockNormalBrush.Value
            : LimitBlockAlertBrush.Value;

    private static Brush BuildPositiveDistanceLimitTextBrush(string text)
        => string.IsNullOrWhiteSpace(text) || ValidAutofocusDistance(text)
            ? LimitBlockNormalTextBrush.Value
            : LimitBlockAlertTextBrush.Value;

    private static bool ValidAutofocusDistance(string text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) && value >= AutofocusDistanceMinMm;

    private static Brush GetThemeBrush(string resourceKey, Color fallbackColor)
        => Application.Current?.Resources.TryGetValue(resourceKey, out var resource) == true && resource is Brush brush
            ? brush
            : new SolidColorBrush(fallbackColor);

    private void RefreshLimitBlockBindings()
    {
        OnPropertyChanged(nameof(Adc1OffsetLimitText));
        OnPropertyChanged(nameof(Adc2OffsetLimitText));
        OnPropertyChanged(nameof(Adc1GainLimitText));
        OnPropertyChanged(nameof(Adc2GainLimitText));
        OnPropertyChanged(nameof(AutofocusSampleRowsLimitText));
        OnPropertyChanged(nameof(AutofocusSampleRowsLimitVisibility));
        OnPropertyChanged(nameof(AutofocusTiltProbeStepsLimitText));
        OnPropertyChanged(nameof(AutofocusTiltProbeStepsLimitVisibility));
        OnPropertyChanged(nameof(AutofocusZProbeStepsLimitText));
        OnPropertyChanged(nameof(AutofocusZProbeStepsLimitVisibility));
        OnPropertyChanged(nameof(AutofocusMaxTiltIterationsLimitVisibility));
        OnPropertyChanged(nameof(AutofocusMaxZIterationsLimitVisibility));
        OnPropertyChanged(nameof(AutofocusInputLimitsText));
        OnPropertyChanged(nameof(ManualFocusDistanceLimitText));
        OnPropertyChanged(nameof(ManualFocusDistanceLimitVisibility));
        OnPropertyChanged(nameof(AutofocusMotorIntervalLimitText));
        OnPropertyChanged(nameof(AutofocusMotorIntervalLimitVisibility));
        OnPropertyChanged(nameof(Adc1OffsetLimitBrush));
        OnPropertyChanged(nameof(Adc2OffsetLimitBrush));
        OnPropertyChanged(nameof(Adc1GainLimitBrush));
        OnPropertyChanged(nameof(Adc2GainLimitBrush));
        OnPropertyChanged(nameof(AutofocusSampleRowsLimitBrush));
        OnPropertyChanged(nameof(AutofocusTiltProbeStepsLimitBrush));
        OnPropertyChanged(nameof(AutofocusZProbeStepsLimitBrush));
        OnPropertyChanged(nameof(ManualFocusDistanceLimitBrush));
        OnPropertyChanged(nameof(AutofocusMotorIntervalLimitBrush));
        OnPropertyChanged(nameof(Adc1OffsetLimitTextBrush));
        OnPropertyChanged(nameof(Adc2OffsetLimitTextBrush));
        OnPropertyChanged(nameof(Adc1GainLimitTextBrush));
        OnPropertyChanged(nameof(Adc2GainLimitTextBrush));
        OnPropertyChanged(nameof(AutofocusSampleRowsLimitTextBrush));
        OnPropertyChanged(nameof(AutofocusTiltProbeStepsLimitTextBrush));
        OnPropertyChanged(nameof(AutofocusZProbeStepsLimitTextBrush));
        OnPropertyChanged(nameof(ManualFocusDistanceLimitTextBrush));
        OnPropertyChanged(nameof(AutofocusMotorIntervalLimitTextBrush));
    }

    private void NotifyManualFocusAvailabilityChanged()
    {
        OnPropertyChanged(nameof(CanStartManualFocusAction));
    }

    private void NotifyPreviewStatePropertiesChanged()
    {
        OnPropertyChanged(nameof(ObservationModeText));
        OnPropertyChanged(nameof(HasPreviewImage));
        OnPropertyChanged(nameof(ObservationFooterText));
        OnPropertyChanged(nameof(ObservationFooterVisibility));
        OnPropertyChanged(nameof(IsPreviewImageAvailable));
        OnPropertyChanged(nameof(PreviewEmptyStateVisibility));
        OnPropertyChanged(nameof(PreviewEmptyStateTitleText));
        OnPropertyChanged(nameof(PreviewEmptyStateDescriptionText));
        OnPropertyChanged(nameof(ShowPreviewEmptyStateDescription));
    }

    private void NotifyScanAcquisitionSettingsEditabilityChanged()
    {
        OnPropertyChanged(nameof(AreScanAcquisitionSettingsEditable));
        OnPropertyChanged(nameof(CanEditWhiteSource));
        NotifyScanWorkflowDependencyEditabilityChanged();
        RefreshAcquisitionChannelEditability();
    }

    private void NotifyScanWorkflowDependencyEditabilityChanged()
    {
        OnPropertyChanged(nameof(CanEditCaptureMode));
        OnPropertyChanged(nameof(CanEditScanLedAutoControl));
        OnPropertyChanged(nameof(CanEditWaterfall));
    }

    private void NotifyCaptureModeAvailabilityChanged()
    {
        OnPropertyChanged(nameof(CaptureModeUnavailableReasonText));
        NotifyActionAvailabilityChanged();
    }

    private void NotifyDeviceActionAvailabilityChanged()
    {
        OnPropertyChanged(nameof(IsDeviceConnectActionAvailable));
        OnPropertyChanged(nameof(IsDeviceDisconnectActionAvailable));
        NotifyActionAvailabilityChanged();
    }

    private void NotifyActionAvailabilityChanged()
    {
        OnPropertyChanged(nameof(RunActivityText));
        OnPropertyChanged(nameof(RunPresentationText));
        OnPropertyChanged(nameof(RunContextText));
        OnPropertyChanged(nameof(IsStartActionAvailable));
        OnPropertyChanged(nameof(IsStopActionAvailable));
        OnPropertyChanged(nameof(IsExportDngActionAvailable));
        OnPropertyChanged(nameof(CanStartManualFocusAction));
        OnPropertyChanged(nameof(CanRunAutoFocusAction));
        OnPropertyChanged(nameof(StartDisabledReasonText));
        OnPropertyChanged(nameof(ExportDngDisabledReasonText));
        OnPropertyChanged(nameof(DeviceClockDisabledReasonText));
        OnPropertyChanged(nameof(ChannelParametersDisabledReasonText));
        OnPropertyChanged(nameof(SessionIlluminationDisabledReasonText));
        NotifyRuntimeOperationAvailabilityChanged();
    }

    private void NotifyRuntimeOperationAvailabilityChanged()
    {
        OnPropertyChanged(nameof(CanEditWhiteSource));
        OnPropertyChanged(nameof(CanSaveFilmProfileFile));
        OnPropertyChanged(nameof(CanSaveFilmProfileForScan));
        OnPropertyChanged(nameof(FilmProfileSaveHintText));
        NotifyCalibrationGuideChanged();
        NotifyWorkflowGuideChanged();
        OnPropertyChanged(nameof(RunActivityText));
        OnPropertyChanged(nameof(RunPresentationText));
        OnPropertyChanged(nameof(RunContextText));
        ConnectDevicesCommand.NotifyCanExecuteChanged();
        DisconnectDevicesCommand.NotifyCanExecuteChanged();
        StartScanCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(StopDisabledReasonText));
        StopScanCommand.NotifyCanExecuteChanged();
        ExportDngCommand.NotifyCanExecuteChanged();
        ApplyDeviceClockCommand.NotifyCanExecuteChanged();
        ApplyParametersCommand.NotifyCanExecuteChanged();
        RefreshIlluminationCommand.NotifyCanExecuteChanged();
        ApplyIlluminationCommand.NotifyCanExecuteChanged();
        TestIlluminationSteadyCommand.NotifyCanExecuteChanged();
        TestIlluminationAcquisitionSyncCommand.NotifyCanExecuteChanged();
        TestIlluminationOffCommand.NotifyCanExecuteChanged();
        RefreshMotionCommand.NotifyCanExecuteChanged();
        EnableMotorCommand.NotifyCanExecuteChanged();
        DisableMotorCommand.NotifyCanExecuteChanged();
        MoveMotorCommand.NotifyCanExecuteChanged();
        StopMotorCommand.NotifyCanExecuteChanged();
        StopAllFocusCommand.NotifyCanExecuteChanged();
        StopAllMotorsCommand.NotifyCanExecuteChanged();
        ApplyMotorConfigCommand.NotifyCanExecuteChanged();
        AutoBlackAdjustCommand.NotifyCanExecuteChanged();
        AutoWhiteAdjustCommand.NotifyCanExecuteChanged();
        AutoCalibrateCommand.NotifyCanExecuteChanged();
        AutoFocusCommand.NotifyCanExecuteChanged();
        QuickFocusCommand.NotifyCanExecuteChanged();
        FineFocusCommand.NotifyCanExecuteChanged();
        SaveFocusMappingCommand.NotifyCanExecuteChanged();
        TestLeftFocusMappingCommand.NotifyCanExecuteChanged();
        TestRightFocusMappingCommand.NotifyCanExecuteChanged();
        SaveChannelProfileCommand.NotifyCanExecuteChanged();
        ClearChannelProfileCommand.NotifyCanExecuteChanged();
        SaveColumnSampleAsBlackLevelCommand.NotifyCanExecuteChanged();
        SaveColumnSampleAsWhiteLevelCommand.NotifyCanExecuteChanged();
        NotifyManualReferenceAvailabilityChanged();
        SaveFilmProfileJsonCommand.NotifyCanExecuteChanged();
        LoadFilmProfileJsonCommand.NotifyCanExecuteChanged();
        ApplyStagedFilmProfileImportCommand.NotifyCanExecuteChanged();
        DiscardStagedFilmProfileImportCommand.NotifyCanExecuteChanged();
        NewFilmProfileCommand.NotifyCanExecuteChanged();
        ValidateFilmProfileCommand.NotifyCanExecuteChanged();
        ResetSelectedRoiCommand.NotifyCanExecuteChanged();
        ApplySelectedRoiInputsCommand.NotifyCanExecuteChanged();
        UseObservationRangeForCalibrationCommand.NotifyCanExecuteChanged();
        ResetAllRoisCommand.NotifyCanExecuteChanged();
        ApplyAdcRoiInputsCommand.NotifyCanExecuteChanged();
        ApplyWorkbenchAdcRangesCommand.NotifyCanExecuteChanged();
        ReloadWorkbenchAdcRangesCommand.NotifyCanExecuteChanged();
        ResetWorkbenchAdcRangesCommand.NotifyCanExecuteChanged();
        ResetAdcRoiCommand.NotifyCanExecuteChanged();
        ReloadAdcRoiInputsCommand.NotifyCanExecuteChanged();
        ApplyFocusRoiInputsCommand.NotifyCanExecuteChanged();
        ResetFocusRoiCommand.NotifyCanExecuteChanged();
        ReloadFocusRoiInputsCommand.NotifyCanExecuteChanged();
    }

    private void MarkMotionStateReadRequired()
    {
        _motionRuntimeState.MarkReadRequired();
        NotifyMotionFreshnessChanged();
    }

    private void NotifyMotionFreshnessChanged()
    {
        MotionStateReadRequiredText = _motionRuntimeState.RequiresRead
            ? GetTodo18Localized("ScanDebug_Runtime_MotionStateReadRequired", "Motion state is unknown. Read device motion state before starting another motion command.")
            : string.Empty;
        OnPropertyChanged(nameof(IsMotionStateReadRequired));
        OnPropertyChanged(nameof(MotionStateReadRequiredVisibility));
        NotifyRuntimeOperationAvailabilityChanged();
        NotifyAutofocusAvailabilityChanged();
    }

    private void NotifyProfileStateChanged()
    {
        OnPropertyChanged(nameof(CurrentProfileNameText));
        OnPropertyChanged(nameof(ProfileSaveStateText));
        OnPropertyChanged(nameof(SaveProfileDisabledReasonText));
    }

    private void NotifyStagedFilmProfileImportStateChanged()
    {
        OnPropertyChanged(nameof(StagedFilmProfileImportDisplayNameText));
        OnPropertyChanged(nameof(StagedFilmProfileImportChannelCountText));
        OnPropertyChanged(nameof(StagedFilmProfileImportCaption));
        OnPropertyChanged(nameof(ResumeImportReviewText));
        OnPropertyChanged(nameof(HasPendingFilmProfileImportResult));
        OnPropertyChanged(nameof(FilmProfileImportResultReviewVisibility));
        OnPropertyChanged(nameof(FilmProfileWorkbenchContentVisibility));
        OnPropertyChanged(nameof(StagedFilmProfileImportReviewVisibility));
        OnPropertyChanged(nameof(StagedFilmProfileImportSeverity));
        OnPropertyChanged(nameof(StagedFilmProfileDirtyReplacementWarningText));
        OnPropertyChanged(nameof(StagedFilmProfileDirtyReplacementWarningVisibility));
        OnPropertyChanged(nameof(CanApplyStagedFilmProfileImport));
        ApplyStagedFilmProfileImportCommand.NotifyCanExecuteChanged();
        DiscardStagedFilmProfileImportCommand.NotifyCanExecuteChanged();
    }

    private void NotifyAcquisitionPlanChanged()
    {
        if (GetSelectedAcquisitionChannelCount() > 1 && IsWaterfallEnabled)
            IsWaterfallEnabled = false;

        NotifyAcquisitionCalibrationPresentation();

        IsMultiChannelScanEnabled = CaptureChannels(useTrialCapture: false).Count() > 1;
        OnPropertyChanged(nameof(AcquisitionPlanSummaryText));
        OnPropertyChanged(nameof(AcquisitionChannelOrderText));
        OnPropertyChanged(nameof(ChannelLedBindingSummaryText));
        OnPropertyChanged(nameof(ProfileChannelOverviewText));
        OnPropertyChanged(nameof(CaptureModeUnavailableReasonText));
        NotifyScanWorkflowDependencyEditabilityChanged();
        NotifyActionAvailabilityChanged();
        StartScanCommand.NotifyCanExecuteChanged();
    }

    private void NotifyChannelProfileOverviewChanged()
    {
        ClearChannelProfileCommand.NotifyCanExecuteChanged();
        NotifyAcquisitionCalibrationPresentation();
        OnPropertyChanged(nameof(ProfileChannelOverviewText));
        NotifyPreviewStatePropertiesChanged();
    }

    private string BuildProfileChannelOverviewText()
    {
        var roles = GetEffectiveDeviceChannelRoles();
        var items = new List<string>(ScanDebugConstants.IlluminationChannelCount);
        for (var index = 0; index < roles.Length; index++)
        {
            var role = roles[index];
            if (!IsActiveIlluminationRole(role))
            {
                items.Add("ScanDebug_ProfileChannelOverviewUnusedItem".GetLocalizedFormat($"LED{index + 1}"));
                continue;
            }

            var calibrationState = GetAcquisitionChannelCalibrationStatusText(role);
            items.Add("ScanDebug_ProfileChannelOverviewItem".GetLocalizedFormat($"LED{index + 1}", GetCalibrationChannelDisplayName(role), calibrationState));
        }

        return string.Join(" / ", items);
    }

    private string BuildPreviewEmptyStateTitle()
    {
        if (IsRunning)
            return "ScanDebug_PreviewEmptyTitleScanning".GetLocalized();
        if (!IsConnected)
            return IsDevicesPresent
                ? "ScanDebug_PreviewEmptyTitleDeviceDetected".GetLocalized()
                : "ScanDebug_PreviewEmptyTitleNoDevice".GetLocalized();
        if (!HasSelectedCalibrationProfile())
            return "ScanDebug_PreviewEmptyTitleChannelUncalibrated".GetLocalizedFormat(GetCalibrationChannelDisplayName(SelectedCalibrationChannel));
        if (_hasValidScanBuffer)
            return "ScanDebug_PreviewEmptyTitleCapturedNoPreview".GetLocalized();
        return "ScanDebug_PreviewEmptyTitleReady".GetLocalized();
    }

    private string BuildPreviewEmptyStateDescription()
    {
        if (IsRunning)
            return "ScanDebug_PreviewEmptyDescriptionScanning".GetLocalized();
        if (!IsConnected)
            return IsDevicesPresent
                ? "ScanDebug_PreviewEmptyDescriptionDeviceDetected".GetLocalized()
                : "ScanDebug_PreviewEmptyDescriptionNoDevice".GetLocalized();
        if (!HasSelectedCalibrationProfile())
            return "ScanDebug_PreviewEmptyDescriptionChannelUncalibrated".GetLocalizedFormat(GetCalibrationChannelDisplayName(SelectedCalibrationChannel), GetBoundLedName(SelectedCalibrationChannel));
        if (_hasValidScanBuffer)
            return "ScanDebug_PreviewEmptyDescriptionCapturedNoPreview".GetLocalized();
        return "ScanDebug_PreviewEmptyDescriptionReady".GetLocalizedFormat(AcquisitionChannelOrderText);
    }

    private bool HasSelectedCalibrationProfile()
        => !string.IsNullOrWhiteSpace(SelectedCalibrationChannel)
            && TryGetSavedCalibrationProfile(SelectedCalibrationChannel, out _);

    private string BuildStartDisabledReason()
    {
        if (IsRunning)
            return "ScanDebug_DisabledReasonScanRunning".GetLocalized();
        if (IsOutputOperationRunning)
            return "ScanDebug_DisabledReasonOutputRunning".GetLocalized();
        if (IsAutoFocusing || IsManualFocusing || IsApplyingIllumination || IsApplyingMotion)
            return "ScanDebug_DisabledReasonDeviceBusy".GetLocalized();
        if (!IsConnected)
            return "ScanDebug_DisabledReasonConnectDevice".GetLocalized();
        if (!HasSelectedAcquisitionChannels())
            return "ScanDebug_DisabledReasonNoAcquisitionChannels".GetLocalized();
        if (HasMissingAcquisitionChannelMapping())
            return GetMissingAcquisitionChannelMappingText();
        if (!IsCaptureModeCompatibleWithSelection())
            return BuildCaptureModeUnavailableReason();
        if (!TryParseRequestedRows(out _))
            return "ScanDebug_DisabledReasonInvalidRows".GetLocalized();
        return "ScanDebug_DisabledReasonUnavailable".GetLocalized();
    }

    private string BuildExportDngDisabledReason()
    {
        if (IsRunning)
            return "ScanDebug_DisabledReasonScanRunning".GetLocalized();
        if (IsOutputOperationRunning)
            return "ScanDebug_DisabledReasonOutputRunning".GetLocalized();
        if (IsManualFocusing)
            return "ScanDebug_DisabledReasonDeviceBusy".GetLocalized();
        // The source line already indicates when there is no complete capture.
        if (SelectedSampleOutput is null)
            return string.Empty;
        return "ScanDebug_DisabledReasonUnavailable".GetLocalized();
    }

    private string BuildDeviceClockDisabledReason()
    {
        if (!TryParseSysClockMhzText(SysClockMhz, out _))
            return "ScanDebug_Runtime_DeviceClockInvalidReason".GetLocalized();

        return BuildRuntimeCommandDisabledReason(ScanDebugRuntimeCommandKind.ApplyDeviceClock);
    }

    private string BuildChannelParametersDisabledReason()
    {
        var runtimeReason = BuildRuntimeCommandDisabledReason(ScanDebugRuntimeCommandKind.ApplyParameters);
        if (!string.Equals(runtimeReason, "ScanDebug_DisabledReasonUnavailable".GetLocalized(), StringComparison.Ordinal))
            return runtimeReason;

        if (!HasDeviceKnownTimingForSelectedChannelParameterApply())
            return "ScanDebug_Runtime_DeviceClockReadRequiredReason".GetLocalized();

        return runtimeReason;
    }

    private string BuildSessionIlluminationDisabledReason()
    {
        var runtimeReason = BuildRuntimeCommandDisabledReason(ScanDebugRuntimeCommandKind.ApplyIllumination);
        if (!string.Equals(runtimeReason, "ScanDebug_DisabledReasonUnavailable".GetLocalized(), StringComparison.Ordinal))
            return runtimeReason;

        if (HasUnsafeDeviceTimingForActiveRoles(GetActiveRoles(BuildDebugChannelAssignment())))
            return "ScanDebug_Runtime_DeviceClockReadRequiredReason".GetLocalized();

        return runtimeReason;
    }

    private string BuildRuntimeCommandDisabledReason(ScanDebugRuntimeCommandKind command)
    {
        var gate = GetRuntimeOperationGateResult(command);
        return gate.ReasonCode switch
        {
            ScanDebugRuntimeOperationGateReason.DeviceDisconnected => "ScanDebug_DisabledReasonConnectDevice".GetLocalized(),
            ScanDebugRuntimeOperationGateReason.RuntimeOperationActive => "ScanDebug_DisabledReasonDeviceBusy".GetLocalized(),
            _ => "ScanDebug_DisabledReasonUnavailable".GetLocalized()
        };
    }

    private async Task LoadIlluminationStateAsync(CancellationToken ct)
    {
        var generation = Volatile.Read(ref _calibrationDeviceSessionGeneration);
        var session = _session;
        var state = await _illumination.GetStateAsync(session, ct);
        if (_isCleanedUp || !ReferenceEquals(_session, session)
            || generation != Volatile.Read(ref _calibrationDeviceSessionGeneration))
            throw new OperationCanceledException();
        ApplyDeviceIlluminationSnapshot(state);
    }

    private static ScanIlluminationState BuildIlluminationState(IlluminationRequest request)
        => new(
            request.Led1Level,
            request.Led2Level,
            request.Led3Level,
            request.Led4Level,
            request.SteadyMask,
            request.SyncMask,
            0,
            request.Led1PulseClock,
            request.Led2PulseClock,
            request.Led3PulseClock,
            request.Led4PulseClock);

    private async Task LoadMotionStateAsync(CancellationToken ct, bool requireIdleConfirmationOnFailure = false)
    {
        var read = _motionRuntimeState.CaptureRead();
        try
        {
            var states = await _session.GetMotionStateAsync(ct);
            if (_motionRuntimeState.TryAcceptCompleteRead(read, states))
            {
                ApplyMotionStateToInputs(states);
                NotifyMotionFreshnessChanged();
                return;
            }

            if (_motionRuntimeState.TryMarkReadUnavailable(read, requireIdleConfirmationOnFailure))
                NotifyMotionFreshnessChanged();
        }
        catch
        {
            if (_motionRuntimeState.TryMarkReadUnavailable(read, requireIdleConfirmationOnFailure))
                NotifyMotionFreshnessChanged();
            throw;
        }
    }

    private static bool IsIlluminationOff(ScanIlluminationState state)
        => state.SteadyMask == 0 && state.SyncMask == 0 && state.SyncActiveMask == 0;

    private void ApplyDeviceIlluminationSnapshot(ScanIlluminationState state)
    {
        if (IsIlluminationOff(state)
            && _engineeringIlluminationGeneration == Volatile.Read(ref _calibrationDeviceSessionGeneration))
            HasPendingEngineeringIllumination = false;
        _deviceIlluminationSnapshot = state;
        OnPropertyChanged(nameof(DeviceIlluminationSnapshot));
        OnPropertyChanged(nameof(DeviceLed1Level));
        OnPropertyChanged(nameof(DeviceLed2Level));
        OnPropertyChanged(nameof(DeviceLed3Level));
        OnPropertyChanged(nameof(DeviceLed4Level));
        OnPropertyChanged(nameof(DeviceLed1PulseClock));
        OnPropertyChanged(nameof(DeviceLed2PulseClock));
        OnPropertyChanged(nameof(DeviceLed3PulseClock));
        OnPropertyChanged(nameof(DeviceLed4PulseClock));
        OnPropertyChanged(nameof(IsDeviceLed1SteadyEnabled));
        OnPropertyChanged(nameof(IsDeviceLed2SteadyEnabled));
        OnPropertyChanged(nameof(IsDeviceLed3SteadyEnabled));
        OnPropertyChanged(nameof(IsDeviceLed4SteadyEnabled));
        OnPropertyChanged(nameof(IsDeviceLed1SyncEnabled));
        OnPropertyChanged(nameof(IsDeviceLed2SyncEnabled));
        OnPropertyChanged(nameof(IsDeviceLed3SyncEnabled));
        OnPropertyChanged(nameof(IsDeviceLed4SyncEnabled));
        IlluminationSummaryText = BuildIlluminationSummary(state);
    }

    private void ApplyDraftIlluminationStateToInputs(ScanIlluminationState state)
    {
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            Led1Level = state.Led1Level.ToString();
            Led2Level = state.Led2Level.ToString();
            Led3Level = state.Led3Level.ToString();
            Led4Level = state.Led4Level.ToString();
            Led1PulseClock = state.Led1PulseClock.ToString();
            Led2PulseClock = state.Led2PulseClock.ToString();
            Led3PulseClock = state.Led3PulseClock.ToString();
            Led4PulseClock = state.Led4PulseClock.ToString();
            IsLed1SteadyEnabled = (state.SteadyMask & 0x01) != 0;
            IsLed2SteadyEnabled = (state.SteadyMask & 0x02) != 0;
            IsLed3SteadyEnabled = (state.SteadyMask & 0x04) != 0;
            IsLed4SteadyEnabled = (state.SteadyMask & 0x08) != 0;
            IsLed1SyncEnabled = (state.SyncMask & 0x01) != 0;
            IsLed2SyncEnabled = (state.SyncMask & 0x02) != 0;
            IsLed3SyncEnabled = (state.SyncMask & 0x04) != 0;
            IsLed4SyncEnabled = (state.SyncMask & 0x08) != 0;
            RefreshActiveIlluminationChannels();
        }
        finally
        {
            _isSynchronizingFilmProfileWorkspace = wasSynchronizing;
            RefreshFilmProfileWorkspaceProjection();
        }
    }

    private void ApplyProfileAcquisitionSettings(ScanFilmAcquisitionSettings settings, bool includeIllumination = true)
    {
        var normalized = settings.Normalize() with
        {
            ScanMotorId = _deviceSettings.Settings.Normalize().DefaultScanMotorId!.Value
        };
        _selectedFilmAcquisitionSettings = normalized;
        SelectedRows = normalized.Rows.ToString(CultureInfo.InvariantCulture);
        if (normalized.ScanMotorId < MotorOptions.Count)
            SelectedScanMotor = MotorOptions[normalized.ScanMotorId];
        SelectedStartingDirection = normalized.StartingDirectionPositive ? ForwardDirection : ReverseDirection;
        IsWarmUpEnabled = normalized.WarmUpEnabled;
        IsAlternateMotorDirectionEnabled = normalized.TransportStrategy == ScanFilmTransportStrategy.AlternateDirection;

        if (includeIllumination)
            ApplyDraftIlluminationStateToInputs(new ScanIlluminationState(
                normalized.Led1Level,
                normalized.Led2Level,
                normalized.Led3Level,
                normalized.Led4Level,
                normalized.SteadyMask,
                normalized.SyncMask,
                0,
                normalized.Led1PulseClock,
                normalized.Led2PulseClock,
                normalized.Led3PulseClock,
                normalized.Led4PulseClock));

        string? targetLinePitchDisplayValue = null;
        var hasTargetLinePitch = normalized.TargetLinePitchMicrometers is double targetLinePitchMicrometers
            && ScanMotorDistanceText.TryFormatDisplayValue(targetLinePitchMicrometers / 1000.0, MotorDistancePerLineUnit, GetCurrentScanMotorSettings(), out targetLinePitchDisplayValue);
        _isMotorDistanceDerivedFromInterval = !hasTargetLinePitch;
        MotorIntervalUs = FormatMotorIntervalInput(normalized.MotorIntervalNs);
        if (hasTargetLinePitch && targetLinePitchDisplayValue is not null)
        {
            MotorDistancePerLineValue = targetLinePitchDisplayValue;
        }
        else
        {
            RefreshDerivedMotorDistanceFromCurrentInterval();
        }

        var selectedSlots = normalized.AcquisitionChannelAssignment?.Roles.ToArray() ?? [];
        RefreshAcquisitionChannels(GetEffectiveDeviceChannelRoles(), selectedSlots.ToHashSet(StringComparer.OrdinalIgnoreCase));
        foreach (var channel in AcquisitionChannels)
        {
            var isSelected = selectedSlots.Any(role => string.Equals(role, channel.Role, StringComparison.OrdinalIgnoreCase));
            channel.SetSelectedFromOwner(isSelected);
        }

        NotifyAcquisitionPlanChanged();
        if (TryParseSelectedScanMotor(out var motorId, out _))
            ApplyMotorSpeedFromIntervalNs(motorId, normalized.MotorIntervalNs);

        UpdateComputedMotorSummary();
    }

    private void ResetIlluminationInputs()
    {
        Led1Level = "0";
        Led2Level = "0";
        Led3Level = "0";
        Led4Level = "0";
        Led1PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        Led2PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        Led3PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        Led4PulseClock = ScanDebugConstants.IlluminationMinSyncPulseClock.ToString();
        IsLed1SteadyEnabled = false;
        IsLed2SteadyEnabled = false;
        IsLed3SteadyEnabled = false;
        IsLed4SteadyEnabled = false;
        IsLed1SyncEnabled = false;
        IsLed2SyncEnabled = false;
        IsLed3SyncEnabled = false;
        IsLed4SyncEnabled = false;
        RefreshActiveIlluminationChannels();
        IlluminationSummaryText = "ScanDebug_Runtime_IlluminationSummaryIdle".GetLocalized();
    }

    private void ApplyMotionStateToInputs(IReadOnlyList<ScanMotorState> states)
    {
        var indexedStates = new ScanMotorState?[ScanDebugConstants.MotionMotorCount];
        foreach (var state in states)
        {
            if (state.MotorId < indexedStates.Length)
                indexedStates[state.MotorId] = state;
        }

        ProjectWorkbenchMotorStates(states);
        Motor1StatusText = BuildMotorStatusText(indexedStates[0]);
        Motor2StatusText = BuildMotorStatusText(indexedStates[1]);
        Motor3StatusText = BuildMotorStatusText(indexedStates[2]);
        MotionSummaryText = BuildMotionSummary(indexedStates);
    }

    private void ResetMotionInputs()
    {
        Array.Clear(_workbenchMotorStates);
        Motor1StatusText = "ScanDebug_Runtime_MotorStatusIdle".GetLocalized();
        Motor2StatusText = "ScanDebug_Runtime_MotorStatusIdle".GetLocalized();
        Motor3StatusText = "ScanDebug_Runtime_MotorStatusIdle".GetLocalized();
        Motor1MoveDirection = MotorDirectionLabels[0];
        Motor2MoveDirection = MotorDirectionLabels[0];
        Motor3MoveDirection = MotorDirectionLabels[0];
        Motor1MoveUnit = MotorUnitSteps;
        Motor2MoveUnit = MotorUnitSteps;
        Motor3MoveUnit = MotorUnitSteps;
        Motor1MoveValue = "200";
        Motor2MoveValue = "200";
        Motor3MoveValue = "200";
        Motor1MoveSteps = "200";
        Motor2MoveSteps = "200";
        Motor3MoveSteps = "200";
        ApplyMotorSpeedFromIntervalNs(0, ScanDebugConstants.MotionDefaultIntervalNs);
        ApplyMotorSpeedFromIntervalNs(1, ScanDebugConstants.MotionDefaultIntervalNs);
        ApplyMotorSpeedFromIntervalNs(2, ScanDebugConstants.MotionDefaultIntervalNs);
        MotorIntervalUs = FormatMotorIntervalInput(ScanDebugConstants.MotionDefaultIntervalNs);
        _isMotorDistanceDerivedFromInterval = true;
        RefreshDerivedMotorDistanceFromCurrentInterval();
        MotionSummaryText = "ScanDebug_Runtime_MotionSummaryIdle".GetLocalized();
        UpdateComputedMotorSummary();
        UpdateMotorSemanticProjection();
    }

    private void UpdateMotorSemanticProjection()
    {
        MoveMotorCommand.NotifyCanExecuteChanged();
        UpdateMotorDirectionDisplayOptions();
        for (byte motorId = 0; motorId < ScanDebugConstants.MotionMotorCount; motorId++)
        {
            var roleText = BuildMotorRoleText(motorId);
            var summary = BuildMotorMoveSummary(motorId, roleText);
            var applyEffect = GetTodo18LocalizedFormat(
                "ScanDebug_Runtime_MotorApplyConfigEffect",
                "Applies the device motor configuration to {0}, then reads motion state. Editor speed, distance, and direction fields are not sent by this command.",
                FormatMotorOption(motorId));
            switch (motorId)
            {
                case 0:
                    Motor1RoleText = roleText;
                    Motor1MoveSummaryText = summary;
                    Motor1ApplyConfigEffectText = applyEffect;
                    break;
                case 1:
                    Motor2RoleText = roleText;
                    Motor2MoveSummaryText = summary;
                    Motor2ApplyConfigEffectText = applyEffect;
                    break;
                case 2:
                    Motor3RoleText = roleText;
                    Motor3MoveSummaryText = summary;
                    Motor3ApplyConfigEffectText = applyEffect;
                    break;
            }
        }
    }

    private void UpdateMotorDirectionDisplayOptions()
    {
        var mapping = _deviceSettings.Settings.Normalize().FocusMotorMapping;
        byte? transportMotorId = TryParseSelectedScanMotor(out var scanMotorId, out _) ? scanMotorId : null;
        IReadOnlyList<ScanMotorDirectionOption>[] optionsByMotor =
            [Motor1MoveDirectionOptions, Motor2MoveDirectionOptions, Motor3MoveDirectionOptions];
        for (byte motorId = 0; motorId < optionsByMotor.Length; motorId++)
        {
            foreach (var option in optionsByMotor[motorId])
                option.DisplayName = ScanSelectorDisplayNameConverter.GetMappedMotorDirectionDisplayName(
                    option.Token, motorId, mapping, transportMotorId);
        }
    }

    private string BuildMotorRoleText(byte motorId)
    {
        var roles = new List<string>();
        var settings = _deviceSettings.Settings.Normalize();
        if (TryGetValidatedFocusMotorMapping(settings, out var mapping, out _))
        {
            if (mapping.LeftMotorId == motorId)
                roles.Add(GetTodo18Localized("ScanDebug_Runtime_MotorRoleLeftFocus", "left focus motor"));
            if (mapping.RightMotorId == motorId)
                roles.Add(GetTodo18Localized("ScanDebug_Runtime_MotorRoleRightFocus", "right focus motor"));
        }

        if (TryParseSelectedScanMotor(out var scanMotorId, out _) && scanMotorId == motorId)
            roles.Add(GetTodo18Localized("ScanDebug_Runtime_MotorRoleScanTransport", "film transport motor"));

        var roleText = roles.Count == 0 ? GetTodo18Localized("ScanDebug_Runtime_MotorRoleNone", "no configured semantic role") : string.Join("; ", roles);
        return roleText;
    }

    private string BuildMotorMoveSummary(byte motorId, string roleText, bool includeDetails = true)
    {
        if (!TryBuildMotorMoveRequest(motorId, out var request, out var error))
            return GetTodo18LocalizedFormat("ScanDebug_Runtime_MotorMoveSummaryInvalid", "{0}.\nRequested move is invalid: {1}", roleText, error);

        var settings = _deviceSettings.Settings.Normalize();
        var distanceMm = ScanTimingMath.ConvertMotorStepsToMillimeters(request.Steps, settings.GetMotorSettings(motorId));
        var durationSeconds = request.Steps * (double)request.IntervalNs / 1_000_000_000.0;
        var rawDirection = request.Direction
            ? "ScanDebug_Runtime_MotorDirectionDir1".GetLocalizedOrFallback("Dir1")
            : "ScanDebug_Runtime_MotorDirectionDir0".GetLocalizedOrFallback("Dir0");
        var logicalDirections = new List<string>();
        if (TryGetValidatedFocusMotorMapping(settings, out var mapping, out _)
            && (mapping.LeftMotorId == motorId || mapping.RightMotorId == motorId))
        {
            logicalDirections.Add(request.Direction == mapping.ZPositiveDirection
                ? GetTodo18Localized("ScanDebug_Runtime_MotorLogicalDirectionFocusZPositive", "focus Z+")
                : GetTodo18Localized("ScanDebug_Runtime_MotorLogicalDirectionFocusZNegative", "focus Z-"));
        }

        if (TryParseSelectedScanMotor(out var scanMotorId, out _) && scanMotorId == motorId)
            logicalDirections.Add(GetTodo18LocalizedFormat("ScanDebug_Runtime_MotorLogicalDirectionTransport", "film transport {0}", GetLocalizedDirectionLabel(request.Direction ? ForwardDirection : ReverseDirection)));

        var logicalDirection = logicalDirections.Count == 0 ? GetTodo18Localized("ScanDebug_Runtime_MotorLogicalDirectionUnmapped", "unmapped") : string.Join(Environment.NewLine, logicalDirections);
        return GetTodo18LocalizedFormat(
            includeDetails ? "ScanDebug_Runtime_MotorMoveSummary" : "ScanDebug_Runtime_MotorMovePreview",
            includeDetails
                ? "Move estimate: {0}.\nDistance {1}\u00A0mm; estimated steps {2}.\nEstimated duration {3}\u00A0s; logical direction {4}.\nRaw direction {5}; physical direction unknown."
                : "Estimated {1}\u00A0mm · {2} steps · {3}\u00A0s\nLogical direction: {4}",
            roleText,
            FormatMotionDecimal(distanceMm),
            request.Steps,
            FormatMotionDecimal(durationSeconds),
            logicalDirection,
            rawDirection);
    }

    private static string LocalizeGlobalMotorStopResult(ScanOperationResult result)
    {
        var message = result.Message?.Trim() ?? string.Empty;
        if (result.Success && string.Equals(message, "Motor stop commands completed for IDs 0, 1, and 2. Hardware motion state was not verified.", StringComparison.Ordinal))
            return GetTodo18Localized("ScanDebug_Runtime_StatusStopAllMotorsSucceeded", "All motor stop commands were dispatched for Motor1, Motor2, and Motor3. Hardware motion state was not verified; read motion state before resuming motion.");

        if (message.StartsWith("Motor stop commands completed with failures: ", StringComparison.Ordinal))
        {
            var details = message["Motor stop commands completed with failures: ".Length..];
            const string suffix = ". Hardware motion state was not verified.";
            if (details.EndsWith(suffix, StringComparison.Ordinal))
                details = details[..^suffix.Length];
            return GetTodo18LocalizedFormat("ScanDebug_Runtime_StatusStopAllMotorsPartial", "Stop all motors completed with failures: {0}. Hardware motion state was not verified; read motion state before resuming motion.", details);
        }

        if (message.StartsWith("Global motor stop timed out with an unknown outcome. The current command transaction remains quarantined. Unattempted motors: ", StringComparison.Ordinal))
        {
            var details = message["Global motor stop timed out with an unknown outcome. The current command transaction remains quarantined. Unattempted motors: ".Length..];
            const string suffix = ". Hardware motion state was not verified.";
            if (details.EndsWith(suffix, StringComparison.Ordinal))
                details = details[..^suffix.Length];
            return GetTodo18LocalizedFormat("ScanDebug_Runtime_StatusStopAllMotorsQuarantined", "Global motor stop outcome is unknown. The command transaction remains quarantined. Unattempted motors: {0}. Hardware motion state was not verified; read motion state before resuming motion.", details);
        }

        if (string.Equals(message, "No connected scanner session is available for a global motor stop.", StringComparison.Ordinal))
            return GetTodo18LocalizedFormat("ScanDebug_Runtime_StatusStopAllMotorsFailed", "Stop all motors failed: {0}", "ScanDebug_Runtime_ServiceScannerNotConnectedShort".GetLocalized());

        return result.Success
            ? GetTodo18Localized("ScanDebug_Runtime_StatusStopAllMotorsSucceeded", "All motor stop commands were dispatched for Motor1, Motor2, and Motor3. Hardware motion state was not verified; read motion state before resuming motion.")
            : GetTodo18LocalizedFormat("ScanDebug_Runtime_StatusStopAllMotorsFailed", "Stop all motors failed: {0}", ScanRuntimeMessageLocalizer.LocalizeScanDebugStatus(message));
    }

    private static string GetTodo18Localized(string resourceKey, string fallback)
        => resourceKey.GetLocalizedOrFallback(fallback);

    private static string GetTodo18LocalizedFormat(string resourceKey, string fallbackFormat, params object[] args)
        => resourceKey.GetLocalizedFormatOrFallback(fallbackFormat, args);

    private static string FormatMotionDecimal(double value)
        => value.ToString("0.###", CultureInfo.CurrentCulture);

    private static string GetLocalizedDirectionLabel(string direction)
        => string.Equals(direction, ForwardDirection, StringComparison.Ordinal)
            ? "Scan_Runtime_DirectionForward".GetLocalized()
            : "Scan_Runtime_DirectionReverse".GetLocalized();

    private async Task ApplySessionIlluminationTestAsync(SessionIlluminationTestKind kind)
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryBuildSessionIlluminationTestState(kind, out var state, out var error))
        {
            StatusText = error;
            ReportOperationFailure("IlluminationTest", StatusText);
            return;
        }

        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.ApplyIllumination, out var runtimeClaim))
            return;

        await WriteEngineeringIlluminationAsync(state, runtimeClaim, raw: false);
    }

    private async Task WriteEngineeringIlluminationAsync(ScanIlluminationState? state,
        ScanDebugRuntimeOperationClaims.ScanDebugRuntimeOperationLease? runtimeClaim, bool raw)
    {
        var generation = Volatile.Read(ref _calibrationDeviceSessionGeneration);
        var expectedSession = _session;
        if (state is not null && (state.SteadyMask != 0 || state.SyncMask != 0))
        {
            _engineeringIlluminationGeneration = generation;
            HasPendingEngineeringIllumination = true;
        }
        IsApplyingIllumination = true;
        try
        {
            StatusText = "ScanDebug_Runtime_StatusApplyingIllumination".GetLocalized();
            if (raw)
                await EnsureDeviceSettingsInitializedAsync();
            var snapshot = await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, token) =>
                {
                    if (!ReferenceEquals(session, expectedSession) || generation != Volatile.Read(ref _calibrationDeviceSessionGeneration))
                        throw new OperationCanceledException();
                    if (state is null)
                        await _illumination.TurnOffAsync(session, token);
                    else
                        await _illumination.ApplyStateWithSafeTransitionAsync(session, state, token);
                    return await _illumination.GetStateAsync(session, token);
                },
                expectedSession.ConnectionToken);

            if (_isCleanedUp || !ReferenceEquals(_session, expectedSession)
                || generation != Volatile.Read(ref _calibrationDeviceSessionGeneration))
                return;
            ApplyDeviceIlluminationSnapshot(snapshot);
            if (state is null && !IsIlluminationOff(snapshot))
                throw new InvalidOperationException("Engineering_OffUnconfirmed".GetLocalized());
            StatusText = "ScanDebug_Runtime_StatusIlluminationUpdated".GetLocalized();
        }
        catch (OperationCanceledException)
        {
            StatusText = "ScanDebug_Runtime_StatusIlluminationUpdateCanceled".GetLocalized();
        }
        catch (Exception ex)
        {
            StatusText = "ScanDebug_Runtime_StatusIlluminationUpdateFailed".GetLocalizedFormat(ex.Message);
            ReportOperationFailure(raw ? "Illumination" : "IlluminationTest", StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingIllumination = false;
        }
    }

    private bool TryBuildSessionIlluminationTestState(SessionIlluminationTestKind kind, out ScanIlluminationState state, out string error)
    {
        state = new ScanIlluminationState(0, 0, 0, 0, 0, 0, 0, 2, 2, 2, 2);
        if (!int.TryParse(SessionTestLedIndex, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ledNumber)
            || ledNumber < 1
            || ledNumber > ScanDebugConstants.IlluminationChannelCount)
        {
            error = $"{"ScanDebug_SessionTestLedIndexTextBox.Header".GetLocalized()} (1–{ScanDebugConstants.IlluminationChannelCount})";
            return false;
        }

        if (!TryParseLedLevel(SessionTestLedLevel, "ScanDebug_IlluminationLevelHeader".GetLocalized(), out var level, out error)
            || !TryParsePulseClock(SessionTestPulseClock, "ScanDebug_IlluminationPulseClockHeader".GetLocalized(), out var pulseClock, out error))
        {
            return false;
        }

        var levels = new ushort[ScanDebugConstants.IlluminationChannelCount];
        var pulses = Enumerable.Repeat(ScanDebugConstants.IlluminationMinSyncPulseClock, ScanDebugConstants.IlluminationChannelCount).ToArray();
        var ledIndex = ledNumber - 1;
        levels[ledIndex] = level;
        pulses[ledIndex] = pulseClock;
        var bit = (byte)(1 << ledIndex);
        state = new ScanIlluminationState(
            levels[0],
            levels[1],
            levels[2],
            levels[3],
            kind == SessionIlluminationTestKind.Steady ? bit : (byte)0,
            kind == SessionIlluminationTestKind.AcquisitionSync ? bit : (byte)0,
            0,
            pulses[0],
            pulses[1],
            pulses[2],
            pulses[3]);
        var validation = ScanIlluminationValidator.ValidateState(state, "rawIllumination.session");
        if (validation.IsValid)
        {
            error = string.Empty;
            return true;
        }

        error = FormatIlluminationValidation(validation);
        return false;
    }

    private bool TryBuildRawIlluminationState(out ScanIlluminationState state, out string error)
    {
        RawIlluminationValidationIssues = Array.Empty<ScanIlluminationValidationIssue>();
        state = new ScanIlluminationState(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        if (!TryParseRawLedLevel(RawLed1Level, "rawIllumination.led1.level", "ScanDebug_Runtime_FieldLed1Level".GetLocalized(), out var led1Level, out error)
            || !TryParseRawLedLevel(RawLed2Level, "rawIllumination.led2.level", "ScanDebug_Runtime_FieldLed2Level".GetLocalized(), out var led2Level, out error)
            || !TryParseRawLedLevel(RawLed3Level, "rawIllumination.led3.level", "ScanDebug_Runtime_FieldLed3Level".GetLocalized(), out var led3Level, out error)
            || !TryParseRawLedLevel(RawLed4Level, "rawIllumination.led4.level", "ScanDebug_Runtime_FieldLed4Level".GetLocalized(), out var led4Level, out error)
            || !TryParseRawPulseClock(RawLed1PulseClock, "rawIllumination.led1.pulseClock", "ScanDebug_Runtime_FieldLed1PulseClock".GetLocalized(), out var led1PulseClock, out error)
            || !TryParseRawPulseClock(RawLed2PulseClock, "rawIllumination.led2.pulseClock", "ScanDebug_Runtime_FieldLed2PulseClock".GetLocalized(), out var led2PulseClock, out error)
            || !TryParseRawPulseClock(RawLed3PulseClock, "rawIllumination.led3.pulseClock", "ScanDebug_Runtime_FieldLed3PulseClock".GetLocalized(), out var led3PulseClock, out error)
            || !TryParseRawPulseClock(RawLed4PulseClock, "rawIllumination.led4.pulseClock", "ScanDebug_Runtime_FieldLed4PulseClock".GetLocalized(), out var led4PulseClock, out error))
        {
            return false;
        }

        state = new ScanIlluminationState(
            led1Level,
            led2Level,
            led3Level,
            led4Level,
            BuildMask(IsRawLed1SteadyEnabled, IsRawLed2SteadyEnabled, IsRawLed3SteadyEnabled, IsRawLed4SteadyEnabled),
            BuildMask(IsRawLed1SyncEnabled, IsRawLed2SyncEnabled, IsRawLed3SyncEnabled, IsRawLed4SyncEnabled),
            0,
            led1PulseClock,
            led2PulseClock,
            led3PulseClock,
            led4PulseClock);
        var validation = ScanIlluminationValidator.ValidateState(state, "rawIllumination");
        RawIlluminationValidationIssues = validation.Issues;
        if (validation.IsValid)
        {
            error = string.Empty;
            return true;
        }

        error = FormatIlluminationValidation(validation);
        return false;
    }

    private bool TryParseRawLedLevel(string text, string fieldPath, string fieldName, out ushort value, out string error)
    {
        if (TryParseLedLevel(text, fieldName, out value, out var detail))
        {
            error = string.Empty;
            return true;
        }

        error = SetRawIlluminationParseFailure(fieldPath, detail);
        return false;
    }

    private bool TryParseRawPulseClock(string text, string fieldPath, string fieldName, out uint value, out string error)
    {
        if (TryParsePulseClock(text, fieldName, out value, out var detail))
        {
            error = string.Empty;
            return true;
        }

        error = SetRawIlluminationParseFailure(fieldPath, detail);
        return false;
    }

    private string SetRawIlluminationParseFailure(string fieldPath, string detail)
    {
        RawIlluminationValidationIssues = new[]
        {
            new ScanIlluminationValidationIssue(fieldPath, ScanIlluminationValidationCode.InvalidNumericInput)
        };
        return $"{fieldPath}: {detail}";
    }

    private static string FormatIlluminationValidation(ScanIlluminationValidationResult validation)
    {
        var first = validation.Issues[0];
        if (first.Code == ScanIlluminationValidationCode.SteadySyncOverlap)
            return "ScanDebug_Runtime_ErrorSteadySyncOverlap".GetLocalized();
        if (first.Code == ScanIlluminationValidationCode.SyncPulseClockBelowMinimum)
        {
            var led = first.FieldPath.Split('.')[^2].ToUpperInvariant();
            var pulseClock = "ScanDebug_IlluminationPulseClockHeader".GetLocalized();
            return "ScanDebug_Runtime_ErrorSyncPulseMinimum".GetLocalizedFormat(
                $"{led} {pulseClock}", ScanDebugConstants.IlluminationMinSyncPulseClock);
        }
        return $"{first.FieldPath}: {first.Code}";
    }

    private bool TryBuildIlluminationRequest(out IlluminationRequest request, out string error, bool clearUnusedInputs = true)
    {
        request = new IlluminationRequest(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        if (clearUnusedInputs)
            ClearUnusedIlluminationInputs(GetEffectiveDeviceChannelRoles());

        if (!TryParseLedLevel(Led1Level, "ScanDebug_Runtime_FieldLed1Level".GetLocalized(), out var led1Level, out error)
            || !TryParseLedLevel(Led2Level, "ScanDebug_Runtime_FieldLed2Level".GetLocalized(), out var led2Level, out error)
            || !TryParseLedLevel(Led3Level, "ScanDebug_Runtime_FieldLed3Level".GetLocalized(), out var led3Level, out error)
            || !TryParseLedLevel(Led4Level, "ScanDebug_Runtime_FieldLed4Level".GetLocalized(), out var led4Level, out error)
            || !TryParsePulseClock(Led1PulseClock, "ScanDebug_Runtime_FieldLed1PulseClock".GetLocalized(), out var led1PulseClock, out error)
            || !TryParsePulseClock(Led2PulseClock, "ScanDebug_Runtime_FieldLed2PulseClock".GetLocalized(), out var led2PulseClock, out error)
            || !TryParsePulseClock(Led3PulseClock, "ScanDebug_Runtime_FieldLed3PulseClock".GetLocalized(), out var led3PulseClock, out error)
            || !TryParsePulseClock(Led4PulseClock, "ScanDebug_Runtime_FieldLed4PulseClock".GetLocalized(), out var led4PulseClock, out error))
        {
            return false;
        }

        var steadyMask = BuildMask(IsLed1SteadyEnabled, IsLed2SteadyEnabled, IsLed3SteadyEnabled, IsLed4SteadyEnabled);
        var syncMask = BuildMask(IsLed1SyncEnabled, IsLed2SyncEnabled, IsLed3SyncEnabled, IsLed4SyncEnabled);

        if ((steadyMask & syncMask) != 0)
        {
            error = "ScanDebug_Runtime_ErrorSteadySyncOverlap".GetLocalized();
            return false;
        }

        if (!ValidateSyncPulse(syncMask, 0x01, led1PulseClock, "ScanDebug_Runtime_FieldLed1PulseClock".GetLocalized(), out error)
            || !ValidateSyncPulse(syncMask, 0x02, led2PulseClock, "ScanDebug_Runtime_FieldLed2PulseClock".GetLocalized(), out error)
            || !ValidateSyncPulse(syncMask, 0x04, led3PulseClock, "ScanDebug_Runtime_FieldLed3PulseClock".GetLocalized(), out error)
            || !ValidateSyncPulse(syncMask, 0x08, led4PulseClock, "ScanDebug_Runtime_FieldLed4PulseClock".GetLocalized(), out error))
        {
            return false;
        }

        request = new IlluminationRequest(
            led1Level,
            led2Level,
            led3Level,
            led4Level,
            steadyMask,
            syncMask,
            led1PulseClock,
            led2PulseClock,
            led3PulseClock,
            led4PulseClock);
        error = string.Empty;
        return true;
    }

    private async Task SetMotorEnabledCoreAsync(string? motorDisplayId, bool enabled)
    {
        if (!IsConnected)
        {
            StatusText = "ScanDebug_Runtime_StatusScannerNotConnected".GetLocalized();
            return;
        }

        if (!TryParseMotorTarget(motorDisplayId, out var motorId, out var motorName, out var error))
        {
            StatusText = error;
            return;
        }

        var command = enabled
            ? ScanDebugRuntimeCommandKind.EnableMotor
            : ScanDebugRuntimeCommandKind.DisableMotor;
        var producer = _motionRuntimeState.CaptureProducer();
        if (!TryClaimRuntimeOperation(command, out var runtimeClaim))
            return;

        IsApplyingMotion = true;
        try
        {
            if (!_motionRuntimeState.IsCurrent(producer))
                return;
            StatusText = enabled ? "ScanDebug_Runtime_StatusMotorEnabling".GetLocalizedFormat(motorName) : "ScanDebug_Runtime_StatusMotorDisabling".GetLocalizedFormat(motorName);
            await _sessionCoordinator.UseConnectedSessionAsync(
                async (session, token) =>
                {
                    if (enabled)
                        producer.CancellationToken.ThrowIfCancellationRequested();
                    await session.SetMotorEnabledAsync(motorId, enabled, token);
                    return true;
                },
                enabled ? producer.CancellationToken : CancellationToken.None);
            await LoadMotionStateAsync(_session.ConnectionToken);
            StatusText = enabled ? "ScanDebug_Runtime_StatusMotorEnabled".GetLocalizedFormat(motorName) : "ScanDebug_Runtime_StatusMotorDisabled".GetLocalizedFormat(motorName);
        }
        catch (OperationCanceledException)
        {
            MarkMotionStateReadRequired();
            StatusText = enabled ? "ScanDebug_Runtime_StatusMotorEnableCanceled".GetLocalizedFormat(motorName) : "ScanDebug_Runtime_StatusMotorDisableCanceled".GetLocalizedFormat(motorName);
        }
        catch (Exception ex)
        {
            MarkMotionStateReadRequired();
            StatusText = enabled ? "ScanDebug_Runtime_StatusMotorEnableFailed".GetLocalizedFormat(motorName, ex.Message) : "ScanDebug_Runtime_StatusMotorDisableFailed".GetLocalizedFormat(motorName, ex.Message);
            ReportOperationFailure(motorName, StatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            IsApplyingMotion = false;
        }
    }

    private bool TryParseMotorTarget(string? motorDisplayId, out byte motorId, out string motorName, out string error)
    {
        motorId = 0;
        motorName = string.Empty;

        if (!int.TryParse(motorDisplayId, out var displayIndex) || displayIndex < 1 || displayIndex > ScanDebugConstants.MotionMotorCount)
        {
            error = "ScanDebug_Runtime_ErrorMotorSelectionRange".GetLocalizedFormat(ScanDebugConstants.MotionMotorCount);
            return false;
        }

        motorId = (byte)(displayIndex - 1);
        motorName = $"Motor{displayIndex}";
        error = string.Empty;
        return true;
    }

    private bool TryBuildMotorMoveRequest(byte motorId, out MotorMoveRequest request, out string error)
    {
        request = new MotorMoveRequest(false, 0, 0);

        var (directionText, moveValueText, moveUnitText, speedValueText, speedUnitText) = GetMotorMoveInputs(motorId);
        var direction = string.Equals(directionText, MotorDirectionLabels[1], StringComparison.Ordinal);

        if (!TryBuildMotorMoveSteps(motorId, moveValueText, moveUnitText, out var steps, out error)
            || !TryBuildMotorIntervalFromInputs(motorId, speedValueText, speedUnitText, out var intervalNs, out error))
        {
            return false;
        }

        request = new MotorMoveRequest(direction, steps, intervalNs);
        error = string.Empty;
        return true;
    }

    private (string DirectionText, string MoveValueText, string MoveUnitText, string SpeedValueText, string SpeedUnitText) GetMotorMoveInputs(byte motorId)
        => motorId switch
        {
            0 => (Motor1MoveDirection, Motor1MoveValue, Motor1MoveUnit, Motor1SpeedValue, Motor1SpeedUnit),
            1 => (Motor2MoveDirection, Motor2MoveValue, Motor2MoveUnit, Motor2SpeedValue, Motor2SpeedUnit),
            2 => (Motor3MoveDirection, Motor3MoveValue, Motor3MoveUnit, Motor3SpeedValue, Motor3SpeedUnit),
            _ => throw new ArgumentOutOfRangeException(nameof(motorId))
        };

    private void ConvertMotorMoveUnit(byte motorId, string? oldUnit, string newUnit)
    {
        if (_motionInputBindingInitializationDepth > 0 || oldUnit is null)
            return;

        // Convert the actual step count. Never reinterpret an invalid number in another unit.
        var text = string.Empty;
        if (TryBuildMotorMoveSteps(motorId, GetMotorMoveInputs(motorId).MoveValueText, oldUnit, out var steps, out _))
        {
            var mechanics = _deviceSettings.Settings.GetMotorSettings(motorId);
            text = newUnit switch
            {
                MotorUnitSteps => steps.ToString(CultureInfo.InvariantCulture),
                MotorUnitMillimeters => ScanTimingMath.ConvertMotorStepsToMillimeters(steps, mechanics).ToString("G15", CultureInfo.InvariantCulture),
                MotorUnitMicrometers => ScanTimingMath.ConvertMotorStepsToMicrometers(steps, mechanics).ToString("G15", CultureInfo.InvariantCulture),
                _ => string.Empty
            };
            if (!TryBuildMotorMoveSteps(motorId, text, newUnit, out var roundTrip, out _) || roundTrip != steps)
                text = string.Empty;
        }

        switch (motorId)
        {
            case 0: Motor1MoveValue = text; break;
            case 1: Motor2MoveValue = text; break;
            case 2: Motor3MoveValue = text; break;
        }
        UpdateMotorSemanticProjection();
    }

    private void ConvertMotorSpeedUnit(byte motorId, string? oldUnit, string newUnit)
    {
        if (_isApplyingDerivedMotorSpeed || _motionInputBindingInitializationDepth > 0 || oldUnit is null)
            return;

        // Parsing a rounded speed back through Ceiling can drift by one or more ns per edit.
        // Keep the exact interval until a new speed is typed, just as when loading a plan.
        if (MotorUnitLabels.Contains(newUnit)
            && TryBuildMotorIntervalFromInputs(motorId, GetMotorMoveInputs(motorId).SpeedValueText, oldUnit, out var intervalNs, out _))
        {
            ApplyMotorSpeedFromIntervalNs(motorId, intervalNs, newUnit);
            return;
        }

        switch (motorId)
        {
            case 0: Motor1SpeedValue = string.Empty; break;
            case 1: Motor2SpeedValue = string.Empty; break;
            case 2: Motor3SpeedValue = string.Empty; break;
        }
        UpdateMotorSemanticProjection();
    }

    private bool TryBuildMotorMoveSteps(byte motorId, string moveValueText, string moveUnitText, out uint steps, out string error)
    {
        steps = 0;
        var unit = NormalizeMotorUnit(moveUnitText);
        var displayMotorId = motorId + 1;

        if (unit == MotorUnitSteps)
        {
            if (!uint.TryParse(moveValueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out steps) || steps == 0)
            {
                error = "ScanDebug_Runtime_ErrorMotorStepsPositive".GetLocalizedFormat(displayMotorId);
                return false;
            }

            error = string.Empty;
            return true;
        }

        if (unit is null || !double.TryParse(moveValueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var distanceValue) || !double.IsFinite(distanceValue) || distanceValue <= 0.0)
        {
            error = "ScanDebug_Runtime_ErrorMotorMoveValuePositive".GetLocalizedFormat(displayMotorId, unit ?? string.Empty);
            return false;
        }

        var distanceMm = unit == MotorUnitMicrometers ? distanceValue / 1000.0 : distanceValue;
        if (!ScanTimingMath.TryConvertMillimetersToMotorSteps(distanceMm, _deviceSettings.Settings.GetMotorSettings(motorId), out steps))
        {
            error = "ScanDebug_Runtime_ErrorMotorMoveDistanceTooSmall".GetLocalizedFormat(displayMotorId, unit);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private bool TryBuildMotorIntervalFromInputs(byte motorId, string speedValueText, string speedUnitText, out uint intervalNs, out string error)
    {
        if (NormalizeMotorUnit(speedUnitText) is not null && TryGetDerivedMotorIntervalNs(motorId, out intervalNs))
        {
            error = string.Empty;
            return true;
        }
        return TryParseMotorSpeedInterval(motorId, speedValueText, speedUnitText, out intervalNs, out error);
    }

    private bool TryParseMotorSpeedInterval(byte motorId, string speedValueText, string speedUnitText, out uint intervalNs, out string error)
    {
        intervalNs = 0;
        var unit = NormalizeMotorUnit(speedUnitText);
        var displayMotorId = motorId + 1;
        if (unit is null || !double.TryParse(speedValueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var speedValue) || !double.IsFinite(speedValue) || speedValue <= 0.0)
        {
            error = "ScanDebug_Runtime_ErrorMotorSpeedValuePositive".GetLocalizedFormat(displayMotorId, unit ?? string.Empty);
            return false;
        }

        if (unit == MotorUnitSteps)
        {
            var computed = Math.Ceiling(1_000_000_000.0 / speedValue);
            if (!double.IsFinite(computed) || computed < ScanDebugConstants.MotionMinIntervalNs || computed > uint.MaxValue)
            {
                error = "ScanDebug_Runtime_ErrorMotorSpeedTooHigh".GetLocalizedFormat(displayMotorId, ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
                return false;
            }

            intervalNs = (uint)computed;
            error = string.Empty;
            return true;
        }

        var speedMmPerSecond = unit == MotorUnitMicrometers ? speedValue / 1000.0 : speedValue;
        if (!ScanTimingMath.TryConvertMillimetersPerSecondToMotorIntervalNs(speedMmPerSecond, _deviceSettings.Settings.GetMotorSettings(motorId), ScanDebugConstants.MotionMinIntervalNs, out intervalNs))
        {
            error = "ScanDebug_Runtime_ErrorMotorSpeedTooHigh".GetLocalizedFormat(displayMotorId, ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static string? NormalizeMotorUnit(string? unitText)
        => unitText?.Trim().ToLowerInvariant() switch
        {
            MotorUnitMicrometers => MotorUnitMicrometers,
            MotorUnitMillimeters => MotorUnitMillimeters,
            MotorUnitSteps => MotorUnitSteps,
            _ => null
        };

    private static string FormatMotorSpeedStepsPerSecond(uint intervalNs)
        => ScanTimingMath.ConvertMotorIntervalToStepsPerSecond(intervalNs).ToString("0.###", CultureInfo.InvariantCulture);

    private static string FormatMotorIntervalInput(uint intervalNs)
        => ScanMotorIntervalText.TryFormatMicroseconds(intervalNs, out var intervalUs) ? intervalUs : string.Empty;

    private async Task EnsureDeviceSettingsInitializedAsync()
    {
        await _deviceSettingsInitializationTask;
        ApplyInitializedDeviceSettingsProjection();
        RefreshActiveIlluminationChannels();
    }

    private async Task InitializeDeviceSettingsProjectionAsync()
    {
        await _deviceSettingsInitializationTask;
        _dispatcher.TryEnqueue(() =>
        {
            ApplyInitializedDeviceSettingsProjection();
            RefreshActiveIlluminationChannels();
        });
    }

    private void ApplyInitializedDeviceSettingsProjection()
    {
        if (_hasAppliedDeviceSettingsFocusMapping)
            return;

        _hasAppliedDeviceSettingsFocusMapping = true;
        var settings = _deviceSettings.Settings.Normalize();
        if (TryGetValidatedFocusMotorMapping(settings, out var mapping, out var error))
        {
            ApplyFocusMappingInputs(mapping);
            SetFocusMappingStatus("ScanDebug_Runtime_FocusMappingReadyStatus".GetLocalized());
            RefreshAutofocusBounds();
        }
        else
        {
            SetFocusMappingValidation(error);
        }

        NotifyAutofocusAvailabilityChanged();
        OnPropertyChanged(nameof(CanSaveFocusMappingAction));
        OnPropertyChanged(nameof(CanTestFocusMappingAction));
        ApplyDeviceTransportDefault(settings);
        UpdateMotorSemanticProjection();
    }

    private string[] GetEffectiveDeviceChannelRoles()
        => _deviceSettings.Settings.Normalize().ChannelRoles.ToArray();

    private static bool UsesDeviceDefaults(ScanFilmProfileDraft draft)
        => string.IsNullOrWhiteSpace(draft.ProfileName)
            && draft.SavedAtUtc == DateTimeOffset.UnixEpoch
            && draft.ScanRecipeSettings is null
            && (draft.AcquisitionSettings is null || draft.AcquisitionSettings == ScanFilmAcquisitionSettings.CreateDefault());

    private ScanFilmAcquisitionSettings CreateDeviceDefaultAcquisitionSettings()
    {
        var settings = _deviceSettings.Settings.Normalize();
        return ScanFilmAcquisitionSettings.CreateDefault() with
        {
            ScanMotorId = settings.DefaultScanMotorId!.Value,
            Led1ChannelColor = settings.Channel1Role,
            Led2ChannelColor = settings.Channel2Role,
            Led3ChannelColor = settings.Channel3Role,
            Led4ChannelColor = settings.Channel4Role,
            WhiteChannelSettings = !settings.ChannelRoles.Contains("White", StringComparer.OrdinalIgnoreCase)
                && new[] { "Red", "Green", "Blue" }.All(role => settings.ChannelRoles.Count(candidate => string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase)) == 1)
                ? new WhiteChannelSettings(WhiteLightSource.RgbComposite) : null,
            AcquisitionChannelAssignment = new ScanChannelAssignment(settings.Channel1Role, settings.Channel2Role,
                settings.Channel3Role, settings.Channel4Role, false, false, false, false)
        };
    }

    private void ApplyDeviceTransportDefault(ScanDeviceSettings settings)
    {
        if (settings.DefaultScanMotorId is not { } motorId || motorId >= MotorOptions.Count)
            return;

        var hadEditorChanges = HasFilmProfileEditorInputChanges();
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            var motorChanged = SelectedScanMotor != MotorOptions[motorId];
            SelectedScanMotor = MotorOptions[motorId];
            if (motorChanged && ScanMotorIntervalText.TryParseMicroseconds(MotorIntervalUs, out var intervalNs)
                && intervalNs >= ScanDebugConstants.MotionMinIntervalNs)
                ApplyMotorSpeedFromIntervalNs(motorId, intervalNs);
        }
        finally
        {
            _isSynchronizingFilmProfileWorkspace = wasSynchronizing;
        }

        if (!hadEditorChanges)
            AcceptFilmProfileEditorInputBaseline();
    }

    internal string GetBoundLedName(string channelRole)
    {
        if (string.Equals(channelRole, "White", StringComparison.OrdinalIgnoreCase))
            return SelectedWhiteLightSource == WhiteLightSource.RgbComposite
                ? $"{GetWhiteSourceName(SelectedWhiteLightSource)} · {GetPhysicalLedName("Red")} + {GetPhysicalLedName("Green")} + {GetPhysicalLedName("Blue")}"
                : $"{GetWhiteSourceName(SelectedWhiteLightSource)} · {GetPhysicalLedName("White")}";
        var roles = GetEffectiveDeviceChannelRoles();
        for (var index = 0; index < roles.Length; index++)
        {
            if (string.Equals(roles[index], channelRole, StringComparison.OrdinalIgnoreCase))
                return $"LED{index + 1}";
        }

        return "ScanDebug_ChannelLedBindingUnassigned".GetLocalized();
    }

    internal string GetIlluminationLevelInput(int ledIndex)
        => ledIndex switch
        {
            0 => Led1Level,
            1 => Led2Level,
            2 => Led3Level,
            3 => Led4Level,
            _ => throw new ArgumentOutOfRangeException(nameof(ledIndex))
        };

    internal bool SetIlluminationLevelInput(int ledIndex, string value)
    {
        if (string.Equals(GetIlluminationLevelInput(ledIndex), value, StringComparison.Ordinal))
            return false;

        switch (ledIndex)
        {
            case 0:
                Led1Level = value;
                break;
            case 1:
                Led2Level = value;
                break;
            case 2:
                Led3Level = value;
                break;
            case 3:
                Led4Level = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(ledIndex));
        }

        NotifyCurrentCalibrationIlluminationInputChanged(ledIndex);
        return true;
    }

    internal string GetIlluminationPulseClockInput(int ledIndex)
        => ledIndex switch
        {
            0 => Led1PulseClock,
            1 => Led2PulseClock,
            2 => Led3PulseClock,
            3 => Led4PulseClock,
            _ => throw new ArgumentOutOfRangeException(nameof(ledIndex))
        };

    internal bool SetIlluminationPulseClockInput(int ledIndex, string value)
    {
        if (string.Equals(GetIlluminationPulseClockInput(ledIndex), value, StringComparison.Ordinal))
            return false;

        switch (ledIndex)
        {
            case 0:
                Led1PulseClock = value;
                break;
            case 1:
                Led2PulseClock = value;
                break;
            case 2:
                Led3PulseClock = value;
                break;
            case 3:
                Led4PulseClock = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(ledIndex));
        }

        NotifyCurrentCalibrationIlluminationInputChanged(ledIndex);
        return true;
    }

    internal bool GetIlluminationSteadyInput(int ledIndex)
        => ledIndex switch
        {
            0 => IsLed1SteadyEnabled,
            1 => IsLed2SteadyEnabled,
            2 => IsLed3SteadyEnabled,
            3 => IsLed4SteadyEnabled,
            _ => throw new ArgumentOutOfRangeException(nameof(ledIndex))
        };

    internal bool SetIlluminationSteadyInput(int ledIndex, bool value)
    {
        if (GetIlluminationSteadyInput(ledIndex) == value)
            return false;

        switch (ledIndex)
        {
            case 0:
                IsLed1SteadyEnabled = value;
                break;
            case 1:
                IsLed2SteadyEnabled = value;
                break;
            case 2:
                IsLed3SteadyEnabled = value;
                break;
            case 3:
                IsLed4SteadyEnabled = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(ledIndex));
        }

        if (value)
            SetIlluminationSyncInput(ledIndex, false);

        NotifyCurrentCalibrationIlluminationInputChanged(ledIndex);
        return true;
    }

    internal bool GetIlluminationSyncInput(int ledIndex)
        => ledIndex switch
        {
            0 => IsLed1SyncEnabled,
            1 => IsLed2SyncEnabled,
            2 => IsLed3SyncEnabled,
            3 => IsLed4SyncEnabled,
            _ => throw new ArgumentOutOfRangeException(nameof(ledIndex))
        };

    internal bool SetIlluminationSyncInput(int ledIndex, bool value)
    {
        if (GetIlluminationSyncInput(ledIndex) == value)
            return false;

        switch (ledIndex)
        {
            case 0:
                IsLed1SyncEnabled = value;
                break;
            case 1:
                IsLed2SyncEnabled = value;
                break;
            case 2:
                IsLed3SyncEnabled = value;
                break;
            case 3:
                IsLed4SyncEnabled = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(ledIndex));
        }

        if (value)
            SetIlluminationSteadyInput(ledIndex, false);

        NotifyCurrentCalibrationIlluminationInputChanged(ledIndex);
        return true;
    }

    internal string GetIlluminationWorkModeInput(int ledIndex)
    {
        if (GetIlluminationSyncInput(ledIndex))
            return GetIlluminationWorkModeDisplayName(IlluminationWorkModeSync);
        if (GetIlluminationSteadyInput(ledIndex))
            return GetIlluminationWorkModeDisplayName(IlluminationWorkModeSteady);
        return GetIlluminationWorkModeDisplayName(IlluminationWorkModeOff);
    }

    internal bool SetIlluminationWorkModeInput(int ledIndex, string value)
    {
        var mode = ParseIlluminationWorkModeDisplayName(value);
        var steady = mode == IlluminationWorkModeSteady;
        var sync = mode == IlluminationWorkModeSync;
        var changed = false;
        changed |= SetIlluminationSteadyInput(ledIndex, steady);
        changed |= SetIlluminationSyncInput(ledIndex, sync);
        return changed;
    }

    private static string GetIlluminationWorkModeDisplayName(string mode)
        => mode switch
        {
            IlluminationWorkModeSteady => "ScanDebug_IlluminationWorkModeSteady".GetLocalized(),
            IlluminationWorkModeSync => "ScanDebug_IlluminationWorkModeSync".GetLocalized(),
            _ => "ScanDebug_IlluminationWorkModeOff".GetLocalized()
        };

    private static string ParseIlluminationWorkModeDisplayName(string value)
    {
        if (string.Equals(value, "ScanDebug_IlluminationWorkModeSteady".GetLocalized(), StringComparison.Ordinal))
            return IlluminationWorkModeSteady;
        if (string.Equals(value, "ScanDebug_IlluminationWorkModeSync".GetLocalized(), StringComparison.Ordinal))
            return IlluminationWorkModeSync;
        return IlluminationWorkModeOff;
    }

    private void RefreshActiveIlluminationChannels()
    {
        var roles = GetEffectiveDeviceChannelRoles();
        ClearUnusedIlluminationInputs(roles);
        RefreshAcquisitionChannels(roles);

        for (var index = ActiveIlluminationChannels.Count - 1; index >= 0; index--)
        {
            if (IsActiveIlluminationRole(roles[ActiveIlluminationChannels[index].LedIndex]))
                continue;

            ActiveIlluminationChannels.RemoveAt(index);
        }

        for (var index = 0; index < ScanDebugConstants.IlluminationChannelCount; index++)
        {
            var role = roles[index];
            if (!IsActiveIlluminationRole(role))
                continue;

            var existing = ActiveIlluminationChannels.FirstOrDefault(channel => channel.LedIndex == index);
            if (existing is null)
            {
                ActiveIlluminationChannels.Add(new ScanDebugIlluminationChannelViewModel(this, index, role));
                continue;
            }

            existing.UpdateRole(role);
        }

        var orderedChannels = ActiveIlluminationChannels.OrderBy(channel => channel.LedIndex).ToArray();
        for (var index = 0; index < orderedChannels.Length; index++)
        {
            if (!ReferenceEquals(ActiveIlluminationChannels[index], orderedChannels[index]))
                ActiveIlluminationChannels.Move(ActiveIlluminationChannels.IndexOf(orderedChannels[index]), index);
        }

        RefreshActiveIlluminationChannelBindings();
        RefreshCalibrationChannelItems();
        NotifyCurrentCalibrationIlluminationChannelChanged();
        OnPropertyChanged(nameof(CanReverseCurrentChannel));
    }

    private void NotifyCurrentCalibrationIlluminationChannelChanged()
    {
        RefreshWhiteChannelEditors();
        OnPropertyChanged(nameof(CurrentCalibrationIlluminationChannel));
        OnPropertyChanged(nameof(HasCurrentCalibrationIlluminationChannel));
        OnPropertyChanged(nameof(CurrentCalibrationChannelReversed));
        NotifyCurrentCalibrationIlluminationInputsChanged();
    }

    private void NotifyCurrentCalibrationChannelReversedChanged(int ledIndex)
    {
        if (CurrentCalibrationIlluminationChannel?.LedIndex == ledIndex)
            OnPropertyChanged(nameof(CurrentCalibrationChannelReversed));
    }

    private void NotifyCurrentCalibrationIlluminationInputChanged(int ledIndex)
    {
        if (CurrentCalibrationIlluminationChannel?.LedIndex == ledIndex)
            NotifyCurrentCalibrationIlluminationInputsChanged();

        SynchronizeFilmProfileDraftFromInputs();
    }

    private void NotifyCurrentCalibrationIlluminationInputsChanged()
    {
        OnPropertyChanged(nameof(CurrentCalibrationIlluminationLevel));
        OnPropertyChanged(nameof(CurrentCalibrationIlluminationPulseClock));
        OnPropertyChanged(nameof(CurrentCalibrationIlluminationWorkMode));
    }

    private void RefreshAcquisitionChannels(IReadOnlyList<string> roles, IReadOnlySet<string>? selectedRoleOverride = null)
    {
        roles = roles.Take(4).Concat(!roles.Take(4).Contains("White", StringComparer.OrdinalIgnoreCase)
            && (IsWhiteSourceAvailable(WhiteLightSource.RgbComposite) || _whiteChannelSettings?.ActiveSettings?.Profile is not null)
                ? new[] { "White" } : Array.Empty<string>()).ToArray();
        var selectedRoles = selectedRoleOverride ?? AcquisitionChannels
            .Where(channel => channel.IsSelected)
            .Select(channel => channel.Role)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hadExistingChannels = AcquisitionChannels.Count > 0;
        var oldPhysicalChannels = AcquisitionChannels.Where(channel => channel.LedIndex < 4).ToArray();
        var mappingChanged = hadExistingChannels
            && (oldPhysicalChannels.Length != roles.Take(4).Count(IsActiveIlluminationRole)
                || oldPhysicalChannels.Any(channel => !string.Equals(channel.Role, roles[channel.LedIndex], StringComparison.OrdinalIgnoreCase)));
        if (mappingChanged)
        {
            foreach (var channel in oldPhysicalChannels)
                _acquisitionRoleReversedInputs[channel.Role] = channel.LedIndex switch
                {
                    0 => IsChannel1Reversed,
                    1 => IsChannel2Reversed,
                    2 => IsChannel3Reversed,
                    _ => IsChannel4Reversed
                };
            if (!oldPhysicalChannels.Any(channel => string.Equals(channel.Role, "White", StringComparison.OrdinalIgnoreCase)))
                _acquisitionRoleReversedInputs["White"] = _isVirtualWhiteChannelReversed;
        }

        for (var index = AcquisitionChannels.Count - 1; index >= 0; index--)
        {
            if (AcquisitionChannels[index].LedIndex < roles.Count && IsActiveIlluminationRole(roles[AcquisitionChannels[index].LedIndex]))
                continue;

            AcquisitionChannels.RemoveAt(index);
        }

        for (var index = 0; index < roles.Count; index++)
        {
            var role = roles[index];
            if (!IsActiveIlluminationRole(role))
                continue;

            var existing = AcquisitionChannels.FirstOrDefault(channel => channel.LedIndex == index);
            var isSelected = (selectedRoleOverride is null && !hadExistingChannels && index < 4) || selectedRoles.Contains(role);
            if (existing is null)
            {
                AcquisitionChannels.Add(new ScanDebugAcquisitionChannelViewModel(this, index, role, isSelected));
                continue;
            }

            existing.UpdateRole(role);
            existing.SetSelectedFromOwner(isSelected);
            existing.RefreshStatus();
        }

        // Keep requested roles visible when their physical mapping disappears.
        // These UI-only rows never become hardware pass indexes.
        var missingRoles = selectedRoles.Where(IsActiveIlluminationRole)
            .Where(role => !roles.Contains(role, StringComparer.OrdinalIgnoreCase))
            .OrderBy(role => role, StringComparer.OrdinalIgnoreCase).ToArray();
        for (var index = 0; index < missingRoles.Length; index++)
            AcquisitionChannels.Add(new ScanDebugAcquisitionChannelViewModel(this, 5 + index, missingRoles[index], true));

        if (mappingChanged)
        {
            var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
            _isSynchronizingFilmProfileWorkspace = true;
            try
            {
                IsChannel1Reversed = _acquisitionRoleReversedInputs.GetValueOrDefault(roles[0]);
                IsChannel2Reversed = _acquisitionRoleReversedInputs.GetValueOrDefault(roles[1]);
                IsChannel3Reversed = _acquisitionRoleReversedInputs.GetValueOrDefault(roles[2]);
                IsChannel4Reversed = _acquisitionRoleReversedInputs.GetValueOrDefault(roles[3]);
                _isVirtualWhiteChannelReversed = _acquisitionRoleReversedInputs.GetValueOrDefault("White");
                OnPropertyChanged(nameof(CurrentCalibrationChannelReversed));
            }
            finally { _isSynchronizingFilmProfileWorkspace = wasSynchronizing; }
        }

        var orderedChannels = AcquisitionChannels.OrderBy(channel => channel.LedIndex).ToArray();
        for (var index = 0; index < orderedChannels.Length; index++)
        {
            if (!ReferenceEquals(AcquisitionChannels[index], orderedChannels[index]))
                AcquisitionChannels.Move(AcquisitionChannels.IndexOf(orderedChannels[index]), index);
        }

        OnPropertyChanged(nameof(AcquisitionChannelsInDisplayOrder));
        NotifyAcquisitionPlanChanged();
        OnPropertyChanged(nameof(CanSaveFilmProfileFile));
        OnPropertyChanged(nameof(CanSaveFilmProfileForScan));
        OnPropertyChanged(nameof(FilmProfileSaveHintText));
    }

    internal void SetAcquisitionChannelSelection(ScanDebugAcquisitionChannelViewModel channel, bool isSelected)
    {
        NotifyAcquisitionPlanChanged();
        SynchronizeFilmProfileDraftFromInputs();
    }

    internal string GetAcquisitionChannelCalibrationStatusText(string role)
        => _filmProfileWorkspace.Snapshot.CurrentDraft.ChannelProfiles.ContainsKey(role)
            ? "ScanDebug_ProfileChannelOverviewCalibrationConfigured".GetLocalizedOrFallback("Channel parameters configured")
            : TryGetSavedCalibrationProfile(role, out _)
            ? "ScanDebug_ProfileChannelOverviewCalibrationSaved".GetLocalized()
            : "ScanDebug_ProfileChannelOverviewCalibrationMissing".GetLocalized();

    internal void RequestCalibrationForAcquisitionChannel(string role)
    {
        SelectedCalibrationChannel = role;
        CalibrationSectionRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool HasSelectedAcquisitionChannels(bool useTrialCapture = true)
        => CaptureChannelRoles(useTrialCapture).Any();

    private bool HasMissingAcquisitionChannelMapping(bool useTrialCapture = true)
        => useTrialCapture && _trialCaptureContext is { } trial
            ? !trial.SkipIllumination && trial.Roles.Any(role => !IsTrialRoleMapped(role))
            : CaptureChannels(useTrialCapture).Any(channel => (channel.LedIndex >= 5 || string.Equals(channel.Role, "White", StringComparison.OrdinalIgnoreCase)
                && !IsWhiteSourceAvailable(SelectedWhiteLightSource)));

    private string GetMissingAcquisitionChannelMappingText()
    {
        var channel = CaptureChannels().FirstOrDefault(channel => (channel.LedIndex >= 5 || string.Equals(channel.Role, "White", StringComparison.OrdinalIgnoreCase)
                && !IsWhiteSourceAvailable(SelectedWhiteLightSource)));
        if (channel is null) return _trialCaptureContext is null ? string.Empty
            : "Prototype_TrialMappingRequired".GetLocalizedOrFallback("Configure an LED mapping for every trial channel.");
        if (string.Equals(channel.Role, "White", StringComparison.OrdinalIgnoreCase))
            return WhiteSourceAvailabilityText;
        return "Scan_Runtime_ChannelMappingRequired".GetLocalizedFormatOrFallback(
            "Configure exactly one {0} LED mapping for the selected capture channel.", GetCalibrationChannelDisplayName(channel.Role));
    }

    private int GetSelectedAcquisitionChannelCount()
        => CaptureChannelRoles().Count();

    private bool ShouldUseDebugWorkflowScan()
        => _trialCaptureContext is not null || IsScanMotorTransportEnabled || GetSelectedAcquisitionChannelCount() > 1;

    private bool IsCaptureModeCompatibleWithSelection()
        => EffectiveCaptureMode != ScanDebugCaptureMode.Continuous || GetSelectedAcquisitionChannelCount() == 1;

    private string BuildCaptureModeUnavailableReason()
        => EffectiveCaptureMode == ScanDebugCaptureMode.Continuous && GetSelectedAcquisitionChannelCount() != 1
            ? "ScanDebug_Runtime_ErrorContinuousRequiresSingleChannel".GetLocalized()
            : string.Empty;

    private void RefreshAcquisitionChannelEditability()
    {
        foreach (var channel in AcquisitionChannels)
            channel.RefreshSelectionEditability();
    }

    private string? GetSingleSelectedAcquisitionChannelRole()
    {
        var selected = CaptureChannelRoles().Take(2).ToArray();
        return selected.Length == 1 ? selected[0] : null;
    }

    private ScanDebugAcquisitionChannelViewModel[] GetSelectedAcquisitionChannelsForSummary()
    {
        return AcquisitionChannels
            .Where(channel => channel.IsSelected)
            .OrderBy(channel => channel.LedIndex)
            .ToArray();
    }

    private void RefreshActiveIlluminationChannelBindings()
    {
        foreach (var channel in ActiveIlluminationChannels)
        {
            channel.RefreshInputBindings();
        }
    }

    private void ClearUnusedIlluminationInputs(IReadOnlyList<string> roles)
    {
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            for (var index = 0; index < ScanDebugConstants.IlluminationChannelCount; index++)
            {
                if (IsActiveIlluminationRole(roles[index]))
                    continue;

                SetIlluminationLevelInput(index, "0");
                SetIlluminationPulseClockInput(index, ScanDebugConstants.IlluminationMinSyncPulseClock.ToString(CultureInfo.InvariantCulture));
                SetIlluminationSteadyInput(index, false);
                SetIlluminationSyncInput(index, false);
            }
        }
        finally
        {
            _isSynchronizingFilmProfileWorkspace = wasSynchronizing;
        }
    }

    private static bool IsActiveIlluminationRole(string role)
        => !string.Equals(role, "Unused", StringComparison.OrdinalIgnoreCase);

    public IDisposable BeginMotionInputBindingInitialization()
        => new MotionInputBindingInitializationScope(this);

    private sealed class MotionInputBindingInitializationScope : IDisposable
    {
        private ScanDebugViewModel? _owner;

        public MotionInputBindingInitializationScope(ScanDebugViewModel owner)
        {
            _owner = owner;
            owner._motionInputBindingInitializationDepth++;
        }

        public void Dispose()
        {
            if (_owner is not { } owner)
                return;
            _owner = null;
            owner._motionInputBindingInitializationDepth--;
        }
    }

    private void OnMotorSpeedInputChanged(byte motorId)
    {
        // Deferred ComboBox realization can briefly publish a null SelectedItem
        // while attaching ItemsSource. This is a control projection, not an edit.
        if (_isApplyingDerivedMotorSpeed || _motionInputBindingInitializationDepth > 0)
            return;

        SetMotorSpeedDerivedFromInterval(motorId, false);
        if (TryParseSelectedScanMotor(out var selectedMotorId, out _) && motorId == selectedMotorId)
            SynchronizeFilmProfileDraftFromInputs();
    }

    private void ApplyMotorSpeedFromIntervalNs(byte motorId, uint intervalNs, string unit = MotorUnitSteps)
    {
        var mechanics = _deviceSettings.Settings.GetMotorSettings(motorId);
        var speedValue = unit switch
        {
            MotorUnitMillimeters => ScanTimingMath.ConvertMotorIntervalToMillimetersPerSecond(intervalNs, mechanics).ToString("G12", CultureInfo.InvariantCulture),
            MotorUnitMicrometers => ScanTimingMath.ConvertMotorIntervalToMicrometersPerSecond(intervalNs, mechanics).ToString("G12", CultureInfo.InvariantCulture),
            _ => FormatMotorSpeedStepsPerSecond(intervalNs)
        };
        _isApplyingDerivedMotorSpeed = true;
        try
        {
            switch (motorId)
            {
                case 0:
                    Motor1SpeedValue = speedValue;
                    Motor1SpeedUnit = unit;
                    Motor1IntervalNs = intervalNs.ToString(CultureInfo.InvariantCulture);
                    break;
                case 1:
                    Motor2SpeedValue = speedValue;
                    Motor2SpeedUnit = unit;
                    Motor2IntervalNs = intervalNs.ToString(CultureInfo.InvariantCulture);
                    break;
                case 2:
                    Motor3SpeedValue = speedValue;
                    Motor3SpeedUnit = unit;
                    Motor3IntervalNs = intervalNs.ToString(CultureInfo.InvariantCulture);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(motorId));
            }
        }
        finally
        {
            _isApplyingDerivedMotorSpeed = false;
        }

        SetMotorSpeedDerivedFromInterval(motorId, true);
        UpdateMotorSemanticProjection();
    }

    private void RefreshDerivedMotorSpeedUnits()
    {
        // A restored draft or a change to microstepping can change the physical
        // speed represented by the saved interval. Keep the readout consistent.
        for (byte motorId = 0; motorId < ScanDebugConstants.MotionMotorCount; motorId++)
        {
            var unit = GetMotorMoveInputs(motorId).SpeedUnitText;
            if (unit is MotorUnitMillimeters or MotorUnitMicrometers
                && TryGetDerivedMotorIntervalNs(motorId, out var intervalNs))
                ApplyMotorSpeedFromIntervalNs(motorId, intervalNs, unit);
        }
        UpdateMotorSemanticProjection();
    }

    private void ClearMotorIntervalInput(byte motorId)
    {
        switch (motorId)
        {
            case 0:
                Motor1IntervalNs = string.Empty;
                break;
            case 1:
                Motor2IntervalNs = string.Empty;
                break;
            case 2:
                Motor3IntervalNs = string.Empty;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(motorId));
        }
    }

    private bool TryGetDerivedMotorIntervalNs(byte motorId, out uint intervalNs)
    {
        intervalNs = 0;
        if (!IsMotorSpeedDerivedFromInterval(motorId))
            return false;

        var intervalText = motorId switch
        {
            0 => Motor1IntervalNs,
            1 => Motor2IntervalNs,
            2 => Motor3IntervalNs,
            _ => throw new ArgumentOutOfRangeException(nameof(motorId))
        };

        return uint.TryParse(intervalText, NumberStyles.Integer, CultureInfo.InvariantCulture, out intervalNs)
            && intervalNs >= ScanDebugConstants.MotionMinIntervalNs;
    }

    private bool IsMotorSpeedDerivedFromInterval(byte motorId)
        => motorId switch
        {
            0 => _isMotor1SpeedDerivedFromInterval,
            1 => _isMotor2SpeedDerivedFromInterval,
            2 => _isMotor3SpeedDerivedFromInterval,
            _ => throw new ArgumentOutOfRangeException(nameof(motorId))
        };

    private void SetMotorSpeedDerivedFromInterval(byte motorId, bool value)
    {
        switch (motorId)
        {
            case 0:
                _isMotor1SpeedDerivedFromInterval = value;
                break;
            case 1:
                _isMotor2SpeedDerivedFromInterval = value;
                break;
            case 2:
                _isMotor3SpeedDerivedFromInterval = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(motorId));
        }
    }

    private bool CanUseManualFocusSurface() =>
        CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.StartManualFocus) &&
        IsConnected &&
        !IsConnecting &&
        !IsRunning &&
        !IsOutputOperationRunning &&
        !IsApplyingParameters &&
        !IsAutoCalibrating &&
        !IsAutoFocusing &&
        !IsApplyingIllumination &&
        !IsApplyingMotion &&
        !IsUpdatingFocusMapping;

    private bool CanSaveFocusMapping()
        => !IsUpdatingFocusMapping
           && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.UpdateFocusMapping)
           && TryBuildFocusMotorMappingFromInputs(out _, out _);

    private bool CanTestFocusMapping()
        => CanUseManualFocusSurface()
           && TryGetValidatedFocusMotorMapping(_deviceSettings.Settings, out _, out _)
           && ScanMotorIntervalText.TryParseMicroseconds(AutofocusMotorIntervalUs, out var intervalNs)
           && intervalNs >= ScanDebugConstants.MotionMinIntervalNs;

    private async Task TestFocusMappingMotorAsync(bool left)
    {
        var producer = _motionRuntimeState.CaptureProducer();
        if (!TryClaimRuntimeOperation(ScanDebugRuntimeCommandKind.MoveMotor, out var runtimeClaim))
            return;

        if (!_motionRuntimeState.IsCurrent(producer))
        {
            runtimeClaim?.Dispose();
            return;
        }
        var mappingTestCts = CancellationTokenSource.CreateLinkedTokenSource(_session.ConnectionToken, producer.CancellationToken);
        _focusMappingTestCts = mappingTestCts;
        IsManualFocusing = true;
        ScanFocusMotorMapping? mapping = null;
        var noticeOrigin = (_attachedPageOwner ?? _reservedPageOwner, _rawPageEpoch, Volatile.Read(ref _calibrationDeviceSessionGeneration));
        try
        {
            await EnsureDeviceSettingsInitializedAsync();
            if (!_motionRuntimeState.IsCurrent(producer))
                return;
            mappingTestCts.Token.ThrowIfCancellationRequested();
            // Settings can save a new assignment without reloading the tuning page.
            // Resolve both axes, direction and mechanics from one saved snapshot.
            var settings = _deviceSettings.Settings.Normalize();
            if (!TryGetValidatedFocusMotorMapping(settings, out mapping, out var error))
            {
                SetFocusMappingValidation(error);
                return;
            }
            _activeManualFocusMappingSnapshot = mapping;
            var motorId = left ? mapping.LeftMotorId : mapping.RightMotorId;
            if (!ScanTimingMath.TryConvertMillimetersToMotorSteps(FocusMappingTestMoveMm, settings.GetMotorSettings(motorId), out var steps) || steps == 0)
            {
                SetFocusMappingValidation("ScanDebug_Runtime_ErrorFocusMappingTestMoveTooSmall".GetLocalized());
                ReportOperationFailure("FocusMapping", FocusMappingStatusText);
                return;
            }

            if (!ScanMotorIntervalText.TryParseMicroseconds(AutofocusMotorIntervalUs, out var intervalNs) || intervalNs < ScanDebugConstants.MotionMinIntervalNs)
            {
                SetFocusMappingValidation("ScanDebug_Runtime_ErrorAutofocusIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs)));
                ReportOperationFailure("FocusMapping", FocusMappingStatusText);
                return;
            }

            var motorLabel = left ? "ScanDebug_Runtime_FocusMappingLeftMotorLabel".GetLocalized() : "ScanDebug_Runtime_FocusMappingRightMotorLabel".GetLocalized();
            SetFocusMappingStatus("ScanDebug_Runtime_FocusMappingTestMoveStarted".GetLocalizedFormat(motorLabel, FocusMappingTestMoveMm.ToString("0.###", CultureInfo.InvariantCulture)));
            await _sessionCoordinator.RunConnectedSessionStateAsync(
                ScannerSessionState.Running,
                async (session, token) =>
                {
                    var direction = mapping.ZPositiveDirection;
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        await session.MoveMotorStepsAndWaitForCompletionAsync(motorId, direction, steps, intervalNs, token);
                        token.ThrowIfCancellationRequested();
                        await session.MoveMotorStepsAndWaitForCompletionAsync(motorId, !direction, steps, intervalNs, token);
                    }
                    finally
                    {
                        await TryStopManualFocusMotorAsync(session, motorId, noticeOrigin);
                    }

                    return true;
                },
                mappingTestCts.Token,
                waitForAvailability: false);
            mappingTestCts.Token.ThrowIfCancellationRequested();
            SetFocusMappingStatus("ScanDebug_Runtime_FocusMappingTestMoveCompleted".GetLocalizedFormat(motorLabel));
            await LoadMotionStateAsync(mappingTestCts.Token);
        }
        catch (OperationCanceledException)
        {
            MarkMotionStateReadRequired();
            SetFocusMappingStatus("ScanDebug_Runtime_FocusMappingTestMoveCanceled".GetLocalized());
        }
        catch (Exception ex)
        {
            MarkMotionStateReadRequired();
            SetFocusMappingValidation("ScanDebug_Runtime_FocusMappingTestMoveFailed".GetLocalizedFormatOrFallback("Focus mapping test failed: {0}", ex.Message));
            ReportOperationFailure("FocusMapping", FocusMappingStatusText);
        }
        finally
        {
            runtimeClaim?.Dispose();
            if (ReferenceEquals(_focusMappingTestCts, mappingTestCts))
                _focusMappingTestCts = null;
            if (ReferenceEquals(_activeManualFocusMappingSnapshot, mapping))
                _activeManualFocusMappingSnapshot = null;
            IsManualFocusing = false;
            mappingTestCts.Dispose();
        }
    }

    private void OnFocusMappingInputChanged()
    {
        if (_isApplyingFocusMappingInputs)
            return;

        if (TryBuildFocusMotorMappingFromInputs(out _, out var error))
            SetFocusMappingStatus("ScanDebug_Runtime_FocusMappingReadyStatus".GetLocalized());
        else
            SetFocusMappingValidation(error);

        RefreshAutofocusBounds();
        NotifyAutofocusAvailabilityChanged();
        OnPropertyChanged(nameof(CanSaveFocusMappingAction));
        OnPropertyChanged(nameof(CanTestFocusMappingAction));
    }

    private void NotifyAutofocusAvailabilityChanged()
    {
        OnPropertyChanged(nameof(CanStartManualFocusAction));
        OnPropertyChanged(nameof(CanRunAutoFocusAction));
        AutoFocusCommand.NotifyCanExecuteChanged();
        QuickFocusCommand.NotifyCanExecuteChanged();
        FineFocusCommand.NotifyCanExecuteChanged();
    }

    private void ApplyFocusMappingInputs(ScanFocusMotorMapping mapping)
    {
        _isApplyingFocusMappingInputs = true;
        try
        {
            FocusMappingLeftMotor = FormatMotorOption(mapping.LeftMotorId);
            FocusMappingRightMotor = FormatMotorOption(mapping.RightMotorId);
            FocusMappingZPositiveDirection = FormatMotorDirectionOption(mapping.ZPositiveDirection);
            FocusMappingTiltPositiveDirection = FormatMotorDirectionOption(mapping.TiltPositiveDirection);
        }
        finally
        {
            _isApplyingFocusMappingInputs = false;
        }
    }

    private bool TryBuildFocusMotorMappingFromInputs(out ScanFocusMotorMapping mapping, out string error)
    {
        mapping = new ScanFocusMotorMapping();
        if (!TryParseMotorOption(FocusMappingLeftMotor, out var leftMotorId)
            || !TryParseMotorOption(FocusMappingRightMotor, out var rightMotorId))
        {
            error = "ScanDebug_Runtime_ErrorFocusMappingMotorSelection".GetLocalizedFormat(ScanDebugConstants.MotionMotorCount);
            return false;
        }

        mapping = new ScanFocusMotorMapping(
            leftMotorId,
            rightMotorId,
            ParseMotorDirectionOption(FocusMappingZPositiveDirection),
            ParseMotorDirectionOption(FocusMappingTiltPositiveDirection));

        var validation = mapping.Validate();
        if (!validation.IsValid)
        {
            error = LocalizeFocusMappingValidation(validation);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryGetValidatedFocusMotorMapping(ScanDeviceSettings settings, out ScanFocusMotorMapping mapping, out string error)
    {
        mapping = settings.Normalize().FocusMotorMapping ?? new ScanFocusMotorMapping();
        var validation = mapping.Validate();
        if (!validation.IsValid)
        {
            error = LocalizeFocusMappingValidation(validation);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static string LocalizeFocusMappingValidation(ScanFocusMotorMappingValidationResult validation)
        => validation.Error switch
        {
            ScanFocusMotorMappingValidationError.LeftMotorIdOutOfRange => "ScanDebug_Runtime_ErrorFocusMappingLeftMotorRange".GetLocalizedFormat(ScanDebugConstants.MotionMotorCount),
            ScanFocusMotorMappingValidationError.RightMotorIdOutOfRange => "ScanDebug_Runtime_ErrorFocusMappingRightMotorRange".GetLocalizedFormat(ScanDebugConstants.MotionMotorCount),
            ScanFocusMotorMappingValidationError.DuplicateMotorIds => "ScanDebug_Runtime_ErrorFocusMappingDuplicateMotors".GetLocalized(),
            _ => validation.Message
        };

    private static string FormatMotorOption(byte motorId)
        => motorId < ScanMotorLabels.Length ? ScanMotorLabels[motorId] : ScanMotorLabels[0];

    private static bool TryParseMotorOption(string? motorText, out byte motorId)
    {
        motorId = 0;
        if (string.IsNullOrWhiteSpace(motorText))
            return false;

        for (var index = 0; index < ScanMotorLabels.Length; index++)
        {
            if (string.Equals(motorText, ScanMotorLabels[index], StringComparison.Ordinal))
            {
                motorId = (byte)index;
                return true;
            }
        }

        return false;
    }

    private static string FormatMotorDirectionOption(bool direction)
        => direction ? MotorDirectionLabels[1] : MotorDirectionLabels[0];

    private static bool ParseMotorDirectionOption(string? directionText)
        => string.Equals(directionText, MotorDirectionLabels[1], StringComparison.Ordinal);

    private void SetFocusMappingStatus(string status)
    {
        FocusMappingStatusText = status;
        FocusMappingValidationVisibility = Visibility.Collapsed;
    }

    private void SetFocusMappingValidation(string error)
    {
        FocusMappingStatusText = error;
        FocusMappingValidationVisibility = Visibility.Visible;
    }

    private void ApplyAutofocusPresetToInputs(ScanAutofocusPresetDefinition definition)
    {
        AutofocusSampleRows = definition.SampleRows.ToString(CultureInfo.InvariantCulture);
        AutofocusTiltProbeSteps = definition.TiltProbeMillimeters.ToString("0.###", CultureInfo.InvariantCulture);
        AutofocusZProbeSteps = definition.ZProbeMillimeters.ToString("0.###", CultureInfo.InvariantCulture);
        AutofocusMotorIntervalUs = FormatMotorIntervalInput(definition.MotorIntervalNs);
        AutofocusMaxTiltIterations = definition.MaxTiltIterations.ToString(CultureInfo.InvariantCulture);
        AutofocusMaxZIterations = definition.MaxZIterations.ToString(CultureInfo.InvariantCulture);
    }

    private void RefreshAutofocusBounds()
    {
        AutofocusResolutionLimitsText = string.Empty;
        AutofocusEstimatedCapturesText = string.Empty;
        AutofocusCumulativeTravelText = string.Empty;
        AutofocusEstimatedDurationText = string.Empty;
        if (!TryBuildAutofocusDefinitionFromInputs(out var definition, out var error))
        {
            AutofocusBoundsText = error;
            return;
        }

        if (!TryBuildFocusMotorMappingFromInputs(out var mapping, out error))
        {
            AutofocusBoundsText = error;
            return;
        }

        var settings = _deviceSettings.Settings.Normalize();
        var mechanics = settings.GetMotorSettings(mapping.LeftMotorId);
        try
        {
            var resolved = ScanAutofocusPresetResolver.Resolve(definition, mechanics);
            AutofocusEstimatedCapturesText = "ScanDebug_Runtime_AutofocusEstimatedCaptures".GetLocalizedFormat(resolved.Bounds.CaptureCount);
            AutofocusCumulativeTravelText = "ScanDebug_Runtime_AutofocusCumulativeTravel".GetLocalizedFormat(
                resolved.Bounds.TotalMovementMillimeters.ToString("0.###", CultureInfo.InvariantCulture));
            AutofocusEstimatedDurationText = "ScanDebug_Runtime_AutofocusEstimatedDuration".GetLocalizedFormat(
                TimeSpan.FromMilliseconds(resolved.Bounds.EstimatedDurationMs).ToString(@"m\:ss", CultureInfo.InvariantCulture));
            AutofocusResolutionLimitsText = "ScanDebug_Runtime_AutofocusResolutionLimits".GetLocalizedFormat(
                resolved.TiltProbeSteps,
                resolved.Bounds.MaxTiltSteps,
                resolved.ZProbeSteps,
                resolved.Bounds.MaxZSteps);
            AutofocusBoundsText = string.Empty;
        }
        catch (Exception ex)
        {
            AutofocusBoundsText = ex.Message;
        }
    }

    private bool TryBuildAutofocusDefinitionFromInputs(out ScanAutofocusPresetDefinition definition, out string error)
    {
        definition = new ScanAutofocusPresetDefinition(ScanAutofocusPresetKind.Custom, 0, 0, 0, 0, false, false, 0, 0);
        if (!int.TryParse(AutofocusSampleRows, out var sampleRows) || sampleRows <= 0 || sampleRows > _session.SingleTransferMaxRows)
        {
            error = "ScanDebug_Runtime_ErrorAutofocusRowsRange".GetLocalizedFormat(_session.SingleTransferMaxRows);
            return false;
        }

        if (!double.TryParse(AutofocusTiltProbeSteps, NumberStyles.Float, CultureInfo.InvariantCulture, out var tiltProbeMm)
            || !double.IsFinite(tiltProbeMm)
            || tiltProbeMm < AutofocusDistanceMinMm)
        {
            error = "ScanDebug_Runtime_ErrorAutofocusTiltPositive".GetLocalized();
            return false;
        }

        if (!double.TryParse(AutofocusZProbeSteps, NumberStyles.Float, CultureInfo.InvariantCulture, out var zProbeMm)
            || !double.IsFinite(zProbeMm)
            || zProbeMm < AutofocusDistanceMinMm)
        {
            error = "ScanDebug_Runtime_ErrorAutofocusZPositive".GetLocalized();
            return false;
        }

        if (!ScanMotorIntervalText.TryParseMicroseconds(AutofocusMotorIntervalUs, out var intervalNs) || intervalNs < ScanDebugConstants.MotionMinIntervalNs)
        {
            error = "ScanDebug_Runtime_ErrorAutofocusIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
            return false;
        }

        if (!int.TryParse(AutofocusMaxTiltIterations, out var maxTiltIterations) || maxTiltIterations <= 0
            || !int.TryParse(AutofocusMaxZIterations, out var maxZIterations) || maxZIterations <= 0)
        {
            error = "ScanDebug_Runtime_ErrorAutofocusIterationsPositive".GetLocalized();
            return false;
        }

        definition = new ScanAutofocusPresetDefinition(
            SelectedAutofocusPreset,
            sampleRows,
            tiltProbeMm,
            zProbeMm,
            intervalNs,
            false,
            false,
            maxTiltIterations,
            maxZIterations);
        error = string.Empty;
        return true;
    }

    private bool TryBuildManualFocusRequest(bool positive, out ManualFocusRequest request, out string error)
    {
        request = default;

        if (!int.TryParse(AutofocusSampleRows, out var sampleRows) || sampleRows <= 0 || sampleRows > _session.SingleTransferMaxRows)
        {
            error = "ScanDebug_Runtime_ErrorAutofocusRowsRange".GetLocalizedFormat(_session.SingleTransferMaxRows);
            return false;
        }

        var settingsSnapshot = _deviceSettings.Settings.Normalize();
        if (!TryGetValidatedFocusMotorMapping(settingsSnapshot, out var mapping, out error))
            return false;

        if (!double.TryParse(ManualFocusDistanceMm, NumberStyles.Float, CultureInfo.InvariantCulture, out var distanceMm)
            || !double.IsFinite(distanceMm)
            || distanceMm <= 0.0)
        {
            error = "ScanDebug_Runtime_ErrorManualFocusDistancePositive".GetLocalized();
            return false;
        }

        if (distanceMm > ManualFocusMaximumDistanceMm)
        {
            error = "ScanDebug_Runtime_ErrorManualFocusDistanceMaximum".GetLocalizedFormat(ManualFocusMaximumDistanceMm.ToString("0.0", CultureInfo.InvariantCulture));
            return false;
        }

        if (!ScanTimingMath.TryConvertMillimetersToMotorSteps(distanceMm, settingsSnapshot.GetMotorSettings(mapping.LeftMotorId), out var leftSteps)
            || !ScanTimingMath.TryConvertMillimetersToMotorSteps(distanceMm, settingsSnapshot.GetMotorSettings(mapping.RightMotorId), out var rightSteps)
            || leftSteps is 0 or > ManualFocusMaximumStepsPerMappedMotor
            || rightSteps is 0 or > ManualFocusMaximumStepsPerMappedMotor)
        {
            error = "ScanDebug_Runtime_ErrorManualFocusStepRange".GetLocalizedFormat(ManualFocusMaximumStepsPerMappedMotor);
            return false;
        }

        if (!ScanMotorIntervalText.TryParseMicroseconds(AutofocusMotorIntervalUs, out var intervalNs) || intervalNs < ScanDebugConstants.MotionMinIntervalNs)
        {
            error = "ScanDebug_Runtime_ErrorAutofocusIntervalMinimum".GetLocalizedFormat(ScanMotorIntervalText.MinimumWholeMicroseconds(ScanDebugConstants.MotionMinIntervalNs));
            return false;
        }

        var estimatedOneWayTravelDurationMs = (double)Math.Max(leftSteps, rightSteps) * intervalNs / 1_000_000.0;
        if (!double.IsFinite(estimatedOneWayTravelDurationMs)
            || estimatedOneWayTravelDurationMs > ManualFocusMaximumEstimatedOneWayTravelDurationMs)
        {
            error = "ScanDebug_Runtime_ErrorManualFocusDurationMaximum".GetLocalizedFormat(ManualFocusMaximumEstimatedOneWayTravelDurationMs);
            return false;
        }

        var direction = positive ? mapping.ZPositiveDirection : !mapping.ZPositiveDirection;
        var directionLabel = positive ? "Z+" : "Z-";
        request = new ManualFocusRequest(
            sampleRows,
            mapping.LeftMotorId,
            mapping.RightMotorId,
            leftSteps,
            rightSteps,
            intervalNs,
            direction,
            directionLabel,
            distanceMm.ToString("0.###", CultureInfo.InvariantCulture),
            mapping);
        error = string.Empty;
        return true;
    }

    private bool TryBuildAutofocusRequest(out ScanAutofocusRequest request, out string error)
    {
        request = new ScanAutofocusRequest(0, 0, 0, 0, 0, 0, ScanCalibrationRoiSettings.CreateDefault(), new ScanFocusMotorMapping());

        // All three focus regions are consumed, even if the editor shows only one.
        if (PendingFocusRoiSelection is { } pending)
        {
            error = FormatRoiNumericStatus(pending);
            return false;
        }

        if (!_deviceSettingsInitializationTask.IsCompletedSuccessfully)
        {
            error = "ScanDebug_Runtime_StatusLoadingParameters".GetLocalized();
            return false;
        }
        // Initialization can finish before its queued UI projection is dispatched.
        // Resolve the request against the initialized mapping and its mechanics together.
        if (_deviceSettingsInitializationTask.IsCompletedSuccessfully && !_hasAppliedDeviceSettingsFocusMapping)
            ApplyInitializedDeviceSettingsProjection();
        var settings = _deviceSettings.Settings.Normalize();
        if (!TryBuildAutofocusDefinitionFromInputs(out var definition, out error))
            return false;

        if (!TryBuildFocusMotorMappingFromInputs(out var mapping, out error))
            return false;

        ScanAutofocusResolvedOptions resolved;
        try
        {
            var leftMechanics = settings.GetMotorSettings(mapping.LeftMotorId);
            var rightMechanics = settings.GetMotorSettings(mapping.RightMotorId);
            if (leftMechanics != rightMechanics)
            {
                error = "ScanDebug_Runtime_ErrorAutofocusMappedMechanicsMismatch".GetLocalized();
                return false;
            }

            resolved = ScanAutofocusPresetResolver.Resolve(definition, leftMechanics);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        request = new ScanAutofocusRequest(
            definition.SampleRows,
            resolved.TiltProbeSteps,
            resolved.ZProbeSteps,
            definition.MotorIntervalNs,
            definition.MaxTiltIterations,
            definition.MaxZIterations,
            _roiSettings,
            mapping);
        error = string.Empty;
        return true;
    }

    private static string BuildAutofocusSummary(ScanAutofocusResult result)
        => "ScanDebug_Runtime_AutofocusSummary".GetLocalizedFormat(result.SampleRows, result.FinalTiltOffsetSteps.ToString("+#;-#;0"), result.FinalZOffsetSteps.ToString("+#;-#;0"), result.FinalOverallSharpness.ToString("0.0000"), result.FinalLeftSharpness.ToString("0.0000"), result.FinalRightSharpness.ToString("0.0000"), result.FinalTiltImbalance.ToString("+0.0000;-0.0000;0.0000"));

    private static bool TryParseLedLevel(string text, string fieldName, out ushort value, out string error)
    {
        if (!ushort.TryParse(text, out value))
        {
            error = "Shared_Runtime_ErrorIntegerRange0To65535".GetLocalizedFormat(fieldName);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool TryParsePulseClock(string text, string fieldName, out uint value, out string error)
    {
        if (!uint.TryParse(text, out value))
        {
            error = "ScanDebug_Runtime_ErrorNonNegativeInteger".GetLocalizedFormat(fieldName);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool ValidateSyncPulse(byte syncMask, byte channelBit, uint pulseClock, string fieldName, out string error)
    {
        if ((syncMask & channelBit) != 0 && pulseClock < ScanDebugConstants.IlluminationMinSyncPulseClock)
        {
            error = "ScanDebug_Runtime_ErrorSyncPulseMinimum".GetLocalizedFormat(fieldName, ScanDebugConstants.IlluminationMinSyncPulseClock);
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static byte BuildMask(bool bit0, bool bit1, bool bit2, bool bit3)
        => (byte)((bit0 ? 0x01 : 0x00) |
                  (bit1 ? 0x02 : 0x00) |
                  (bit2 ? 0x04 : 0x00) |
                  (bit3 ? 0x08 : 0x00));

    private static string BuildIlluminationSummary(ScanIlluminationState state)
        => "ScanDebug_Runtime_IlluminationSummary".GetLocalizedFormat(FormatMask(state.SteadyMask), FormatMask(state.SyncMask), FormatMask(state.SyncActiveMask));

    private static string BuildMotorStatusText(ScanMotorState? state)
    {
        if (state is null)
            return "ScanDebug_Runtime_MotorStatusUnavailable".GetLocalized();

        return "ScanDebug_Runtime_MotorStatus".GetLocalizedFormat(FormatBool(state.Enabled), FormatBool(state.Running), FormatDirection(state.Direction), state.Diag != 0 ? "ScanDebug_Runtime_DiagHigh".GetLocalized() : "ScanDebug_Runtime_DiagLow".GetLocalized(), FormatMotorIntervalStatus(state.IntervalNs), state.RemainingSteps);
    }

    private static string FormatMotorIntervalStatus(uint intervalNs)
        => (intervalNs / 1_000m).ToString("0.###", CultureInfo.InvariantCulture);

    private static string BuildMotionSummary(IReadOnlyList<ScanMotorState?> states)
    {
        var parts = new List<string>(ScanDebugConstants.MotionMotorCount);
        for (var index = 0; index < ScanDebugConstants.MotionMotorCount; index++)
        {
            var state = states[index];
            parts.Add(state is null
                ? "ScanDebug_Runtime_MotionSummaryItemUnavailable".GetLocalizedFormat(index + 1)
                : "ScanDebug_Runtime_MotionSummaryItem".GetLocalizedFormat(index + 1, state.Enabled ? (state.Running ? "ScanDebug_Runtime_MotionStateRunning".GetLocalized() : "ScanDebug_Runtime_MotionStateEnabled".GetLocalized()) : "ScanDebug_Runtime_MotionStateDisabled".GetLocalized()));
        }

        return "ScanDebug_Runtime_MotionSummary".GetLocalizedFormat(string.Join(", ", parts));
    }

    private static string FormatBool(bool value)
        => value ? "ScanDebug_Runtime_Yes".GetLocalized() : "ScanDebug_Runtime_No".GetLocalized();

    private static string FormatDirection(bool direction)
        => ScanRuntimeMessageLocalizer.GetLocalizedDirection(direction);

    private static string FormatMask(byte mask)
    {
        if ((mask & ScanDebugConstants.IlluminationValidMask) == 0)
            return "ScanDebug_Runtime_None".GetLocalized();

        var labels = new List<string>(ScanDebugConstants.IlluminationChannelCount);
        for (var index = 0; index < ScanDebugConstants.IlluminationChannelCount; index++)
        {
            if (((mask >> index) & 0x01) != 0)
                labels.Add(IlluminationChannelLabels[index]);
        }

        return string.Join(", ", labels);
    }

    private void SetDngAlignmentWarning(string message)
    {
        DngAlignmentWarningMessage = message;
        DngAlignmentWarningVisibility = Visibility.Visible;
    }

    private void ClearDngAlignmentWarning()
    {
        DngAlignmentWarningMessage = string.Empty;
        DngAlignmentWarningVisibility = Visibility.Collapsed;
    }

    private static string FormatDngAffectedChannelRoles(ScanDngExportResult exportResult)
        => exportResult.AffectedChannelRoles.Count == 0
            ? "Scan_Runtime_DngAlignmentWarningUnknownChannels".GetLocalized()
            : string.Join(", ", exportResult.AffectedChannelRoles.Select(GetCalibrationChannelDisplayName));

    internal static string GetCalibrationChannelDisplayName(string channelRole)
        => channelRole switch
        {
            "Red" or "RED" => "Scan_Runtime_ChannelRoleRed".GetLocalized(),
            "Green" or "GREEN" => "Scan_Runtime_ChannelRoleGreen".GetLocalized(),
            "Blue" or "BLUE" => "Scan_Runtime_ChannelRoleBlue".GetLocalized(),
            "White" or "WHITE" => "Scan_Runtime_ChannelRoleWhite".GetLocalized(),
            "IR" => "Scan_Runtime_ChannelRoleIr".GetLocalized(),
            _ => channelRole
        };

    private static string GetRoiSelectionDisplayName(string roiSelection)
        => roiSelection switch
        {
            RoiSelectionBwActive => "ScanDebug_Runtime_RoiSelectionBwActive".GetLocalized(),
            RoiSelectionBwShield => "ScanDebug_Runtime_RoiSelectionBwShield".GetLocalized(),
            RoiSelectionFocusOverall => "ScanDebug_Runtime_RoiSelectionFocusOverall".GetLocalized(),
            RoiSelectionFocusLeft => "ScanDebug_Runtime_RoiSelectionFocusLeft".GetLocalized(),
            RoiSelectionFocusRight => "ScanDebug_Runtime_RoiSelectionFocusRight".GetLocalized(),
            _ => roiSelection
        };

    private static string GetLimitLabelDisplayName(string label)
        => label switch
        {
            "ADC1 offset" => "ScanDebug_Runtime_LimitLabelAdc1Offset".GetLocalized(),
            "ADC2 offset" => "ScanDebug_Runtime_LimitLabelAdc2Offset".GetLocalized(),
            "ADC1 gain" => "ScanDebug_Runtime_LimitLabelAdc1Gain".GetLocalized(),
            "ADC2 gain" => "ScanDebug_Runtime_LimitLabelAdc2Gain".GetLocalized(),
            "Sample rows" => "ScanDebug_Runtime_LimitLabelSampleRows".GetLocalized(),
            "Tilt probe distance" => "ScanDebug_Runtime_LimitLabelTiltProbeDistance".GetLocalized(),
            "Z probe distance" => "ScanDebug_Runtime_LimitLabelZProbeDistance".GetLocalized(),
            "Manual focus distance" => "ScanDebug_Runtime_LimitLabelManualFocusDistance".GetLocalized(),
            "Tilt probe steps" => "ScanDebug_Runtime_LimitLabelTiltProbeSteps".GetLocalized(),
            "Z probe steps" => "ScanDebug_Runtime_LimitLabelZProbeSteps".GetLocalized(),
            "Motor interval" => "ScanDebug_Runtime_LimitLabelMotorInterval".GetLocalized(),
            _ => label
        };

    private sealed record IlluminationRequest(
        ushort Led1Level,
        ushort Led2Level,
        ushort Led3Level,
        ushort Led4Level,
        byte SteadyMask,
        byte SyncMask,
        uint Led1PulseClock,
        uint Led2PulseClock,
        uint Led3PulseClock,
        uint Led4PulseClock);

    private enum SessionIlluminationTestKind
    {
        Steady,
        AcquisitionSync
    }

    private sealed record MotorMoveRequest(bool Direction, uint Steps, uint IntervalNs);

    private readonly record struct ManualFocusRequest(
        int SampleRows,
        byte LeftMotorId,
        byte RightMotorId,
        uint LeftSteps,
        uint RightSteps,
        uint IntervalNs,
        bool ZDirection,
        string DirectionLabel,
        string DistanceText,
        ScanFocusMotorMapping FocusMotorMapping);

    private bool RenderPreview(int rows)
    {
        if (_streamingWorkflowPreviewResult is not null && _streamingWorkflowPreviewCompletedRowsByPassIndex is not null)
        {
            var assignment = _streamingWorkflowPreviewAssignment ?? BuildDebugChannelAssignment();
            var singleActiveIndex = GetSingleActiveRoleIndex(assignment);
            if (singleActiveIndex >= 0)
            {
                if (singleActiveIndex >= _streamingWorkflowPreviewResult.Passes.Count)
                {
                    StatusText = "ScanDebug_Runtime_StatusWorkflowPreviewChannelUnavailable".GetLocalized();
                    ReportOperationFailure("Preview", StatusText);
                    return false;
                }

                _lineBuffer = _streamingWorkflowPreviewResult.Passes[singleActiveIndex].ImageBytes;
            }
            else
            {
                if (!_channelImages.TryBuildPartialRgbComposite(_streamingWorkflowPreviewResult, assignment, BuildDebugColorManagementOptions(), _streamingWorkflowPreviewCompletedRowsByPassIndex, null, out var streamingCompositeFrame, out var streamingCompositeError, _calibrationProfiles.Snapshot.Profiles, IsWhiteLevelPreviewEnabled) || streamingCompositeFrame is null)
                {
                    StatusText = streamingCompositeError;
                    ReportOperationFailure("Preview", StatusText);
                    return false;
                }

                PreviewFrame = CreatePreviewFrame(streamingCompositeFrame.Buffer);
                OnPropertyChanged(nameof(CanEditRoiSelection));
                OnPropertyChanged(nameof(CanEditColumnSampleSelection));
                RefreshRoiStatus();
                RefreshColumnSampleStatus();
                return true;
            }
        }

        if (_lastWorkflowResult is not null)
        {
            var assignment = _lastWorkflowChannelAssignment ?? BuildCapturedWorkflowChannelAssignment(_lastWorkflowResult);
            if (GetSingleActiveRoleIndex(assignment) < 0)
            {
                if (HasRgbRoles(assignment))
                {
                    if (!_channelImages.TryBuildRgbComposite(_lastWorkflowResult, assignment, BuildDebugColorManagementOptions(), ScanChannelAlignmentMode.Ecc, null, out var compositeFrame, out var compositeError, _calibrationProfiles.Snapshot.Profiles, IsWhiteLevelPreviewEnabled) || compositeFrame is null)
                    {
                        StatusText = compositeError;
                        ReportOperationFailure("Preview", StatusText);
                        return false;
                    }

                    PreviewFrame = CreatePreviewFrame(compositeFrame.Buffer);
                }
                else
                {
                    var completedRowsByPassIndex = Enumerable.Range(0, _lastWorkflowResult.Passes.Count)
                        .ToDictionary(index => index, _ => _lastWorkflowResult.Rows);
                    if (!_channelImages.TryBuildPartialRgbComposite(_lastWorkflowResult, assignment, BuildDebugColorManagementOptions(), completedRowsByPassIndex, null, out var partialCompositeFrame, out var partialCompositeError, _calibrationProfiles.Snapshot.Profiles, IsWhiteLevelPreviewEnabled) || partialCompositeFrame is null)
                    {
                        StatusText = partialCompositeError;
                        ReportOperationFailure("Preview", StatusText);
                        return false;
                    }

                    PreviewFrame = CreatePreviewFrame(partialCompositeFrame.Buffer);
                }

                OnPropertyChanged(nameof(CanEditRoiSelection));
                OnPropertyChanged(nameof(CanEditColumnSampleSelection));
                RefreshRoiStatus();
                RefreshColumnSampleStatus();
                return true;
            }
        }

        var gamma = 1.0;
        if (IsGammaCorrectionEnabled && !TryParsePreviewGamma(out gamma))
            gamma = double.NaN;

        var whiteLevel = (ushort)0;
        var whiteLevelEnabled = IsWhiteLevelPreviewEnabled && TryGetSelectedPreviewWhiteLevel(out whiteLevel);

        if (!_previewPresenter.TryRender(
                _lineBuffer,
                rows,
                new ScanPreviewRenderOptions(IsWaterfallEnabled, IsWaterfallCompressedEnabled, IsGammaCorrectionEnabled, gamma, whiteLevelEnabled, whiteLevelEnabled ? whiteLevel : (ushort)0),
                PreviewFrame,
                out var previewFrame,
                out var error))
        {
            StatusText = error;
            ReportOperationFailure("Preview", StatusText);
            return false;
        }

        PreviewFrame = previewFrame;
        OnPropertyChanged(nameof(CanEditRoiSelection));
        OnPropertyChanged(nameof(CanEditColumnSampleSelection));
        RefreshRoiStatus();
        RefreshColumnSampleStatus();
        return true;
    }

    private static byte[][] CreateWorkflowPreviewPassBuffers(int rows, int passCount)
    {
        var bufferLength = ScanDebugConstants.BytesPerLine * rows;
        var buffers = new byte[passCount][];
        for (var index = 0; index < passCount; index++)
            buffers[index] = new byte[bufferLength];

        return buffers;
    }

    private static ScanWorkflowResult BuildStreamingWorkflowPreviewResult(
        ScanWorkflowRequest request,
        byte[][] passBuffers,
        int[] completedRows,
        bool[] passDirections,
        uint[] passMotorSteps,
        uint[] passMotorIntervals)
    {
        var firstCapturedPassIndex = Array.FindIndex(completedRows, rows => rows > 0);
        var legacyMotorSteps = firstCapturedPassIndex >= 0 ? passMotorSteps[firstCapturedPassIndex] : 0u;
        var legacyMotorInterval = firstCapturedPassIndex >= 0 ? passMotorIntervals[firstCapturedPassIndex] : 0u;
        return new ScanWorkflowResult(
            request.Rows,
            Enumerable.Range(0, request.PassChannelRoles.Length)
                .Select(passIndex => new ScanPassCapture(
                    passIndex + 1,
                    (byte)passIndex,
                    passDirections[passIndex],
                    request.Rows,
                    passMotorSteps[passIndex],
                    passBuffers[passIndex]))
                .ToArray(),
            legacyMotorSteps,
            legacyMotorInterval,
            request.ExposureTicks,
            request.SysClockKhz);
    }

    private bool TryParsePreviewGamma(out double gamma)
        => double.TryParse(PreviewGamma, NumberStyles.Float, CultureInfo.InvariantCulture, out gamma);

    private bool TryGetSelectedPreviewWhiteLevel(out ushort whiteLevel)
    {
        whiteLevel = 0;
        return TryGetSavedCalibrationProfile(SelectedCalibrationChannel, out var profile)
            && profile.WhiteLevel is ushort configuredWhiteLevel
            && configuredWhiteLevel > 0
            && (profile.BlackLevel is not ushort blackLevel || configuredWhiteLevel > blackLevel);
    }

    private ScanPreviewFrame CreatePreviewFrame(ScanCompositePixelBuffer buffer)
    {
        unchecked
        {
            return new ScanPreviewFrame(buffer.Pixels, buffer.Width, buffer.Height, buffer.Width * 4, ScanPreviewPixelFormat.Bgra8, ++_previewFrameVersion);
        }
    }

    private void ClearPreview()
    {
        _rawRenderedCaptureId = null;
        ClearRawSignal("ScanDebug_RawSignalUnavailablePreview");
        _previewPresenter.Reset();
        PreviewFrame = null;
        OnPropertyChanged(nameof(CanEditRoiSelection));
        OnPropertyChanged(nameof(CanEditColumnSampleSelection));
        RefreshRoiStatus();
        RefreshColumnSampleStatus();
    }

    private void RefreshPreviewSelectionState()
    {
        OnPropertyChanged(nameof(IsPreviewToggleEnabled));
        OnPropertyChanged(nameof(IsPreviewEnabledForCurrentRows));
        OnPropertyChanged(nameof(CanEditRoiSelection));
        OnPropertyChanged(nameof(CanEditColumnSampleSelection));
        EnsureColumnSampleEditModeAvailability();
    }

    private bool IsPreviewForcedOffForSelectedRows()
        => int.TryParse(SelectedRows, out var rows) && IsPreviewForcedOffForRows(rows);

    private static bool IsPreviewForcedOffForRows(int rows)
        => rows > ScanDebugConstants.MaxPreviewRows;

    public async Task RefreshDeviceSettingsBindingsAsync()
    {
        try
        {
            await _deviceSettingsInitializationTask;
            await _filmProfileWorkspace.InitializeAsync(_terminalCleanupCts.Token);
        }
        catch (OperationCanceledException) when (_terminalCleanupCts.IsCancellationRequested) { return; }
        if (_isCleanedUp)
            return;

        var hadEditorChanges = HasFilmProfileEditorInputChanges();
        var wasSynchronizing = _isSynchronizingFilmProfileWorkspace;
        _isSynchronizingFilmProfileWorkspace = true;
        try
        {
            _hasAppliedDeviceSettingsFocusMapping = false;
            await EnsureDeviceSettingsInitializedAsync();
            RefreshDerivedMotorSpeedUnits();
            RefreshDerivedMotorDistanceFromCurrentInterval();
            NotifyChannelProfileOverviewChanged();
        }
        finally
        {
            _isSynchronizingFilmProfileWorkspace = wasSynchronizing;
        }

        if (!hadEditorChanges)
            AcceptFilmProfileEditorInputBaseline();
    }

    public async Task DeactivateAsync()
    {
        await Task.CompletedTask;
        _attachedPageOwner = null;
        ClearObservationCopies();
        DeactivateRawPage();
        EndStreamingScanPreview(_streamingPreviewSessionVersion);
        DetachRuntimeBindings();
        UnsubscribeFilmProfileWorkspace();
        CancelFilmProfileOperationAutoCloseTimer();
        ClearPreview();
        IsScanReadProgressVisible = false;
    }

    public async Task CleanupAsync()
    {
        if (_isCleanedUp)
            return;

        _isCleanedUp = true;
        PropertyChanged -= OnPrototypeWorkbenchPropertyChanged;
        _terminalCleanupCts.Cancel();
        _sessionCoordinator.SnapshotChanged -= OnSessionCoordinatorSnapshotChanged;
        _motionRuntimeState.AdvanceSession();
        _motionRuntimeState.BeginGlobalStop();
        _scanCts?.Cancel();
        _autoCalibrationCts?.Cancel();
        _autoFocusCts?.Cancel();
        _manualFocusCts?.Cancel();
        _manualFocusStopAllCts?.Cancel();
        _focusMappingTestCts?.Cancel();
        await DeactivateAsync();
    }
}
