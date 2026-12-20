using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shapes;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class StatisticsGraph : UserControl
{
    private QualityStatistics? selected;
    private HashSet<string> selectedIds = [];
    private bool IsSelected(QualityStatistics item) => selectedIds.Contains(item.Video.Id);
    private QualityStatistics[] items = [];
    private double seconds, limit, duration;
    private double? cursorTime;
    private QualityStatistics[] displayed = [];

    public StatisticsGraph()
    {
        InitializeComponent();
        Configure(First, 1);
        Configure(Second, 5);
        foreach (var check in new[] { ShowAll, Smooth })
        {
            check.Checked += (_, _) => Draw();
            check.Unchecked += (_, _) => Draw();
        }
        Chart.MouseRightButtonDown += (_, e) =>
        {
            if (dragging != null)
            {
                Plot.ReleaseMouseCapture();
                e.Handled = true;
                return;
            }
            cursorTime = null;
            Overlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
        };
        Chart.MouseLeftButtonDown += (_, e) =>
        {
            var point = e.GetPosition(Plot);
            if (duration <= 0 || Plot.IsMouseCaptured) return;
            var guide = HitGuide(point);
            if (guide == null && !plotArea.Contains(point)) return;
            if (!Plot.CaptureMouse()) return;
            if (guide != null) BeginGuide(guide, point.Y);
            else MoveCursor(point.X);
            e.Handled = true;
        };
        Plot.MouseMove += (_, e) =>
        {
            var point = e.GetPosition(Plot);
            if (dragging != null) PreviewGuide(point.Y);
            else if (Plot.IsMouseCaptured) MoveCursor(point.X);
            else Plot.Cursor = HitGuide(point) == null ? Cursors.SizeWE : Cursors.SizeNS;
        };
        Plot.MouseLeftButtonUp += (_, e) =>
        {
            if (!Plot.IsMouseCaptured) return;
            var point = e.GetPosition(Plot);
            if (dragging != null)
            {
                PreviewGuide(point.Y);
                CommitGuide();
            }
            else MoveCursor(point.X);
            Plot.ReleaseMouseCapture();
        };
        Plot.LostMouseCapture += (_, _) =>
        {
            if (dragging == null) return;
            dragging = null;
            Draw();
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
    }

    private static int? Percent(ComboBox box) =>
        int.TryParse(box.Text, out var value) && value is >= 1 and <= 100 ? value : null;

    internal int? FirstPercent => Percent(First);
    internal int? SecondPercent => Percent(Second);

    internal void Update(QualityStatistics? selection, HashSet<string> ids, QualityStatistics[] results, double duration, double threshold)
    {
        selected = selection;
        selectedIds = ids;
        items = results;
        seconds = duration;
        limit = threshold;
        Draw();
    }

    private void Draw()
    {
        if (dragging != null)
        {
            dragging = null;
            if (Plot.IsMouseCaptured) Plot.ReleaseMouseCapture();
        }
        guides.Clear();
        Bands.Children.Clear();
        Plot.Children.Clear();
        Overlay.Visibility = Visibility.Collapsed;
        Values.Children.Clear();
        duration = 0;
        var s = selected;
        var palette = GraphPalette.Screen;
        var bands = new List<(double Value, Brush Brush, int Percent, ComboBox Box)>();
        void Read(ComboBox box, int? percent, TextBlock label, Brush brush)
        {
            if (percent is not int p)
            {
                label.Text = "%（1～100の整数）";
                return;
            }
            label.Text = "%";
            if (s?.Percentile(p) is not double value) return;
            label.Text += s.Result.Metric == QualityMetric.Ssim ? $"（{value:F5}）" : $"（{value:F2}）";
            bands.Add((value, brush, p, box));
        }
        Read(First, FirstPercent, FirstValue, palette.Series[1]);
        Read(Second, SecondPercent, SecondValue, palette.Series[2]);
        bool Valid(QualityStatistics item) => item.Minimum.HasValue && item.Rate > 0;
        var series = items.Where(item => Valid(item)
            && (selectedIds.Count == 0 || ShowAll.IsChecked == true || IsSelected(item)))
            .OrderBy(IsSelected).ThenBy(item => item == s).ToArray();
        if (series.Length == 0 || Plot.ActualWidth < 200 || Plot.ActualHeight < 8) return;
        var (min, max) = QualityGraphScale.VerticalRange(series.SelectMany(item =>
            new[] { item.Minimum!.Value, item.Maximum!.Value }));
        // 縮小時は軸やラベルの重なりを避け、折れ線だけを残す。
        var compact = Plot.ActualHeight < 110;
        var plot = compact ? new Rect(0, 2, Plot.ActualWidth, Plot.ActualHeight - 4) : QualityGraphPanel.PlotArea(Plot);
        duration = Math.Max(seconds, series.Max(item => (item.Result.Frames[^1].Number + 1) / item.Rate));
        if (!compact) QualityGraphPanel.DrawAxes(Plot, plot, duration, min, max, "秒", series[0].Result.Metric, palette);
        double X(long number, double rate) => plot.Left + plot.Width * (number / rate / duration);
        double Y(double value) => plot.Top + plot.Height * ((max - value) / (max - min));
        plotArea = plot;
        minimum = min;
        maximum = max;
        if (!compact && limit >= min && limit <= max)
            AddGuide(Threshold, limit, UiTheme.Warning, null);
        if (!compact)
            foreach (var band in bands.OrderByDescending(b => b.Value))
                AddGuide(band.Box, band.Value, band.Brush, band.Percent);
        var colors = items.Where(item => double.IsFinite(item.Overall))
            .Select((item, index) => (item, color: palette.Series[index % palette.Series.Length]))
            .ToDictionary(pair => pair.item, pair => pair.color);
        var smooth = Smooth.IsChecked == true;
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
                Opacity = raw ? 0.18 : selectedIds.Count == 0 || IsSelected(item) ? 1 : 0.28,
                StrokeThickness = raw || !smooth ? 1 : selectedIds.Count == 0 || IsSelected(item) ? 2.5 : 2,
                ToolTip = item.Name });
        }
        Brush ColorFor(int index) => colors.GetValueOrDefault(series[index], palette.Series[0]);
        if (smooth)
            for (int i = 0; i < series.Length; i++)
                if (IsSelected(series[i])) Curve(series[i], series[i].Result.Frames, ColorFor(i), true);
        for (int i = 0; i < series.Length; i++)
        {
            var item = series[i];
            var frames = item.Result.Frames;
            Curve(item, smooth ? FrameGraphSmoothing.Average(frames, item.Rate) : frames, ColorFor(i), false);
        }
        if (compact)
        {
            duration = 0;
            return;
        }
        var readout = Enumerable.Range(0, series.Length).Reverse()
            .Where(i => selectedIds.Count == 0 || IsSelected(series[i])).ToArray();
        displayed = readout.Select(i => series[i]).ToArray();
        foreach (int i in readout)
            Values.Children.Add(new TextBlock { Foreground = ColorFor(i), FontSize = UiTheme.Small,
                TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = series[i].Name });
        UpdateCursor(plot);
        LayoutGuides();
        if (s?.MinimumFrame is not long number || s.Rate <= 0) return;
        var marker = new Ellipse { Width = 8, Height = 8, Fill = UiTheme.Warning };
        Canvas.SetLeft(marker, X(number, s.Rate) - 4);
        Canvas.SetTop(marker, Y(s.Minimum!.Value) - 4);
        Plot.Children.Add(marker);
    }
}
