using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Helpers;
using PRISM_Utility.ViewModels;
using Windows.System;

namespace PRISM_Utility.Views;

public sealed partial class ShellPage
{
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private readonly SemaphoreSlim _calibrationPromptGate = new(1, 1);
    private readonly CancellationTokenSource _shellLifetime = new();
    private ScanCalibrationPromptRequest? _pendingCalibrationPrompt;
    private LogPage? _logPage;
    private string? _sidePanelKind;
    private bool _hadImportReview;
    private bool _isDecisionOpen;

    private void InitializeWorkbenchHost()
    {
        ViewModel.Tuning.AttachRuntimeBindings();
        var saveAccelerator = new KeyboardAccelerator { Key = VirtualKey.S, Modifiers = VirtualKeyModifiers.Control };
        saveAccelerator.Invoked += SaveAccelerator_Invoked;
        KeyboardAccelerators.Add(saveAccelerator);
        ViewModel.Tuning.CalibrationPromptRequested += OnShellCalibrationPromptRequested;
        ViewModel.Tuning.FilmProfileDiscardConfirmationRequested += OnShellDiscardConfirmationRequested;
        ViewModel.Tuning.NoticeRequested += OnShellNoticeRequested;
        ViewModel.Tuning.FilmProfileValidationReviewRequested += OnShellValidationRequested;
        ViewModel.Tuning.CurrentFilmProfileIssueNavigationRequested += OnShellProfileIssueNavigationRequested;
        ViewModel.Tuning.PropertyChanged += OnTuningPresentationChanged;
        NavigationFrame.Navigated += OnWorkspaceNavigated;
        KeyDown += OnWorkbenchKeyDown;
    }

    private void UnregisterWorkbenchHost()
    {
        _shellLifetime.Cancel();
        if (_logPage is not null) _logPage.DockCloseRequested -= CloseLogs_Click;
        _pendingCalibrationPrompt?.CompletionSource.TrySetResult(false);
        ViewModel.Tuning.CalibrationPromptRequested -= OnShellCalibrationPromptRequested;
        ViewModel.Tuning.FilmProfileDiscardConfirmationRequested -= OnShellDiscardConfirmationRequested;
        ViewModel.Tuning.NoticeRequested -= OnShellNoticeRequested;
        ViewModel.Tuning.FilmProfileValidationReviewRequested -= OnShellValidationRequested;
        ViewModel.Tuning.CurrentFilmProfileIssueNavigationRequested -= OnShellProfileIssueNavigationRequested;
        ViewModel.Tuning.PropertyChanged -= OnTuningPresentationChanged;
        NavigationFrame.Navigated -= OnWorkspaceNavigated;
        KeyDown -= OnWorkbenchKeyDown;
    }

    private void OnWorkspaceNavigated(object sender, NavigationEventArgs args)
    {
        if (args.SourcePageType == typeof(SettingsPage)) CloseSidePanel();
    }

