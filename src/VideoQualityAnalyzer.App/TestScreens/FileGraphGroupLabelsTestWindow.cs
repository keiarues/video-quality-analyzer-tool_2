using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace VideoQualityAnalyzer.App;

// グループ端点名と評価値の配置を本体へ組み込む前に確認する専用画面。
internal sealed class FileGraphGroupLabelsTestWindow : Window
{
    private readonly Canvas graph = new() { Background = Brushes.White };
    private readonly Point[] points =
    [
        new(115, 335), new(260, 260), new(400, 215), new(145, 235), new(315, 165),
        new(510, 120), new(180, 115), new(390, 340), new(560, 280), new(680, 205),
        new(610, 365), new(705, 330)
    ];
    private readonly string[] groups = ["AV1", "AV1", "AV1", "H.265", "H.265", "H.265", "H.264", "H.264", "H.264", "H.264", "", ""];

    public FileGraphGroupLabelsTestWindow(bool automatic)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "ファイルグラフ・グループ名配置テスト";
        Width = 900; Height = 570; MinWidth = 850; MinHeight = 530;
        var root = new DockPanel { Margin = new Thickness(12) };
        Content = root;
        var heading = new TextBlock { Text = "12本の動画・3グループ＋未設定：接続線と点の数値を確認",
            Style = (Style)FindResource("UiTitleStyle"), Margin = new Thickness(4, 2, 4, 8) };
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);
        var note = new TextBlock { Text = "グループ未設定の2本も線で結びます。点の数値は評価値（小数2桁） / kbpsです。",
            Margin = new Thickness(4, 0, 4, 8) };
        DockPanel.SetDock(note, Dock.Top); root.Children.Add(note);
        root.Children.Add(graph);
        Loaded += (_, _) =>
        {
            Draw();
            if (automatic) Dispatcher.BeginInvoke(() =>
            {
                try { Verify(); Capture(); Console.WriteLine("ファイルグラフ：12点・3グループと未設定の接続、数値表記を確認。");
                    Application.Current.Shutdown(0); }
                catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        };
    }

    private FileGraphLabelLayoutResult? layout;

    private void Draw()
    {
        graph.Children.Clear();
        var plot = new Rect(35, 25, 730, 390);
        var ends = groups.Select((group, index) => (group, index))
            .Where(item => FileGraphGroup.From(item.group).HasName).GroupBy(item => item.group)
            .SelectMany(group => group.First().index == group.Last().index
                ? new[] { group.First().index } : new[] { group.First().index, group.Last().index }).ToArray();
        var names = ends.Select(index => new FileGraphLabel(points[index], new Size(58, 20))).ToArray();
        var values = points.Select(point => new FileGraphLabel(point, new Size(104, 17))).ToArray();
        layout = FileGraphLabelLayout.Arrange(plot, points, names, values);
        var background = new Rectangle { Width = plot.Width, Height = plot.Height, Fill = Brushes.White,
            Stroke = Brushes.LightGray };
        Canvas.SetLeft(background, plot.Left); Canvas.SetTop(background, plot.Top); graph.Children.Add(background);
        foreach (var group in groups.Distinct())
        {
            var indices = Enumerable.Range(0, groups.Length).Where(index => groups[index] == group).ToArray();
            for (var index = 1; index < indices.Length; index++)
                graph.Children.Add(new Line { X1 = points[indices[index - 1]].X, Y1 = points[indices[index - 1]].Y,
                    X2 = points[indices[index]].X, Y2 = points[indices[index]].Y,
                    Stroke = Brushes.Gray, StrokeThickness = 1,
                    Tag = FileGraphGroup.From(group).HasName ? null : "未設定グループ接続" });
        }
        for (var index = 0; index < points.Length; index++)
        {
            var point = new Ellipse { Width = 12, Height = 12, Fill = Brushes.RoyalBlue };
            Canvas.SetLeft(point, points[index].X - 6); Canvas.SetTop(point, points[index].Y - 6);
            graph.Children.Add(point);
            if (!layout.Values[index].IsEmpty)
                AddLabel(FileGraphText.PointValue(0.91 + index * 0.006, 800 + index * 300),
                    layout.Values[index], Brushes.DimGray);
        }
        for (var index = 0; index < ends.Length; index++)
            AddLabel(groups[ends[index]], layout.GroupNames[index], Brushes.DarkBlue);
    }

    private void AddLabel(string value, Rect bounds, Brush color)
    {
        var text = new TextBlock { Text = value, FontSize = 11, Foreground = color, Background = Brushes.White };
        Canvas.SetLeft(text, bounds.Left); Canvas.SetTop(text, bounds.Top); graph.Children.Add(text);
    }

    private void Verify()
    {
        if (layout is null || layout.GroupNames.Count != 6 || layout.Values.Count != 12)
            throw new InvalidOperationException("端点名または評価値の件数が異なります。");
        var pointValue = FileGraphText.PointValue(0.9139, 1200);
        if (graph.Children.OfType<Line>().Count(line => Equals(line.Tag, "未設定グループ接続")) != 1 ||
            FileGraphGroup.From(null) != FileGraphGroup.From(" ") ||
            !pointValue.StartsWith("0.91 / ") || pointValue.Contains("kbps"))
            throw new InvalidOperationException("未設定グループの接続または点の数値表記が不正です。");
        for (var index = 0; index < layout.GroupNames.Count; index++)
        {
            var name = layout.GroupNames[index];
            if (points.Any(point => name.IntersectsWith(new Rect(point.X - 8, point.Y - 8, 16, 16))))
                throw new InvalidOperationException("グループ名が点と重なりました。");
            if (layout.GroupNames.Skip(index + 1).Any(name.IntersectsWith))
                throw new InvalidOperationException("グループ名同士が重なりました。");
        }
        var compactPlot = new Rect(0, 0, 180, 90);
        var compact = FileGraphLabelLayout.Arrange(compactPlot, [new Point(90, 45)],
            [new FileGraphLabel(new Point(90, 45), new Size(140, 18))],
            [new FileGraphLabel(new Point(90, 45), new Size(175, 75))]);
        if (!compactPlot.Contains(compact.GroupNames[0]) || !compact.Values[0].IsEmpty)
            throw new InvalidOperationException("長いグループ名または密集時の評価値省略が不正です。");
    }

    private void Capture()
    {
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../measurement-results/file-graph-group-labels"));
        Directory.CreateDirectory(output);
        var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(this);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(output, "test-screen.png"));
        encoder.Save(stream);
    }
}
