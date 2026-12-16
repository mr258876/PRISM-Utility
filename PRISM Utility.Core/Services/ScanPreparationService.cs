using System.Collections.ObjectModel;
using PRISM_Utility.Core.Helpers;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

public sealed record ScanProfileSelection(
    ScanFilmParameterProfileSet Document,
    ScanDeviceSettings Device,
    ScanChannelAssignment ChannelAssignment,
    ScanColorManagementOptions ColorManagement);

public sealed record PreparedScan(
    ScanWorkflowRequest Request,
    ScanChannelAssignment ChannelAssignment,
    IReadOnlyDictionary<string, ScanChannelCalibrationProfile> ChannelProfiles,
    ScanColorManagementOptions ColorManagement,
    ScanChannelAlignmentMode AlignmentMode,
    ScanDngExportMode DngExportMode,
    string ProfileName,
    bool RequiresLiveClockVerification,
    ScanLinePitchPlanResult LinePitchPlan);

public sealed class ScanPreparationException(string message) : InvalidOperationException(message)
{
}

public static class ScanPreparationService
{
    /// <summary>
    /// Prepare an imported film document without changing the calibration repository.
    /// Without a scanner snapshot this is a preview using the first active profile's
    /// timing. Prepare again under the running session with the live clock and row limit.
    /// </summary>
    public static PreparedScan Prepare(
        ScanFilmParameterProfileSet profile,
        ScanDeviceSettings device,
        ScanBulkInTransferOptions transfer,
        ScanParameterSnapshot? live = null,
        int? singleTransferMaxRows = null,
        ScanColorManagementOptions? defaultColor = null)
        => Prepare(ResolveProfile(profile, device, defaultColor), transfer, live, singleTransferMaxRows);

    /// <summary>Validate the profile, channel mappings and calibration without assuming live sensor timing.</summary>
    public static ScanProfileSelection ResolveProfile(ScanFilmParameterProfileSet profile, ScanDeviceSettings device,
        ScanColorManagementOptions? defaultColor = null)
    {
        // Import migrates older documents. Validate again after any in-memory overrides.
        if (profile.SchemaVersion != ScanFilmProfileDocumentService.CurrentSchemaVersionValue)
            throw new ScanPreparationException("Import the film profile with the current document service before preparing a scan.");
        var parsed = ScanFilmProfileDocumentNormalization.NormalizeCurrentDocument(profile, profile.SchemaVersion);
        if (!parsed.CanApply)
        {
            var issue = parsed.Validation.Issues.First(i => i.Severity == ScanFilmProfileValidationSeverity.Error);
            throw new ScanPreparationException($"Invalid film profile at {issue.FieldPath} ({issue.Code}).");
        }
        var document = parsed.Document!;
        var acquisition = document.AcquisitionSettings!;
        var recipe = document.ScanRecipeSettings;
        device = device.Normalize();
        var mappings = device.ValidateMappings();
        if (!mappings.IsValid)
            throw new ScanPreparationException($"Invalid device mappings ({mappings.Error}).");

        var selected = acquisition.AcquisitionChannelAssignment!;
        var selectedRoles = selected.Roles.Select(ScanDeviceSettings.NormalizeProjectedChannelRole).ToArray();
        var physical = device.ChannelRoles;
        var whiteSource = acquisition.WhiteChannelSettings?.Source ?? WhiteLightSource.DedicatedLed;
        if (!TryValidateChannelMapping(selectedRoles, physical, whiteSource, out var missing, out var forWhite))
            throw new ScanPreparationException(missing is null ? "Select at least one acquisition channel."
                : $"Configure exactly one {missing} LED for the selected {(forWhite ? "white light source" : "capture channel")}.");

        var orientation = recipe?.ChannelAssignment ?? selected;
        var roles = ProjectRoles(selectedRoles, physical);
        var assignment = ProjectAssignment(roles, orientation.Roles, orientation.ReversedFlags);
        foreach (var role in roles.Where(ScanChannelRoleHelper.IsActiveRole))
            GetProfile(role, acquisition, document.ChannelProfiles);
        var color = PrepareColor(recipe?.ColorManagement ?? defaultColor ?? ScanColorManagementOptions.CreateDefault());
        return new ScanProfileSelection(document, device, assignment, color);
    }

