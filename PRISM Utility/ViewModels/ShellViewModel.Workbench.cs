using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.ViewModels;

public sealed record WorkbenchProfileChange(string Field, string Before, string After);

public partial class ShellViewModel
{
    private IScanFilmProfileWorkspace _profileWorkspace = null!;
    private bool _isSettingsWorkspace;
    public ScanDebugViewModel Tuning { get; private set; } = null!;
    public ScanViewModel Scan { get; private set; } = null!;
    public ObservableCollection<WorkbenchProfileChange> ProfileChanges { get; } = [];
    public IAsyncRelayCommand StopActiveTaskCommand { get; private set; } = null!;
    public Visibility ProfileBarVisibility => _isSettingsWorkspace ? Visibility.Collapsed : Visibility.Visible;
    public bool HasActiveTask => Scan.IsRunning || Scan.IsOutputOperationRunning || Tuning.HasActiveWorkbenchOperation;
    private bool CanStopActiveTask => Scan.IsRunning ? Scan.StopScanCommand.CanExecute(null)
        : Tuning.HasActiveWorkbenchOperation ? Tuning.StopActiveWorkbenchOperationCommand.CanExecute(null)
        : Scan.IsOutputOperationRunning && (Scan.SaveRgbImageCancelCommand.CanExecute(null) || Scan.ExportDngChannelsCancelCommand.CanExecute(null));
    public Visibility TaskBarVisibility => HasActiveTask ? Visibility.Visible : Visibility.Collapsed;
    public string TaskTitle => Scan.IsRunning
        ? "PrototypeShell_TaskScan".GetLocalizedOrFallback("Scanning")
        : Tuning.HasActiveWorkbenchOperation ? Tuning.ActiveWorkbenchOperationText
        : Scan.IsOutputOperationRunning ? "PrototypeShell_TaskOutput".GetLocalizedOrFallback("Output") : string.Empty;
    public string TaskDetail => Scan.IsRunning ? Scan.HeaderScanStatusText
        : Tuning.HasActiveWorkbenchOperation ? Tuning.RunContextText : Scan.IsOutputOperationRunning ? Scan.StatusText : string.Empty;
    public double TaskProgress => Scan.IsRunning ? Scan.ScanProgressValue
        : Tuning.HasActiveWorkbenchOperation ? Tuning.ActiveWorkbenchProgress : 0;
    public double TaskProgressMaximum => Scan.IsRunning ? Math.Max(1, Scan.ScanProgressMaximum) : 100;
    public bool IsTaskProgressIndeterminate => Scan.IsRunning ? Scan.IsScanProgressIndeterminate
        : Tuning.HasActiveWorkbenchOperation ? Tuning.IsWorkbenchProgressIndeterminate : Scan.IsOutputOperationRunning;
    public bool CanEditProfile => !HasActiveTask && !Tuning.IsFilmProfileOperationRunning;
    public bool CanSaveProfile => CanEditProfile && Tuning.SaveFilmProfileJsonCommand.CanExecute(null);
    public string ProfilePickerText => Tuning.HasUnsavedProfileChanges
        ? Tuning.CurrentProfileNameText + " *" : Tuning.CurrentProfileNameText;
    public Visibility PendingScanInputVisibility => Scan.HasUnpublishedScanInput ? Visibility.Visible : Visibility.Collapsed;
    public string PendingScanInputMessage => "PrototypeShell_PendingScanInput".GetLocalizedOrFallback(
        "Complete the remaining inputs in Scan before scanning.");
    public string ChangesSummary => Scan.HasUnpublishedScanInput ? PendingScanInputMessage : ProfileChanges.Count > 0
        ? "PrototypeShell_ChangesCount".GetLocalizedFormatOrFallback("{0} changed fields", ProfileChanges.Count)
        : Tuning.HasUnsavedProfileChanges
            ? "PrototypeShell_PendingInput".GetLocalizedOrFallback("The current input has changes that are not yet a valid configuration. Check the highlighted fields.")
            : _profileWorkspace.LastSavedDocument is null ? Tuning.ProfileSaveStateText
                : "PrototypeShell_NoChanges".GetLocalizedOrFallback("The current configuration matches the saved values.");