    private void ShellRoot_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        LogDock.Height = Math.Clamp(args.NewSize.Height * .30, 180, 300);
        UpdateSidePanelWidth();
    }

    private void UpdateSidePanelWidth()
    {
        var width = PageContentHost.ActualWidth;
        var open = _sidePanelKind is not null;
        var stacked = open && width < 760;
        SidePanelColumn.Width = !open || stacked ? new GridLength(0)
            : new GridLength(Math.Min(360, Math.Max(260, width * .38)));
        SidePanelRow.Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(SidePanel, stacked ? 0 : 1);
        Grid.SetRow(SidePanel, stacked ? 1 : 0);
        Grid.SetColumnSpan(SidePanel, stacked ? 2 : 1);
        WorkspaceArea.ColumnSpacing = open && !stacked ? 12 : 0;
        WorkspaceArea.RowSpacing = stacked ? 12 : 0;
    }

    private void OpenSidePanel(string kind)
    {
        _sidePanelKind = kind;
        SidePanel.Visibility = Visibility.Visible;
        ChangesContent.Visibility = ChangesActions.Visibility = kind == "changes" ? Visibility.Visible : Visibility.Collapsed;
        IssuesContent.Visibility = kind == "issues" ? Visibility.Visible : Visibility.Collapsed;
        ImportContent.Visibility = ImportActions.Visibility = kind == "import" ? Visibility.Visible : Visibility.Collapsed;
        SidePanelTitle.Text = (kind switch
        {
            "changes" => "PrototypeShell_ChangesTitle",
            "import" => "PrototypeShell_ImportTitle",
            _ => "PrototypeShell_IssuesTitle"
        }).GetLocalized();
        UpdateSidePanelWidth();
        UpdateImportReviewEntry();
    }

    private void CloseSidePanel()
    {
        _sidePanelKind = null;
        SidePanel.Visibility = Visibility.Collapsed;
        UpdateSidePanelWidth();
        UpdateImportReviewEntry();
    }

    private void UpdateImportReviewEntry()
        => ResumeProfileImportButton.Visibility = ViewModel.Tuning.HasPendingFilmProfileImportResult && _sidePanelKind != "import"
            ? Visibility.Visible : Visibility.Collapsed;

    private void ResumeImportReview_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.Tuning.HasPendingFilmProfileImportResult)
            OpenSidePanel("import");
    }

    internal void ShowProfilePicker(FrameworkElement? anchor = null)
    {
        if (ShowPendingScanInput()) return;
        if (ViewModel.CanEditProfile) ProfilePickerFlyout.ShowAt(anchor ?? ProfilePicker);
    }

    internal void FocusWorkbenchSaveAction()
    {
        SaveProfileButton.StartBringIntoView();
        SaveProfileButton.Focus(FocusState.Programmatic);
    }

    internal void ShowProfileReview()
        => OpenSidePanel(ViewModel.Tuning.HasPendingFilmProfileImportResult ? "import" : "issues");

    internal void ShowDeviceClockSettings()
        => ViewModel.NavigationService.NavigateTo(AppRoute.Settings, "clock");

    private void CloseSidePanel_Click(object sender, RoutedEventArgs args)
    {
        var closingImport = _sidePanelKind == "import";
        CloseSidePanel();
        if (closingImport && ResumeProfileImportButton.Visibility == Visibility.Visible)
            ResumeProfileImportButton.Focus(FocusState.Programmatic);
        else
            ProfileChangesButton.Focus(FocusState.Programmatic);
    }
    private void ProfileChanges_Click(object sender, RoutedEventArgs args)
    {
        if (_sidePanelKind == "changes") CloseSidePanel(); else OpenSidePanel("changes");
    }

    private void ValidateProfile_Click(object sender, RoutedEventArgs args)
    {
        if (ShowPendingScanInput()) return;
        if (ViewModel.Tuning.ValidateFilmProfileCommand.CanExecute(null))
            ViewModel.Tuning.ValidateFilmProfileCommand.Execute(null);
        OpenSidePanel("issues");
    }

    private void OnShellValidationRequested(object? sender, EventArgs args)
        => DispatcherQueue.TryEnqueue(() => OpenSidePanel("issues"));

    private void OnShellProfileIssueNavigationRequested(ScanFilmProfileIssueNavigationRequest request)
    {
        if (request.Section == ScanFilmProfileIssueNavigationSection.AcquisitionPlan)
        {
            if (request.EditorTarget == ScanFilmProfileIssueEditorTarget.ScanMotor)
                ViewModel.NavigationService.NavigateTo(AppRoute.Settings, "motors");
            else if (NavigationFrame.Content is ScanPage scanPage)
                scanPage.FocusPlanField(request.EditorTarget);
            else
                ViewModel.NavigationService.NavigateTo(AppRoute.Scan, request.EditorTarget);
            return;
        }
        if (request.EditorTarget == ScanFilmProfileIssueEditorTarget.ChannelParameters
            && ViewModel.Tuning.CurrentFilmProfileValidationIssues.Any(issue => issue.FieldPath == request.FieldPath
                && FilmProfileValidationTextPresenter.IsSystemClockInputIssue(issue)))
            ShowDeviceClockSettings();
    }

    private void OnTuningPresentationChanged(object? sender, PropertyChangedEventArgs args)
    {
        var hasReview = ViewModel.Tuning.HasPendingFilmProfileImportResult;
        if (hasReview && !_hadImportReview) OpenSidePanel("import");
        else if (!hasReview && _hadImportReview && _sidePanelKind == "import") CloseSidePanel();
        if (hasReview != _hadImportReview) UpdateImportReviewEntry();
        _hadImportReview = hasReview;
    }

    private async void LocateProfileIssue_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: ScanFilmProfileValidationIssueDisplay issue }) return;
        var destination = ScanFilmProfileIssueNavigation.Resolve(issue.Issue, issue.Source, ViewModel.Tuning.CalibrationChannelOptions);
        if (destination?.Section == ScanFilmProfileIssueNavigationSection.AcquisitionPlan
            || FilmProfileValidationTextPresenter.IsSystemClockInputIssue(issue.Issue))
        {
            // The view model rejects stale/import issues before the shell routes its request.
            await ViewModel.Tuning.TryRequestCurrentFilmProfileIssueNavigationAsync(issue);
            return;
        }
        if (NavigationFrame.Content is not ScanDebugPage)
        {
            if (!ViewModel.NavigationService.NavigateTo(AppRoute.ScanDebug)) return;
        }
        if (NavigationFrame.Content is not ScanDebugPage page) return;
        try { await page.WaitForWorkbenchNavigationReadyAsync(_shellLifetime.Token); }
        catch (OperationCanceledException) { return; }
        if (!ReferenceEquals(NavigationFrame.Content, page)) return;
        await ViewModel.Tuning.NavigateToCurrentFilmProfileValidationIssueCommand.ExecuteAsync(issue);
    }

    private async void OpenProfile_Click(object sender, RoutedEventArgs args)
    {
        ProfilePickerFlyout.Hide();
        if (ShowPendingScanInput()) return;
        await ViewModel.Tuning.LoadFilmProfileJsonCommand.ExecuteAsync(null);
        if (ViewModel.Tuning.HasPendingFilmProfileImportResult) OpenSidePanel("import");
    }

    private async void NewProfile_Click(object sender, RoutedEventArgs args)
    {
        ProfilePickerFlyout.Hide();
        if (ShowPendingScanInput()) return;
        await ViewModel.Tuning.NewFilmProfileCommand.ExecuteAsync(null);
    }

    private async void OpenDraft_Click(object sender, RoutedEventArgs args)
    {
        ProfilePickerFlyout.Hide();
        if (ShowPendingScanInput()) return;
        await ViewModel.Tuning.LoadEditingDraftAsync(App.GetService<IScanFilmProfileFileGateway>());
    }

    private async void SaveDraft_Click(object sender, RoutedEventArgs args)
    {
        ProfilePickerFlyout.Hide();
        if (ShowPendingScanInput()) return;
        await ViewModel.Tuning.SaveEditingDraftAsync(App.GetService<IScanFilmProfileFileGateway>());
    }

    internal async Task<bool> ConfirmWindowCloseAsync()
    {
        var tuning = ViewModel.Tuning;
        var page = NavigationFrame.Content;
        var settings = page as SettingsPage;
        bool IsCurrent() => !_shellLifetime.IsCancellationRequested && ReferenceEquals(page, NavigationFrame.Content);

        // Do not interrupt a picker or turn a pending in-app decision into a discard.
        if (_isDecisionOpen || tuning.IsFilmProfileOperationRunning || tuning.SaveFilmProfileJsonCommand.IsRunning)
            return false;
        if (settings?.ViewModel.SaveDeviceSettingsCommand.ExecutionTask is { IsCompleted: false } saving)
            await saving;
        if (!IsCurrent()) return false;

        var deviceEdited = settings?.ViewModel.HasDeviceSettingsChanges == true;
        var profileEdited = tuning.HasUnsavedWorkbenchEdits;
        var incompleteScan = ViewModel.Scan.HasUnpublishedScanInput;
        if (!deviceEdited && !profileEdited && !incompleteScan) return true;

        // Unpublished scan text is local to Scan and cannot be saved in a tuning draft.
        var saveDraft = profileEdited && tuning.RequiresEditingDraftForClose;
        var canSave = !incompleteScan && !ViewModel.HasActiveTask
            && (!deviceEdited || settings!.ViewModel.CanSaveDeviceSettings)
            && (!profileEdited || (saveDraft ? tuning.CanUseEditingDraftFiles : ViewModel.CanSaveProfile));
        var messages = new List<string>();
        if (deviceEdited) messages.Add("Settings_DeviceLeaveMessage".GetLocalized());
        if (profileEdited) messages.Add("Shell_CloseProfile".GetLocalized());
        if (incompleteScan) messages.Add("Shell_CloseIncompleteScan".GetLocalized());
        else if (!canSave) messages.Add("ScanDebug_SaveHintBusy".GetLocalized());
        var choice = await ShowDecisionAsync(new ContentDialog
        {
            Title = "Shell_CloseTitle".GetLocalized(),
            Content = string.Join(Environment.NewLine, messages),
            PrimaryButtonText = canSave ? (saveDraft ? "Shell_CloseSaveDraft" : "Shell_CloseSave").GetLocalized() : string.Empty,
            SecondaryButtonText = "Shell_CloseDiscard".GetLocalized(),
            CloseButtonText = "Settings_DeviceKeepEditing".GetLocalized(),
            DefaultButton = ContentDialogButton.Close
        });
        if (!IsCurrent()) return false;
        if (choice == ContentDialogResult.Secondary) return true;
        if (choice != ContentDialogResult.Primary || !canSave) return false;

        // Validate the device first so the saved configuration uses the correct motor mapping.
        if (deviceEdited)
        {
            await settings!.SaveCurrentSettingsAsync();
            if (!IsCurrent() || settings.ViewModel.HasDeviceSettingsChanges) return false;
        }
        if (profileEdited)
        {
            if (!ViewModel.CanEditProfile || saveDraft != tuning.RequiresEditingDraftForClose) return false;
            if (saveDraft)
                await tuning.SaveEditingDraftAsync(App.GetService<IScanFilmProfileFileGateway>());
            else if (!await tuning.EnsureSavedFilmProfileForScanAsync())
                return false;
        }

        // Saving can yield to another edit, a canceled picker or a failed write.
        return IsCurrent() && settings?.ViewModel.HasDeviceSettingsChanges != true
            && !tuning.HasUnsavedWorkbenchEdits && !ViewModel.Scan.HasUnpublishedScanInput;
    }

    internal async Task<ContentDialogResult> ShowDecisionAsync(ContentDialog dialog, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shellLifetime.Token);
        try
        {
            await _dialogGate.WaitAsync(linked.Token);
        }
        catch (OperationCanceledException) { return ContentDialogResult.None; }
        try
        {
            if (linked.IsCancellationRequested) return ContentDialogResult.None;
            _isDecisionOpen = true;
            dialog.XamlRoot = XamlRoot;
            dialog.RequestedTheme = ActualTheme;
            var showing = dialog.ShowAsync();
            using var cancel = linked.Token.Register(() => DispatcherQueue.TryEnqueue(dialog.Hide));
            return await showing;
        }
        finally
        {
            _isDecisionOpen = false;
            _dialogGate.Release();
        }
    }

    private void OnShellCalibrationPromptRequested(object? sender, ScanCalibrationPromptRequest request)
    {
        if (!DispatcherQueue.TryEnqueue(async () => await ShowCalibrationPromptAsync(request)))
            request.CompletionSource.TrySetResult(false);
    }

    private async Task ShowCalibrationPromptAsync(ScanCalibrationPromptRequest request)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(request.HostCancellationToken, _shellLifetime.Token);
        var acquired = false;
        try
        {
            await _calibrationPromptGate.WaitAsync(linked.Token);
            acquired = true;
            if (request.CompletionSource.Task.IsCompleted) return;
            _pendingCalibrationPrompt = request;
            PromptTitle.Text = request.Prompt.Title;
            PromptMessage.Text = request.Prompt.Content;
            PromptAcceptButton.Content = request.Prompt.PrimaryButtonText;
            PromptCancelButton.Content = request.Prompt.CloseButtonText;
            ShellPrompt.Visibility = Visibility.Visible;
            using var cancel = linked.Token.Register(() => request.CompletionSource.TrySetResult(false));
            await request.CompletionSource.Task;
        }
        catch (OperationCanceledException) { request.CompletionSource.TrySetResult(false); }
        catch (Exception error) { request.CompletionSource.TrySetException(error); }
        finally
        {
            if (ReferenceEquals(_pendingCalibrationPrompt, request))
            {
                _pendingCalibrationPrompt = null;
                ShellPrompt.Visibility = Visibility.Collapsed;
            }
            if (acquired) _calibrationPromptGate.Release();
        }
    }

    private void PromptAccept_Click(object sender, RoutedEventArgs args) => _pendingCalibrationPrompt?.CompletionSource.TrySetResult(true);
    private void PromptCancel_Click(object sender, RoutedEventArgs args) => _pendingCalibrationPrompt?.CompletionSource.TrySetResult(false);

    private void OnShellDiscardConfirmationRequested(object? sender, ScanFilmProfileDiscardConfirmationRequest request)
    {
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var result = await ShowDecisionAsync(new ContentDialog
                {
                    Title = request.TitleResourceKey.GetLocalized(), Content = request.MessageResourceKey.GetLocalized(),
                    PrimaryButtonText = request.PrimaryButtonResourceKey.GetLocalized(), CloseButtonText = request.CloseButtonResourceKey.GetLocalized(),
                    DefaultButton = ContentDialogButton.Close
                }, request.HostCancellationToken);
                request.CompletionSource.TrySetResult(result == ContentDialogResult.Primary);
            }
            catch (Exception error) { request.CompletionSource.TrySetException(error); }
        })) request.CompletionSource.TrySetResult(false);
    }

    private void OnShellNoticeRequested(object? sender, ScanNoticeRequest request)
    {
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            if (!request.HostCancellationToken.IsCancellationRequested && !_shellLifetime.IsCancellationRequested)
            {
                ShellNotice.Title = request.Title;
                ShellNotice.Message = request.Content;
                ShellNotice.Visibility = Visibility.Visible;
                ShellNotice.IsOpen = true;
            }
            request.CompletionSource.TrySetResult();
        })) request.CompletionSource.TrySetResult();
    }

    private void ShellNotice_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (!sender.IsOpen) sender.Visibility = Visibility.Collapsed;
    }
    private void LogDockItem_Tapped(object sender, TappedRoutedEventArgs args) { ToggleLogDock(); args.Handled = true; }
    private void LogDockItem_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Enter or VirtualKey.Space) { ToggleLogDock(); args.Handled = true; }
    }
    private void ToggleLogDock()
    {
        if (LogDock.Visibility == Visibility.Visible) { CloseLogs(); return; }
        if (_logPage is null)
        {
            _logPage = new LogPage();
            _logPage.DockCloseRequested += CloseLogs_Click;
        }
        LogDockContent.Content = _logPage;
        LogDock.Visibility = Visibility.Visible;
    }
    private void CloseLogs() { LogDock.Visibility = Visibility.Collapsed; LogDockContent.Content = null; }
    private void CloseLogs_Click(object? sender, EventArgs args)
    {
        CloseLogs();
        LogDockItem.Focus(FocusState.Programmatic);
    }

    private async void SaveAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_isDecisionOpen) return;
        args.Handled = true;
        if (NavigationFrame.Content is SettingsPage settings) await settings.SaveCurrentSettingsAsync();
        else if (!ShowPendingScanInput() && ViewModel.CanSaveProfile)
            await ViewModel.Tuning.SaveFilmProfileJsonCommand.ExecuteAsync(null);
    }

    private bool ShowPendingScanInput()
    {
        if (!ViewModel.Scan.HasUnpublishedScanInput) return false;
        OpenSidePanel("changes");
        return true;
    }

    private void ReviewScanInput_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.NavigationService.NavigateTo(AppRoute.Scan) || NavigationFrame.Content is ScanPage)
            CloseSidePanel();
    }

    private void OnWorkbenchKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (_isDecisionOpen) return;
        if (args.Key == VirtualKey.Escape && _sidePanelKind is not null) { CloseSidePanel(); args.Handled = true; }
        else if (args.Key == VirtualKey.Escape && LogDock.Visibility == Visibility.Visible) { CloseLogs(); args.Handled = true; }
    }
}
