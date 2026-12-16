using Microsoft.UI.Xaml.Controls;
using PRISM_Utility.Helpers;

namespace PRISM_Utility.Views;

public sealed partial class SettingsPage
{
    internal Task<bool> ConfirmEngineeringLeaveAsync()
        => App.MainWindow.Content is ShellPage shell
            ? shell.ConfirmEngineeringLeaveAsync()
            : Task.FromResult(!Workbench.HasPendingEngineeringIllumination);
}

public sealed partial class ShellPage
{
    private bool _confirmingEngineeringLeave;

    // The scanner outlives the settings page. Check again at shutdown even when
    // the user explicitly left test lighting on while switching workspaces.
    internal async Task<bool> ConfirmEngineeringLeaveAsync()
    {
        var tuning = ViewModel.Tuning;
        if (!tuning.HasPendingEngineeringIllumination) return true;
        if (_confirmingEngineeringLeave) return false;

        _confirmingEngineeringLeave = true;
        try
        {
            var retry = false;
            while (tuning.HasPendingEngineeringIllumination)
            {
                var decision = await ShowDecisionAsync(new ContentDialog
                {
                    Title = (retry ? "Engineering_OffUnconfirmed" : "Engineering_LeaveTitle").GetLocalized(),
                    PrimaryButtonText = (retry ? "Engineering_Retry" : "Engineering_LeaveOff").GetLocalized(),
                    SecondaryButtonText = "Engineering_LeaveOn".GetLocalized(),
                    CloseButtonText = "Engineering_LeaveCancel".GetLocalized(),
                    DefaultButton = ContentDialogButton.Primary
                });
                if (decision != ContentDialogResult.Primary)
                    return decision == ContentDialogResult.Secondary;
                if (await tuning.TurnOffEngineeringIlluminationAsync()) return true;
                retry = true;
            }
            return true;
        }
        finally
        {
            _confirmingEngineeringLeave = false;
        }
    }
}
