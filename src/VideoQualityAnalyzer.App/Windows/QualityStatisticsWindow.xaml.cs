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
    private sealed record Row(VideoEntry File, QualityStatistics? Stats, int? Below, double? FirstPoint, double? SecondPoint)
    {
        public Dictionary<string, Brush?> Colors { get; } = new();
        public double? Percent => Stats?.Count > 0 ? 100d * Below / Stats.Count : null;
        public double? Seconds => Stats?.Rate > 0 ? Below / Stats.Rate : null;
    }

    private ComboBox Threshold => Graph.Threshold;
    private static string PointHeader(int? percent) => percent is int p ? $"下位{p}%点" : "下位—%点";
    private bool changingMetric;
    private bool refreshing;
    private readonly List<string> selectedIds = [];
    private readonly List<string> fileOrder;
    private readonly Dictionary<string, VideoEntry> files;
    private SortDescription? fileSort;
    private readonly VideoDescriptor reference;
    private readonly QualityStatistics[] data;
    private readonly QualityMetric[] metrics;
    private readonly Dictionary<QualityMetric, double> thresholds = new()
    {
        [QualityMetric.Vmaf] = 85, [QualityMetric.Ssim] = 0.95,
        [QualityMetric.Psnr] = 35, [QualityMetric.Xpsnr] = 35
    };
    private QualityMetric Current => metrics[Metric.SelectedIndex];
    private Row? Selected => Table.SelectedItems.Cast<Row>().LastOrDefault(r => r.Stats != null)
        ?? Table.SelectedItems.Cast<Row>().LastOrDefault();
    public QualityStatistics? Target { get; private set; }

    public QualityStatisticsWindow(VideoDescriptor reference, QualityStatistics[] data, QualityMetric initial, VideoEntry[] registered, IEnumerable<string> selection)
    {
        InitializeComponent();
        this.reference = reference;
        this.data = data;
        files = registered.ToDictionary(item => item.Descriptor.Id);
        fileOrder = registered.Select(item => item.Descriptor.Id).ToList();
        metrics = QualityMetricDisplayOrder.All.Where(m => data.Length == 0 || data.Any(s => s.Result.Metric == m)).ToArray();
        Scope.Text = $"元動画　{reference.Name}　／　{data.FirstOrDefault()?.Result.Selection.Description ?? "未評価"}";
        Scope.ToolTip = Scope.Text;
        foreach (var control in new Control[] { Metric, Threshold, Save, Jump }) UiTheme.ApplyStandardSizing(control);
        Metric.ItemsSource = metrics.Select(QualityMetricName.Display).ToArray();
        Metric.SelectionChanged += (_, _) => ChangeMetric();
        var textProperty = DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty, typeof(ComboBox));
        void Refresh(object? sender, EventArgs e)
        {
            if (!changingMetric) UpdateRows();
        }
        foreach (var box in new[] { Threshold, Graph.First, Graph.Second })
        {
            textProperty.AddValueChanged(box, Refresh);
            Closed += (_, _) => textProperty.RemoveValueChanged(box, Refresh);
        }
        Table.SelectionChanged += (_, e) =>
        {
            if (refreshing || e.OriginalSource != Table) return;
            selectedIds.Clear();
            selectedIds.AddRange(Table.SelectedItems.Cast<Row>().Select(row => row.File.Descriptor.Id));
            Draw();
        };
        Table.PreviewMouseDown += FileListSelection.DeselectOnRepeatClick;
        Table.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != System.Windows.Input.MouseButton.Left) return;
            var node = e.OriginalSource as DependencyObject;
            while (node != null && node != Table)
            {
                if (node is DataGridRow or System.Windows.Controls.Primitives.DataGridColumnHeadersPresenter
                    or System.Windows.Controls.Primitives.ScrollBar or System.Windows.Controls.Primitives.ButtonBase) return;
                node = VisualTreeHelper.GetParent(node);
            }
            if (node != Table) return;
            Table.UnselectAll();
            e.Handled = true;
        };
        Table.PreviewKeyDown += FileListSelection.ClearOnEscape;
        Table.Sorting += (_, e) =>
        {
            e.Handled = true;
            SortRows(e.Column);
        };
        selectedIds.AddRange(selection.Where(files.ContainsKey));
        Metric.SelectedIndex = Math.Max(0, Array.IndexOf(metrics, initial));
    }

    private void SortRows(DataGridColumn column)
    {
        var descending = column.SortDirection == ListSortDirection.Ascending;
        var path = column.SortMemberPath;
        IComparable? Key(Row row) => path switch
        {
            "File.Descriptor.Name" => row.File.Descriptor.Name,
            "File.Group" => row.File.Group,
            "File.Descriptor.Codec" => row.File.Descriptor.Codec,
            "File.Descriptor.AverageBitrateKbps" => row.File.AverageBitrateKbps,
            "Stats.Overall" => row.Stats?.Overall,
            "Stats.Median" => row.Stats?.Median,
            nameof(Row.FirstPoint) => row.FirstPoint,
            nameof(Row.SecondPoint) => row.SecondPoint,
            "Stats.Minimum" => row.Stats?.Minimum,
            "Stats.Maximum" => row.Stats?.Maximum,
            "Stats.Deviation" => row.Stats?.Deviation,
            nameof(Row.Below) => row.Below,
            nameof(Row.Percent) => row.Percent,
            nameof(Row.Seconds) => row.Seconds,
            _ => throw new InvalidOperationException("並べ替え対象の列が不明です。")
        };
        var ordered = VideoLibrary.SortBy(Table.Items.Cast<Row>(), Key, row => row.File.RegistrationOrder, descending);
        fileOrder.Clear();
        fileOrder.AddRange(ordered.Select(row => row.File.Descriptor.Id));
        fileSort = new SortDescription(path, descending ? ListSortDirection.Descending : ListSortDirection.Ascending);
        ShowRows(ordered);
    }

    private void ChangeMetric()
    {
        refreshing = true;
        Table.ItemsSource = null;
        int index = 0;
        void Column(string label, string path, string? format = null)
        {
            var binding = new Binding(path) { TargetNullValue = "—", FallbackValue = "—", StringFormat = format };
            if (index++ < Table.Columns.Count)
            {
                ((DataGridTextColumn)Table.Columns[index - 1]).Binding = binding;
                return;
            }
            var style = new Style(typeof(TextBlock), DataGridTextColumn.DefaultElementStyle);
            var alignment = path == "File.Descriptor.Codec" ? TextAlignment.Center :
                format != null || path == "Below" ? TextAlignment.Right : TextAlignment.Left;
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, alignment));
            if (alignment == TextAlignment.Right)
                style.Setters.Add(new Setter(TextBlock.BackgroundProperty, new Binding($"Colors[{path.Split('.').Last()}]")));
            Table.Columns.Add(new DataGridTextColumn { ElementStyle = style, Header = label, Binding = binding, SortMemberPath = path,
                MinWidth = path == "File.Descriptor.Name" ? 145 : 60, Width = path == "File.Descriptor.Name" ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto });
        }
        var fmt = Current == QualityMetric.Ssim ? "F5" : "F2";
        Column("ファイル名", "File.Descriptor.Name");
        Column("グループ", "File.Group");
        Column("コーデック", "File.Descriptor.Codec");
        Column("kbps", "File.Descriptor.AverageBitrateKbps", "F0");
        Column("平均値", "Stats.Overall", fmt);
        Column("中央値", "Stats.Median", fmt);
        Column(PointHeader(Graph.FirstPercent), nameof(Row.FirstPoint), fmt);
        Column(PointHeader(Graph.SecondPercent), nameof(Row.SecondPoint), fmt);
        Column("最低値", "Stats.Minimum", fmt);
        Column("最高値", "Stats.Maximum", fmt);
        Column("標準偏差", "Stats.Deviation", fmt);
        Column("基準割れ", "Below");
        Column("基準割れ％", "Percent", "F2");
        Column("基準割れ秒", "Seconds", "F3");
        Graph.Unit.Text = Current is QualityMetric.Psnr or QualityMetric.Xpsnr ? "dB" : "";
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
        UpdateRows();
    }

    private string? Explain(DataGridColumn column)
    {
        const string high = "数値が大きい方が良い";
        const string low = "数値が小さい方が良い";
        var average = Current switch
        {
            QualityMetric.Psnr => "評価範囲全体の平均二乗誤差から求めたPSNR。各フレームのdB値の単純平均とは異なります。",
            QualityMetric.Xpsnr => "色成分ごとに時間集計したXPSNRの最小値。各フレームの単純平均とは異なります。",
            QualityMetric.Ssim => "評価したフレームのSSIM（All）の平均値",
            _ => "評価したフレームのVMAFの平均値"
        };
        string Tip(string meaning, string insight, string direction) =>
            $"項目：{column.Header}\n数値の意味：{meaning}\nそこから分かること：{insight}\n良い方向：{direction}";
        return column.SortMemberPath switch
        {
            "File.Descriptor.AverageBitrateKbps" => Tip("1秒あたりの平均データ量（キロビット）", "同じ映像を保存するために必要なデータ量", "同じ画質なら数値が小さい方が良い"),
            "Stats.Overall" => Tip(average, "評価範囲の総合的な画質", high),
            "Stats.Median" => Tip("評価値を小さい順に並べた中央の値", "極端な劣化の影響を受けにくい普段の画質", high),
            nameof(Row.FirstPoint) or nameof(Row.SecondPoint) => Tip($"{column.Header}に相当する評価値（有限値を低い順に集計）", "指定した割合の低画質な場面と、それ以外の場面の境界", high),
            "Stats.Minimum" => Tip("最も低いフレーム評価値", "最も画質が崩れた瞬間の品質", high),
            "Stats.Maximum" => Tip("最も高いフレーム評価値", "最も画質が良好な瞬間の品質", high),
            "Stats.Deviation" => Tip("フレーム評価値の平均からのばらつき（母標準偏差）", "場面による画質の変動の大きさ", "平均値が同程度なら数値が小さい方が安定"),
            "Below" => Tip("基準値を下回ったフレーム数", "画質が基準に届かなかったフレームの合計", low),
            "Percent" => Tip("評価済みの全フレームに占める基準割れの割合", "動画のどれくらいの部分で基準を下回ったか", low),
            "Seconds" => Tip("基準割れのフレーム数を評価fpsで割った秒数", "画質が基準を下回った合計時間（連続時間とは限りません）", low),
            _ => null
        };
    }

    private void UpdateRows()
    {
        var first = Graph.FirstPercent;
        var second = Graph.SecondPercent;
        foreach (var column in Table.Columns)
        {
            if (column.SortMemberPath == nameof(Row.FirstPoint)) column.Header = PointHeader(first);
            if (column.SortMemberPath == nameof(Row.SecondPoint)) column.Header = PointHeader(second);
            if (column.SortMemberPath is not ("File.Descriptor.Name" or "File.Group"))
            {
                var type = typeof(System.Windows.Controls.Primitives.DataGridColumnHeader);
                var style = new Style(type, TryFindResource(type) as Style);
                style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(3, 4, 3, 4)));
                style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,
                    column.SortMemberPath == "File.Descriptor.Codec" ? HorizontalAlignment.Center : HorizontalAlignment.Right));
                if (Explain(column) is string tip) style.Setters.Add(new Setter(ToolTipService.ToolTipProperty, tip));
                column.HeaderStyle = style;
            }
        }
        var valid = double.TryParse(Threshold.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            && double.IsFinite(value);
        Save.IsEnabled = valid && first.HasValue && second.HasValue && data.Length > 0;
        Graph.Error.Text = valid ? "" : "数値を入力してください。";
        refreshing = true;
        if (!valid)
        {
            Table.ItemsSource = null;
            refreshing = false;
            Draw();
            return;
        }
        thresholds[Current] = value;
        var byId = data.Where(s => s.Result.Metric == Current).ToDictionary(s => s.Video.Id);
        var rows = fileOrder.Select(id =>
        {
            var stats = byId.GetValueOrDefault(id);
            return new Row(files[id], stats, stats?.Below(value),
                first is int p ? stats?.Percentile(p) : null, second is int q ? stats?.Percentile(q) : null);
        }).ToArray();
        RankRows(rows, Current);
        // 既に並べたファイル順を保ち、再計算で変わる数値列の矢印だけ外す。
        if (fileSort?.PropertyName is not ("File.Descriptor.Name" or "File.Group" or "File.Descriptor.Codec" or "File.Descriptor.AverageBitrateKbps"))
            fileSort = null;
        ShowRows(rows);
    }

    private void ShowRows(Row[] rows)
    {
        refreshing = true;
        Table.ItemsSource = rows;
        foreach (var column in Table.Columns)
            column.SortDirection = column.SortMemberPath == fileSort?.PropertyName ? fileSort?.Direction : null;
        var rowsById = rows.ToDictionary(r => r.File.Descriptor.Id);
        foreach (var id in selectedIds) Table.SelectedItems.Add(rowsById[id]);
        refreshing = false;
        Draw();
    }

    private static void RankRows(Row[] rows, QualityMetric metric)
    {
        int digits = metric == QualityMetric.Ssim ? 5 : 2;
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
        Rank("AverageBitrateKbps", r => r.File.Descriptor.AverageBitrateKbps, true, 0);
        Rank("Overall", r => r.Stats?.Overall);
        Rank("Median", r => r.Stats?.Median);
        Rank(nameof(Row.FirstPoint), r => r.FirstPoint);
        Rank(nameof(Row.SecondPoint), r => r.SecondPoint);
        Rank("Minimum", r => r.Stats?.Minimum);
        Rank("Maximum", r => r.Stats?.Maximum);
        Rank("Deviation", r => r.Stats?.Deviation, true);
        Rank("Below", r => r.Below, true);
        Rank("Percent", r => r.Percent, true, 2);
        Rank("Seconds", r => r.Seconds, true, 3);
    }

    private void Draw()
    {
        var s = Selected?.Stats;
        Jump.IsEnabled = s?.MinimumSeconds != null;
        Detail.Text = s == null ? (Table.Items.Count > 0 ? "未選択　全動画を表示中。行を選ぶと下位ラインと最低値を表示します。" : "") : $"{s.Name}" +
            (s.MinimumSeconds is double time ? $"　 最低値の位置　#{s.MinimumFrame}（{time:F3} 秒）" : "　 有限値なし");
        if (Selected is { Stats: null } missing)
            Detail.Text = $"{missing.File.Descriptor.Name}　この指標は未評価です。";
        if (Table.SelectedItems.Count > 1)
            Detail.Text = $"{Table.SelectedItems.Count}本選択　下位点・最低値の対象：{Detail.Text}";
        Detail.ToolTip = Detail.Text;
        Graph.Update(s, selectedIds.ToHashSet(), Table.Items.Count > 0 ? data.Where(item => item.Result.Metric == Current).ToArray() : [], reference.Duration.TotalSeconds, thresholds[Current]);
    }

    internal string Csv() => QualityCsvExporter.Statistics(reference,
        Table.Items.Cast<Row>().Select(r => r.Stats).OfType<QualityStatistics>(), thresholds[Current],
        Graph.FirstPercent!.Value, Graph.SecondPercent!.Value);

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
