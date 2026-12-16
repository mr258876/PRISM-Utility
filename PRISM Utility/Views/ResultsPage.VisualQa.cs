#if PRISM_VISUAL_QA
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using PRISM_Utility.Core.Contracts.Services;
using Windows.Foundation;

namespace PRISM_Utility.Views;

public sealed partial class ResultsPage
{
    private bool _historyVisualQaSeeded;

    internal async Task<object> ApplyHistoryVisualQaAsync(string? scenario, double? width, double? height, string? theme)
    {
        if (Enum.TryParse<ElementTheme>(theme, true, out var requestedTheme)
            && App.MainWindow.Content is FrameworkElement shell)
            shell.RequestedTheme = requestedTheme;
        if (width is > 0 && height is > 0)
        {
            CompactResultSelector.IsDropDownOpen = false;
            // The compact rail leaves more than 760 DIPs even at the minimum window width.
            // Constrain only the QA content for the stacked layout scenario.
            ContentArea.MaxWidth = width.Value < 760 ? width.Value : double.PositiveInfinity;
            await PrismVisualQaCaptureService.ResizePageContentAsync(ContentArea, width.Value, height.Value);
        }

        switch (scenario)
        {
            case "empty":
                if (_historyVisualQaSeeded || ViewModel.CapturedResults.Count != 0)
                    throw new InvalidOperationException("The empty result view requires an untouched native session.");
                break;
            case "seedHistory":
                if (_historyVisualQaSeeded || ViewModel.CapturedResults.Count != 0)
                    throw new InvalidOperationException("Result history can only be seeded once, from an empty session.");
                ViewModel.SeedVisualQaHistory();
                _historyVisualQaSeeded = true;
                break;
            case "showHistory":
            case "selectFirst":
            case "selectSecond":
                if (!_historyVisualQaSeeded || ViewModel.CapturedResults.Count < 2)
                    throw new InvalidOperationException("The native history exercise needs at least two retained captures.");
                var selector = VisibleHistorySelector;
                if (!selector.IsEnabled)
                    throw new InvalidOperationException("The result selector is disabled.");
                if (scenario == "showHistory")
                {
                    if (selector == CompactResultSelector)
                        CompactResultSelector.IsDropDownOpen = true;
                    else
                        ResultHistoryList.ScrollIntoView(ResultHistoryList.Items[0]);
                }
                else
                {
                    // Exercise the same two-way SelectedItem binding as an interactive selection.
                    selector.SelectedIndex = scenario == "selectFirst" ? 0 : 1;
                    CompactResultSelector.IsDropDownOpen = false;
                }
                break;
            default:
                throw new ArgumentException($"Unknown results visual QA scenario '{scenario}'.", nameof(scenario));
        }

        UpdateLayout();
        await Task.Delay(250);
        var renderedRecords = ReadVisualQaHistoryRecords();
        if (scenario == "showHistory")
        {
            // Popup creation and item virtualization can span multiple native layout frames.
            for (var attempt = 0; attempt < 20 && (renderedRecords.Length < 2 || renderedRecords.Any(texts => texts.Length == 0)); attempt++)
            {
                await Task.Delay(75);
                UpdateLayout();
                renderedRecords = ReadVisualQaHistoryRecords();
            }
        }

        return new
        {
            page = nameof(ResultsPage), isLoaded = IsLoaded,
            actualSessionConnected = App.GetService<IScannerDeviceSessionManager>().TryGetConnectedSession() is not null,
            rootWidth = ContentArea.ActualWidth, rootHeight = ContentArea.ActualHeight,
            windowRootWidth = XamlRoot.Size.Width, windowRootHeight = XamlRoot.Size.Height,
            capturedResultCount = ViewModel.CapturedResults.Count,
            historyLayout = VisibleHistorySelector == CompactResultSelector ? "compact" : "wide",
            compactPickerOpen = CompactResultSelector.IsDropDownOpen,
            expectedRecords = ViewModel.CapturedResults.Take(2).Select(capture => new
            {
                name = capture.Name, caption = capture.Caption, channels = capture.ChannelSummary,
                time = capture.CapturedAt.ToLocalTime().ToString("HH:mm:ss"), rows = capture.Result.Rows
            }).ToArray(),
            renderedRecords,
            compactSelectionTexts = VisibleHistorySelector == CompactResultSelector && !CompactResultSelector.IsDropDownOpen
                ? VisibleHistoryTexts(CompactResultSelector, ContentArea).ToArray() : Array.Empty<string>(),
            selectedIndex = ViewModel.SelectedCaptureResult is { } selected ? ViewModel.CapturedResults.IndexOf(selected) : -1,
            selectorIndex = VisibleHistorySelector.SelectedIndex,
            notice = new { text = ResultHistoryNoticeText.Text, inViewport = WithinHistoryViewport(ResultHistoryNoticeText, ContentArea) }
        };
    }

    private Selector VisibleHistorySelector =>
        HistoryPanel.Visibility == Visibility.Visible ? ResultHistoryList : CompactResultSelector;

    internal FrameworkElement? GetHistoryVisualQaPopup()
    {
        if (!CompactResultSelector.IsDropDownOpen || CompactResultSelector.ContainerFromIndex(0) is not FrameworkElement item)
            return null;
        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot);
        for (DependencyObject? ancestor = item; ancestor is not null; ancestor = VisualTreeHelper.GetParent(ancestor))
            if (popups.Any(popup => ReferenceEquals(popup.Child, ancestor)))
                return ancestor as FrameworkElement;
        return null;
    }

    private string[][] ReadVisualQaHistoryRecords()
    {
        var selector = VisibleHistorySelector;
        var viewport = selector == CompactResultSelector ? GetHistoryVisualQaPopup() : ContentArea;
        return Enumerable.Range(0, Math.Min(2, selector.Items.Count)).Select(index =>
            viewport is not null && selector.ContainerFromIndex(index) is FrameworkElement container
                ? VisibleHistoryTexts(container, viewport).ToArray() : Array.Empty<string>()).ToArray();
    }

    private static IEnumerable<string> VisibleHistoryTexts(DependencyObject root, FrameworkElement viewport)
    {
        if (root is TextBlock text && !string.IsNullOrWhiteSpace(text.Text) && WithinHistoryViewport(text, viewport))
            yield return text.Text;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var value in VisibleHistoryTexts(VisualTreeHelper.GetChild(root, index), viewport))
                yield return value;
    }

    private static bool WithinHistoryViewport(FrameworkElement element, FrameworkElement viewport)
    {
        if (!element.IsLoaded || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            return false;
        var rect = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is not FrameworkElement ancestor)
                continue;
            if (ancestor.Visibility != Visibility.Visible)
                return false;
            if (ancestor is ScrollViewer || ReferenceEquals(ancestor, viewport))
            {
                var bounds = element.TransformToVisual(ancestor).TransformBounds(rect);
                if (bounds.Left < -1 || bounds.Top < -1
                    || bounds.Right > ancestor.ActualWidth + 1 || bounds.Bottom > ancestor.ActualHeight + 1)
                    return false;
                if (ReferenceEquals(ancestor, viewport))
                    return true;
            }
        }
        return false;
    }
}
#endif