    private void InitializeWorkbench(ScanDebugViewModel tuning, ScanViewModel scan, IScanFilmProfileWorkspace workspace)
    {
        Tuning = tuning;
        Scan = scan;
        Tuning.ScanEditor = scan;
        _profileWorkspace = workspace;
        StopActiveTaskCommand = new AsyncRelayCommand(StopActiveTaskAsync, () => HasActiveTask && CanStopActiveTask);
        Tuning.PropertyChanged += OnWorkbenchPropertyChanged;
        Scan.PropertyChanged += OnWorkbenchPropertyChanged;
        Tuning.StopActiveWorkbenchOperationCommand.CanExecuteChanged += OnStopCommandStateChanged;
        Tuning.SaveFilmProfileJsonCommand.CanExecuteChanged += OnSaveCommandStateChanged;
        Scan.StopScanCommand.CanExecuteChanged += OnStopCommandStateChanged;
        Scan.SaveRgbImageCancelCommand.CanExecuteChanged += OnStopCommandStateChanged;
        Scan.ExportDngChannelsCancelCommand.CanExecuteChanged += OnStopCommandStateChanged;
        _profileWorkspace.SnapshotChanged += OnProfileSnapshotChanged;
        RefreshProfileChanges();
    }

    private void UnregisterWorkbench()
    {
        Tuning.ScanEditor = null;
        Tuning.PropertyChanged -= OnWorkbenchPropertyChanged;
        Scan.PropertyChanged -= OnWorkbenchPropertyChanged;
        Tuning.StopActiveWorkbenchOperationCommand.CanExecuteChanged -= OnStopCommandStateChanged;
        Tuning.SaveFilmProfileJsonCommand.CanExecuteChanged -= OnSaveCommandStateChanged;
        Scan.StopScanCommand.CanExecuteChanged -= OnStopCommandStateChanged;
        Scan.SaveRgbImageCancelCommand.CanExecuteChanged -= OnStopCommandStateChanged;
        Scan.ExportDngChannelsCancelCommand.CanExecuteChanged -= OnStopCommandStateChanged;
        _profileWorkspace.SnapshotChanged -= OnProfileSnapshotChanged;
    }

    private void OnStopCommandStateChanged(object? sender, EventArgs args)
        => StopActiveTaskCommand.NotifyCanExecuteChanged();

    private void OnSaveCommandStateChanged(object? sender, EventArgs args)
        => OnPropertyChanged(nameof(CanSaveProfile));