    public static PreparedScan Prepare(ScanProfileSelection selection, ScanBulkInTransferOptions transfer,
        ScanParameterSnapshot? live = null, int? singleTransferMaxRows = null)
    {
        var (document, device, assignment, color) = selection;
        var acquisition = document.AcquisitionSettings!;
        var recipe = document.ScanRecipeSettings;
        var roles = assignment.Roles;
        var scanner = live ?? GetProfile(roles.First(ScanChannelRoleHelper.IsActiveRole), acquisition, document.ChannelProfiles).Parameters;
        var request = BuildWorkflowRequest(acquisition, device, scanner, assignment, document.ChannelProfiles, out var plan);
        if (singleTransferMaxRows is int limit && !IsTransferSupported(request, transfer, limit))
            throw new ScanPreparationException($"Scan exceeds the single-transfer limit of {limit} rows.");

        var dng = recipe?.DngExportMode ?? ScanDngExportMode.LinearRaw4;
        if (dng == ScanDngExportMode.LinearRgbIrw && !SupportsDualFileDng(roles))
            dng = ScanDngExportMode.LinearRaw4;

        return new PreparedScan(request, assignment, CaptureChannelProfiles(request, document.ChannelProfiles), color,
            recipe?.AlignmentMode ?? ScanChannelAlignmentMode.Ecc, dng, document.ProfileName, live is null, plan);
    }

    // Import accepts historical values. Check active processing inputs before
    // capturing and supply valid defaults for inactive fields, as the editor does.
    private static ScanColorManagementOptions PrepareColor(ScanColorManagementOptions color)
    {
        if (!double.IsFinite(color.OutputGamma) || color.OutputGamma < 0.1)
            throw new ScanPreparationException("Output gamma must be at least 0.1.");

        static bool ValidWavelength(double value) => value is >= 380 and <= 780;
        var modeValid = Enum.IsDefined(color.TargetWhitePointMode);
        var temperatureValid = color.ManualWhitePointColorTemperatureK is >= 1667 and <= 25000;
        if (color.IsEnabled)
        {
            if (!ValidWavelength(color.RedWavelengthNm) || !ValidWavelength(color.GreenWavelengthNm) || !ValidWavelength(color.BlueWavelengthNm))
                throw new ScanPreparationException("RGB wavelengths must be between 380 and 780 nm.");
            if (!modeValid)
                throw new ScanPreparationException("Invalid target white point mode.");
            if (color.TargetWhitePointMode == ScanTargetWhitePointMode.ManualColorTemperature && !temperatureValid)
                throw new ScanPreparationException("Manual white point color temperature must be between 1667 and 25000 K.");
        }
        var defaults = ScanColorManagementOptions.CreateDefault();
        return color with
        {
            RedWavelengthNm = ValidWavelength(color.RedWavelengthNm) ? color.RedWavelengthNm : defaults.RedWavelengthNm,
            GreenWavelengthNm = ValidWavelength(color.GreenWavelengthNm) ? color.GreenWavelengthNm : defaults.GreenWavelengthNm,
            BlueWavelengthNm = ValidWavelength(color.BlueWavelengthNm) ? color.BlueWavelengthNm : defaults.BlueWavelengthNm,
            TargetWhitePointMode = modeValid ? color.TargetWhitePointMode : defaults.TargetWhitePointMode,
            ManualWhitePointColorTemperatureK = temperatureValid ? color.ManualWhitePointColorTemperatureK : defaults.ManualWhitePointColorTemperatureK
        };
    }

