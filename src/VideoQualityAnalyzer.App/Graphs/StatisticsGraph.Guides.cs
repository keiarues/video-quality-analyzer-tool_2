using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class StatisticsGraph
{
    private sealed class Guide(ComboBox box, Line line, TextBlock label, Rectangle? band)
    {
        public ComboBox Box { get; } = box;
        public Line Line { get; } = line;
        public TextBlock Label { get; } = label;
        public Rectangle? Band { get; } = band;
        public Rect Bounds { get; set; }
        public string Text { get; set; } = box.Text;
    }

    private readonly List<Guide> guides = [];
    private Rect plotArea;
    private double minimum, maximum, startY, originalY;
    private Guide? dragging;

    private void AddGuide(ComboBox box, double value, Brush brush, int? percent)
    {
        var y = plotArea.Top + plotArea.Height * (maximum - value) / (maximum - minimum);
        var line = new Line { X1 = plotArea.Left, X2 = plotArea.Right, Y1 = y, Y2 = y,
            Stroke = brush, StrokeThickness = percent == null ? 1 : 1.5,
            StrokeDashArray = percent == null ? new DoubleCollection { 5, 3 } : new DoubleCollection { 2, 2 } };
        Plot.Children.Add(line);
        Rectangle? band = null;
        if (percent != null)
        {
            band = new Rectangle { Width = plotArea.Width, Height = plotArea.Bottom - y, Fill = brush, Opacity = 0.15 };
            Canvas.SetLeft(band, plotArea.Left);
            Canvas.SetTop(band, y);
            Bands.Children.Insert(0, band);
        }
        var label = new TextBlock { Text = percent == null ? $"基準値 {value:G6}" : $"下位{percent}%",
            FontSize = UiTheme.Small, Foreground = brush, Background = GraphPalette.Screen.Plot,
            Padding = new Thickness(4, 0, 4, 0), IsHitTestVisible = false,
            Tag = percent == null ? "基準値ライン" : "下位ライン" };
        Panel.SetZIndex(label, 1);
        Plot.Children.Add(label);
        guides.Add(new Guide(box, line, label, band));
    }

    private void LayoutGuides()
    {
        double previousLeft = plotArea.Right, previousY = double.NegativeInfinity;
        foreach (var guide in guides.OrderBy(g => g.Line.Y1))
        {
            var label = guide.Label;
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var y = guide.Line.Y1;
            var left = plotArea.Left;
            if (guide.Box != Threshold)
            {
                var right = y - previousY < label.DesiredSize.Height ? previousLeft - 4 : plotArea.Right;
                previousLeft = left = right - label.DesiredSize.Width;
                previousY = y;
            }
            guide.Bounds = new Rect(new Point(left, y - label.DesiredSize.Height / 2), label.DesiredSize);
            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, guide.Bounds.Top);
        }
    }

    private Guide? HitGuide(Point point)
    {
        foreach (var guide in guides)
            if (guide.Bounds.Contains(point)) return guide;
        if (!plotArea.Contains(point)) return null;
        return guides.Where(g => Math.Abs(g.Line.Y1 - point.Y) <= 5)
            .MinBy(g => Math.Abs(g.Line.Y1 - point.Y));
    }

    private void BeginGuide(Guide guide, double y)
    {
        dragging = guide;
        startY = y;
        originalY = guide.Line.Y1;
        Plot.Cursor = Cursors.SizeNS;
        Overlay.Visibility = Visibility.Collapsed;
    }

    private void PreviewGuide(double y)
    {
        if (dragging is not { } guide) return;
        var top = Math.Clamp(originalY + y - startY, plotArea.Top, plotArea.Bottom);
        var value = maximum - (top - plotArea.Top) / plotArea.Height * (maximum - minimum);
        int digits = displayed[0].Result.Metric == QualityMetric.Ssim ? 5 : 2;
        if (guide.Box == Threshold)
        {
            value = Math.Clamp(Math.Round(value, digits), minimum, maximum);
            guide.Text = y == startY ? guide.Box.Text : value.ToString();
            guide.Label.Text = $"基準値 {value:G6}";
        }
        else
        {
            // 1％刻みで最も近い評価値に合わせる。同値なら開始時の割合に近い方を優先する。
            int best = Percent(guide.Box)!.Value;
            int initial = best;
            double distance = double.PositiveInfinity;
            for (int p = 1; p <= 100; p++)
            {
                var delta = Math.Abs(selected!.Percentile(p)!.Value - value);
                if (delta < distance || (delta == distance && Math.Abs(p - initial) < Math.Abs(best - initial)))
                {
                    best = p;
                    distance = delta;
                }
            }
            value = selected!.Percentile(best)!.Value;
            top = plotArea.Top + plotArea.Height * (maximum - value) / (maximum - minimum);
            guide.Text = best.ToString();
            guide.Label.Text = $"下位{best}%（{value.ToString($"F{digits}")}）";
            guide.Band!.Height = Math.Max(0, plotArea.Bottom - top);
            Canvas.SetTop(guide.Band, top);
        }
        guide.Line.Y1 = guide.Line.Y2 = top;
        LayoutGuides();
    }

    private void CommitGuide()
    {
        if (dragging is not { } guide) return;
        dragging = null;
        // 既存の入力処理で一覧・順位・CSVをまとめて更新する。
        if (guide.Box.Text != guide.Text) guide.Box.Text = guide.Text;
        else Draw();
    }
}
