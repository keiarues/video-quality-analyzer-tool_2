using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;

namespace VideoQualityAnalyzer.GpuPreview;

public partial class ComparisonPanel
{
    // 再生とフレーム選択は既存の共通処理を使い、各比較表示で倍率と位置を共有する。
    public void MoveZoomControlsTo(Panel host)
    {
        if (ZoomControls.Parent is Panel parent) parent.Children.Remove(ZoomControls);
        host.Children.Add(ZoomControls);
        ZoomControls.Margin = new Thickness(0, 4, 0, 0);
    }

    public void EnableZoomTest() => EnableZoom(true);

    public void EnableZoom(bool testMode = false, ZoomControlBar? controls = null, ZoomControlBar? buttonControls = null)
    {
        {
            // Canvas上で配置し、拡大画像のレイアウト切り抜きが移動量に影響しないようにする。
            foreach (var image in new[] { WipeLeftImage, WipeRightImage })
            {
                var parent = (Grid)image.Parent;
                var index = parent.Children.IndexOf(image);
                parent.Children.Remove(image);
                var canvas = new Canvas();
                canvas.Children.Add(image);
                parent.Children.Insert(index, canvas);
            }
        }
        var images = new[] { LeftImage, RightImage, HeatmapImage };
        var viewers = new List<ScrollViewer>();
        var fit = true;
        var updating = false;
        var scale = 1.0;
        var x = 0.0;
        var y = 0.0;
        var zoomWheelRemainder = 0;
        var externalControls = controls is not null;
        controls ??= new ZoomControlBar();
        var label = controls.ScaleLabel;
        var slider = controls.ScaleSlider;
        bool AlignToLeft() => !wipeMode && currentLeft is not null;
        void Apply()
        {
            updating = true;
            var dpi = VisualTreeHelper.GetDpi(this);
            var align = AlignToLeft();
            var leftWidth = (currentLeft?.Width ?? 0) * leftPixelAspectRatio;
            var leftHeight = currentLeft?.Height ?? 0;
            var activeViewers = viewers.Take(twoScreenMode ? 2 : 3);
            var fitScale = align && fit ? Math.Min(activeViewers.Min(v => v.ViewportWidth) / leftWidth,
                activeViewers.Min(v => v.ViewportHeight) / leftHeight) : 0;
            for (var i = 0; i < images.Length; i++)
            {
                var image = images[i];
                if (fit)
                {
                    image.Width = fitScale > 0 ? leftWidth * fitScale : double.NaN;
                    image.Height = fitScale > 0 ? leftHeight * fitScale : double.NaN;
                    image.Stretch = fitScale > 0 ? Stretch.Fill : Stretch.Uniform;
                    viewers[i].HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    viewers[i].VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                }
                else if (image.Source is BitmapSource bitmap)
                {
                    viewers[i].HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
                    viewers[i].VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                    image.Stretch = Stretch.Fill;
                    var pixelAspect = i == 0 ? leftPixelAspectRatio : i == 1 ? rightPixelAspectRatio : 1;
                    image.Width = (align ? leftWidth : bitmap.PixelWidth * pixelAspect) * scale / dpi.DpiScaleX;
                    image.Height = (align ? leftHeight : bitmap.PixelHeight) * scale / dpi.DpiScaleY;
                    viewers[i].ScrollToHorizontalOffset(x / dpi.DpiScaleX);
                    viewers[i].ScrollToVerticalOffset(y / dpi.DpiScaleY);
                }
            }
            {
                wipeBoundaryController.UseViewportBounds = !fit;
                wipeBoundaryController.Update();
                var wipeBase = GetWipeBaseFrame();
                var baseWidth = (wipeBase?.Width ?? 0) * GetWipeBasePixelAspectRatio();
                var baseHeight = wipeBase?.Height ?? 0;
                foreach (var image in new[] { WipeLeftImage, WipeRightImage })
                {
                    if (fit)
                    {
                        var wipeScale = baseWidth > 0 && baseHeight > 0 ?
                            Math.Min(WipeViewport.ActualWidth / baseWidth, WipeViewport.ActualHeight / baseHeight) : 0;
                        image.Width = Math.Max(0, baseWidth * wipeScale);
                        image.Height = Math.Max(0, baseHeight * wipeScale);
                        image.HorizontalAlignment = HorizontalAlignment.Left;
                        image.VerticalAlignment = VerticalAlignment.Top;
                        image.Stretch = Stretch.Fill;
                        image.RenderTransform = new TranslateTransform(
                            Math.Max(0, (WipeViewport.ActualWidth - image.Width) / 2),
                            Math.Max(0, (WipeViewport.ActualHeight - image.Height) / 2));
                    }
                    else if (image.Source is BitmapSource && baseWidth > 0 && baseHeight > 0)
                    {
                        image.HorizontalAlignment = HorizontalAlignment.Left;
                        image.VerticalAlignment = VerticalAlignment.Top;
                        image.Width = baseWidth * scale / dpi.DpiScaleX;
                        image.Height = baseHeight * scale / dpi.DpiScaleY;
                        image.Stretch = Stretch.Fill;
                        var offsetX = Math.Clamp(x / dpi.DpiScaleX, 0, Math.Max(0, image.Width - WipeViewport.ActualWidth));
                        var offsetY = Math.Clamp(y / dpi.DpiScaleY, 0, Math.Max(0, image.Height - WipeViewport.ActualHeight));
                        image.RenderTransform = new TranslateTransform(Math.Max(0, (WipeViewport.ActualWidth - image.Width) / 2) - offsetX,
                            Math.Max(0, (WipeViewport.ActualHeight - image.Height) / 2) - offsetY);
                    }
                }
            }
            label.Text = fit ? "自動" : $"{scale * 100:0}%";
            updating = false;
        }
        void ZoomAt(FrameworkElement viewport, Point pointer, int delta, BitmapSource? bitmap)
        {
            if (AlignToLeft()) bitmap = LeftImage.Source as BitmapSource;
            if (bitmap is null) return;
            var pixelAspect = ReferenceEquals(bitmap, HeatmapImage.Source) ? 1 :
                ReferenceEquals(bitmap, RightImage.Source) ? rightPixelAspectRatio : leftPixelAspectRatio;
            var displayWidth = bitmap.PixelWidth * pixelAspect;
            zoomWheelRemainder += delta;
            var steps = zoomWheelRemainder / Mouse.MouseWheelDeltaForOneLine;
            zoomWheelRemainder %= Mouse.MouseWheelDeltaForOneLine;
            if (steps == 0) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            var previousScale = fit ? Math.Min(viewport.ActualWidth * dpi.DpiScaleX / displayWidth,
                viewport.ActualHeight * dpi.DpiScaleY / bitmap.PixelHeight) : scale;
            if (!double.IsFinite(previousScale) || previousScale <= 0) previousScale = scale;
            if (fit && AlignToLeft() && LeftImage.ActualWidth > 0)
                previousScale = LeftImage.ActualWidth * dpi.DpiScaleX / displayWidth;
            var oldWidth = displayWidth * previousScale / dpi.DpiScaleX;
            var oldHeight = bitmap.PixelHeight * previousScale / dpi.DpiScaleY;
            var originX = Math.Max(0, (viewport.ActualWidth - oldWidth) / 2);
            var originY = Math.Max(0, (viewport.ActualHeight - oldHeight) / 2);
            var sourceX = Math.Clamp(((pointer.X - originX) * dpi.DpiScaleX + (fit ? 0 : x)) / previousScale, 0, displayWidth);
            var sourceY = Math.Clamp(((pointer.Y - originY) * dpi.DpiScaleY + (fit ? 0 : y)) / previousScale, 0, bitmap.PixelHeight);
            var targetPercent = Math.Clamp(Math.Round(previousScale * 100 / 10) * 10 + steps * 10,
                slider.Minimum, slider.Maximum);
            if (!fit && Math.Abs(targetPercent - scale * 100) < 0.001) return;
            var targetScale = targetPercent / 100;
            x = Math.Clamp(sourceX * targetScale - pointer.X * dpi.DpiScaleX, 0,
                Math.Max(0, displayWidth * targetScale - viewport.ActualWidth * dpi.DpiScaleX));
            y = Math.Clamp(sourceY * targetScale - pointer.Y * dpi.DpiScaleY, 0,
                Math.Max(0, bitmap.PixelHeight * targetScale - viewport.ActualHeight * dpi.DpiScaleY));
            fit = false;
            scale = targetScale;
            slider.Value = targetPercent;
            Apply();
        }
        foreach (var image in images)
        {
            image.Focusable = true;
            image.PreviewMouseLeftButtonDown += (_, _) => image.Focus();
            var border = (Border)image.Parent;
            border.Child = null;
            var viewer = new ScrollViewer { Content = image, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            border.Child = viewer;
            viewers.Add(viewer);
            viewer.PreviewMouseWheel += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control) return;
                ZoomAt(viewer, e.GetPosition(viewer), e.Delta, image.Source as BitmapSource);
                e.Handled = true;
            };
            Point? dragStart = null;
            double startX = 0, startY = 0;
            image.Cursor = System.Windows.Input.Cursors.Hand;
            image.MouseLeftButtonDown += (_, e) =>
            {
                if (fit) return;
                dragStart = e.GetPosition(viewer);
                startX = x;
                startY = y;
                image.CaptureMouse();
                e.Handled = true;
            };
            image.MouseMove += (_, e) =>
            {
                if (dragStart is not Point start || !image.IsMouseCaptured) return;
                var position = e.GetPosition(viewer);
                var dpi = VisualTreeHelper.GetDpi(this);
                x = Math.Max(0, startX - (position.X - start.X) * dpi.DpiScaleX);
                y = Math.Max(0, startY - (position.Y - start.Y) * dpi.DpiScaleY);
                Apply();
                e.Handled = true;
            };
            image.MouseLeftButtonUp += (_, e) =>
            {
                if (dragStart is null) return;
                dragStart = null;
                image.ReleaseMouseCapture();
                e.Handled = true;
            };
            image.LostMouseCapture += (_, _) => dragStart = null;
            viewer.ScrollChanged += (_, e) =>
            {
                if (updating || fit || (e.HorizontalChange == 0 && e.VerticalChange == 0)) return;
                var dpi = VisualTreeHelper.GetDpi(this);
                x = viewer.HorizontalOffset * dpi.DpiScaleX;
                y = viewer.VerticalOffset * dpi.DpiScaleY;
                Apply();
            };
        }
        slider.ValueChanged += (_, _) => { fit = false; scale = slider.Value / 100; Apply(); };
        buttonControls ??= controls;
        buttonControls.FitButton.Click += (_, _) => { fit = true; x = y = 0; Apply(); };
        foreach (var (button, percent) in new[] { (buttonControls.Scale100Button, 100), (buttonControls.Scale125Button, 125), (buttonControls.Scale150Button, 150), (buttonControls.Scale200Button, 200) })
            button.Click += (_, _) => { fit = false; slider.Value = Math.Round(percent / 10.0) * 10; scale = percent / 100.0; Apply(); };
        if (!externalControls) ZoomControls.Children.Add(controls);
        {
            WipeTab.Visibility = Visibility.Visible;
            WipeViewport.Focusable = true;
            WipeViewport.PreviewMouseLeftButtonDown += (_, _) => WipeViewport.Focus();
            var boundaryDragging = false;
            WipeViewport.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Shift || !WipeViewport.CaptureMouse()) return;
                boundaryDragging = true;
                wipeBoundaryController.SetFromViewportX(e.GetPosition(WipeViewport).X);
                e.Handled = true;
            };
            WipeViewport.PreviewMouseMove += (_, e) =>
            {
                if (!boundaryDragging || !WipeViewport.IsMouseCaptured) return;
                wipeBoundaryController.SetFromViewportX(e.GetPosition(WipeViewport).X);
                e.Handled = true;
            };
            WipeViewport.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (!boundaryDragging) return;
                wipeBoundaryController.SetFromViewportX(e.GetPosition(WipeViewport).X);
                boundaryDragging = false;
                WipeViewport.ReleaseMouseCapture();
                e.Handled = true;
            };
            WipeViewport.LostMouseCapture += (_, _) => boundaryDragging = false;
            WipeViewport.PreviewMouseWheel += (_, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control) return;
                var wipeBitmap = ReferenceEquals(GetWipeBaseFrame(), currentRight) ?
                    WipeRightImage.Source : WipeLeftImage.Source;
                ZoomAt(WipeViewport, e.GetPosition(WipeViewport), e.Delta, wipeBitmap as BitmapSource);
                e.Handled = true;
            };
            Point? start = null;
            double initialX = 0, initialY = 0;
            WipeViewport.MouseLeftButtonDown += (_, e) =>
            {
                if (fit || e.Handled) return;
                start = e.GetPosition(WipeViewport);
                initialX = x;
                initialY = y;
                WipeViewport.CaptureMouse();
                e.Handled = true;
            };
            WipeViewport.MouseMove += (_, e) =>
            {
                if (start is not Point origin || !WipeViewport.IsMouseCaptured) return;
                var point = e.GetPosition(WipeViewport);
                var dpi = VisualTreeHelper.GetDpi(this);
                x = Math.Max(0, initialX - (point.X - origin.X) * dpi.DpiScaleX);
                y = Math.Max(0, initialY - (point.Y - origin.Y) * dpi.DpiScaleY);
                Apply();
                e.Handled = true;
            };
            WipeViewport.MouseLeftButtonUp += (_, e) =>
            {
                if (start is null) return;
                start = null;
                WipeViewport.ReleaseMouseCapture();
                e.Handled = true;
            };
            WipeViewport.LostMouseCapture += (_, _) => start = null;
        }
        HeatmapTab.Visibility = Visibility.Visible;
        Loaded += (_, _) => CompositionTarget.Rendering += Refresh;
        ZoomControls.Visibility = externalControls ? Visibility.Collapsed : Visibility.Visible;
        void Refresh(object? sender, EventArgs args) => Apply();
        Unloaded += (_, _) => CompositionTarget.Rendering -= Refresh;
        Apply();
    }
}
