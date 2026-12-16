#if PRISM_VISUAL_QA
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PRISM_Utility.Views;
using Windows.Foundation;

namespace PRISM_Utility;

internal static partial class PrismVisualQaCaptureService
{
    private static List<(string Name, Rect Bounds)> GetColdNavigationIcons(ShellPage shell, string? scenario)
    {
        var wide = scenario switch
        {
            "wide" => true,
            "compact" => false,
            _ => throw new ArgumentException("Cold navigation requires a wide or compact launch.")
        };
        VerifyScannerStatusCaptionAlignment(shell);
        var nav = (NavigationView)shell.FindName("NavigationViewControl");
        var mode = wide ? NavigationViewDisplayMode.Expanded : NavigationViewDisplayMode.Compact;
        if ((shell.ActualWidth >= 1000) != wide || nav.DisplayMode != mode || nav.IsPaneOpen != wide)
            throw new InvalidOperationException($"Cold {scenario} launch: width {shell.ActualWidth}, mode {nav.DisplayMode}, open {nav.IsPaneOpen}.");

        var items = nav.MenuItems.Concat(nav.FooterMenuItems).Append(nav.SettingsItem).Cast<NavigationViewItem>().ToList();
        if (items.Count != 5)
            throw new InvalidOperationException($"Expected five cold navigation entries, found {items.Count}.");

        var paneWidth = wide ? nav.OpenPaneLength : nav.CompactPaneLength;
        var navTop = nav.TransformToVisual(shell).TransformPoint(default).Y;
        Rect BoundsInShell(FrameworkElement element) => element.TransformToVisual(shell)
            .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        bool IsCentered(Rect rect) => Math.Abs(rect.Left + rect.Width / 2 - paneWidth / 2) <= 1.5;

        var icons = new List<(string Name, Rect Bounds)>();
        foreach (var item in items)
        {
            var name = item.Content?.ToString() ?? item.Name;
            var icon = item.Icon;
            if (icon is null || !icon.IsLoaded || !IsTargetVisible(icon))
                throw new InvalidOperationException($"Cold navigation icon '{name}' is not visible.");
            var bounds = BoundsInShell(icon);
            if (bounds.Width < 2 || bounds.Height < 2 || bounds.Left < 2 || bounds.Right > paneWidth
                || bounds.Top < navTop || bounds.Bottom > shell.ActualHeight)
                throw new InvalidOperationException($"Cold navigation icon '{name}' is outside the visible pane: {bounds}.");
            if (!IsCentered(bounds))
                throw new InvalidOperationException($"Cold navigation icon '{name}' is off center in the {paneWidth} DIP pane: {bounds}.");
            icons.Add((name, bounds));

            var caption = item.FindDescendant<TextBlock>(text => text.Name == "NavigationCaption");
            if (caption is null || IsTargetVisible(caption) != wide)
                throw new InvalidOperationException($"Cold {scenario} navigation caption '{name}' is missing or has incorrect visibility.");
            if (!wide) continue;

            var label = BoundsInShell(caption);
            if (!caption.IsLoaded || string.IsNullOrWhiteSpace(caption.Text) || caption.IsTextTrimmed
                || label.Width <= 0 || label.Height <= 0 || label.Left < 0 || label.Right > paneWidth
                || !IsCentered(label) || label.Top < bounds.Bottom || label.Bottom > BoundsInShell(item).Bottom)
                throw new InvalidOperationException($"Cold navigation caption '{name}' must fit centered below its icon: {label}, icon {bounds}.");
        }
        return icons;
    }

    private static void VerifyScannerStatusCaptionAlignment(ShellPage shell)
    {
        var caption = App.MainWindow.AppWindow.TitleBar;
        var scale = shell.XamlRoot.RasterizationScale;
        foreach (var name in new[] { "ScannerConnectionButton", "ScannerStatusBadge" })
        {
            var element = (FrameworkElement)shell.FindName(name);
            var bounds = element.TransformToVisual(shell).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            var center = (bounds.Top + bounds.Height / 2) * scale;
            if (bounds.Width <= 0 || Math.Abs(center - caption.Height / 2d) > 1.5 ||
                bounds.Left * scale < caption.LeftInset || (shell.ActualWidth - bounds.Right) * scale < caption.RightInset)
                throw new InvalidOperationException($"{name} at {bounds} (scale {scale}) is misaligned with caption height {caption.Height} and insets {caption.LeftInset}, {caption.RightInset}.");
        }
    }

    private static void VerifyColdNavigationPixels(List<(string Name, Rect Bounds)> icons, FrameworkElement shell,
        int pixelWidth, int pixelHeight, byte[] pixels)
    {
        var scaleX = pixelWidth / shell.ActualWidth;
        var scaleY = pixelHeight / shell.ActualHeight;
        foreach (var (name, bounds) in icons)
        {
            var left = (int)Math.Floor(bounds.Left * scaleX);
            var right = Math.Min(pixelWidth, (int)Math.Ceiling(bounds.Right * scaleX));
            var top = (int)Math.Floor(bounds.Top * scaleY);
            var bottom = Math.Min(pixelHeight, (int)Math.Ceiling(bounds.Bottom * scaleY));
            var ink = 0;
            for (var y = top; y < bottom; y++)
            {
                // Compare the glyph with its own row background, including for the selected navigation item.
                var bg = 4 * (y * pixelWidth + left - 1);
                for (var x = left; x < right; x++)
                {
                    var i = 4 * (y * pixelWidth + x);
                    if (Math.Abs(pixels[i] - pixels[bg]) > 48 || Math.Abs(pixels[i + 1] - pixels[bg + 1]) > 48
                        || Math.Abs(pixels[i + 2] - pixels[bg + 2]) > 48)
                        ink++;
                }
            }
            if (ink < 4)
                throw new InvalidOperationException($"Cold navigation icon '{name}' has only {ink} foreground pixels at {bounds}.");
        }
    }

