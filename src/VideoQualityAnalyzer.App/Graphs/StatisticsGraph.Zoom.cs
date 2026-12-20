using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class StatisticsGraph
{
    private enum Gesture { None, Pending, Pan, Cursor, Guide }
    private readonly Dictionary<QualityStatistics, QualityFrame[]> averages = [];
    private Gesture gesture;
    private Point origin;
    private double originalStart, start, lastDuration;
    private int wheelDelta;
    private double? requestedSpan;
    private bool syncing, compact;
    private double Span => Math.Min(duration, requestedSpan ?? duration);
    private double LastStart => Math.Max(0, duration - Span);
    private bool VisibleAt(double time) => time >= start - 1e-9 && time <= start + Span + 1e-9;
    private double Fraction(double x) => Math.Clamp((x - plotArea.Left) / plotArea.Width, 0, 1);

    private static int LowerBound(IReadOnlyList<QualityFrame> frames, double frameNumber)
    {
        int lo = 0, hi = frames.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (frames[mid].Number < frameNumber) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private void InitializeZoom()
    {
        UiTheme.ApplyStandardSizing(RangeBox);
        foreach (int seconds in new[] { 0, 3600, 1800, 1200, 600, 300, 180, 60, 30, 20, 10, 5, 3, 1 })
            RangeBox.Items.Add(new ComboBoxItem { Content = seconds == 0 ? "全体" : FormatSpan(seconds), Tag = seconds });
        RangeBox.SelectionChanged += (_, _) =>
        {
            if (!syncing && RangeBox.SelectedItem is ComboBoxItem { Tag: int value })
                SetSpan(value == 0 ? duration : value);
        };
        RangeBox.PreviewKeyDown += (_, e) =>
        {
            if (RangeBox.IsDropDownOpen || e.Key is not (Key.Enter or Key.Escape)) return;
            CommitRange(e.Key == Key.Enter);
            e.Handled = true;
        };
        RangeBox.LostKeyboardFocus += (_, _) =>
        {
            if (!RangeBox.IsKeyboardFocusWithin && !RangeBox.IsDropDownOpen) CommitRange(true);
        };
        Fit.Click += (_, _) => SetSpan(duration);
        Minute.Click += (_, _) => SetSpan(60);
        TenSeconds.Click += (_, _) => SetSpan(10);
        ZoomSlider.ValueChanged += (_, e) =>
        {
            if (!syncing) SetSpan(Math.Pow(duration, 1 - e.NewValue));
        };
        Options.SizeChanged += (_, _) => ResizeZoomBar();
        Timeline.ValueChanged += (_, e) =>
        {
            if (!syncing) PanTo(e.NewValue);
        };
        SizeChanged += (_, _) =>
        {
            var narrow = ActualWidth < 860;
            ShowAll.Content = narrow ? "全表示" : "全グラフ表示";
            Smooth.Content = narrow ? "平均線" : "移動平均線";
            ResizeZoomBar();
            Threshold.Width = 82;
            First.Padding = Second.Padding = Threshold.Padding = new Thickness(2, 2, 2, 2);
            SecondCaption.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            ShowAll.Margin = Smooth.Margin = new Thickness(0, 0, narrow ? 4 : 8, 0);
            Draw();
        };
        Plot.SizeChanged += (_, _) =>
        {
            if (Plot.IsMouseCaptured) Plot.ReleaseMouseCapture();
            Draw();
        };
        Plot.PreviewMouseWheel += (_, e) =>
        {
            var point = e.GetPosition(Plot);
            if (Keyboard.Modifiers != ModifierKeys.Control || !plotArea.Contains(point)) return;
            Wheel(e.Delta, point.X);
            e.Handled = true;
        };
        Chart.MouseRightButtonDown += (_, e) =>
        {
            if (Plot.IsMouseCaptured)
            {
                if (gesture == Gesture.Pan) PanTo(originalStart);
                Plot.ReleaseMouseCapture();
            }
            else
            {
                cursorTime = null;
                Overlay.Visibility = Visibility.Collapsed;
            }
            e.Handled = true;
        };
        Chart.MouseLeftButtonDown += (_, e) =>
        {
            var point = e.GetPosition(Plot);
            if (duration <= 0 || Plot.IsMouseCaptured || (!plotArea.Contains(point) && HitGuide(point) == null)) return;
            if (!Plot.CaptureMouse()) return;
            BeginGesture(point);
            e.Handled = true;
        };
        Plot.MouseMove += (_, e) =>
        {
            var point = e.GetPosition(Plot);
            if (Plot.IsMouseCaptured) MoveGesture(point);
            else Plot.Cursor = HitGuide(point) != null ? Cursors.SizeNS :
                LastStart > 0 && !OnCursor(point) ? Cursors.Hand : Cursors.SizeWE;
        };
        Plot.MouseLeftButtonUp += (_, e) =>
        {
            if (!Plot.IsMouseCaptured) return;
            EndGesture(e.GetPosition(Plot));
            Plot.ReleaseMouseCapture();
        };
        Plot.LostMouseCapture += (_, _) =>
        {
            gesture = Gesture.None;
            if (dragging == null) return;
            dragging = null;
            Draw();
        };
    }

    private void ResizeZoomBar()
    {
        ZoomBar.Width = Math.Clamp(ActualWidth - Options.ActualWidth - 4, 0, 400);
        Minute.Visibility = TenSeconds.Visibility = ZoomBar.Width < 270 ? Visibility.Collapsed : Visibility.Visible;
        RangeBox.Width = ZoomBar.Width < 270 ? 96 : 122;
    }

    private static string FormatSpan(double value) => value % 60 == 0 ? $"{value / 60:0}分" : $"{value:0.###}秒";
    private string RangeText => LastStart == 0 ? "全体" : FormatSpan(Span);

    private void CommitRange(bool apply)
    {
        if (syncing || duration <= 0) return;
        var text = RangeBox.Text.Trim();
        if (apply && text == RangeText) return;
        if (apply && text == "全体") SetSpan(duration);
        else if (apply)
        {
            bool minutes = text.EndsWith('分');
            if (minutes || text.EndsWith('秒')) text = text[..^1];
            if (double.TryParse(text, System.Globalization.NumberStyles.Float, null, out var value))
            {
                value *= minutes ? 60 : 1;
                if (value >= 1 && value <= duration) SetSpan(value);
            }
        }
        RangeBox.Text = RangeText;
    }

    private void SetDuration(double total)
    {
        duration = total;
        if (duration > 0)
        {
            if (lastDuration > 0 && lastDuration != total)
                start += (Math.Min(lastDuration, requestedSpan ?? lastDuration) - Span) / 2;
            lastDuration = duration;
            start = Math.Clamp(start, 0, LastStart);
        }
        syncing = true;
        try
        {
            ZoomBar.IsEnabled = duration > 0;
            Minute.IsEnabled = duration >= 60;
            TenSeconds.IsEnabled = duration >= 10;
            ZoomSlider.IsEnabled = duration > 1;
            ZoomSlider.Value = LastStart > 0 ? 1 - Math.Log(Span) / Math.Log(duration) : 0;
            foreach (ComboBoxItem option in RangeBox.Items)
                option.IsEnabled = (int)option.Tag <= duration;
            if (RangeBox.Text != RangeText) RangeBox.Text = RangeText;
            Timeline.IsEnabled = LastStart > 0;
            Timeline.Maximum = LastStart;
            Timeline.ViewportSize = Span;
            Timeline.SmallChange = Span / 10;
            Timeline.LargeChange = Span * 0.9;
            Timeline.Value = duration > 0 ? start : 0;
        }
        finally { syncing = false; }
    }

    private void SetSpan(double value, double? anchor = null)
    {
        if (duration <= 0 || gesture != Gesture.None) return;
        var position = anchor ?? (cursorTime is double time && VisibleAt(time) ?
            Math.Clamp((time - start) / Span, 0, 1) : 0.5);
        double oldSpan = Span;
        requestedSpan = value >= duration || duration <= 1 ? null : Math.Max(1, value);
        start = Math.Clamp(start + position * (oldSpan - Span), 0, LastStart);
        Draw();
    }

    private void Wheel(int delta, double x)
    {
        if (gesture != Gesture.None || duration <= 0) return;
        wheelDelta += delta;
        var steps = wheelDelta / Mouse.MouseWheelDeltaForOneLine;
        wheelDelta %= Mouse.MouseWheelDeltaForOneLine;
        if (steps != 0) SetSpan(Span / Math.Pow(1.25, steps), Fraction(x));
    }

    private void PanTo(double seconds)
    {
        var next = Math.Clamp(seconds, 0, LastStart);
        if (next == start) return;
        start = next;
        Draw();
    }

    private bool OnCursor(Point point) => Overlay.IsVisible && Math.Abs(point.X - CursorLine.X1) <= 5;

    private void BeginGesture(Point point)
    {
        origin = point;
        originalStart = start;
        var guide = HitGuide(point);
        if (guide != null && (guide.Bounds.Contains(point) || !OnCursor(point)))
        {
            gesture = Gesture.Guide;
            BeginGuide(guide, point.Y);
        }
        else if (guide != null || (LastStart > 0 && !OnCursor(point)))
            gesture = Gesture.Pending;
        else
        {
            gesture = Gesture.Cursor;
            MoveCursor(point.X);
        }
    }

    private void MoveGesture(Point point)
    {
        var delta = point - origin;
        if (gesture == Gesture.Pending)
        {
            // 交点では最初に動かした方向で縦線と水平線を選び分ける。
            var guide = HitGuide(origin);
            if (guide != null && Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance &&
                Math.Abs(delta.Y) > Math.Abs(delta.X))
            {
                gesture = Gesture.Guide;
                BeginGuide(guide, origin.Y);
            }
            else if (Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance)
                gesture = guide != null ? Gesture.Cursor : Gesture.Pan;
        }
        switch (gesture)
        {
            case Gesture.Pan:
                PanTo(originalStart - delta.X * Span / plotArea.Width);
                break;
            case Gesture.Cursor:
                MoveCursor(point.X);
                break;
            case Gesture.Guide:
                PreviewGuide(point.Y);
                break;
        }
    }

    private void EndGesture(Point point)
    {
        MoveGesture(point);
        if (gesture == Gesture.Pending) MoveCursor(point.X);
        if (gesture == Gesture.Guide) CommitGuide();
        gesture = Gesture.None;
    }

    private void DrawEndpoints()
    {
        foreach (var (time, right) in new[] { (start, false), (start + Span, true) })
        {
            var label = new TextBlock { Text = $"{time:0.#####}秒", FontSize = UiTheme.Small,
                IsHitTestVisible = false, Tag = "目盛り" };
            if (right) Canvas.SetRight(label, 2);
            else Canvas.SetLeft(label, 2);
            Canvas.SetBottom(label, 0);
            Plot.Children.Add(label);
        }
    }
}
