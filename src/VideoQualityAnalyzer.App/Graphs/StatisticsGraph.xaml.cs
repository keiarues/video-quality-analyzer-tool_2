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
    private double seconds, limit;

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
        Plot.SizeChanged += (_, _) => Draw();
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
        selected = selection;
        items = results;
        seconds = duration;
        limit = threshold;
        Draw();
    }

    private void Draw(TextBox? input = null, ComboBox? editing = null)
    {
        Plot.Children.Clear();
        var s = selected;
        var palette = GraphPalette.Screen;
        var bands = new List<(double Value, Brush Brush)>();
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
            bands.Add((value, brush));
        }
        Read(First, FirstValue, palette.Series[1]);
        Read(Second, SecondValue, palette.Series[2]);
        bool Valid(QualityStatistics item) => item.Minimum.HasValue && item.Rate > 0;
        var series = items.Where(item => item.Result.Metric == s?.Result.Metric && Valid(item)
            && (ShowAll.IsChecked == true || item == s)).OrderBy(item => item == s).ToArray();
        if (s == null || series.Length == 0 || Plot.ActualWidth < 140 || Plot.ActualHeight < 55) return;
        var min = series.Min(item => item.Minimum!.Value);
        var max = series.Max(item => item.Maximum!.Value);
        var width = (int)Plot.ActualWidth - 84;
        var height = Plot.ActualHeight - 36;

        var duration = Math.Max(seconds, series.Max(item => (item.Result.Frames[^1].Number + 1) / item.Rate));
        var pad = Math.Max((max - min) * 0.08, s.Result.Metric == QualityMetric.Ssim ? 0.001 : 0.1);
        double X(long number, double rate) => 60 + width * (number / rate / duration);
        double Y(double value) => 8 + height * ((max + pad - value) / (max - min + 2 * pad));
        void Label(string text, double x, double y)
        {
            var label = new TextBlock { Text = text, Style = (Style)FindResource("UiSmallTextStyle") };
            Canvas.SetLeft(label, x); Canvas.SetTop(label, y); Plot.Children.Add(label);
        }
        for (int i = 0; i <= 4; i++)
        {
            var x = 60 + width * i / 4d;
            Plot.Children.Add(new Line { X1 = x, X2 = x, Y1 = 8, Y2 = height + 8, Stroke = UiTheme.ControlBorder });
            Label($"{duration * i / 4:F1}秒", x - 25, height + 12);
        }
        Label($"{max + pad:F3}", 0, 0);
        Label($"{min - pad:F3}", 0, height);
        if (limit >= min - pad && limit <= max + pad)
            Plot.Children.Add(new Line { X1 = 60, X2 = width + 60, Y1 = Y(limit), Y2 = Y(limit),
                Stroke = UiTheme.Warning, StrokeDashArray = new DoubleCollection { 5, 3 } });
        foreach (var band in bands.OrderByDescending(b => b.Value))
        {
            var top = Y(band.Value);
            var area = new Rectangle { Width = width, Height = height + 8 - top, Fill = band.Brush, Opacity = 0.15 };
            Canvas.SetLeft(area, 60);
            Canvas.SetTop(area, top);
            Plot.Children.Insert(0, area);
            Plot.Children.Add(new Line { X1 = 60, X2 = width + 60, Y1 = top, Y2 = top,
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
                Opacity = raw ? 0.2 : item == s ? 1 : 0.72, StrokeThickness = item == s && !raw ? 1.8 : 1,
                ToolTip = item.Name });
        }
        var smooth = Smooth.IsChecked == true;
        Brush ColorFor(int index) => series[index] == s ? UiTheme.Emphasis :
            palette.Series[1 + index % (palette.Series.Length - 1)];
        if (smooth)
            for (int i = 0; i < series.Length; i++)
                Curve(series[i], series[i].Result.Frames, ColorFor(i), true);
        for (int i = 0; i < series.Length; i++)
        {
            var item = series[i];
            var frames = item.Result.Frames;
            Curve(item, smooth ? FrameGraphSmoothing.Average(frames, item.Rate) : frames, ColorFor(i), false);
        }
        if (s.MinimumFrame is not long number || s.Rate <= 0) return;
        var marker = new Ellipse { Width = 8, Height = 8, Fill = UiTheme.Warning };
        Canvas.SetLeft(marker, X(number, s.Rate) - 4);
        Canvas.SetTop(marker, Y(s.Minimum!.Value) - 4);
        Plot.Children.Add(marker);
    }
}
