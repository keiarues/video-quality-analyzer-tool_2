using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal sealed class ResolutionEncodingTestWindow : Window
{
    private readonly ComboBox preset = new();
    private readonly TextBox width = new() { Width = 90 };
    private readonly TextBox height = new() { Width = 90 };
    private readonly TextBlock status = new() { Text = "未実行" };

    public ResolutionEncodingTestWindow(bool automatic)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "解像度エンコード専用テスト";
        Width = 700; Height = 230;
        var root = new StackPanel { Margin = new Thickness(16) };
        Content = root;
        root.Children.Add(new TextBlock { Text = "解像度変更の検証", Style = (Style)FindResource("UiTitleStyle") });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 8) };
        root.Children.Add(row);
        preset.Width = 340;
        preset.DisplayMemberPath = nameof(EncodingResolutionChoice.Display);
        preset.ItemsSource = EncodingResolutionCatalog.Choices;
        preset.SelectedItem = EncodingResolutionCatalog.Choices.First(choice => choice.Width == 640 && choice.Height == 360);
        preset.SelectionChanged += (_, _) =>
        {
            if (preset.SelectedItem is EncodingResolutionChoice choice && choice.Kind == EncodingResolutionKind.Preset)
            { width.Text = choice.Width!.Value.ToString(); height.Text = choice.Height!.Value.ToString(); }
        };
        foreach (Control control in new Control[] { preset, width, height }) UiTheme.ApplyStandardSizing(control);
        row.Children.Add(preset);
        row.Children.Add(new TextBlock { Text = "幅", Margin = new Thickness(8, 5, 4, 0) });
        row.Children.Add(width);
        row.Children.Add(new TextBlock { Text = "× 高さ", Margin = new Thickness(8, 5, 4, 0) });
        row.Children.Add(height);
        width.Text = "640"; height.Text = "360";
        var run = new Button { Content = "合成動画で検証", HorizontalAlignment = HorizontalAlignment.Left };
        UiTheme.ApplyStandardSizing(run);
        run.Click += async (_, _) => await VerifyAsync();
        root.Children.Add(run); root.Children.Add(status);
        if (automatic) Loaded += async (_, _) => await VerifyAsync();
    }

    private async Task VerifyAsync()
    {
        try
        {
            var ffmpeg = FfmpegSettings.ActivePath ?? throw new InvalidOperationException("FFmpegが見つかりません。");
            var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../../measurement-results/encoding-resolution-test"));
            Directory.CreateDirectory(folder);
            var input = Path.Combine(folder, "source.ts");
            var unchanged = Path.Combine(folder, "unchanged.mkv");
            var scaled = Path.Combine(folder, "scaled.mkv");
            var start = new ProcessStartInfo(ffmpeg)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var argument in new[] { "-hide_banner", "-v", "error", "-f", "lavfi", "-i",
                "testsrc2=size=64x64:rate=10", "-t", "1", "-vf", "setsar=4/3", "-c:v", "mpeg2video",
                "-f", "mpegts", "-y", input }) start.ArgumentList.Add(argument);
            using (var process = Process.Start(start)!)
            {
                var errors = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                if (process.ExitCode != 0) throw new InvalidDataException(await errors);
            }
            var service = new EncodingService(ffmpeg);
            var source = await service.ProbeAsync(input, CancellationToken.None);
            if (source.SampleAspectRatio != "4:3") throw new InvalidDataException("入力SARが4:3ではありません。");
            var request = new EncodingRequest(input, unchanged, "ffv1", EncodingDeinterlace.None,
                EncodingParity.Auto, null, VideoStreamIndex: source.StreamIndex, OverwriteExisting: true);
            var same = await service.EncodeAsync(request, null, CancellationToken.None);
            if (same.OutputInfo.Width != source.Width || same.OutputInfo.Height != source.Height ||
                same.OutputInfo.SampleAspectRatio != "4:3")
                throw new InvalidDataException("変更しない場合の解像度とSARが維持されませんでした。");
            var resized = await service.EncodeAsync(request with
            { EncodedOutput = scaled, OutputWidth = 640, OutputHeight = 360 }, null, CancellationToken.None);
            if (resized.OutputInfo.Width != 640 || resized.OutputInfo.Height != 360 ||
                resized.OutputInfo.SampleAspectRatio != "1:1")
                throw new InvalidDataException("変更後の解像度とSARが一致しませんでした。");
            status.Text = "変更なしと640×360・SAR 1:1の出力を確認しました。";
            Console.WriteLine(status.Text);
            if (Application.Current.MainWindow == this && Environment.GetCommandLineArgs().Contains("--auto"))
                Application.Current.Shutdown(0);
        }
        catch (Exception error)
        {
            status.Text = "検証失敗: " + error.Message;
            Console.Error.WriteLine(status.Text);
            if (Environment.GetCommandLineArgs().Contains("--auto")) Application.Current.Shutdown(1);
        }
    }
}
