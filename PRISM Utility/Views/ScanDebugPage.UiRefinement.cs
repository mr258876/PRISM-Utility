using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.ViewModels;

namespace PRISM_Utility.Views;

public sealed partial class ScanDebugPage
{
    private async void SaveCurrentConfigurationButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SaveFilmProfileJsonCommand.CanExecute(null))
            await ViewModel.SaveFilmProfileJsonCommand.ExecuteAsync(null);
        else if (ViewModel.CanUseEditingDraftFiles)
            await ViewModel.SaveEditingDraftAsync(App.GetService<IScanFilmProfileFileGateway>());
    }

    private void OpenDeviceChannelsSettings_Click(object sender, RoutedEventArgs e)
        => App.GetService<INavigationService>().NavigateTo(AppRoute.Settings,
            SettingsViewModel.DeviceChannelsNavigationParameter);


}
