using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class StatisticsGraph : UserControl
{
    private QualityStatistics? selected;
    private QualityStatistics[] items = [];
    private double seconds, limit, duration;
    private double? cursorTime;
    private bool showAllWhenSelected;
    private QualityStatistics[] displayed = [];

    public StatisticsGraph()
    {
        InitializeComponent();
        Configure(First, 5);
        Configure(Second, 10);
        foreach (var check in new[] { ShowAll, Smooth })
        {
            check.Checked += (_, _) => Draw();
            check.Unchecked += (_, _) => Draw();
        }
        Chart.MouseRightButtonDown += (_, e) =>
        {
            cursorTime = null;
            Overlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
        };
        Chart.MouseLeftButtonDown += (_, e) =>
        {
            var point = e.GetPosition(Plot);
            if (duration <= 0 || !QualityGraphPanel.PlotArea(Plot).Contains(point) || !Plot.CaptureMouse()) return;
            MoveCursor(point.X);
            e.Handled = true;
        };
        Plot.MouseMove += (_, e) =>
        {
            if (Plot.IsMouseCaptured) MoveCursor(e.GetPosition(Plot).X);
        };
        Plot.MouseLeftButtonUp += (_, e) =>
        {
            if (!Plot.IsMouseCaptured) return;
            MoveCursor(e.GetPosition(Plot).X);
            Plot.ReleaseMouseCapture();
        };
        Plot.SizeChanged += (_, _) => Draw();
    }

    internal void MoveCursor(double x)
    {
        if (duration <= 0) return;
        var area = QualityGraphPanel.PlotArea(Plot);
        cursorTime = Math.Clamp((x - area.Left) / area.Width, 0, 1) * duration;
        UpdateCursor(area);
    }

    private void UpdateCursor(Rect area)
    {
        if (cursorTime is not double time) return;
        time = Math.Min(time, duration);
        Overlay.Visibility = Visibility.Visible;
        var x = area.Left + area.Width * time / duration;
        CursorLine.X1 = CursorLine.X2 = x;
        CursorLine.Y1 = area.Top;
        CursorLine.Y2 = area.Bottom;
        TimeLabel.Text = $"{time:0.###}秒";
        for (int i = 0; i < displayed.Length; i++)
        {
            var item = displayed[i];
            // 右端ちょうどでは、直前のフレームを参照する。
            var sample = time == duration ? Math.Max(0, time - 0.00001) : time;
            var value = QualityGraphPanel.FrameValueAt(item.Result, item.Video, sample);
            ((TextBlock)Values.Children[i]).Text = $"{value}　{item.Name}";
        }
        Readout.Width = Math.Min(260, Math.Max(60, area.Width / 2 - 12));
        ResultsScroll.MaxHeight = Math.Max(20, area.Height - 30);
        Canvas.SetLeft(Readout, x + Readout.Width + 6 <= area.Right ? x + 6 : x - Readout.Width - 6);
        Canvas.SetTop(Readout, area.Top + 2);
    }

    private void Configure(ComboBox box, int initial)
    {
        UiTheme.ApplyStandardSizing(box);
        box.ItemsSource = Enumerable.Range(1, 100).ToArray();
        box.SelectedItem = initial;
        box.ToolTip = "1～100の整数を選択または入力";
        box.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, e) =>
        {
            if (e.OriginalSource is TextBox input) Draw(input, box);
        }));
    }

    internal void Update(QualityStatistics? selection, QualityStatistics[] results, double duration, double threshold)
    {
        if (selected != null) showAllWhenSelected = ShowAll.IsChecked == true;
        selected = selection;
        ShowAll.IsEnabled = First.IsEnabled = Second.IsEnabled = selection != null;
        items = results;
        seconds = duration;
        limit = threshold;
        var showAll = selection == null || showAllWhenSelected;
        if (ShowAll.IsChecked == showAll) Draw();
        else ShowAll.IsChecked = showAll;
    }

    private void Draw(TextBox? input = null, ComboBox? editing = null)
    {
        Bands.Children.Clear();
        Plot.Children.Clear();
        Overlay.Visibility = Visibility.Collapsed;
        Values.Children.Clear();
        duration = 0;
        var s = selected;
        var palette = GraphPalette.Screen;
        var bands = new List<(double Value, Brush Brush, int Percent)>();
        void Read(ComboBox box, TextBlock label, Brush brush)
        {
            var text = box == editing ? input!.Text : box.Text;
            if (!int.TryParse(text, out var p) || p is < 1 or > 100)
            {
                label.Text = "%（1～100の整数）";
                return;
            }
            label.Text = "%";
            if (s?.Percentile(p) is not double value) return;
            label.Text += s.Result.Metric == QualityMetric.Ssim ? $"（{value:F5}）" : $"（{value:F2}）";
            bands.Add((value, brush, p));
        }
        Read(First, FirstValue, palette.Series[1]);
        Read(Second, SecondValue, palette.Series[2]);
        bool Valid(QualityStatistics item) => item.Minimum.HasValue && item.Rate > 0;
        var series = items.Where(item => Valid(item)
            && (s == null || ShowAll.IsChecked == true || item == s)).OrderBy(item => item == s).ToArray();
        if (series.Length == 0 || Plot.ActualWidth < 200 || Plot.ActualHeight < 110) return;
        var (min, max) = QualityGraphScale.VerticalRange(series.SelectMany(item =>
            new[] { item.Minimum!.Value, item.Maximum!.Value }));
        var plot = QualityGraphPanel.PlotArea(Plot);
        duration = Math.Max(seconds, series.Max(item => (item.Result.Frames[^1].Number + 1) / item.Rate));
        QualityGraphPanel.DrawAxes(Plot, plot, duration, min, max, "秒", series[0].Result.Metric, palette);
        double X(long number, double rate) => plot.Left + plot.Width * (number / rate / duration);
        double Y(double value) => plot.Top + plot.Height * ((max - value) / (max - min));
        if (limit >= min && limit <= max)
            Plot.Children.Add(new Line { X1 = plot.Left, X2 = plot.Right, Y1 = Y(limit), Y2 = Y(limit),
                Stroke = UiTheme.Warning, StrokeDashArray = new DoubleCollection { 5, 3 } });
        foreach (var band in bands.OrderByDescending(b => b.Value))
        {
            var top = Y(band.Value);
            var area = new Rectangle { Width = plot.Width, Height = plot.Bottom - top, Fill = band.Brush, Opacity = 0.15 };
            Canvas.SetLeft(area, plot.Left);
            Canvas.SetTop(area, top);
            Bands.Children.Insert(0, area);
            Plot.Children.Add(new Line { X1 = plot.Left, X2 = plot.Right, Y1 = top, Y2 = top,
                Stroke = band.Brush, StrokeDashArray = new DoubleCollection { 2, 2 }, StrokeThickness = 1.5 });
        }
        void Curve(QualityStatistics item, IReadOnlyList<QualityFrame> frames, Brush brush, bool raw)
        {
            // 画面の1画素ごとの上下端を残す。欠番の前後は接続しない。
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                long previous = -2;
                int pixel = -1;
                double low = 0, high = 0;
                void Flush()
                {
                    if (pixel < 0) return;
                    ctx.LineTo(new Point(pixel, Y(high)), true, false);
                    ctx.LineTo(new Point(pixel + 0.5, Y(low)), true, false);
                }
                foreach (var frame in frames)
                {
                    if (!double.IsFinite(frame.Value)) continue;
                    var x = (int)X(frame.Number, item.Rate);
                    if (pixel != x || frame.Number != previous + 1)
                    {
                        Flush();
                        if (frame.Number != previous + 1) ctx.BeginFigure(new Point(x, Y(frame.Value)), false, false);
                        pixel = x;
                        low = high = frame.Value;
                    }
                    low = Math.Min(low, frame.Value);
                    high = Math.Max(high, frame.Value);
                    previous = frame.Number;
                }
                Flush();
            }
            Plot.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Stroke = brush,
                Opacity = raw ? 0.2 : s == null || item == s ? 1 : 0.28, StrokeThickness = item == s && !raw ? 1.8 : 1,
                ToolTip = item.Name });
        }
        var smooth = Smooth.IsChecked == true;
        Brush ColorFor(int index) => s == null ? palette.Series[index % palette.Series.Length] :
            series[index] == s ? UiTheme.Emphasis :
            palette.Series[1 + index % (palette.Series.Length - 1)];
        if (smooth && s != null && Valid(s))
            Curve(s, s.Result.Frames, UiTheme.Emphasis, true);
        for (int i = 0; i < series.Length; i++)
        {
            var item = series[i];
            var frames = item.Result.Frames;
            Curve(item, smooth ? FrameGraphSmoothing.Average(frames, item.Rate) : frames, ColorFor(i), false);
        }
        displayed = series.Reverse().ToArray();
        for (int i = series.Length - 1; i >= 0; i--)
            Values.Children.Add(new TextBlock { Foreground = ColorFor(i), FontSize = UiTheme.Small,
                TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = series[i].Name });
        UpdateCursor(plot);
        double previousLeft = plot.Right;
        double previousY = double.NegativeInfinity;
        foreach (var band in bands.OrderByDescending(b => b.Value))
        {
            var label = new TextBlock { Text = $"下位{band.Percent}%", FontSize = UiTheme.Small,
                Foreground = band.Brush, Background = palette.Plot, Padding = new Thickness(4, 0, 4, 0),
                IsHitTestVisible = false, Tag = "下位ライン" };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var y = Y(band.Value);
            var right = y - previousY < label.DesiredSize.Height ? previousLeft - 4 : plot.Right;
            previousLeft = right - label.DesiredSize.Width;
            previousY = y;
            Canvas.SetLeft(label, previousLeft);
            Canvas.SetTop(label, y - label.DesiredSize.Height / 2);
            Plot.Children.Add(label);
        }
        if (s?.MinimumFrame is not long number || s.Rate <= 0) return;
        var marker = new Ellipse { Width = 8, Height = 8, Fill = UiTheme.Warning };
        Canvas.SetLeft(marker, X(number, s.Rate) - 4);
        Canvas.SetTop(marker, Y(s.Minimum!.Value) - 4);
        Plot.Children.Add(marker);
    }
}
