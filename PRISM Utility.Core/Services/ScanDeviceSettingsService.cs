using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;

namespace PRISM_Utility.Core.Services;

public sealed class ScanDeviceSettingsService : IScanDeviceSettingsService
{
    private const string SettingsKey = "ScanDeviceSettings";

    private readonly ILocalSettingsService _localSettingsService;
    private readonly IPrismLogger? _logger;
    private readonly SemaphoreSlim _initializeGate = new(1, 1);
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private bool _isInitialized;

    public ScanDeviceSettings DefaultSettings => ScanDeviceSettings.CreateDefault();

    public ScanDeviceSettings Settings { get; private set; } = ScanDeviceSettings.CreateDefault();

    public ScanDeviceSettingsService(ILocalSettingsService localSettingsService, IPrismLogger? logger = null)
    {
        _localSettingsService = localSettingsService;
        _logger = logger;
    }

    public async Task InitializeAsync()
    {
        if (_isInitialized)
            return;

        await _initializeGate.WaitAsync();
        try
        {
            if (_isInitialized)
                return;

            ScanDeviceSettings? saved = null;
            try
            {
                saved = await _localSettingsService.ReadSettingAsync<ScanDeviceSettings>(SettingsKey);
            }
            catch (Exception ex)
            {
                _logger.TryLog(PrismLogLevel.Warning, nameof(ScanDeviceSettingsService), "Failed to read saved device settings. Using defaults.", ex);
                saved = null;
            }

            Settings = NormalizeOrDefault(saved);
            _isInitialized = true;
        }
        finally
        {
            _initializeGate.Release();
        }
    }

    public async Task SetSettingsAsync(ScanDeviceSettings settings)
    {
        await InitializeAsync();
        var normalized = NormalizeOrDefault(settings);
        var mappingValidation = normalized.FocusMotorMapping!.Validate();
        if (!mappingValidation.IsValid)
            throw new ArgumentException(mappingValidation.Message, nameof(settings));

        var validation = normalized.ValidateMappings();
        if (!validation.IsValid)
            throw new ArgumentException($"Invalid device channel mapping: {validation.Error}.", nameof(settings));

        await _saveGate.WaitAsync();
        try
        {
            if (Settings == normalized)
                return;

            await _localSettingsService.SaveSettingAsync(SettingsKey, normalized);
            Settings = normalized;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    private ScanDeviceSettings NormalizeOrDefault(ScanDeviceSettings? settings)
        => (settings ?? DefaultSettings).Normalize();
}