    public static bool IsValidClock(uint khz)
        => khz is >= ScanDebugConstants.MinSysClockKhz and <= ScanDebugConstants.MaxSysClockKhz;

    public static void VerifyClock(ScanWorkflowRequest request, ScanParameterSnapshot live)
    {
        if (!IsValidClock(live.SysClockKhz))
            throw new ScanPreparationException("The scanner clock is unavailable.");
        if (live.SysClockKhz != request.SysClockKhz)
            throw new ScanPreparationException("The scanner clock changed. Prepare the scan again.");
    }

    public static bool IsTransferSupported(ScanWorkflowRequest request, ScanBulkInTransferOptions transfer, int singleTransferMaxRows)
        => request.Rows <= singleTransferMaxRows || request.WarmUpEnabled
            || (transfer.ReadMode == ScanBulkInReadMode.MultiBuffered && transfer.RawIoEnabled);

    public static bool SupportsDualFileDng(IEnumerable<string> channelRoles)
    {
        var roles = channelRoles.Where(ScanChannelRoleHelper.IsActiveRole).ToArray();
        var extras = ScanChannelRoleHelper.CountIrOrWhiteRoles(roles);
        return extras is 1 or 2 && roles.Length == 3 + extras
            && roles.Distinct(StringComparer.OrdinalIgnoreCase).Count() == roles.Length
            && new[] { "Red", "Green", "Blue" }.All(role => roles.Contains(role));
    }

    public static bool TryValidateChannelMapping(
        IReadOnlyList<string> selectedRoles, IReadOnlyList<string> physicalRoles, WhiteLightSource whiteSource,
        out string? missingRole, out bool forWhite)
    {
        forWhite = false;
        missingRole = selectedRoles.FirstOrDefault(role => ScanChannelRoleHelper.IsActiveRole(role)
            && role != "White" && ScanChannelRoleHelper.CountRole(physicalRoles, role) != 1);
        if (missingRole is not null || !selectedRoles.Any(ScanChannelRoleHelper.IsActiveRole))
            return false;

        if (selectedRoles.Contains("White"))
        {
            var required = whiteSource == WhiteLightSource.RgbComposite ? new[] { "Red", "Green", "Blue" } : new[] { "White" };
            missingRole = required.FirstOrDefault(role => ScanChannelRoleHelper.CountRole(physicalRoles, role) != 1);
            forWhite = missingRole is not null;
        }
        return missingRole is null;
    }

    public static string[] ProjectRoles(IReadOnlyList<string> selectedRoles, IReadOnlyList<string> physicalRoles)
    {
        var projected = physicalRoles.Select(role => selectedRoles.Contains(role, StringComparer.OrdinalIgnoreCase) ? role : "Unused").ToList();
        if (selectedRoles.Contains("White", StringComparer.OrdinalIgnoreCase) && !projected.Contains("White"))
            projected.Add("White");
        return projected.ToArray();
    }

    public static ScanChannelAssignment ProjectAssignment(
        string[] roles, IReadOnlyList<string> originalRoles, IReadOnlyList<bool> originalReversed)
    {
        bool IsReversed(string role)
        {
            if (!ScanChannelRoleHelper.IsActiveRole(role))
                return false;
            for (var index = 0; index < originalRoles.Count; index++)
                if (string.Equals(originalRoles[index], role, StringComparison.OrdinalIgnoreCase))
                    return originalReversed[index];
            return false;
        }
        return new(roles[0], roles[1], roles[2], roles[3],
            IsReversed(roles[0]), IsReversed(roles[1]), IsReversed(roles[2]), IsReversed(roles[3]),
            roles.Length > 4 ? roles[4] : "Unused", roles.Length > 4 && IsReversed(roles[4]));
    }

