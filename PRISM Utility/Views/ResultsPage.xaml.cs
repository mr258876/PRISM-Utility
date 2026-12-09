using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PRISM_Utility.Contracts.Navigation;
using PRISM_Utility.Contracts.Services;
using PRISM_Utility.Contracts.ViewModels;
using PRISM_Utility.ViewModels;
using Windows.Foundation;
using Windows.System;

namespace PRISM_Utility.Views;

public sealed partial class ResultsPage : Page, IPageViewModelHost<ScanViewModel>
{
    private bool _isLoaded;
    private static readonly float[] PreviewZoomLevels = { 0.001f, 0.0025f, 0.005f, 0.01f, 0.025f, 0.05f, 0.1f, 0.125f, 0.2f, 0.25f, 0.5f, 0.75f, 1f, 2f, 3f, 4f, 6f, 8f, 12f, 16f, 20f };
    private const float MinimumPreviewZoom = 0.001f;
    private const float MaximumPreviewZoom = 20f;
    private bool _previewFitToWindow = true;
    private bool _previewFitUpdateQueued;
    private bool _updatingPreviewView;
    private float _previewContentScale = 1;
    private float _previewFitZoom = 1;
    private uint? _previewPanPointerId;
    private Point _previewPanStart;
    private double _previewPanHorizontalOffset;
    private double _previewPanVerticalOffset;

    public ScanViewModel ViewModel { get; } = App.GetService<ScanViewModel>();

    public ResultsPage()
    {
        InitializeComponent();
        PreviewScrollViewer.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(PreviewScrollViewer_PointerWheelChanged), true);
        PreviewScrollViewer.AddHandler(PointerPressedEvent, new PointerEventHandler(PreviewScrollViewer_PointerPressed), true);
        PreviewScrollViewer.AddHandler(PointerMovedEvent, new PointerEventHandler(PreviewScrollViewer_PointerMoved), true);
        PreviewScrollViewer.AddHandler(PointerReleasedEvent, new PointerEventHandler(PreviewScrollViewer_PointerReleased), true);
        PreviewScrollViewer.AddHandler(PointerCanceledEvent, new PointerEventHandler(PreviewScrollViewer_PointerReleased), true);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
#if PRISM_VISUAL_QA
        Loaded += OnVisualQaLoaded;
        Unloaded += OnVisualQaUnloaded;
#endif
    }

#if PRISM_VISUAL_QA
    private void OnVisualQaLoaded(object sender, RoutedEventArgs e)
        => PrismVisualQaCaptureService.Start(this);

    private async void OnVisualQaUnloaded(object sender, RoutedEventArgs e)
        => await PrismVisualQaCaptureService.StopAsync(this);
