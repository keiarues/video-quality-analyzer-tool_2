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
        InitializeZoom();
    }

    internal void MoveCursor(double x)
    {
        if (duration <= 0) return;
        cursorTime = start + Fraction(x) * Span;
        UpdateCursor(plotArea);
    }

    private void UpdateCursor(Rect area)
    {
        Overlay.Visibility = Visibility.Collapsed;
        if (cursorTime is not double time || !VisibleAt(time) || compact) return;
        Overlay.Visibility = Visibility.Visible;
        var x = area.Left + area.Width * (time - start) / Span;
        CursorLine.X1 = CursorLine.X2 = x;
        CursorLine.Y1 = area.Top;
        CursorLine.Y2 = area.Bottom;
        TimeLabel.Text = $"{time:0.###}秒";
        bool hideNames = ShowAll.IsChecked == true || selectedIds.Count == 0 || items.All(IsSelected);
        for (int i = 0; i < displayed.Length; i++)
        {
            var item = displayed[i];
            // 右端ちょうどでは、直前のフレームを参照する。
            var sample = Math.Abs(time - duration) < 1e-9 ? Math.Max(0, time - 0.00001) : time;
            var value = QualityGraphPanel.FrameValueAt(item.Result, item.Video, sample);
            ((TextBlock)Values.Children[i]).Text = hideNames ? value : $"{value}　{item.Name}";
        }
        Readout.Width = Math.Min(hideNames ? 108 : 260, Math.Max(60, area.Width / 2 - 12));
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
        if (items.FirstOrDefault()?.Result.Metric != results.FirstOrDefault()?.Result.Metric) averages.Clear();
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
        plotArea = Rect.Empty;
        var s = selected;
        var palette = GraphPalette.Screen;
        var bands = new List<(double Value, Brush Brush, int Percent, ComboBox Box)>();
        void Read(ComboBox box, int? percent, TextBlock label, Brush brush)
        {
            label.ToolTip = null;
            if (percent is not int p)
            {
                label.Text = "% !";
                label.ToolTip = "1～100の整数を入力してください";
                return;
            }
            label.Text = "%";
            if (s?.Percentile(p) is not double value) return;
            label.Text += s.Result.Metric == QualityMetric.Ssim ? $"（{value:F5}）" : $"（{value:F2}）";
            label.ToolTip = label.Text;
            if (ActualWidth < 1000) label.Text = "%";
            bands.Add((value, brush, p, box));
        }
        Read(First, FirstPercent, FirstValue, palette.Series[1]);
        Read(Second, SecondPercent, SecondValue, palette.Series[2]);
        bool Valid(QualityStatistics item) => item.Minimum.HasValue && item.Rate > 0;
        var series = items.Where(item => Valid(item)
            && (selectedIds.Count == 0 || ShowAll.IsChecked == true || IsSelected(item)))
            .OrderBy(IsSelected).ThenBy(item => item == s).ToArray();
        var total = items.Where(item => item.Rate > 0 && item.Result.Frames.Count > 0)
            .Select(item => (item.Result.Frames[^1].Number + 1d) / item.Rate).DefaultIfEmpty(0).Max();
        SetDuration(series.Length == 0 ? 0 : Math.Max(seconds, total));
        if (duration <= 0 || Plot.ActualWidth < 200 || Plot.ActualHeight < 8) return;
        var (min, max) = QualityGraphScale.VerticalRange(series.SelectMany(item =>
            new[] { item.Minimum!.Value, item.Maximum!.Value }));
        compact = Plot.ActualHeight < 110;
        var plot = compact ? new Rect(0, 2, Plot.ActualWidth, Math.Max(1, Plot.ActualHeight - 22)) : QualityGraphPanel.PlotArea(Plot);
        if (compact) DrawEndpoints();
        else QualityGraphPanel.DrawAxes(Plot, plot, Span, min, max, "秒", series[0].Result.Metric, palette, start);
        double X(long number, double rate) => plot.Left + plot.Width * ((number / rate - start) / Span);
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
            // 前後1点を含め、表示端をまたぐ線分を残す。
            int first = Math.Max(0, LowerBound(frames, start * item.Rate) - 1);
            int end = Math.Min(frames.Count, LowerBound(frames, (start + Span) * item.Rate) + 1);
            // 画面の1画素ごとの上下端を残す。欠番の前後は接続しない。
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                long previous = -2;
                int pixel = -1;
                double low = 0, high = 0;
                void Flush()
                {
                    if (previous == -2) return;
                    ctx.LineTo(new Point(pixel, Y(high)), true, false);
                    ctx.LineTo(new Point(pixel + 0.5, Y(low)), true, false);
                }
                for (int i = first; i < end; i++)
                {
                    var frame = frames[i];
                    if (!double.IsFinite(frame.Value)) continue;
                    var x = (int)Math.Floor(X(frame.Number, item.Rate));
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
            Plot.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Stroke = brush, Clip = new RectangleGeometry(plot),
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
            if (smooth)
            {
                if (!averages.TryGetValue(item, out var average))
                    averages[item] = average = FrameGraphSmoothing.Average(frames, item.Rate);
                frames = average;
            }
            Curve(item, frames, ColorFor(i), false);
        }
        if (compact) return;
        var readout = Enumerable.Range(0, series.Length).Reverse()
            .Where(i => selectedIds.Count == 0 || IsSelected(series[i])).ToArray();
        displayed = readout.Select(i => series[i]).ToArray();
        foreach (int i in readout)
            Values.Children.Add(new TextBlock { Foreground = ColorFor(i), FontSize = UiTheme.Small,
                TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = series[i].Name });
        UpdateCursor(plot);
        LayoutGuides();
        if (s?.MinimumFrame is not long number || s.Rate <= 0 || !VisibleAt(number / s.Rate)) return;
        var marker = new Ellipse { Width = 8, Height = 8, Fill = UiTheme.Warning };
        Canvas.SetLeft(marker, X(number, s.Rate) - 4);
        Canvas.SetTop(marker, Y(s.Minimum!.Value) - 4);
        Plot.Children.Add(marker);
    }
}