    private static ScanChannelCalibrationProfile GetProfile(
        string role, ScanFilmAcquisitionSettings acquisition, IReadOnlyDictionary<string, ScanChannelCalibrationProfile> profiles)
    {
        var profile = role == "White" && acquisition.WhiteChannelSettings is { } white
            ? white.ActiveSettings?.Profile
            : profiles.GetValueOrDefault(role);
        return profile ?? throw new ScanPreparationException($"Missing calibration profile for {role}.");
    }

    /// <summary>Build a request from current controls or an imported document, with channels projected onto device slots.</summary>
    public static ScanWorkflowRequest BuildWorkflowRequest(
        ScanFilmAcquisitionSettings acquisition, ScanDeviceSettings device, ScanParameterSnapshot scanner,
        ScanChannelAssignment assignment, IReadOnlyDictionary<string, ScanChannelCalibrationProfile> profiles,
        out ScanLinePitchPlanResult linePitchPlan)
    {
        if (!IsValidClock(scanner.SysClockKhz))
            throw new ScanPreparationException("The scanner clock is unavailable.");
        var rows = acquisition.Rows;
        if (!ScanRowCountValidation.IsValidForHostBuffer(rows))
            throw new ScanPreparationException($"Rows must be in [1, {ScanRowCountValidation.MaxHostRows}].");
        device = device.Normalize();
        var motorId = device.DefaultScanMotorId!.Value;
        var motorSettings = device.GetMotorSettings(motorId);
        var intervalNs = acquisition.MotorIntervalNs;
        var pitch = acquisition.TargetLinePitchMicrometers;
        if (pitch is double target && !ScanTimingMath.TryConvertLineDistanceMillimetersToMotorIntervalNs(
                target / 1_000.0, scanner.ExposureTicks, scanner.SysClockKhz, motorSettings,
                ScanDebugConstants.MotionMinIntervalNs, out intervalNs))
            throw new ScanPreparationException("The requested line pitch is outside the supported motor interval range.");
        var targetPitch = pitch ?? ScanTimingMath.ConvertMotorIntervalToLineDistanceMillimeters(
            intervalNs, scanner.ExposureTicks, scanner.SysClockKhz, motorSettings) * 1_000.0;

        var passRoles = assignment.Roles.ToArray();
        var passProfiles = passRoles.Select(role => ScanChannelRoleHelper.IsActiveRole(role)
            ? GetProfile(role, acquisition, profiles).Parameters with { SysClockKhz = scanner.SysClockKhz }
            : scanner).ToArray();
        var alternate = acquisition.TransportStrategy == ScanFilmTransportStrategy.AlternateDirection;
        var linePitchInput = new ScanWorkflowLinePitchInput(
            targetPitch, motorSettings, ScanDebugConstants.MotionMinIntervalNs, new uint?[passRoles.Length]);
        linePitchPlan = ScanTimingMath.BuildLinePitchPlan(new ScanLinePitchPlanRequest(
            rows,
            linePitchInput.TargetLinePitchMicrometers,
            linePitchInput.MotorMechanics,
            linePitchInput.MinimumMotorIntervalNanoseconds,
            passRoles.Select((channelRole, passIndex) => new ScanLinePitchPassInput(
                passIndex,
                channelRole,
                ScanChannelRoleHelper.IsActiveRole(channelRole),
                passProfiles[passIndex].ExposureTicks,
                scanner.SysClockKhz,
                ParameterProfile: passProfiles[passIndex])).ToArray()));
        if (!linePitchPlan.CanScan || (alternate && !linePitchPlan.CanUseAlternateDirection))
        {
            throw new ScanPreparationException(linePitchPlan.Issues.FirstOrDefault(issue => issue.Severity != ScanLinePitchIssueSeverity.Warning
                && (issue.Scope == ScanLinePitchIssueScope.Plan
                    || (alternate && issue.Scope == ScanLinePitchIssueScope.AlternateDirection)))?.Message
                ?? "The requested line pitch cannot be used for this scan.");
        }

        var settings = ProjectLighting(acquisition.Normalize() with { MotorIntervalNs = intervalNs },
            device, assignment, profiles.GetValueOrDefault("White"));
        return new ScanWorkflowRequest(
            rows, settings.WarmUpEnabled,
            new[] { settings.Led1Level, settings.Led2Level, settings.Led3Level, settings.Led4Level },
            passRoles, passProfiles, motorId, intervalNs, settings.StartingDirectionPositive, alternate,
            scanner.ExposureTicks, scanner.SysClockKhz, settings, LinePitchInput: linePitchInput);
    }

