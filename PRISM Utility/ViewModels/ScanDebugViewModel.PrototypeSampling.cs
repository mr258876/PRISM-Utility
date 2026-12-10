using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.Models;

namespace PRISM_Utility.ViewModels;

public sealed class ScanDebugTrialChannel : ObservableObject
{
    private readonly ScanDebugViewModel _owner;
    private bool _isSelected;
    public ScanDebugTrialChannel(ScanDebugViewModel owner, string role)
    { _owner = owner; Role = role; _isSelected = role == "Red"; }
    public string Role { get; }
    public string DisplayName => Role switch { "Red" => "R", "Green" => "G", "Blue" => "B", "White" => "W", _ => Role };
    public bool IsSelected
    {
        get => _isSelected;
        set { if (_owner.CanEditTrialSampling && SetProperty(ref _isSelected, value)) _owner.NotifyTrialSamplingState(); }
    }
    public bool IsEnabled => _owner.CanEditTrialSampling;
    internal void Refresh() => OnPropertyChanged(nameof(IsEnabled));
}

public partial class ScanDebugViewModel
{
    private string _trialRows = "128";
    private int _trialTargetModeIndex;
    private ScanDebugCaptureMode _trialCaptureMode = ScanDebugCaptureMode.Single;
    private TrialCaptureContext? _trialCaptureContext;
    public ObservableCollection<ScanDebugTrialChannel> TrialChannels { get; } = new();
    public IReadOnlyList<ScanDebugCaptureMode> TrialCaptureModeOptions => CaptureModeOptions;
    public string TrialRows
    {
        get => _trialRows;
        set { if (CanEditTrialSampling && SetProperty(ref _trialRows, value)) NotifyTrialSamplingState(); }
    }
    public int TrialTargetModeIndex
    {
        get => _trialTargetModeIndex;
        set { if (CanEditTrialSampling && SetProperty(ref _trialTargetModeIndex, value == 1 ? 1 : 0)) NotifyTrialSamplingState(); }
    }
    public ScanDebugCaptureMode TrialCaptureMode
    {
        get => _trialCaptureMode;
        set
        {
            if (TrialCaptureModeOptions.Contains(value)
                && CanEditTrialSampling && SetProperty(ref _trialCaptureMode, value)) NotifyTrialSamplingState();
        }
    }
    public bool CanEditTrialSampling => AreScanAcquisitionSettingsEditable && _trialCaptureContext is null;
    public Visibility TrialChannelSelectionVisibility => TrialTargetModeIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TrialStopVisibility => _trialCaptureContext is not null && IsRunning ? Visibility.Visible : Visibility.Collapsed;
    public string TrialSampleActionText => "Prototype_StartTrialSample".GetLocalizedFormatOrFallback("Apply and sample {0}",
        string.Join(" / ", GetTrialSelectedRoles().Select(GetCalibrationChannelDisplayName)));
    public string TrialSamplingScopeText => "Prototype_TrialSamplingScope".GetLocalizedOrFallback("Trial rows and channel selection do not change the saved scan plan.");
    public string TrialTransportSummary => TrialCaptureMode == ScanDebugCaptureMode.Transport && !string.IsNullOrWhiteSpace(MotorDistancePerLineValue)
        ? "Prototype_TrialTransportPlan".GetLocalizedFormatOrFallback("{0} {1}/line · {2} · {3}",
            MotorDistancePerLineValue, ScanSelectorDisplayNameConverter.GetMotorUnitDisplayName(MotorDistancePerLineUnit),
            ScanSelectorDisplayNameConverter.GetDirectionDisplayName(SelectedStartingDirection),
            (IsAlternateMotorDirectionEnabled ? "PrototypeShell_AlternateDirection" : "PrototypeShell_ReturnToStart").GetLocalized())
        : string.Empty;
    public string TrialSamplingValidationText
    {
        get
        {
            if (!int.TryParse(TrialRows, out var rows) || rows <= 0)
                return "Prototype_TrialRowsInvalid".GetLocalizedOrFallback("Enter a positive sample row count.");
            var roles = GetTrialSelectedRoles();
            if (roles.Length == 0)
                return "Prototype_TrialChannelRequired".GetLocalizedOrFallback("Select at least one channel.");
            if (TrialCaptureMode == ScanDebugCaptureMode.Continuous && roles.Length != 1)
                return "ScanDebug_Runtime_ErrorContinuousRequiresSingleChannel".GetLocalized();
            if (roles.Any(role => !IsTrialRoleMapped(role)))
                return "Prototype_TrialMappingRequired".GetLocalizedOrFallback("Configure an LED mapping for every trial channel.");
            if (TrialCaptureMode == ScanDebugCaptureMode.Transport)
            {
                if (!_parameters.TryParseInput(ExposureMicroseconds, Adc1Offset, Adc1Gain, Adc2Offset, Adc2Gain, SysClockMhz, out var exposure, out var error)
                    || !TryParseSelectedScanMotor(out _, out error))
                    return error;
                if (!TryGetEffectiveScanMotorIntervalNs(exposure.ExposureTicks, exposure.SysClockKhz, out _, out error, updateEditor: false))
                    return "Prototype_TrialTransportPlanInvalid".GetLocalizedFormatOrFallback("Check the transport settings in Scan. {0}", error);
            }
            return string.Empty;
        }
    }
    public Visibility TrialSamplingValidationVisibility => string.IsNullOrEmpty(TrialSamplingValidationText) ? Visibility.Collapsed : Visibility.Visible;