    private static async Task<CaptureResult> ExerciseNavigationHistoryAsync(Page source, CaptureRequest request)
    {
        var shell = (ShellPage)App.MainWindow.Content;
        var navigation = shell.ViewModel.NavigationService;
        var frame = navigation.Frame ?? throw new InvalidOperationException("The Shell navigation frame is unavailable.");
        var originalPage = source.GetType();
        await ResizePageContentAsync(shell, request.RootWidth!.Value, shell.ActualHeight);
        if (!ReferenceEquals(frame.Content, source) || navigation.CanGoBack || FindVisibleButton(shell, "NavigationViewBackButton") is not null)
            throw new InvalidOperationException("A fresh workspace must open without a visible Back arrow or a previous page.");

        shell.ShowDeviceClockSettings();
        await WaitForNavigationAsync(() => frame.Content is SettingsPage page && page.IsLoaded && page.ViewModel.IsDeviceSettingsLoaded
            && FindVisibleButton(shell, "NavigationViewBackButton") is not null, "The Settings page or history arrow did not appear.");
        var settings = (SettingsPage)frame.Content;
        if (!navigation.CanGoBack || frame.BackStack.Last().SourcePageType != originalPage || settings.VisualQaSection != "Connection")
            throw new InvalidOperationException("Opening clock settings must retain the originating workspace in history.");
        var body = (FrameworkElement)settings.FindName("SettingsBody");
        if (body.TransformToVisual(settings).TransformPoint(default).Y > 16)
            throw new InvalidOperationException("Settings categories should start at the top, without a separate title row.");
        var navigationView = (NavigationView)shell.FindName("NavigationViewControl");
        var back = FindVisibleButton(shell, "NavigationViewBackButton")!;
        var center = back.TransformToVisual(navigationView).TransformPoint(new Point(back.ActualWidth / 2, 0)).X;
        var paneWidth = navigationView.IsPaneOpen ? navigationView.OpenPaneLength : navigationView.CompactPaneLength;
        if (Math.Abs(center - paneWidth / 2) > 1.5)
            throw new InvalidOperationException($"Back arrow is off center in the {paneWidth} DIP pane: {center}.");
        var capture = await CaptureAsync(settings, request);

        var testDirtySettings = source is ResultsPage;
        if (testDirtySettings)
        {
            settings.ViewModel.DngActiveStart = "unfinished";
            if (!settings.ViewModel.HasDeviceSettingsChanges)
                throw new InvalidOperationException("The isolated geometry draft must be dirty before testing navigation.");
        }
        InvokeNavigationButton(FindVisibleButton(shell, "NavigationViewBackButton")!);
        if (testDirtySettings)
        {
            Button? DialogButton(string name) => VisualTreeHelper.GetOpenPopupsForXamlRoot(shell.XamlRoot)
                .Select(popup => FindVisibleButton(popup.Child, name)).FirstOrDefault(button => button is not null);
            await WaitForNavigationAsync(() => settings.VisualQaLeaveDialogOpen && DialogButton("CloseButton") is not null,
                "Back did not open the unsaved settings dialog.");
            InvokeNavigationButton(DialogButton("CloseButton")!);
            // The popup can disappear before ContentDialog.ShowAsync finishes and the page releases its guard.
            await WaitForNavigationAsync(() => !settings.VisualQaLeaveDialogOpen && DialogButton("CloseButton") is null,
                "The Keep editing action did not complete.");
            if (!ReferenceEquals(frame.Content, settings) || !navigation.CanGoBack || settings.ViewModel.DngActiveStart != "unfinished")
                throw new InvalidOperationException("Keeping the draft must leave Settings, its history, and its input intact.");
            InvokeNavigationButton(FindVisibleButton(shell, "NavigationViewBackButton")!);
            await WaitForNavigationAsync(() => settings.VisualQaLeaveDialogOpen, "Back did not reopen the unsaved settings dialog.");
            await WaitForNavigationAsync(() => DialogButton("SecondaryButton") is not null, "The reopened dialog did not show its discard action.");
            InvokeNavigationButton(DialogButton("SecondaryButton")!);
        }
        await WaitForNavigationAsync(() => frame.Content?.GetType() == originalPage && !navigation.CanGoBack
            && FindVisibleButton(shell, "NavigationViewBackButton") is null, "Back did not restore the previous workspace and hide the arrow.");
        return capture;
    }

    private static Button? FindVisibleButton(DependencyObject? node, string name)
    {
        if (node is null || node is UIElement { Visibility: Visibility.Collapsed }) return null;
        if (node is Button button && button.Name == name && button.IsLoaded && button.ActualWidth > 0) return button;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindVisibleButton(VisualTreeHelper.GetChild(node, i), name) is { } match) return match;
        return null;
    }

    private static void InvokeNavigationButton(Button button)
    {
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button) ?? new ButtonAutomationPeer(button);
        if (!button.IsEnabled || peer.GetPattern(PatternInterface.Invoke) is not IInvokeProvider action)
            throw new InvalidOperationException($"The native {button.Name} button cannot be invoked.");
        action.Invoke();
    }

    private static async Task WaitForNavigationAsync(Func<bool> ready, string error)
    {
        for (var attempt = 0; attempt < 80; attempt++)
        {
            if (ready()) return;
            await Task.Delay(50);
        }
        throw new InvalidOperationException(error);
    }
}
#endif
