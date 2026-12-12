using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VideoQualityAnalyzer.App;

// 主画面には接続せず、10系列を同じ条件で見比べるための専用画面。
internal sealed class FrameGraphSmoothingTestWindow : Window
{
    private readonly CheckBox showAverage = new() { Content = "移動平均線", Margin = new Thickness(6),
        VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox showAllGraphs = new() { Content = "常にすべてのグラフを表示",
        Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox selectedVideo = new() { Width = 150, Margin = new Thickness(6) };
    private readonly FrameGraphSmoothingPlot plot = new();

    public FrameGraphSmoothingTestWindow(bool automatic)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "フレームグラフ平滑化・10本比較テスト";
        Width = 1500; Height = 850; MinWidth = 980; MinHeight = 580;

        var root = new DockPanel { Margin = new Thickness(12) };
        Content = root;
        var heading = new TextBlock { Text = "フレームグラフの表示比較（模擬SSIM・10本・約30 fps・60秒）",
            Style = (Style)FindResource("UiTitleStyle"), Margin = new Thickness(4, 2, 4, 8) };
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        toolbar.Children.Add(showAverage);
        toolbar.Children.Add(showAllGraphs);
        toolbar.Children.Add(new TextBlock { Text = "選択動画", VerticalAlignment = VerticalAlignment.Center });
        selectedVideo.Items.Add("すべて表示");
        for (var index = 0; index < 10; index++) selectedVideo.Items.Add($"比較動画 {index + 1:00}");
        toolbar.Children.Add(selectedVideo);
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        var note = new TextBlock { Text = "動画を選ぶとその線だけを表示します。『常にすべて』をオンにすると他の9本も薄く表示します。移動平均をオンにした場合、選択動画の元データを薄く重ねます。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 10),
            Foreground = (Brush)FindResource("UiMutedBrush") };
        DockPanel.SetDock(note, Dock.Top); root.Children.Add(note);
        var legend = new WrapPanel { Margin = new Thickness(8, 4, 8, 4) };
        var palette = GraphPalette.Screen;
        for (var index = 0; index < 10; index++)
        {
            var swatch = new System.Windows.Shapes.Rectangle { Width = 14, Height = 4,
                Fill = palette.Series[index % palette.Series.Length], Margin = new Thickness(8, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center };
            legend.Children.Add(swatch);
            legend.Children.Add(new TextBlock { Text = $"動画{index + 1:00}",
                Foreground = palette.Text, VerticalAlignment = VerticalAlignment.Center });
        }
        DockPanel.SetDock(legend, Dock.Bottom); root.Children.Add(legend);
        root.Children.Add(plot);
        showAverage.Checked += (_, _) => plot.ShowAverage = true;
        showAverage.Unchecked += (_, _) => plot.ShowAverage = false;
        showAllGraphs.Checked += (_, _) => plot.ShowAllGraphs = true;
        showAllGraphs.Unchecked += (_, _) => plot.ShowAllGraphs = false;
        selectedVideo.SelectionChanged += (_, _) => plot.SelectedIndex = selectedVideo.SelectedIndex - 1;
        selectedVideo.SelectedIndex = 0;

        if (automatic) Loaded += (_, _) => Dispatcher.BeginInvoke(VerifyAndCapture,
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void VerifyAndCapture()
    {
        try
        {
            plot.VerifyData();
            VerifyProductionAverage();
            var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../../measurement-results/frame-graph-smoothing/independent"));
            Directory.CreateDirectory(output);
            for (var selection = 0; selection < 2; selection++)
            {
                selectedVideo.SelectedIndex = selection == 0 ? 0 : 8;
                for (var mode = 0; mode < 4; mode++)
                {
                    showAverage.IsChecked = (mode & 1) != 0;
                    showAllGraphs.IsChecked = (mode & 2) != 0;
                    UpdateLayout();
                    plot.VerifyMode();
                    var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(this);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(Path.Combine(output, $"{(selection == 0 ? "all" : "selected")}-mode-{mode + 1:00}.png"));
                    encoder.Save(stream);
                }
            }
            Console.WriteLine($"フレームグラフ平滑化：10本・選択2状態×独立チェック4状態の描画と31フレーム平均を確認。画像保存先: {output}");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }

    private static void VerifyProductionAverage()
    {
        var frames = Enumerable.Range(0, 40).Select(index => new VideoQualityAnalyzer.Media.QualityFrame(index,
            index == 15 ? 1 : 0)).ToArray();
        var averaged = FrameGraphSmoothing.Average(frames, 30);
        if (averaged.Length != frames.Length || Math.Abs(averaged[15].Value - 1d / 31) > 1e-12 ||
            averaged[31].Value != 0 || frames[15].Value != 1)
            throw new InvalidOperationException("本体用の31フレーム移動平均が正しくありません。");
        var slower = FrameGraphSmoothing.Average(frames, 24);
        if (Math.Abs(slower[15].Value - 1d / 25) > 1e-12)
            throw new InvalidOperationException("評価fpsに応じた移動平均の窓幅が正しくありません。");
        var partial = new[] { new VideoQualityAnalyzer.Media.QualityFrame(0, .8),
            new VideoQualityAnalyzer.Media.QualityFrame(1, 1),
            new VideoQualityAnalyzer.Media.QualityFrame(10, .2),
            new VideoQualityAnalyzer.Media.QualityFrame(11, .4) };
        var segments = FrameGraphSmoothing.Average(partial, 2);
        if (Math.Abs(segments[1].Value - .9) > 1e-12 ||
            Math.Abs(segments[2].Value - .3) > 1e-12)
            throw new InvalidOperationException("部分評価の区間をまたいで平均しています。");
    }
}

internal sealed class FrameGraphSmoothingPlot : FrameworkElement
{
    private const int FrameCount = 1800;
    private const int WindowRadius = 15;
    private readonly double[][] original = Enumerable.Range(0, 10).Select(CreateSeries).ToArray();
    private readonly double[][] average;
    private bool showAverage;
    private bool showAllGraphs;
    private int selectedIndex = -1;

    public FrameGraphSmoothingPlot()
    {
        average = original.Select(values => MovingAverage(values, WindowRadius)).ToArray();
        ClipToBounds = true;
    }

    public bool ShowAverage { get => showAverage; set { showAverage = value; InvalidateVisual(); } }
    public bool ShowAllGraphs { get => showAllGraphs; set { showAllGraphs = value; InvalidateVisual(); } }
    public int SelectedIndex { get => selectedIndex; set { selectedIndex = value; InvalidateVisual(); } }

    private static double[] CreateSeries(int series)
    {
        var random = new Random(741 + series * 101);
        return Enumerable.Range(0, FrameCount).Select(frame =>
        {
            var time = frame / 30d;
            var baseValue = .89 + series * .005 + .013 * Math.Sin(time / 5 + series * .43);
            var fluctuation = .012 * Math.Sin(frame * (.89 + series * .06)) + (random.NextDouble() - .5) * .014;
            var dip = Math.Abs(time - (12 + series * 2.8)) < .18 ? -.065 : 0;
            return Math.Clamp(baseValue + fluctuation + dip, .78, .99);
        }).ToArray();
    }

    internal static double[] MovingAverage(double[] values, int radius)
    {
        if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
        var prefix = new double[values.Length + 1];
        for (var index = 0; index < values.Length; index++) prefix[index + 1] = prefix[index] + values[index];
        return Enumerable.Range(0, values.Length).Select(index =>
        {
            var first = Math.Max(0, index - radius);
            var last = Math.Min(values.Length, index + radius + 1);
            return (prefix[last] - prefix[first]) / (last - first);
        }).ToArray();
    }

    private (bool Raw, bool Mean) Layers(int series)
    {
        var visible = SelectedIndex < 0 || series == SelectedIndex || ShowAllGraphs;
        return ShowAverage ? (visible && series == SelectedIndex, visible)
            : (visible, false);
    }

    private byte LineAlpha(int series, bool raw) => SelectedIndex < 0
        ? (raw && ShowAverage ? (byte)45 : (byte)220)
        : series == SelectedIndex
            ? (raw && ShowAverage ? (byte)45 : (byte)230)
            : (byte)65;

    internal void VerifyData()
    {
        if (original.Length != 10 || original.Any(values => values.Length != FrameCount) ||
            average[0].Length != FrameCount ||
            Math.Abs(average[0][0] - original[0].Take(16).Average()) > 1e-10 ||
            Math.Abs(average[0][100] - original[0].Skip(85).Take(31).Average()) > 1e-10 ||
            Math.Abs(average[0][^1] - original[0].TakeLast(16).Average()) > 1e-10)
            throw new InvalidOperationException("模擬データまたは移動平均の計算が正しくありません。");
    }

    internal void VerifyMode()
    {
        var layers = Enumerable.Range(0, 10).Select(Layers).ToArray();
        var raw = layers.Count(layer => layer.Raw);
        var mean = layers.Count(layer => layer.Mean);
        var visibleCount = SelectedIndex < 0 || ShowAllGraphs ? 10 : 1;
        var expectedRaw = ShowAverage ? (SelectedIndex < 0 ? 0 : 1) : visibleCount;
        var expectedMean = ShowAverage ? visibleCount : 0;
        if (raw != expectedRaw || mean != expectedMean ||
            (SelectedIndex >= 0 &&
                (LineAlpha(SelectedIndex, !ShowAverage) <= LineAlpha((SelectedIndex + 1) % 10, !ShowAverage) ||
                 (ShowAverage && (!layers[SelectedIndex].Raw || !layers[SelectedIndex].Mean ||
                     layers.Where((_, index) => index != SelectedIndex).Any(layer => layer.Raw))) ||
                 (!ShowAllGraphs && layers.Where((_, index) => index != SelectedIndex)
                     .Any(layer => layer.Raw || layer.Mean)))) ||
            ActualWidth < 100 || ActualHeight < 100)
            throw new InvalidOperationException("チェック状態の系列数または配置が正しくありません。");
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        var palette = GraphPalette.Screen;
        var plot = new Rect(70, 24, Math.Max(1, ActualWidth - 95), Math.Max(1, ActualHeight - 72));
        drawing.DrawRectangle(palette.Plot, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Label(string label) => new(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface((FontFamily)FindResource("UiFontFamily"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            12, palette.Text, pixelsPerDip);
        for (var tick = 0; tick <= 6; tick++)
        {
            var x = plot.Left + plot.Width * tick / 6;
            drawing.DrawLine(new Pen(palette.Grid, 1), new Point(x, plot.Top), new Point(x, plot.Bottom));
            drawing.DrawText(Label($"{tick * 10}秒"), new Point(x - 12, plot.Bottom + 6));
            var y = plot.Bottom - plot.Height * tick / 6;
            drawing.DrawLine(new Pen(palette.Grid, 1), new Point(plot.Left, y), new Point(plot.Right, y));
            drawing.DrawText(Label((.78 + tick * .035).ToString("0.000")), new Point(8, y - 8));
        }
        drawing.PushClip(new RectangleGeometry(plot));
        for (var series = 0; series < 10; series++)
        {
            var layers = Layers(series);
            var color = ((SolidColorBrush)palette.Series[series % palette.Series.Length]).Color;
            if (layers.Raw) DrawLine(original[series], Color.FromArgb(LineAlpha(series, true),
                color.R, color.G, color.B), 1);
            if (layers.Mean) DrawLine(average[series], Color.FromArgb(LineAlpha(series, false), color.R, color.G, color.B),
                series == SelectedIndex ? 3 : 2.5);
        }
        drawing.Pop();

        void DrawLine(double[] values, Color color, double thickness)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                for (var frame = 0; frame < values.Length; frame++)
                {
                    var point = new Point(plot.Left + plot.Width * frame / (FrameCount - 1),
                        plot.Bottom - plot.Height * (values[frame] - .78) / .21);
                    if (frame == 0) context.BeginFigure(point, false, false);
                    else context.LineTo(point, true, false);
                }
            }
            geometry.Freeze();
            drawing.DrawGeometry(null, new Pen(new SolidColorBrush(color), thickness), geometry);
        }
    }
}
