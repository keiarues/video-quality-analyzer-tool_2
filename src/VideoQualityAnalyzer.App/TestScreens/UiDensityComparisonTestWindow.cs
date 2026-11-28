using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VideoQualityAnalyzer.App;

// 同じ内容を旧・現行・高密度案で並べ、文字と余白の影響を別々に確認する。
internal sealed class UiDensityComparisonTestWindow : Window
{
    private readonly DataGrid[] lists = new DataGrid[3];
    private readonly TextBlock[] bodyLabels = new TextBlock[3];

    public UiDensityComparisonTestWindow(bool automatic)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "UI密度の比較（開発用）";
        MinWidth = 1080;
        MinHeight = 650;
        Loaded += (_, _) =>
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Width = Math.Max(MinWidth, Math.Min(1740,
                Math.Min(SystemParameters.WorkArea.Width - 32, 1920 / dpi.DpiScaleX - 32)));
            Height = Math.Max(MinHeight, Math.Min(910,
                Math.Min(SystemParameters.WorkArea.Height - 32, 1080 / dpi.DpiScaleY - 32)));
        };

        var root = new DockPanel { Margin = new Thickness(12) };
        Content = root;
        var heading = new TextBlock { Text = "UIサイズ比較", FontSize = 20, FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        var systemSize = SystemFonts.MessageFontSize;
        var systemFont = SystemFonts.MessageFontFamily.Source;
        var explanation = new TextBlock
        {
            Text = $"このPCのWindowsメッセージ用文字: {systemFont} {systemSize:0.#}  |  3列とも同じ内容を表示。右列は試案で、通常画面には未適用。",
            FontSize = 12, Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap
        };
        DockPanel.SetDock(explanation, Dock.Top);
        root.Children.Add(explanation);

        var comparison = new Grid();
        for (var i = 0; i < 3; i++) comparison.ColumnDefinitions.Add(new ColumnDefinition());
        root.Children.Add(comparison);
        AddSample(comparison, 0, "変更前：本文14", 14, 32, 12, 8);
        AddSample(comparison, 1, "現行：本文12", 12, 32, 12, 8);
        AddSample(comparison, 2, "高密度案：本文12", 12, 26, 8, 4);

        if (automatic) Loaded += async (_, _) =>
        {
            // DataGridとTabControlの初回描画が完了してから画像化する。
            await System.Threading.Tasks.Task.Delay(800);
            Verify();
        };
    }

    private void AddSample(Grid parent, int index, string title, double fontSize, double rowHeight,
        double inset, double gap)
    {
        var outer = new Border
        {
            Margin = new Thickness(index == 0 ? 0 : 5, 0, index == 2 ? 0 : 5, 0),
            Padding = new Thickness(inset), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            BorderBrush = (Brush)FindResource("UiPanelBorderBrush"), Background = (Brush)FindResource("PanelBrush")
        };
        Grid.SetColumn(outer, index);
        parent.Children.Add(outer);
        var panel = new DockPanel();
        outer.Child = panel;

        var titleText = new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, gap) };
        DockPanel.SetDock(titleText, Dock.Top);
        panel.Children.Add(titleText);
        var dimensions = new TextBlock
        {
            Text = $"本文 {fontSize:0} / 一覧行 {rowHeight:0} / 内側余白 {inset:0} / 間隔 {gap:0}",
            FontSize = 12, Margin = new Thickness(0, 0, 0, gap),
            Foreground = (Brush)FindResource("UiMutedBrush")
        };
        DockPanel.SetDock(dimensions, Dock.Top);
        panel.Children.Add(dimensions);

        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, gap) };
        foreach (var label in new[] { "動画を追加", "動画を削除", "グループ設定" })
        {
            var button = new Button { Content = label, FontSize = fontSize,
                MinHeight = rowHeight, Padding = new Thickness(index == 2 ? 8 : 12, index == 2 ? 2 : 4, index == 2 ? 8 : 12, index == 2 ? 2 : 4),
                Margin = new Thickness(0, 0, gap, gap), BorderBrush = UiTheme.ControlBorder };
            buttons.Children.Add(button);
        }
        DockPanel.SetDock(buttons, Dock.Top);
        panel.Children.Add(buttons);

        bodyLabels[index] = new TextBlock { Text = "評価対象動画", FontSize = fontSize,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, gap) };
        DockPanel.SetDock(bodyLabels[index], Dock.Top);
        panel.Children.Add(bodyLabels[index]);
        var entries = new[]
        {
            new SampleVideo("比較動画_01_AV1_1080p.mkv", "AV1", "98.1234"),
            new SampleVideo("比較動画_02_HEVC_1080p.mkv", "H.265", "96.9876"),
            new SampleVideo("比較動画_03_AV1_1080p.mkv", "AV1", "95.2468"),
            new SampleVideo("比較動画_04_HEVC_1080p.mkv", "H.265", "94.1357"),
            new SampleVideo("比較動画_05_AV1_1080p.mkv", "AV1", "93.8642")
        };
        lists[index] = new DataGrid
        {
            ItemsSource = entries, AutoGenerateColumns = false, IsReadOnly = true,
            CanUserAddRows = false, RowHeight = rowHeight, ColumnHeaderHeight = rowHeight,
            RowHeaderWidth = 0, FontSize = fontSize, Height = rowHeight * 6 + 4,
            Background = (Brush)FindResource("UiListBackgroundBrush"),
            Margin = new Thickness(0, 0, 0, gap)
        };
        lists[index].Columns.Add(new DataGridTextColumn { Header = "ファイル名", Binding = new System.Windows.Data.Binding(nameof(SampleVideo.Name)), Width = 260 });
        lists[index].Columns.Add(new DataGridTextColumn { Header = "形式", Binding = new System.Windows.Data.Binding(nameof(SampleVideo.Codec)), Width = 70 });
        lists[index].Columns.Add(new DataGridTextColumn { Header = "VMAF", Binding = new System.Windows.Data.Binding(nameof(SampleVideo.Score)), Width = 75 });
        DockPanel.SetDock(lists[index], Dock.Top);
        panel.Children.Add(lists[index]);

        var tabs = new TabControl { FontSize = fontSize, Height = rowHeight + 144,
            Margin = new Thickness(0, 0, 0, gap) };
        var preview = new Grid { Background = Brushes.Black };
        preview.ColumnDefinitions.Add(new ColumnDefinition());
        preview.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var side in new[] { 0, 1 })
        {
            var caption = new TextBlock { Text = side == 0 ? "基準動画" : "比較動画", FontSize = fontSize,
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(caption, side);
            preview.Children.Add(caption);
        }
        tabs.Items.Add(new TabItem { Header = "2画面", Content = preview, MinHeight = rowHeight });
        tabs.Items.Add(new TabItem { Header = "差分表示", MinHeight = rowHeight });
        tabs.SelectedIndex = 0;
        DockPanel.SetDock(tabs, Dock.Top);
        panel.Children.Add(tabs);

        var playback = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, gap) };
        playback.Children.Add(new TextBlock { Text = "00:12 / 00:30", FontSize = fontSize,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, gap, 0) });
        foreach (var label in new[] { "■", "▶", "−1秒", "+1秒" })
            playback.Children.Add(new Button { Content = label, FontSize = fontSize, MinHeight = rowHeight,
                MinWidth = rowHeight, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, gap, 0),
                BorderBrush = UiTheme.ControlBorder });
        DockPanel.SetDock(playback, Dock.Top);
        panel.Children.Add(playback);

        var graph = new Border { BorderThickness = new Thickness(1), BorderBrush = (Brush)FindResource("UiPanelBorderBrush"),
            Background = (Brush)FindResource("UiListBackgroundBrush"), MinHeight = 90,
            Child = new TextBlock { Text = "品質グラフ  VMAF / SSIM / PSNR", FontSize = fontSize,
                Margin = new Thickness(gap), VerticalAlignment = VerticalAlignment.Top } };
        panel.Children.Add(graph);
    }

    private void Verify()
    {
        try
        {
            UpdateLayout();
            if (bodyLabels[0].FontSize != 14 || bodyLabels[1].FontSize != 12 || bodyLabels[2].FontSize != 12 ||
                lists[0].RowHeight != 32 || lists[1].RowHeight != 32 || lists[2].RowHeight != 26 ||
                lists.Any(list => list.Items.Count != 5 || list.ActualWidth < 200 ||
                    list.Columns[0].ActualWidth < 250))
                throw new InvalidOperationException("UI密度比較の配置が一致しません。");
            var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../../measurement-results/ui-density"));
            Directory.CreateDirectory(output);
            var dpi = VisualTreeHelper.GetDpi(this);
            var image = new RenderTargetBitmap((int)Math.Ceiling(ActualWidth * dpi.DpiScaleX),
                (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY,
                PixelFormats.Pbgra32);
            image.Render(this);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            var path = Path.Combine(output, "comparison.png");
            using (var stream = File.Create(path)) encoder.Save(stream);
            Console.WriteLine($"UI密度比較画面: 3列の配置が合格。画像: {path}");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }

    private sealed record SampleVideo(string Name, string Codec, string Score);
}
