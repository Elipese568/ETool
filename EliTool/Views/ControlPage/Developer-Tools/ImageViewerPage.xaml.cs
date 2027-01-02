using System.ComponentModel;
using EliTool.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace EliTool.Views.ControlPage.DeveloperTools;

/// <summary>
/// 「图片查看器」页的 WinUI 控件事件：适配/100% 按钮、滚轮缩放锚点、左键拖动平移与滚动位置重置。
/// 选图（含选择器窗口句柄）、解码、状态与所有提示都在 ImageViewerViewModel 中；
/// 这里不使用 async void，点击处理器只做同步状态调用并丢弃无返回的排队操作。
/// </summary>
public sealed partial class ImageViewerPage : Page
{
    private bool _isPanning;
    private uint _panPointerId;
    private double _panStartX;
    private double _panStartY;
    private double _panStartHorizontalOffset;
    private double _panStartVerticalOffset;

    public ImageViewerViewModel ViewModel { get; }

    public ImageViewerPage()
    {
        ViewModel = App.GetService<ImageViewerViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;

        // ScrollViewer 会自己处理一部分指针事件；用 handledEventsToo 保证仍能收到滚轮、拖动与滚条按下。
        ViewerScrollViewer.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(ViewerScrollViewer_PointerWheelChanged), true);
        ViewerScrollViewer.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(ViewerScrollViewer_PointerPressed), true);
        ViewerScrollViewer.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(ViewerScrollViewer_PointerMoved), true);
        ViewerScrollViewer.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(ViewerScrollViewer_PointerReleased), true);
        ViewerScrollViewer.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(ViewerScrollViewer_PointerCanceled), true);
        ViewerScrollViewer.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(ViewerScrollViewer_PointerCaptureLost), true);
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateViewport();
    }

    private void ViewerScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ViewModel.SetViewport(e.NewSize.Width, e.NewSize.Height);
    }

    private void UpdateViewport()
    {
        ViewModel.SetViewport(ViewerScrollViewer.ActualWidth, ViewerScrollViewer.ActualHeight);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageViewerViewModel.ImageSource))
        {
            ResetScrollPosition();
        }
    }

    private void ResetScrollPosition()
    {
        // 等布局按新尺寸完成后再回左上角，避免用旧偏移量把新内容滚动到奇怪位置。
        _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            ViewerScrollViewer.UpdateLayout();
            ViewerScrollViewer.ChangeView(0.0, 0.0, null, true);
        });
    }

    private void FitButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateViewport();
        ViewModel.FitToWindow();
        ViewerScrollViewer.ChangeView(0.0, 0.0, null, true);
    }

    private void ActualSizeButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SetActualSize();
        ViewerScrollViewer.ChangeView(0.0, 0.0, null, true);
    }

    /// <summary>滚轮缩放：保持鼠标位置下的图片点不动（内容小于视口被居中时，由 ChangeView 自动夹到可滚动范围）。</summary>
    private void ViewerScrollViewer_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!ViewModel.CanZoom)
        {
            return;
        }

        var point = e.GetCurrentPoint(ViewerScrollViewer);
        int delta = point.Properties.MouseWheelDelta;
        if (delta == 0)
        {
            return;
        }

        e.Handled = true;
        double oldZoom = ViewModel.Zoom;
        double oldWidth = ViewModel.RenderWidth;
        double oldHeight = ViewModel.RenderHeight;
        ViewModel.ZoomByWheel(delta);
        double newZoom = ViewModel.Zoom;
        if (newZoom == oldZoom || oldZoom <= 0)
        {
            return;
        }

        double ratio = newZoom / oldZoom;
        double viewportWidth = ViewerScrollViewer.ViewportWidth;
        double viewportHeight = ViewerScrollViewer.ViewportHeight;
        double oldAlignX = Math.Max(0.0, (viewportWidth - oldWidth) / 2.0);
        double oldAlignY = Math.Max(0.0, (viewportHeight - oldHeight) / 2.0);
        double contentX = ViewerScrollViewer.HorizontalOffset + point.Position.X - oldAlignX;
        double contentY = ViewerScrollViewer.VerticalOffset + point.Position.Y - oldAlignY;
        double newAlignX = Math.Max(0.0, (viewportWidth - oldWidth * ratio) / 2.0);
        double newAlignY = Math.Max(0.0, (viewportHeight - oldHeight * ratio) / 2.0);
        double targetHorizontalOffset = contentX * ratio + newAlignX - point.Position.X;
        double targetVerticalOffset = contentY * ratio + newAlignY - point.Position.Y;

        _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            ViewerScrollViewer.UpdateLayout();
            ViewerScrollViewer.ChangeView(
                Math.Max(0.0, targetHorizontalOffset),
                Math.Max(0.0, targetVerticalOffset),
                null,
                true);
        });
    }

    private void ViewerScrollViewer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!ViewModel.CanZoom)
        {
            return;
        }

        // 点在滚动条（含滑块）上时交还给 ScrollViewer 自己处理，不要抢指针。
        if (IsFromScrollBar(e.OriginalSource))
        {
            return;
        }

        var point = e.GetCurrentPoint(ViewerScrollViewer);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _isPanning = true;
        _panPointerId = e.Pointer.PointerId;
        _panStartX = point.Position.X;
        _panStartY = point.Position.Y;
        _panStartHorizontalOffset = ViewerScrollViewer.HorizontalOffset;
        _panStartVerticalOffset = ViewerScrollViewer.VerticalOffset;
        ViewerScrollViewer.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void ViewerScrollViewer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPanning || e.Pointer.PointerId != _panPointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(ViewerScrollViewer);
        double dx = point.Position.X - _panStartX;
        double dy = point.Position.Y - _panStartY;
        ViewerScrollViewer.ChangeView(
            _panStartHorizontalOffset - dx,
            _panStartVerticalOffset - dy,
            null,
            true);
        e.Handled = true;
    }

    private void ViewerScrollViewer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPanning || e.Pointer.PointerId != _panPointerId)
        {
            return;
        }

        EndPanning();
        e.Handled = true;
    }

    private void ViewerScrollViewer_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (!_isPanning || e.Pointer.PointerId != _panPointerId)
        {
            return;
        }

        EndPanning();
    }

    private void ViewerScrollViewer_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        // 捕获被系统或其它控件取走时，结束本次拖动。
        _isPanning = false;
        _panPointerId = 0;
    }

    private void EndPanning()
    {
        _isPanning = false;
        _panPointerId = 0;
        try
        {
            ViewerScrollViewer.ReleasePointerCaptures();
        }
        catch (Exception)
        {
            // 指针已由系统释放时忽略；不应让清理异常冒泡到 UI 线程。
        }
    }

    private bool IsFromScrollBar(object? originalSource)
    {
        DependencyObject? current = originalSource as DependencyObject;
        while (current is not null)
        {
            if (ReferenceEquals(current, ViewerScrollViewer))
            {
                return false;
            }

            if (current is ScrollBar)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }
}
