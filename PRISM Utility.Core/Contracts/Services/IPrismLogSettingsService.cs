namespace PRISM_Utility.Core.Contracts.Services;

public interface IPrismLogSettingsService
{
    bool IsDebugConsoleEnabled { get; }

    bool IsFileLogEnabled { get; }

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task SetDebugConsoleEnabledAsync(bool enabled, CancellationToken cancellationToken = default);

    Task SetFileLogEnabledAsync(bool enabled, CancellationToken cancellationToken = default);
}