    /// <summary>Map the film's LED drives to physical slots for focus and calibration as well as scanning.</summary>
    public static ScanFilmAcquisitionSettings ProjectLighting(
        ScanFilmAcquisitionSettings acquisition, ScanDeviceSettings device, ScanChannelCalibrationProfile? legacyWhiteProfile = null)
    {
        var source = acquisition.Normalize();
        device = device.Normalize();
        var selected = source.AcquisitionChannelAssignment!;
        var roles = ProjectRoles(selected.Roles, device.ChannelRoles);
        return ProjectLighting(source, device, ProjectAssignment(roles, selected.Roles, selected.ReversedFlags), legacyWhiteProfile);
    }

    private static ScanFilmAcquisitionSettings ProjectLighting(
        ScanFilmAcquisitionSettings source, ScanDeviceSettings device, ScanChannelAssignment assignment,
        ScanChannelCalibrationProfile? legacyWhiteProfile)
    {
        var physicalRoles = device.ChannelRoles;
        var lighting = physicalRoles.Select(role => WhiteChannelSettings.FindComponent(source, role) ?? new WhiteLightComponentSettings()).ToArray();
        var steadyMask = (byte)lighting.Select((component, index) => component.Mode == WhiteLightDriveMode.Steady ? 1 << index : 0).Sum();
        var syncMask = (byte)lighting.Select((component, index) => component.Mode == WhiteLightDriveMode.Synchronized ? 1 << index : 0).Sum();
        var white = source.WhiteChannelSettings;
        if (white is null && (legacyWhiteProfile is not null || assignment.Roles.Contains("White")))
            white = WhiteChannelSettings.FromLegacy(legacyWhiteProfile, source);
        return (source with
        {
            ScanMotorId = device.DefaultScanMotorId!.Value,
            Led1ChannelColor = physicalRoles[0],
            Led2ChannelColor = physicalRoles[1],
            Led3ChannelColor = physicalRoles[2],
            Led4ChannelColor = physicalRoles[3],
            Led1Level = lighting[0].Level,
            Led2Level = lighting[1].Level,
            Led3Level = lighting[2].Level,
            Led4Level = lighting[3].Level,
            Led1PulseClock = lighting[0].PulseClock,
            Led2PulseClock = lighting[1].PulseClock,
            Led3PulseClock = lighting[2].PulseClock,
            Led4PulseClock = lighting[3].PulseClock,
            SteadyMask = steadyMask,
            SyncMask = syncMask,
            AcquisitionChannelAssignment = assignment,
            WhiteChannelSettings = white
        }).Normalize();
    }

    public static IReadOnlyDictionary<string, ScanChannelCalibrationProfile> CaptureChannelProfiles(
        ScanWorkflowRequest request, IReadOnlyDictionary<string, ScanChannelCalibrationProfile> activeProfiles)
    {
        var profiles = new Dictionary<string, ScanChannelCalibrationProfile>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < request.PassChannelRoles.Length; index++)
        {
            var role = request.PassChannelRoles[index];
            if (!ScanChannelRoleHelper.IsActiveRole(role))
                continue;

            var profile = GetProfile(role, request.AcquisitionSettings!, activeProfiles);
            profiles[role] = profile with { Parameters = request.PassParameterProfiles[index] };
        }
        return new ReadOnlyDictionary<string, ScanChannelCalibrationProfile>(profiles);
    }
}
