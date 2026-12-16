using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Core.Services;

public sealed class ScanSessionServiceFactory : IScanSessionServiceFactory
{
    private readonly IUsbService _usbService;
    private readonly IScanTransferSettingsService _transferSettingsService;
    private readonly IPrismLogger? _logger;

    public ScanSessionServiceFactory(IUsbService usbService, IScanTransferSettingsService transferSettingsService, IPrismLogger? logger = null)
    {
        _usbService = usbService;
        _transferSettingsService = transferSettingsService;
        _logger = logger;
    }

    public IScanSessionService CreateSession()
        => new ScanSessionService(_usbService, new ScanProtocolService(), _transferSettingsService, _logger);
}
