using Microsoft.UI.Xaml;

using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Contracts.Services;

namespace PRISM_Utility.Activation;

public class DefaultActivationHandler : ActivationHandler<LaunchActivatedEventArgs>
{
    private readonly INavigationService _navigationService;

    public DefaultActivationHandler(INavigationService navigationService)
    {
        _navigationService = navigationService;
    }

    protected override bool CanHandleInternal(LaunchActivatedEventArgs args)
    {
        // None of the ActivationHandlers has handled the activation.
        return _navigationService.Frame?.Content == null;
    }

    protected async override Task HandleInternalAsync(LaunchActivatedEventArgs args)
    {
#if PRISM_VISUAL_QA
        // A QA process constructs only its requested page; the capture pump belongs to that page.
        PrismVisualQaPendingCalibrationHook.Activate(_navigationService);
#else
        _navigationService.NavigateTo(AppRoute.ScanDebug, args.Arguments);
#endif

        await Task.CompletedTask;
    }
}
