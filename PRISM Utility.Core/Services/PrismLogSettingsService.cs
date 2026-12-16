using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Core.Services;

public sealed class PrismLogSettingsService : IPrismLogSettingsService
{
    private const string DebugConsoleEnabledKey = "DebugConsoleMirrorEnabled";
    private const string FileLogEnabledKey = "DebugFileLogEnabled";

    private readonly ILocalSettingsService _localSettingsService;
    private readonly SemaphoreSlim _initializeGate = new(1, 1);
    private volatile bool _isInitialized;

    private volatile bool _isDebugConsoleEnabled;
    private volatile bool _isFileLogEnabled;

    public bool IsDebugConsoleEnabled => _isDebugConsoleEnabled;
    public bool IsFileLogEnabled => _isFileLogEnabled;

    public PrismLogSettingsService(ILocalSettingsService localSettingsService)
    {
        _localSettingsService = localSettingsService;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_isInitialized)
            return;

        await _initializeGate.WaitAsync(cancellationToken);
        try
        {
            if (_isInitialized)
                return;

            cancellationToken.ThrowIfCancellationRequested();
            _isDebugConsoleEnabled = await _localSettingsService.ReadSettingAsync<bool?>(DebugConsoleEnabledKey) ?? false;
            _isFileLogEnabled = await _localSettingsService.ReadSettingAsync<bool?>(FileLogEnabledKey) ?? false;
            _isInitialized = true;
        }
        finally
        {
            _initializeGate.Release();
        }
    }

    public async Task SetDebugConsoleEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        if (IsDebugConsoleEnabled == enabled)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        await _localSettingsService.SaveSettingAsync(DebugConsoleEnabledKey, enabled);
        _isDebugConsoleEnabled = enabled;
    }

    public async Task SetFileLogEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        if (IsFileLogEnabled == enabled)
            return;

        cancellationToken.ThrowIfCancellationRequested();
        await _localSettingsService.SaveSettingAsync(FileLogEnabledKey, enabled);
        _isFileLogEnabled = enabled;
    }
}