    private void InitializeTrialSampling()
    {
        if (TrialChannels.Count != 0) return;
        foreach (var role in CalibrationChannelOptions) TrialChannels.Add(new(this, role));
    }

    internal void NotifyTrialSamplingState()
    {
        OnPropertyChanged(nameof(CanEditTrialSampling));
        OnPropertyChanged(nameof(TrialChannelSelectionVisibility));
        OnPropertyChanged(nameof(TrialStopVisibility));
        StopTrialSampleCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(TrialSampleActionText));
        OnPropertyChanged(nameof(TrialTransportSummary));
        OnPropertyChanged(nameof(TrialSamplingValidationText));
        OnPropertyChanged(nameof(TrialSamplingValidationVisibility));
        StartTrialSampleCommand.NotifyCanExecuteChanged();
        foreach (var channel in TrialChannels) channel.Refresh();
    }

    private string[] GetTrialSelectedRoles() => TrialTargetModeIndex == 0
        ? string.IsNullOrWhiteSpace(SelectedCalibrationChannel) ? [] : [SelectedCalibrationChannel]
        : TrialChannels.Where(channel => channel.IsSelected).Select(channel => channel.Role).ToArray();

    private bool IsTrialRoleMapped(string role)
        => AcquisitionChannels.Any(channel => string.Equals(channel.Role, role, StringComparison.OrdinalIgnoreCase)
            && channel.LedIndex < 5)
            && (!string.Equals(role, "White", StringComparison.OrdinalIgnoreCase) || IsWhiteSourceAvailable(SelectedWhiteLightSource));

    private bool CanStartTrialSample() => CanEditTrialSampling && IsConnected
        && string.IsNullOrEmpty(TrialSamplingValidationText)
        && CanExecuteRuntimeCommand(ScanDebugRuntimeCommandKind.StartScan, GetTrialSelectedRoles());

    [RelayCommand(CanExecute = nameof(CanStartTrialSample))]
    private async Task StartTrialSample()
    {
        if (!CanStartTrialSample()) return;
        var roles = GetTrialSelectedRoles();
        var channels = roles.Select(role => AcquisitionChannels.FirstOrDefault(channel => string.Equals(channel.Role, role, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (channels.Any(channel => channel is null))
        {
            StatusText = "Prototype_TrialMappingRequired".GetLocalizedOrFallback("Configure an LED mapping for every trial channel.");
            ReportOperationFailure("TrialSampling", StatusText);
            return;
        }
        _trialCaptureContext = new(TrialRows, TrialCaptureMode, channels.Select(channel => channel!).ToArray());
        NotifyTrialSamplingState();
        try { await StartScan(); }
        finally
        {
            _trialCaptureContext = null;
            NotifyTrialSamplingState();
            NotifyActionAvailabilityChanged();
        }
    }

    private bool CanStopTrialSample() => _trialCaptureContext is not null && CanStopScan();

    [RelayCommand(CanExecute = nameof(CanStopTrialSample))]
    private async Task StopTrialSample()
    {
        if (CanStopTrialSample())
            await StopScan();
    }

    private IEnumerable<ScanDebugAcquisitionChannelViewModel> CaptureChannels(bool useTrialCapture = true)
        => useTrialCapture && _trialCaptureContext is { } trial ? trial.Channels
            : AcquisitionChannels.Where(channel => channel.IsSelected);
    private ScanDebugCaptureMode EffectiveCaptureMode => _trialCaptureContext?.Mode ?? SelectedCaptureMode;
    private string EffectiveCaptureRows => _trialCaptureContext?.Rows ?? SelectedRows;
    private bool TryParseConfigurationRows(out int rows) => int.TryParse(SelectedRows, out rows) && rows > 0;

    private bool TryGetCaptureProfile(string role, out ScanChannelCalibrationProfile profile)
    {
        if (_trialCaptureContext is null) return TryGetSavedCalibrationProfile(role, out profile!);
        if (string.Equals(role, SelectedCalibrationChannel, StringComparison.OrdinalIgnoreCase))
            return TryBuildCurrentCalibrationProfile(out profile!);
        return TryGetCalibrationProfile(role, out profile!);
    }

    private sealed record TrialCaptureContext(string Rows, ScanDebugCaptureMode Mode,
        IReadOnlyList<ScanDebugAcquisitionChannelViewModel> Channels);
}
