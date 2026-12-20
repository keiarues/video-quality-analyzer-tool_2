using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class QualityStatisticsWindow
{
    internal static void VerifyEscape(DataGrid grid)
    {
        var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(grid), Environment.TickCount, System.Windows.Input.Key.Escape)
            { RoutedEvent = UIElement.PreviewKeyDownEvent };
        grid.RaiseEvent(key);
        if (!key.Handled || grid.SelectedItems.Count != 0)
            throw new InvalidDataException("Escキーで全選択を解除できません。");
    }

    internal static void ClickRow(DataGrid grid, object item)
    {
        grid.ScrollIntoView(item);
        grid.UpdateLayout();
        var cell = grid.Columns[0].GetCellContent(item)!;
        cell.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount, System.Windows.Input.MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseDownEvent });
    }

    private void VerifySplitter()
    {
        void Drag(double offset)
        {
            StatisticsSplitter.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            StatisticsSplitter.RaiseEvent(new DragDeltaEventArgs(0, offset) { RoutedEvent = Thumb.DragDeltaEvent });
            StatisticsSplitter.RaiseEvent(new DragCompletedEventArgs(0, offset, false) { RoutedEvent = Thumb.DragCompletedEvent });
            UpdateLayout();
        }

        var listHeight = Table.ActualHeight;
        var plotHeight = Graph.Plot.ActualHeight;
        Drag(-40);
        if (Table.ActualHeight >= listHeight || Graph.Plot.ActualHeight <= plotHeight)
            throw new InvalidDataException("一覧を縮めてもグラフが広がりません。");
        Drag(80);
        if (Table.ActualHeight <= listHeight || Graph.Plot.ActualHeight >= plotHeight)
            throw new InvalidDataException("一覧を広げてもグラフが縮まりません。");
        Drag(10000);
        if (Graph.Plot.ActualHeight is < 8 or > 50 || !Graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Any())
            throw new InvalidDataException("グラフの縮小表示に失敗しました。");
        Drag(-10000);
        if (Table.ActualHeight is < 27 or > 29) throw new InvalidDataException("一覧の最小高さが不足しています。");
        Drag(listHeight - Table.ActualHeight);
        if (Math.Abs(Table.ActualHeight - listHeight) > 1 || Math.Abs(Graph.Plot.ActualHeight - plotHeight) > 1 ||
            !Graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Any())
            throw new InvalidDataException("スプリッターの位置を復元できません。");
    }

    internal static Window Test(bool automatic)
    {
        var source = new VideoDescriptor("ref", "元動画.mkv", 1280, 720, "ffv1", 30, 30, TimeSpan.FromSeconds(60), false, 1800, 1);
        var data = new List<QualityStatistics>();
        foreach (var metric in QualityMetricDisplayOrder.All)
        for (int i = 0; i < 3; i++)
        {
            var video = source with { Id = i.ToString(), Path = $"比較動画{i + 1}.mp4", AverageBitrate = 2500000 + i * 500000 };
            double Value(int n)
            {
                var score = 94 + Math.Sin(n / 15d) - i - Math.Max(0, 25 - Math.Abs(n - 720) / 3d) / (i + 1);
                return metric switch { QualityMetric.Ssim => score / 100, QualityMetric.Vmaf => score, _ => score / 2 };
            }
            var frames = Enumerable.Range(0, 1800).Select(n => new QualityFrame(n, Value(n))).ToArray();
            data.Add(new(video, "検証", new(metric, frames.Average(f => f.Value), frames)));
        }
        var files = data.Take(3).Select(s => new VideoEntry(s.Video) { Group = s.Group }).ToArray();
        var window = new QualityStatisticsWindow(source, data.ToArray(), QualityMetric.Vmaf, files, ["0"]);
        var graph = window.Graph;
        if (automatic) window.ContentRendered += (_, _) =>
        {
            try
            {
                window.VerifySplitter();
                var grid = window.Table;
                if (grid.RowHeight != 26 || grid.ColumnHeaderHeight != 26 ||
                    ((TextBlock)grid.Columns[3].GetCellContent(grid.Items[0])).TextAlignment != TextAlignment.Right ||
                    ((TextBlock)grid.Columns[2].GetCellContent(grid.Items[0])).TextAlignment != TextAlignment.Center)
                    throw new InvalidDataException("行の高さ・数値とコーデックの配置が不正です。");
                if (grid.SelectionMode != DataGridSelectionMode.Extended)
                    throw new InvalidDataException("複数選択が無効です。");
                grid.SelectedItems.Add(grid.Items[1]);
                ClickRow(grid, grid.Items[1]);
                if (grid.SelectedItems.Count != 1 || grid.SelectedItem != grid.Items[0])
                    throw new InvalidDataException("複数選択からの個別解除に失敗しました。");
                graph.ShowAll.IsChecked = true;
                graph.Smooth.IsChecked = true;
                window.UpdateLayout();
                var curves = graph.Plot.Children.OfType<System.Windows.Shapes.Path>().ToArray();
                var areas = graph.Bands.Children.OfType<System.Windows.Shapes.Rectangle>().ToArray();
                var colors = curves.Skip(1).ToDictionary(c => c.ToolTip, c => c.Stroke);
                if (curves[0].StrokeThickness != 1 || curves[1].StrokeThickness != 2 || curves[^1].StrokeThickness != 2.5)
                    throw new InvalidDataException("移動平均線の太さが不正です。");
                if (curves.Length != 4 || curves[0].Opacity != 0.18 || !Equals(curves[0].ToolTip, window.Selected!.Stats!.Name) ||
                    curves.Skip(1).Take(2).Any(c => c.Opacity != 0.28) ||
                    !graph.Plot.Children.OfType<System.Windows.Controls.TextBlock>().Where(l => Equals(l.Tag, "下位ライン"))
                        .Select(l => l.Text).Order().SequenceEqual(new[] { "下位1%", "下位5%" }.Order()) ||
                    graph.Chart.Children.IndexOf(graph.Bands) >= graph.Chart.Children.IndexOf(graph.Plot) ||
                    curves.Last().Opacity != 1 || areas.Length != 2 || areas[0].Height >= areas[1].Height ||
                    graph.First.Text != "1" || graph.Second.Text != "5")
                    throw new InvalidDataException("全件・移動平均・下位背景の検証に失敗しました。");
                graph.First.Text = "0";
                if (graph.Bands.Children.OfType<System.Windows.Shapes.Rectangle>().Count() != 1)
                    throw new InvalidDataException("下位範囲の入力検証に失敗しました。");
                graph.First.Text = "1";
                window.SortRows(grid.Columns[6]);
                string[] Order() => window.Table.Items.Cast<Row>().Select(r => r.File.Descriptor.Id).ToArray();
                var initialOrder = Order();
                graph.First.Text = "25";
                graph.Second.SelectedItem = 30;
                if (!graph.FirstValue.Text.Contains($"{window.Selected!.Stats!.Percentile(25):F2}") ||
                    !graph.SecondValue.Text.Contains($"{window.Selected.Stats!.Percentile(30):F2}"))
                    throw new InvalidDataException("下位ラインの変更に失敗しました。");
                if (!window.Csv().Contains(",下位25%点,下位30%点,"))
                    throw new InvalidDataException("下位点のCSV連動に失敗しました。");
                var rows = window.Table.Items.Cast<Row>().ToArray();
                if (!Equals(window.Table.Columns[6].Header, "下位25%点") || !Equals(window.Table.Columns[7].Header, "下位30%点") ||
                    rows.Any(r => r.FirstPoint != r.Stats!.Percentile(25) || r.SecondPoint != r.Stats!.Percentile(30)) ||
                    !Order().SequenceEqual(initialOrder) || rows.All(r => r.Colors[nameof(Row.FirstPoint)] == null))
                    throw new InvalidDataException("下位点の列・並べ替え・順位の連動に失敗しました。");
                window.SortRows(grid.Columns[0]);
                graph.First.Text = "1";
                graph.Second.SelectedItem = 5;
                window.UpdateLayout();
                var plot = QualityGraphPanel.PlotArea(graph.Plot);
                graph.VerifyGuideDrag();
                graph.MoveCursor(plot.Left + plot.Width * 0.4);
                window.UpdateLayout();
                if (graph.Plot.Children.OfType<System.Windows.Shapes.Line>().Count(l => Equals(l.Tag, "グリッド")) != 12 ||
                    graph.Values.Children.Count != 1 || graph.TimeLabel.Text != "24秒" ||
                    !((System.Windows.Controls.TextBlock)graph.Values.Children[0]).Text.Contains("比較動画1.mp4") ||
                    !((System.Windows.Controls.TextBlock)graph.Values.Children[0]).Text.StartsWith(window.Selected!.Stats!.Minimum!.Value.ToString("F4")))
                    throw new InvalidDataException("目盛り・時刻・ファイル名・評価値の検証に失敗しました。");
                graph.MoveCursor(plot.Right + 10);
                if (graph.CursorLine.X1 != plot.Right || ((System.Windows.Controls.TextBlock)graph.Values.Children[0]).Text.StartsWith("--"))
                    throw new InvalidDataException("末尾の評価値の検証に失敗しました。");
                graph.MoveCursor(plot.Left + plot.Width * 0.4);
                window.UpdateLayout();
                var ranks = Enumerable.Range(0, 7).Select(n => new Row(files[0], data[0], n, null, null)).ToArray();
                RankRows(ranks, QualityMetric.Vmaf);
                if (ranks[3].Colors["Below"] != null || ranks.Any(r => r.Colors["Overall"] != null) ||
                    !ranks.Select(r => Math.Round(r.Colors["Below"]?.Opacity ?? 0, 2)).SequenceEqual(new[] { .45, .30, .15, 0, .15, .30, .45 }))
                    throw new InvalidDataException("順位の濃淡・同順位の検証に失敗しました。");
                var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,
                    (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                image.Render((System.Windows.Media.Visual)window.Content);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/statistics"));
                Directory.CreateDirectory(directory);
                using (var file = File.Create(Path.Combine(directory, "statistics.png"))) encoder.Save(file);
                var beforeZoom = window.Csv();
                graph.VerifyZoom(directory);
                if (window.Csv() != beforeZoom) throw new InvalidDataException("拡大操作でCSVが変化しました。");
                var tip = new ToolTip { Content = window.Explain(window.Table.Columns[4]), PlacementTarget = window.Table };
                tip.IsOpen = true;
                tip.UpdateLayout();
                if (tip.Background != window.FindResource("PanelBrush") || tip.Foreground != window.FindResource("TextBrush"))
                    throw new InvalidDataException("ツールチップがテーマ配色と一致しません。");
                var capture = new RenderTargetBitmap((int)Math.Ceiling(tip.ActualWidth), (int)Math.Ceiling(tip.ActualHeight),
                    96, 96, PixelFormats.Pbgra32);
                capture.Render(tip);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(capture));
                using (var file = File.Create(Path.Combine(directory, $"tooltip-{DisplayStyleSettings.ActivePalette}.png"))) png.Save(file);
                tip.IsOpen = false;
                grid.SelectedItems.Add(grid.Items[1]);
                window.Threshold.Text = "86";
                if (grid.SelectedItems.Count != 2 || !ReferenceEquals(window.Selected, grid.Items[1]) ||
                    graph.Values.Children.Count != 2 || graph.Values.Children.OfType<TextBlock>().Any(l => !l.Text.Contains(".mp4") || l.Text.Contains("比較動画3.mp4")) ||
                    graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count(p => p.Opacity == 1) != 2 ||
                    graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count(p => p.Opacity == 0.18) != 2)
                    throw new InvalidDataException("複数選択と時刻表示の連動に失敗しました。");
                window.UpdateLayout();
                var multi = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                multi.Render((Visual)window.Content);
                var multiEncoder = new PngBitmapEncoder();
                multiEncoder.Frames.Add(BitmapFrame.Create(multi));
                using (var file = File.Create(Path.Combine(directory, "statistics-multi.png"))) multiEncoder.Save(file);
                if (graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Any(c => !Equals(colors[c.ToolTip], c.Stroke)))
                    throw new InvalidDataException("選択変更で動画の色が変わりました。");
                grid.Columns[2].DisplayIndex = 1;
                grid.Columns[2].Width = new DataGridLength(110);
                graph.ShowAll.IsChecked = false;
                if (!graph.Values.Children.OfType<TextBlock>().All(l => l.Text.Contains(".mp4")))
                    throw new InvalidDataException("選択表示のファイル名がありません。");
                window.Metric.SelectedIndex = 1;
                window.UpdateLayout();
                if (grid.Columns[2].DisplayIndex != 1 || grid.Columns[2].Width.Value != 110)
                    throw new InvalidDataException("指標変更で列の位置・幅が変化しました。");
                if (grid.SelectedItems.Count != 2 || graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count() != 4)
                    throw new InvalidDataException("指標変更後の複数選択に失敗しました。");
                var blank = (UIElement)grid.InputHitTest(new Point(20, grid.ActualHeight - 24));
                blank.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                    Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
                if (grid.SelectedItems.Count != 0 || graph.Values.Children.Count != 0 || graph.TimeLabel.Text != "24秒" ||
                    graph.ResultsScroll.Visibility != Visibility.Collapsed || graph.ShowAll.IsChecked != false || !graph.ShowAll.IsEnabled)
                    throw new InvalidDataException("一覧の空白クリックで全件表示に戻りませんでした。");
                var toggle = (System.Windows.Automation.Provider.IToggleProvider)
                    new System.Windows.Automation.Peers.CheckBoxAutomationPeer(graph.ShowAll);
                toggle.Toggle();
                if (graph.ShowAll.IsChecked != true || graph.Values.Children.Count != 0 || graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count() != 3)
                    throw new InvalidDataException("未選択時に全グラフ表示をオンにできません。");
                grid.SelectedIndex = 0;
                if (graph.ShowAll.IsChecked != true || graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count(p => p.Opacity == 0.28) != 2)
                    throw new InvalidDataException("未選択時に設定した全グラフ表示が選択後に反映されません。");
                window.SortRows(grid.Columns[0]);
                var descending = Order();
                var selected = window.Selected!.File.Descriptor.Id;
                window.Metric.SelectedIndex = 2;
                window.UpdateLayout();
                if (!Order().SequenceEqual(descending) || window.Selected?.File.Descriptor.Id != selected)
                    throw new InvalidDataException("指標切り替え後の順序・選択の維持に失敗しました。");
                ClickRow(window.Table, window.Selected!);
                if (window.Table.SelectedItems.Count != 0)
                    throw new InvalidDataException("選択行の再クリックによる解除に失敗しました。");
                window.Threshold.Text = "86";
                window.Metric.SelectedIndex = 1;
                curves = graph.Plot.Children.OfType<System.Windows.Shapes.Path>().ToArray();
                if (!Order().SequenceEqual(descending) || window.Selected != null || window.Jump.IsEnabled || graph.ShowAll.IsChecked != true ||
                    curves.Length != 3 || curves.Any(c => c.Opacity != 1) || graph.Bands.Children.Count != 0)
                    throw new InvalidDataException("選択解除後の全件表示に失敗しました。");
                toggle.Toggle();
                if (graph.ShowAll.IsChecked != false || !graph.ShowAll.IsEnabled ||
                    graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count() != 3)
                    throw new InvalidDataException("未選択時に全グラフ表示をオフにしても全件表示が必要です。");
                window.Table.SelectedIndex = 1;
                if (graph.ShowAll.IsChecked != false || graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count() != 2)
                    throw new InvalidDataException("再選択後の表示に失敗しました。");
                graph.ShowAll.IsChecked = true;
                graph.Smooth.IsChecked = false;
                if (graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Any(c => c.StrokeThickness != 1) ||
                    graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count(c => c.Opacity == 0.28) != 2)
                    throw new InvalidDataException("選択外の元データの濃淡が不正です。");
                graph.Smooth.IsChecked = true;
                for (int i = 0; i < 4; i++)
                {
                    window.Metric.SelectedIndex = i;
                    window.UpdateLayout();
                    const string aggregate = "平均値";
                    string[] headers = ["ファイル名", "グループ", "コーデック", "kbps", aggregate, "中央値",
                        "下位1%点", "下位5%点", "最低値", "最高値", "標準偏差", "基準割れ", "基準割れ％", "基準割れ秒"];
                    if (window.Table.Columns.Skip(3).Any(c => !window.Explain(c)!.Contains("良い方向") || c.HeaderStyle == null))
                        throw new InvalidDataException("統計列の説明がありません。");
                    if (!window.Table.Columns.Select(c => c.Header as string).SequenceEqual(headers) ||
                        window.Table.Columns[2].SortMemberPath != "File.Descriptor.Codec")
                        throw new InvalidDataException("統計一覧の列名・順序・コーデックの検証に失敗しました。");
                    if (window.Table.Items.Count != 3 || graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count() != 4 || !window.Jump.IsEnabled)
                        throw new InvalidDataException("統計一覧・グラフ・最低値位置の検証に失敗しました。");
                    window.Threshold.SelectedIndex = 1;
                    if (window.thresholds[window.Current] != double.Parse(window.Threshold.Text))
                        throw new InvalidDataException("基準値の候補選択に失敗しました。");
                    window.Threshold.Text = "不正";
                    if (window.Save.IsEnabled || window.Jump.IsEnabled) throw new InvalidDataException("入力検証に失敗しました。");
                    window.Threshold.Text = "100";
                    if (!Order().SequenceEqual(descending) || window.Selected?.File.Descriptor.Id != descending[1])
                        throw new InvalidDataException("基準値の再入力後の順序・選択の維持に失敗しました。");
                    window.Threshold.Text = "101";
                    if (window.Selected?.Below != 1800 || !window.Csv().Split('\n')[1].Contains("比較動画3.mp4"))
                        throw new InvalidDataException("基準値・並べ替え・CSVの検証に失敗しました。");
                }
                grid.SelectedItems.Add(grid.Items[0]);
                VerifyEscape(grid);
                if (graph.Values.Children.Count != 0) throw new InvalidDataException("Esc後の時刻のみの表示に失敗しました。");
                var mixed = new QualityStatisticsWindow(source, [data[0]], QualityMetric.Vmaf, files, ["0"]);
                mixed.Table.SelectedIndex = 1;
                if (mixed.Table.Items.Count != 3 || mixed.Selected?.Stats != null || mixed.Jump.IsEnabled ||
                    mixed.Csv().Contains("比較動画2.mp4"))
                    throw new InvalidDataException("未評価ファイルの扱いが不正です。");
                mixed.SortRows(mixed.Table.Columns[0]);
                mixed.SortRows(mixed.Table.Columns[0]);
                for (int i = 0; i < 2; i++)
                {
                    mixed.SortRows(mixed.Table.Columns[4]);
                    if (!mixed.Table.Items.Cast<Row>().Select(r => r.File).SequenceEqual(files))
                        throw new InvalidDataException("未評価行が登録順で末尾に並びません。");
                }
                mixed.Close();
                var multiple = new QualityStatisticsWindow(source, data.ToArray(), QualityMetric.Vmaf, files.Reverse().ToArray(), ["2", "0"]);
                if (multiple.Table.SelectedItems.Count != 2 || multiple.Selected?.File != files[0])
                    throw new InvalidDataException("初期選択を引き継げません。");
                multiple.SortRows(multiple.Table.Columns[1]);
                if (!multiple.Table.Items.Cast<Row>().Select(r => r.File).SequenceEqual(files))
                    throw new InvalidDataException("同値の登録順が不正です。");
                multiple.Close();
                var empty = new QualityStatisticsWindow(source, [], QualityMetric.Xpsnr, files, []);
                if (empty.Table.Items.Count != 3 || empty.Save.IsEnabled || empty.Jump.IsEnabled)
                    throw new InvalidDataException("全件未評価時の一覧が不正です。");
                empty.Close();
                Console.WriteLine("詳細統計の専用画面：4指標、グラフ、基準値、並べ替え、CSV合格");
                Application.Current.Shutdown(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
        };
        return window;
    }
}
