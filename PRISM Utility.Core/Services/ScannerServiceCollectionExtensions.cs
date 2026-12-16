using Microsoft.Extensions.DependencyInjection;
using PRISM_Utility.Core.Contracts.Services;

namespace PRISM_Utility.Core.Services;

public static class ScannerServiceCollectionExtensions
{
    /// <summary>The host supplies its own local settings and logging providers.</summary>
    public static IServiceCollection AddPrismScanner(this IServiceCollection services, bool watchDevices = true)
    {
        services.AddSingleton<IUsbService>(provider =>
            new UsbService(provider.GetRequiredService<IPrismLogger>(), watchDevices: watchDevices));
        services.AddSingleton<ScannerProcessLock>();
        services.AddSingleton<IScanTransferSettingsService, ScanTransferSettingsService>();
        services.AddSingleton<IScanDeviceSettingsService, ScanDeviceSettingsService>();
        services.AddSingleton<IScanColorManagementSettingsService, ScanColorManagementSettingsService>();
        services.AddSingleton<IScanDngGeometrySettingsService, ScanDngGeometrySettingsService>();
        services.AddSingleton<IScanFilmProfileDocumentService, ScanFilmProfileDocumentService>();
        services.AddSingleton<IUsbUsageCoordinator, UsbUsageCoordinator>();
        services.AddSingleton<IScanSessionServiceFactory, ScanSessionServiceFactory>();
        services.AddSingleton<IScannerDeviceSessionManager, ScannerDeviceSessionManager>();
        services.AddTransient<IScanProtocolService, ScanProtocolService>();
        services.AddTransient<IScanImageDecoder, ScanImageDecoder>();
        services.AddTransient<IScanCompositeImageProcessor, ScanCompositeImageProcessor>();
        services.AddTransient<IScanChannelAlignmentService, ScanChannelAlignmentService>();
        services.AddTransient<IScanWorkflowService, ScanWorkflowService>();
        services.AddTransient<IScanIlluminationService, ScanIlluminationService>();
        services.AddTransient<IScanParameterService, ScanParameterService>();
        services.AddTransient<IScanAutoCalibrationService, ScanAutoCalibrationService>();
        services.AddTransient<IScanAutoFocusService, ScanAutoFocusService>();
        services.AddTransient<IScanSessionService, ScanSessionService>();
        services.AddSingleton<IScanWorkflowSessionCoordinator, ScanWorkflowSessionCoordinator>();
        services.AddTransient<IDngWriterService, DngWriterService>();
        services.AddSingleton<IFileService, FileService>();
        services.AddSingleton<IAtomicFileWriter, AtomicFileWriter>();
        services.AddTransient<IScanImageOutputService, ScanImageOutputService>();
        return services;
    }
}
