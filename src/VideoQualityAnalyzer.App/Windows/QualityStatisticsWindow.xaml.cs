using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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
        var s = Selected?.Stats;
        Jump.IsEnabled = s?.MinimumSeconds != null;
        Detail.Text = s == null ? "" : $"{s.Name}　 評価 {s.Count:N0} 枚 ／ 有限値 {s.FiniteCount:N0} 枚" +
            (s.MinimumSeconds is double time ? $"　 最低値の位置　#{s.MinimumFrame}（{time:F3} 秒）" : "　 有限値なし");
        Detail.ToolTip = Detail.Text;
        Graph.Update(s, data, reference.Duration.TotalSeconds, thresholds[Current]);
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