#endif

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isLoaded) return;
        _isLoaded = true;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.SetResultsWorkspaceActive(true);
        UpdatePreviewViewport();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (!_isLoaded) return;
        _isLoaded = false;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.SetResultsWorkspaceActive(false);
        _previewPanPointerId = null;
        PreviewScrollViewer.ReleasePointerCaptures();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScanViewModel.ResultPreviewImage))
            UpdatePreviewViewport();
        if (e.PropertyName == nameof(ScanViewModel.HasCapturedResults))
            UpdateWorkspaceLayout();
    }

    private void ContinueScan_Click(object sender, RoutedEventArgs e)
        => App.GetService<INavigationService>().NavigateTo(AppRoute.Scan);

    private void CancelOutput_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SaveRgbImageCommand.Cancel();
        ViewModel.ExportDngChannelsCommand.Cancel();
    }

    private void ContentArea_SizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateWorkspaceLayout();

    private void UpdateWorkspaceLayout()
    {
        if (ResultsLayout is null || PreviewViewportBorder is null || ContentArea.ActualWidth <= 0)
            return;
        var compact = ContentArea.ActualWidth < 1100;
        var stacked = ContentArea.ActualWidth < 760;
        HistoryPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ResultsHistoryColumn.Width = new GridLength(compact ? 0 : 210);
        CompactResultSelector.Visibility = compact && ViewModel.HasCapturedResults ? Visibility.Visible : Visibility.Collapsed;
        ResultsHeader.Visibility = compact && ViewModel.HasCapturedResults ? Visibility.Visible : Visibility.Collapsed;
        ResultsOutputColumn.Width = new GridLength(stacked ? 0 : 300);
        Grid.SetColumn(OutputPanel, stacked ? 1 : 2);
        Grid.SetRow(OutputPanel, stacked ? 1 : 0);
        OutputScroller.MaxHeight = stacked ? Math.Clamp(ResultsLayout.ActualHeight * 0.4, 160, 280) : double.PositiveInfinity;
        var previewHeight = Math.Clamp(ResultsLayout.ActualHeight - (stacked ? OutputScroller.MaxHeight : 0) - 180, 180, 640);
        if (double.IsNaN(PreviewViewportBorder.Height) || Math.Abs(PreviewViewportBorder.Height - previewHeight) > 0.5)
            PreviewViewportBorder.Height = previewHeight;
    }

    private void UpdatePreviewViewport()
    {
        var bitmap = ViewModel.ResultPreviewImage;
        var hasPreview = bitmap is not null && bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0;
        PreviewZoomTools.IsEnabled = hasPreview;
        PreviewZoomTools.Visibility = hasPreview ? Visibility.Visible : Visibility.Collapsed;
        PreviewScrollViewer.IsEnabled = hasPreview;
        ResultPreviewCaption.Visibility = hasPreview ? Visibility.Visible : Visibility.Collapsed;
        PreviewInteractionHintElement.Visibility = hasPreview ? Visibility.Visible : Visibility.Collapsed;
        UpdateWorkspaceLayout();
        if (!hasPreview)
        {
            _previewPanPointerId = null;
            PreviewScrollViewer.ReleasePointerCaptures();
            UpdatePreviewZoomReadout();
            return;
        }

        // Natural image dimensions make 100% mean one image pixel per logical display pixel.
        // Replacing a live frame does not reset the user's zoom or scroll position.
        PreviewImageElement.Width = bitmap!.PixelWidth * _previewContentScale;
        PreviewImageElement.Height = bitmap.PixelHeight * _previewContentScale;
        if (_previewFitToWindow)
            QueuePreviewFit();
        UpdatePreviewZoomReadout();
    }

    private void QueuePreviewFit()
    {
        if (_previewFitUpdateQueued || !_isLoaded)
            return;

        _previewFitUpdateQueued = true;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _previewFitUpdateQueued = false;
            if (!_isLoaded || !_previewFitToWindow || ViewModel.ResultPreviewImage is null)
                return;

            PreviewScrollViewer.UpdateLayout();
            FitPreviewToWindow();
        }))
            _previewFitUpdateQueued = false;
    }

    private void FitPreviewToWindow()
    {
        if (ViewModel.ResultPreviewImage is null || PreviewScrollViewer.ViewportWidth <= 0 || PreviewScrollViewer.ViewportHeight <= 0)
            return;

        _previewFitZoom = Math.Clamp((float)Math.Min(
            PreviewScrollViewer.ViewportWidth / ViewModel.ResultPreviewImage.PixelWidth,
            PreviewScrollViewer.ViewportHeight / ViewModel.ResultPreviewImage.PixelHeight),
            MinimumPreviewZoom, MaximumPreviewZoom);
        _updatingPreviewView = true;
        try
        {
            SetPreviewContentScale(_previewFitZoom);
            _ = PreviewScrollViewer.ChangeView(0, 0, _previewFitZoom / _previewContentScale, true);
        }
        finally
        {
            _updatingPreviewView = false;
        }
        UpdatePreviewZoomReadout();
    }

    private void PreviewFitButton_Click(object sender, RoutedEventArgs e)
    {
        _previewFitToWindow = true;
        PreviewFitButton.IsChecked = true;
        QueuePreviewFit();
    }

    private void PreviewActualSizeButton_Click(object sender, RoutedEventArgs e)
        => ApplyPreviewZoom(1, PreviewViewportCenter);

    private void PreviewZoomOutButton_Click(object sender, RoutedEventArgs e)
        => StepPreviewZoom(false, PreviewViewportCenter);

    private void PreviewZoomInButton_Click(object sender, RoutedEventArgs e)
        => StepPreviewZoom(true, PreviewViewportCenter);

    private Point PreviewViewportCenter => new(PreviewScrollViewer.ViewportWidth / 2, PreviewScrollViewer.ViewportHeight / 2);
    private float ActualPreviewZoom => PreviewScrollViewer.ZoomFactor * _previewContentScale;

    private void StepPreviewZoom(bool zoomIn, Point anchor)
    {
        if (ViewModel.ResultPreviewImage is null)
            return;

        var currentZoom = ActualPreviewZoom;
        var nextZoom = zoomIn
            ? PreviewZoomLevels.FirstOrDefault(zoom => zoom > currentZoom + 0.0001f, MaximumPreviewZoom)
            : PreviewZoomLevels.LastOrDefault(zoom => zoom < currentZoom - 0.0001f, MinimumPreviewZoom);
        ApplyPreviewZoom(nextZoom, anchor);
    }

    private void ApplyPreviewZoom(float zoom, Point anchor)
    {
        if (ViewModel.ResultPreviewImage is null)
            return;

        _previewFitToWindow = false;
        PreviewFitButton.IsChecked = false;
        var oldZoom = ActualPreviewZoom;
        var newZoom = Math.Clamp(zoom, MinimumPreviewZoom, MaximumPreviewZoom);
        var width = ViewModel.ResultPreviewImage.PixelWidth;
        var height = ViewModel.ResultPreviewImage.PixelHeight;
        var viewportWidth = PreviewScrollViewer.ViewportWidth;
        var viewportHeight = PreviewScrollViewer.ViewportHeight;

        // Account for centering when the image is smaller than the viewport, so the
        // image point under the mouse stays in place as it grows beyond the window.
        var oldOriginX = Math.Max((viewportWidth - width * oldZoom) / 2, 0);
        var oldOriginY = Math.Max((viewportHeight - height * oldZoom) / 2, 0);
        var imageX = (PreviewScrollViewer.HorizontalOffset + anchor.X - oldOriginX) / oldZoom;
        var imageY = (PreviewScrollViewer.VerticalOffset + anchor.Y - oldOriginY) / oldZoom;
        var newOriginX = Math.Max((viewportWidth - width * newZoom) / 2, 0);
        var newOriginY = Math.Max((viewportHeight - height * newZoom) / 2, 0);
        var horizontalOffset = Math.Max(imageX * newZoom + newOriginX - anchor.X, 0);
        var verticalOffset = Math.Max(imageY * newZoom + newOriginY - anchor.Y, 0);
        _updatingPreviewView = true;
        try
        {
            SetPreviewContentScale(newZoom);
            _ = PreviewScrollViewer.ChangeView(horizontalOffset, verticalOffset, newZoom / _previewContentScale, true);
        }
        finally
        {
            _updatingPreviewView = false;
        }
        UpdatePreviewZoomReadout();
    }

    private void SetPreviewContentScale(float actualZoom)
    {
        if (ViewModel.ResultPreviewImage is not { } bitmap)
            return;

        // ScrollViewer cannot zoom below 10%. Pre-scale its content for long scans,
        // while the displayed percentage and 100% action keep their pixel meaning.
        _previewContentScale = Math.Min(1, actualZoom / PreviewScrollViewer.MinZoomFactor);
        PreviewScrollViewer.MaxZoomFactor = MaximumPreviewZoom / _previewContentScale;
        PreviewImageElement.Width = bitmap.PixelWidth * _previewContentScale;
        PreviewImageElement.Height = bitmap.PixelHeight * _previewContentScale;
        PreviewScrollViewer.UpdateLayout();
    }

    private void UpdatePreviewZoomReadout()
    {
        var hasPreview = ViewModel.ResultPreviewImage is not null;
        var zoom = ActualPreviewZoom;
        PreviewZoomReadout.Text = hasPreview ? $"{zoom * 100:0.#}%" : "—";
        PreviewFitButton.IsChecked = _previewFitToWindow;
        PreviewZoomOutButton.IsEnabled = hasPreview && zoom > MinimumPreviewZoom + 0.0001f;
        PreviewZoomInButton.IsEnabled = hasPreview && zoom < MaximumPreviewZoom - 0.0001f;
    }

    private void PreviewScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_previewFitToWindow)
            QueuePreviewFit();
    }

    private void PreviewScrollViewer_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        // A touch pinch also leaves fit mode; incoming frames then preserve that view.
        if (!e.IsIntermediate && !_updatingPreviewView && !_previewFitUpdateQueued && _previewFitToWindow
            && Math.Abs(ActualPreviewZoom - _previewFitZoom) > 0.0001f)
            _previewFitToWindow = false;
        UpdatePreviewZoomReadout();
    }

    private void PreviewScrollViewer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel.ResultPreviewImage is null)
            return;

        var point = e.GetCurrentPoint(PreviewScrollViewer);
        if (point.Properties.MouseWheelDelta == 0 || point.Properties.IsHorizontalMouseWheel)
            return;
        StepPreviewZoom(point.Properties.MouseWheelDelta > 0, point.Position);
        e.Handled = true;
    }

    private void PreviewScrollViewer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel.ResultPreviewImage is null || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || IsPreviewScrollBarSource(e.OriginalSource as DependencyObject))
            return;

        var point = e.GetCurrentPoint(PreviewScrollViewer);
        if ((!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed)
            || point.Position.X >= PreviewScrollViewer.ViewportWidth || point.Position.Y >= PreviewScrollViewer.ViewportHeight)
            return;

        _previewPanPointerId = point.PointerId;
        _previewPanStart = point.Position;
        _previewPanHorizontalOffset = PreviewScrollViewer.HorizontalOffset;
        _previewPanVerticalOffset = PreviewScrollViewer.VerticalOffset;
        PreviewScrollViewer.Focus(FocusState.Pointer);
        PreviewScrollViewer.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private bool IsPreviewScrollBarSource(DependencyObject? source)
    {
        while (source is not null && source != PreviewScrollViewer)
        {
            if (source is ScrollBar)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void PreviewScrollViewer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(PreviewScrollViewer);
        if (_previewPanPointerId != point.PointerId)
            return;

        _ = PreviewScrollViewer.ChangeView(
            Math.Max(_previewPanHorizontalOffset - point.Position.X + _previewPanStart.X, 0),
            Math.Max(_previewPanVerticalOffset - point.Position.Y + _previewPanStart.Y, 0), null, true);
        e.Handled = true;
    }

    private void PreviewScrollViewer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_previewPanPointerId != e.Pointer.PointerId)
            return;

        _previewPanPointerId = null;
        PreviewScrollViewer.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void PreviewScrollViewer_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => _previewPanPointerId = null;

    private void PreviewScrollViewer_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ViewModel.ResultPreviewImage is null)
            return;

        switch (e.Key)
        {
            case VirtualKey.Home:
                PreviewFitButton_Click(PreviewFitButton, new RoutedEventArgs());
                break;
            case VirtualKey.Number0:
            case VirtualKey.NumberPad0:
                ApplyPreviewZoom(1, PreviewViewportCenter);
                break;
            case VirtualKey.Add:
                StepPreviewZoom(true, PreviewViewportCenter);
                break;
            case VirtualKey.Subtract:
                StepPreviewZoom(false, PreviewViewportCenter);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

}