    private void OnWorkbenchPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (ReferenceEquals(sender, Scan) && args.PropertyName == nameof(ScanViewModel.HasUnsavedScanInputs))
            Tuning.OnScanInputsChanged();
        if (ReferenceEquals(sender, Tuning) && args.PropertyName == nameof(ScanDebugViewModel.IsApplyingDeviceClock))
            Scan.OnDeviceClockApplicationChanged(Tuning.IsApplyingDeviceClock);
        RefreshTaskPresentation();
        if ((ReferenceEquals(sender, Tuning) && (args.PropertyName is nameof(ScanDebugViewModel.HasUnsavedProfileChanges) or nameof(ScanDebugViewModel.ProfileSaveStateText)))
            || (ReferenceEquals(sender, Scan) && args.PropertyName == nameof(ScanViewModel.HasUnpublishedScanInput)))
            OnPropertyChanged(nameof(ChangesSummary));
        NotifyScannerConnectionCommandStates();
    }

    private void RefreshTaskPresentation()
    {
        foreach (var name in new[] { nameof(HasActiveTask), nameof(TaskBarVisibility), nameof(TaskTitle), nameof(TaskDetail),
            nameof(TaskProgress), nameof(TaskProgressMaximum), nameof(IsTaskProgressIndeterminate), nameof(CanEditProfile),
            nameof(CanSaveProfile), nameof(ProfilePickerText), nameof(PendingScanInputVisibility) })
            OnPropertyChanged(name);
        StopActiveTaskCommand.NotifyCanExecuteChanged();
    }

    private async Task StopActiveTaskAsync()
    {
        if (Scan.IsRunning)
        {
            if (Scan.StopScanCommand.CanExecute(null)) await Scan.StopScanCommand.ExecuteAsync(null);
        }
        else if (Tuning.HasActiveWorkbenchOperation)
        {
            if (Tuning.StopActiveWorkbenchOperationCommand.CanExecute(null))
                await Tuning.StopActiveWorkbenchOperationCommand.ExecuteAsync(null);
        }
        else if (Scan.IsOutputOperationRunning)
        {
            if (Scan.SaveRgbImageCancelCommand.CanExecute(null)) Scan.SaveRgbImageCancelCommand.Execute(null);
            if (Scan.ExportDngChannelsCancelCommand.CanExecute(null)) Scan.ExportDngChannelsCancelCommand.Execute(null);
        }
    }

    private void OnProfileSnapshotChanged(ScanFilmProfileWorkspaceSnapshot snapshot)
        => _dispatcher.TryEnqueue(RefreshProfileChanges);

    private void RefreshProfileChanges()
    {
        var snapshot = _profileWorkspace.Snapshot;
        static Dictionary<string, string> Flatten(ScanFilmProfileDraft draft)
        {
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            options.Converters.Add(new JsonStringEnumConverter());
            var root = JsonSerializer.SerializeToElement(new { draft.ProfileName, draft.ChannelProfiles, draft.AcquisitionSettings, draft.ScanRecipeSettings }, options);
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            void Visit(JsonElement value, string path)
            {
                if (value.ValueKind == JsonValueKind.Object)
                {
                    if (value.TryGetProperty("start", out var start) && value.TryGetProperty("endInclusive", out var end))
                    {
                        result[path] = $"{start}–{end}";
                        return;
                    }
                    foreach (var property in value.EnumerateObject())
                    {
                        if (property.Name is "savedAtUtc" or "updatedAtUtc" or "activeSettings" or "roles" or "reversedFlags") continue;
                        if (property.Name == "exposureTicks" && value.TryGetProperty("sysClockKhz", out var clock)
                            && clock.TryGetUInt32(out var clockKhz) && clockKhz > 0 && property.Value.TryGetUInt16(out var ticks))
                        {
                            result[path + ".exposureMicroseconds"] = ScanTimingMath.ExposureTicksToMicroseconds(ticks, clockKhz)
                                .ToString("0.###", CultureInfo.CurrentCulture) + " μs";
                            continue;
                        }
                        if (property.Name == "sysClockKhz" && property.Value.TryGetUInt32(out var khz))
                        {
                            result[path + ".sysClockMhz"] = (khz / 1000.0).ToString("0.###", CultureInfo.CurrentCulture) + " MHz";
                            continue;
                        }
                        Visit(property.Value, string.IsNullOrEmpty(path) ? property.Name : path + "." + property.Name);
                    }
                }
                else if (value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                    result[path] = value.ValueKind == JsonValueKind.String ? FormatChangeValue(value.GetString() ?? "—")
                        : value.ValueKind is JsonValueKind.True or JsonValueKind.False
                            ? (value.GetBoolean() ? "PrototypeShell_Enabled" : "PrototypeShell_Disabled").GetLocalized()
                            : value.ToString();
            }
            Visit(root, string.Empty);
            return result;
        }
        var before = Flatten(snapshot.BaselineDraft);
        var after = Flatten(snapshot.CurrentDraft);
        ProfileChanges.Clear();
        foreach (var path in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            var oldValue = before.GetValueOrDefault(path, "—");
            var newValue = after.GetValueOrDefault(path, "—");
            if (!string.Equals(oldValue, newValue, StringComparison.Ordinal))
                ProfileChanges.Add(new(FormatChangeField(path), oldValue, newValue));
        }
        OnPropertyChanged(nameof(ChangesSummary));
    }

    private static string FormatChangeValue(string value) => value switch
    {
        "Red" => "R", "Green" => "G", "Blue" => "B", "White" => "W", "Infrared" => "IR",
        "Unused" => "PrototypeShell_Unused".GetLocalizedOrFallback("Unused"),
        "DedicatedLed" => "PrototypeShell_DedicatedWhite".GetLocalizedOrFallback("Dedicated white LED"),
        "RgbComposite" => "PrototypeShell_RgbWhite".GetLocalizedOrFallback("RGB composite"),
        "ReturnToStart" => "PrototypeShell_ReturnToStart".GetLocalizedOrFallback("Return to start"),
        "AlternateDirection" => "PrototypeShell_AlternateDirection".GetLocalizedOrFallback("Alternate directions"),
        "Off" => "PrototypeShell_Disabled".GetLocalizedOrFallback("Off"),
        "Steady" => "PrototypeShell_Steady".GetLocalizedOrFallback("Steady"),
        "Synchronized" => "PrototypeShell_Synchronized".GetLocalizedOrFallback("Synchronized"),
        _ => value
    };

    private static string FormatChangeField(string path)
    {
        var parts = path.Split('.');
        var field = parts[^1];
        var prefix = new List<string>();
        if (parts[0] == "channelProfiles" && parts.Length > 1) prefix.Add(FormatChangeValue(parts[1]));
        if (parts.Contains("whiteChannelSettings"))
        {
            prefix.Add("W");
            var sourceIndex = Array.IndexOf(parts, "whiteChannelSettings") + 1;
            if (parts.Length > sourceIndex + 1)
                prefix.Add(parts[sourceIndex] == "dedicatedLed"
                    ? "PrototypeShell_DedicatedWhite".GetLocalizedOrFallback("Dedicated white LED")
                    : "PrototypeShell_RgbWhite".GetLocalizedOrFallback("RGB composite"));
            if (parts.Contains("lighting") && parts.Length > 2 && (parts[^2] is "red" or "green" or "blue"))
                prefix.Add(FormatChangeValue(char.ToUpperInvariant(parts[^2][0]) + parts[^2][1..]));
        }

        string label;
        var led = Regex.Match(field, @"^led([1-4])(Level|PulseClock|ChannelColor)$");
        var channel = Regex.Match(field, @"^channel([1-5])(Role|Reversed)$");
        if (led.Success)
        {
            prefix.Add($"LED {led.Groups[1].Value}");
            label = led.Groups[2].Value switch
            {
                "Level" => "PrototypeShell_FieldLevel".GetLocalizedOrFallback("Brightness"),
                "PulseClock" => "PrototypeShell_FieldPulseClock".GetLocalizedOrFallback("Pulse duration / clocks"),
                _ => "PrototypeShell_FieldRole".GetLocalizedOrFallback("Channel role")
            };
        }
        else if (channel.Success)
        {
            prefix.Add((parts[0] == "acquisitionSettings" ? "FilmProfile_Field_Acquisition" : "FilmProfile_Field_ChannelAssignment").GetLocalized());
            prefix.Add("PrototypeShell_FieldChannel".GetLocalizedFormatOrFallback("Channel {0}", channel.Groups[1].Value));
            label = (channel.Groups[2].Value == "Role" ? "PrototypeShell_FieldRole" : "PrototypeShell_FieldReversed").GetLocalized();
        }
        else
        {
            var (key, fallback) = field switch
            {
                "exposureTicks" => ("ExposureTicks", "Exposure / clocks"),
                "sysClockKhz" => ("ClockKhz", "System clock / kHz"),
                "effectiveRange" => ("EffectiveRange", "Effective pixels"),
                "shieldRange" => ("ShieldRange", "Shielded pixels"),
                "focusLeftRange" => ("FocusLeft", "Left focus ROI"),
                "focusRightRange" => ("FocusRight", "Right focus ROI"),
                "focusOverallRange" => ("FocusOverall", "Overall focus ROI"),
                "blackLevel" => ("BlackLevel", "Black reference"),
                "whiteLevel" => ("WhiteLevel", "White reference"),
                "level" => ("Level", "Brightness"),
                "pulseClock" => ("PulseClock", "Pulse duration / clocks"),
                "mode" => ("LightMode", "LED drive mode"),
                "source" => ("WhiteSource", "White light source"),
                "steadyMask" => ("SteadyMask", "Steady LED mask"),
                "syncMask" => ("SyncMask", "Synchronized LED mask"),
                "startingDirectionPositive" => ("StartPositive", "Start in positive direction"),
                "warmUpEnabled" => ("Warmup", "Warm-up"),
                "motorIntervalNs" => ("MotorInterval", "Motor interval / ns"),
                _ => (string.Empty, string.Empty)
            };
            label = key.Length > 0 ? $"PrototypeShell_Field{key}".GetLocalizedOrFallback(fallback)
                : FilmProfileValidationTextPresenter.GetFieldDisplayName(path);
        }
        prefix.Add(label);
        return string.Join(" · ", prefix);
    }
}
