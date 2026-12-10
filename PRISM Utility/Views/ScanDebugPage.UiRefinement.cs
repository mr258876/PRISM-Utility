using Microsoft.UI.Xaml;
using PRISM_Utility.Core.Contracts.Services;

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
}
