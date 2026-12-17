using System.Globalization;
using System.ComponentModel;
using System.Windows.Media;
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
        public Dictionary<string, Brush?> Colors { get; } = new();
        public double? Percent => Stats.Count > 0 ? 100d * Below / Stats.Count : null;
        public double? Seconds => Stats.Rate > 0 ? Below / Stats.Rate : null;
    }

    private bool changingMetric;
    private bool refreshing;
    private bool unselected;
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
        foreach (var control in new Control[] { Metric, Threshold, Save, Jump, ClearSelection }) UiTheme.ApplyStandardSizing(control);
        Metric.ItemsSource = metrics.Select(QualityMetricName.Display).ToArray();
        Metric.SelectionChanged += (_, _) => ChangeMetric();
        DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty, typeof(ComboBox))
            .AddValueChanged(Threshold, (_, _) => { if (!changingMetric) UpdateThreshold(); });
        Table.SelectionChanged += (_, _) =>
        {
            if (refreshing) return;
            unselected = Selected == null;
            Draw();
        };
        ClearSelection.Click += (_, _) => Table.UnselectAll();
        Table.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            Table.UnselectAll();
            e.Handled = true;
        };
        Metric.SelectedIndex = Math.Max(0, Array.IndexOf(metrics, initial));
    }

    private void ChangeMetric()
    {
        refreshing = true;
        Table.ItemsSource = null;
        Table.Columns.Clear();
        void Column(string label, string path, string? format = null)
        {
            var binding = new Binding(path) { TargetNullValue = "—", StringFormat = format };
            var style = new Style(typeof(TextBlock), DataGridTextColumn.DefaultElementStyle);
            if (format != null || path is "Below" or "Stats.Count" or "Stats.FiniteCount")
                style.Setters.Add(new Setter(TextBlock.BackgroundProperty, new Binding($"Colors[{path.Split('.').Last()}]")));
            Table.Columns.Add(new DataGridTextColumn { ElementStyle = style, Header = label, Binding = binding, SortMemberPath = path,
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
        changingMetric = true;
        var presets = Current switch
        {
            QualityMetric.Ssim => Enumerable.Range(0, 101).Select(n => (n / 100d).ToString("F2")),
            QualityMetric.Vmaf => Enumerable.Range(0, 101).Select(n => n.ToString()),
            _ => Enumerable.Range(0, 81).Select(n => n.ToString())
        };
        Threshold.ItemsSource = presets.Reverse().ToArray();
        Threshold.Text = value;
        changingMetric = false;
        UpdateThreshold();
    }

    private void UpdateThreshold()
    {
        var valid = double.TryParse(Threshold.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            && double.IsFinite(value);
        Save.IsEnabled = valid;
        Error.Text = valid ? "" : "数値を入力してください。";
        var id = Selected?.Stats.Video.Id;
        refreshing = true;
        if (!valid)
        {
            Table.ItemsSource = null;
            refreshing = false;
            Draw();
            return;
        }
        thresholds[Current] = value;
        var order = Table.Items.SortDescriptions.ToArray();
        var rows = data.Where(s => s.Result.Metric == Current).Select(s => new Row(s, s.Below(value))).ToArray();
        RankRows(rows);
        Table.ItemsSource = rows;
        foreach (var sort in order) Table.Items.SortDescriptions.Add(sort);
        Table.SelectedItem = unselected ? null : rows.FirstOrDefault(r => r.Stats.Video.Id == id) ?? rows[0];
        refreshing = false;
        Draw();
    }

    private static void RankRows(Row[] rows)
    {
        int digits = rows[0].Stats.Result.Metric == QualityMetric.Ssim ? 5 : 2;
        var palette = GraphPalette.Screen;
        void Rank(string key, Func<Row, double?> read, bool lowerBetter = false, int? decimals = null)
        {
            // 一覧で同じ数値に見える項目は同順位にする。
            double? get(Row row) => read(row) is double value ? Math.Round(value, decimals ?? digits) : null;
            var values = rows.Select(get).OfType<double>().Where(double.IsFinite).Distinct().Order().ToArray();
            if (!lowerBetter) Array.Reverse(values);
            var colors = new Dictionary<double, Brush>();
            for (int i = 0; i < values.Length; i++)
            {
                int opposite = values.Length - i - 1;
                int depth = Math.Min(i, opposite);
                if (depth >= 3 || i == opposite) continue;
                var brush = palette.Series[i < opposite ? 2 : 1].Clone();
                brush.Opacity = 0.45 - 0.15 * depth;
                brush.Freeze();
                colors[values[i]] = brush;
            }
            foreach (var row in rows)
                row.Colors[key] = get(row) is double value ? colors.GetValueOrDefault(value) : null;
        }
        Rank("AverageBitrateKbps", r => r.Stats.Video.AverageBitrateKbps, true, 0);
        Rank("Overall", r => r.Stats.Overall);
        Rank("Median", r => r.Stats.Median);
        Rank("P01", r => r.Stats.P01);
        Rank("P05", r => r.Stats.P05);
        Rank("Minimum", r => r.Stats.Minimum);
        Rank("Maximum", r => r.Stats.Maximum);
        Rank("Deviation", r => r.Stats.Deviation, true);
        Rank("Below", r => r.Below, true);
        Rank("Percent", r => r.Percent, true, 2);
        Rank("Seconds", r => r.Seconds, true, 3);
        Rank("Count", r => r.Stats.Count);
        Rank("FiniteCount", r => r.Stats.FiniteCount);
    }

    private void Draw()
    {
        var s = Selected?.Stats;
        Jump.IsEnabled = s?.MinimumSeconds != null;
        ClearSelection.IsEnabled = s != null;
        Detail.Text = s == null ? (Save.IsEnabled ? "未選択　全動画を表示中。行を選ぶと下位ラインと最低値を表示します。" : "") : $"{s.Name}　 評価 {s.Count:N0} 枚 ／ 有限値 {s.FiniteCount:N0} 枚" +
            (s.MinimumSeconds is double time ? $"　 最低値の位置　#{s.MinimumFrame}（{time:F3} 秒）" : "　 有限値なし");
        Detail.ToolTip = Detail.Text;
        Graph.Update(s, Save.IsEnabled ? data.Where(item => item.Result.Metric == Current).ToArray() : [], reference.Duration.TotalSeconds, thresholds[Current]);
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
