using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class QualityStatisticsWindow : Window
{
    private sealed record Row(QualityStatistics Stats, int Below)
    {
        public double? Percent => Stats.Count > 0 ? 100d * Below / Stats.Count : null;
        public double? Seconds => Stats.Rate > 0 ? Below / Stats.Rate : null;
    }

    private readonly VideoDescriptor reference;
    private readonly QualityStatistics[] data;
    private readonly QualityMetric[] metrics;
    private readonly Dictionary<QualityMetric, double> thresholds = new()
    {
        [QualityMetric.Vmaf] = 85, [QualityMetric.Ssim] = 0.95,
        [QualityMetric.Psnr] = 35, [QualityMetric.Xpsnr] = 35
    };
    private QualityMetric Current => metrics[Metric.SelectedIndex];
    private Row? Selected => Table.SelectedItem as Row;
    public QualityStatistics? Target { get; private set; }

    public QualityStatisticsWindow(VideoDescriptor reference, QualityStatistics[] data, QualityMetric initial)
    {
        InitializeComponent();
        this.reference = reference;
        this.data = data;
        metrics = QualityMetricDisplayOrder.All.Where(m => data.Any(s => s.Result.Metric == m)).ToArray();
        Scope.Text = $"元動画　{reference.Name}　／　{data[0].Result.Selection.Description}";
        Scope.ToolTip = Scope.Text;
        foreach (var control in new Control[] { Metric, Threshold, Save, Jump }) UiTheme.ApplyStandardSizing(control);
        Metric.ItemsSource = metrics.Select(QualityMetricName.Display).ToArray();
        Metric.SelectionChanged += (_, _) => ChangeMetric();
        Threshold.TextChanged += (_, _) => UpdateThreshold();
        Table.SelectionChanged += (_, _) => Draw();
        Plot.SizeChanged += (_, _) => Draw();
        Metric.SelectedIndex = Math.Max(0, Array.IndexOf(metrics, initial));
    }

    private void ChangeMetric()
    {
        Table.ItemsSource = null;
        Table.Columns.Clear();
        void Column(string label, string path, string? format = null)
        {
            var binding = new Binding(path) { TargetNullValue = "—", StringFormat = format };
            Table.Columns.Add(new DataGridTextColumn { Header = label, Binding = binding, SortMemberPath = path,
                MinWidth = path == "Stats.Name" ? 145 : 60, Width = path == "Stats.Name" ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto });
        }
        var fmt = Current == QualityMetric.Ssim ? "F5" : "F2";
        Column("比較動画", "Stats.Name");
        Column("kbps", "Stats.Video.AverageBitrateKbps", "F0");
        Column("全体値", "Stats.Overall", fmt);
        Column("中央値", "Stats.Median", fmt);
        Column("下位1%点", "Stats.P01", fmt);
        Column("下位5%点", "Stats.P05", fmt);
        Column("最低値", "Stats.Minimum", fmt);
        Column("最高値", "Stats.Maximum", fmt);
        Column("標準偏差", "Stats.Deviation", fmt);
        Column("未満数", "Below");
        Column("未満 %", "Percent", "F2");
        Column("未満 秒", "Seconds", "F3");
        Column("評価数", "Stats.Count");
        Column("有限値数", "Stats.FiniteCount");
        Column("グループ", "Stats.Group");
        Unit.Text = Current is QualityMetric.Psnr or QualityMetric.Xpsnr ? "dB" : "";
        var value = thresholds[Current].ToString(CultureInfo.CurrentCulture);
        if (Threshold.Text == value) UpdateThreshold();
        else Threshold.Text = value;
    }

    private void UpdateThreshold()
    {
        var valid = double.TryParse(Threshold.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            && double.IsFinite(value);
        Save.IsEnabled = valid;
        Error.Text = valid ? "" : "数値を入力してください。";
        var id = Selected?.Stats.Video.Id;
        if (!valid) { Table.ItemsSource = null; return; }
        thresholds[Current] = value;
        var order = Table.Items.SortDescriptions.ToArray();
        var rows = data.Where(s => s.Result.Metric == Current).Select(s => new Row(s, s.Below(value))).ToArray();
        Table.ItemsSource = rows;
        foreach (var sort in order) Table.Items.SortDescriptions.Add(sort);
        Table.SelectedItem = rows.FirstOrDefault(r => r.Stats.Video.Id == id) ?? rows[0];
    }

    private void Draw()
    {
        Plot.Children.Clear();
        var s = Selected?.Stats;
        Jump.IsEnabled = s?.MinimumSeconds != null;
        Detail.Text = s == null ? "" : $"{s.Name}　 評価 {s.Count:N0} 枚 ／ 有限値 {s.FiniteCount:N0} 枚" +
            (s.MinimumSeconds is double time ? $"　 最低値の位置　#{s.MinimumFrame}（{time:F3} 秒）" : "　 有限値なし");
        Detail.ToolTip = Detail.Text;
        if (s?.Minimum is not double min || s.Maximum is not double max || s.Rate <= 0 ||
            Plot.ActualWidth < 140 || Plot.ActualHeight < 55) return;
        var width = (int)Plot.ActualWidth - 84;
        var height = Plot.ActualHeight - 36;
        var limit = thresholds[Current];
        var duration = Math.Max(reference.Duration.TotalSeconds, (s.Result.Frames[^1].Number + 1) / s.Rate);
        var pad = Math.Max((max - min) * 0.08, Current == QualityMetric.Ssim ? 0.001 : 0.1);
        double X(long number) => 60 + width * (number / s.Rate / duration);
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
            foreach (var frame in s.Result.Frames)
            {
                if (!double.IsFinite(frame.Value)) continue;
                var x = (int)X(frame.Number);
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
        Plot.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Stroke = UiTheme.Emphasis, StrokeThickness = 1.5 });
        var marker = new Ellipse { Width = 8, Height = 8, Fill = UiTheme.Warning };
        Canvas.SetLeft(marker, X(s.MinimumFrame!.Value) - 4); Canvas.SetTop(marker, Y(min) - 4);
        Plot.Children.Add(marker);
    }

    internal string Csv() => QualityCsvExporter.Statistics(reference,
        Table.Items.Cast<Row>().Select(r => r.Stats), thresholds[Current]);

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { FileName = $"詳細統計_{QualityMetricName.Display(Current)}.csv", Filter = "CSV (*.csv)|*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try { await QualityCsvExporter.SaveAsync(dialog.FileName, Csv()); }
        catch (Exception error) { MessageBox.Show(this, error.Message, "統計の保存に失敗しました"); }
    }

    private void Jump_Click(object sender, RoutedEventArgs e)
    {
        Target = Selected?.Stats;
        DialogResult = true;
    }
}
