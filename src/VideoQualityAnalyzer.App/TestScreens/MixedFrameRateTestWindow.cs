using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

// 異なるfpsの素材を通常画面から分離して検証する。表示用に縮小した左右画像を同一時刻で取得する。
public sealed class MixedFrameRateTestWindow : Window
{
    private const int FrameRate = 24;
    private const int SideWidth = 640;
    private const int HeightPixels = 480;
    private const int FrameBytes = SideWidth * 2 * HeightPixels * 4;
    private readonly string[] paths;
    private readonly string ffmpegPath;
    private readonly bool automatic;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / FrameRate) };
    private readonly WriteableBitmap bitmap = new(SideWidth * 2, HeightPixels, 96, 96, PixelFormats.Bgra32, null);
    private readonly TextBlock status = new();
    private readonly TextBlock qualityStatus = new() { Text = "品質指標: 未計算" };
    private readonly TextBox frameBox = new() { Width = 100, Text = "0" };
    private MixedRateReader? reader;
    private long frameNumber = -1;
    private bool busy;

    public MixedFrameRateTestWindow(bool automatic, string[] files)
    {
        if (files.Length != 2) throw new ArgumentException("24 fpsと29.97 fpsの動画を2本指定してください。");
        paths = files;
        ffmpegPath = FfmpegRgbReader.FindExecutable() ?? throw new FileNotFoundException("FFmpegが見つかりません。");
        this.automatic = automatic;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "異なるfpsの比較検証";
        Width = 1320;
        Height = 660;
        var root = new DockPanel { Margin = new Thickness(8) };
        Content = root;
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(controls, Dock.Top);
        root.Children.Add(controls);
        UiTheme.ApplyStandardSizing(frameBox);
        AddButton(controls, "再生", async () => { timer.Start(); await Task.CompletedTask; });
        AddButton(controls, "一時停止", async () => { timer.Stop(); await Task.CompletedTask; });
        AddButton(controls, "前の1コマ", async () => await StopAndShowAsync(() => Math.Max(0, frameNumber - 1), restart: true));
        AddButton(controls, "次の1コマ", async () => await StopAndShowAsync(() => frameNumber + 1));
        controls.Children.Add(frameBox);
        AddButton(controls, "指定位置へ", async () =>
        {
            if (long.TryParse(frameBox.Text, out var number)) await StopAndShowAsync(() => Math.Clamp(number, 0, 1439), restart: true);
        });
        AddButton(controls, "3秒の品質値を比較", async () => await RunQualityAsync());
        status.Text = "左: 24 fps / 右: 約29.97 fps / 共通時刻軸: 24 fps / 音声なし / 実提示fps: 未測定";
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        DockPanel.SetDock(qualityStatus, Dock.Bottom);
        root.Children.Add(qualityStatus);
        root.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
        timer.Tick += async (_, _) =>
        {
            if (busy) return;
            if (frameNumber >= 1439) { timer.Stop(); return; }
            await ShowFrameAsync(frameNumber + 1, fromPlayback: true);
        };
        Loaded += async (_, _) =>
        {
            try
            {
                await ShowFrameAsync(0, restart: true);
                if (automatic) await VerifyAsync();
            }
            catch (Exception error) { Fail(error); }
        };
        Closed += (_, _) => { timer.Stop(); reader?.Dispose(); };
    }

    private static void AddButton(Panel parent, string label, Func<Task> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 4, 0) };
        UiTheme.ApplyStandardSizing(button);
        button.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception error) { MessageBox.Show(error.Message, "検証エラー", MessageBoxButton.OK, MessageBoxImage.Error); }
        };
        parent.Children.Add(button);
    }

    private async Task ShowFrameAsync(long target, bool restart = false, bool fromPlayback = false)
    {
        if (busy || target < 0 || target > 1439) return;
        busy = true;
        try
        {
            if (restart || reader is null || target != frameNumber + 1)
            {
                reader?.Dispose();
                reader = new MixedRateReader(ffmpegPath, paths, target);
            }
            var pixels = await reader.ReadAsync();
            if (pixels is null) { timer.Stop(); return; }
            if (fromPlayback && !timer.IsEnabled)
            {
                reader.Dispose();
                reader = null;
                return;
            }
            bitmap.WritePixels(new Int32Rect(0, 0, SideWidth * 2, HeightPixels), pixels, SideWidth * 2 * 4, 0);
            frameNumber = target;
            frameBox.Text = target.ToString(CultureInfo.InvariantCulture);
            status.Text = $"左24 fps・右約29.97 fps / 共通フレーム {target} / 時刻 {target / (double)FrameRate:F3} 秒 / 左右表示用画素一致: {SameSides(pixels)} / 実提示fps: 未測定";
        }
        finally { busy = false; }
    }

    private async Task StopAndShowAsync(Func<long> target, bool restart = false)
    {
        timer.Stop();
        while (busy) await Task.Delay(10);
        await ShowFrameAsync(target(), restart);
    }

    private static bool SameSides(byte[] pixels)
    {
        var sideBytes = SideWidth * 4;
        var rowBytes = sideBytes * 2;
        for (var row = 0; row < HeightPixels; row++)
            if (!pixels.AsSpan(row * rowBytes, sideBytes).SequenceEqual(pixels.AsSpan(row * rowBytes + sideBytes, sideBytes))) return false;
        return true;
    }

    private async Task VerifyAsync()
    {
        var checks = new List<object>();
        foreach (var target in new long[] { 0, 1, 7, 359, 719, 1081, 1437 })
        {
            await ShowFrameAsync(target, restart: true);
            var pixels = reader?.LastPixels ?? throw new InvalidDataException("フレームを取得できません。");
            if (frameNumber != target || !SameSides(pixels)) throw new InvalidDataException($"{target}番の左右画像が一致しません。");
            checks.Add(new { Frame = target, MatchingPixels = true });
        }
        await ShowFrameAsync(719, restart: true);
        await ShowFrameAsync(720);
        if (frameNumber != 720 || !SameSides(reader!.LastPixels!)) throw new InvalidDataException("次の1コマが不正です。");
        await ShowFrameAsync(719, restart: true);
        if (frameNumber != 719 || !SameSides(reader!.LastPixels!)) throw new InvalidDataException("前の1コマが不正です。");
        timer.Start();
        await Task.Delay(350);
        timer.Stop();
        if (frameNumber <= 719) throw new InvalidDataException("再生でフレームが進みません。");
        var pausedFrame = frameNumber;
        await Task.Delay(150);
        if (frameNumber != pausedFrame) throw new InvalidDataException("一時停止後にフレームが進みました。");
        var quality = await RunQualityAsync();
        if (quality[0].FrameCount != 72 || quality[0].ExactSsimFrames != 72 || quality[0].FinitePsnrFrames != 0 ||
            quality[0].FinitePsnrMean is not null || !double.IsFinite(quality[0].VmafMean) ||
            quality[1].FrameCount != 90 || quality[1].ExactSsimFrames != 72 || quality[1].FinitePsnrFrames != 18 ||
            quality[1].FinitePsnrMean is null || quality[1].SsimMean >= 1 || !double.IsFinite(quality[1].VmafMean))
            throw new InvalidDataException("共通fpsごとの品質値が期待と異なります。");
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/frame-rate-feasibility"));
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "dedicated-screen.json"),
            JsonSerializer.Serialize(new { Checks = checks, NextFrame = true, PreviousFrame = true,
                PlaybackAdvanced = pausedFrame > 719, PauseHeld = true, Quality = quality, PresentedFps = "未測定" },
                new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(0);
    }

    private async Task<IReadOnlyList<MixedFrameRateQualityExperiment.GridResult>> RunQualityAsync()
    {
        qualityStatus.Text = "冒頭3秒の品質値を計算中...";
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/frame-rate-feasibility"));
        var result = await MixedFrameRateQualityExperiment.RunAsync(ffmpegPath, paths[0], paths[1], output);
        qualityStatus.Text = $"24 fps基準: SSIM {result[0].SsimMean:F6} / PSNR 全組無限大 / VMAF {result[0].VmafMean:F3}　　" +
            $"29.97 fps基準: SSIM {result[1].SsimMean:F6} / 有限PSNR {result[1].FinitePsnrFrames}/{result[1].FrameCount}組 / VMAF {result[1].VmafMean:F3}";
        return result;
    }

    private static void Fail(Exception error)
    {
        Console.Error.WriteLine(error);
        Application.Current.Shutdown(1);
    }

    private sealed class MixedRateReader : IDisposable
    {
        private readonly Process process;
        public byte[]? LastPixels { get; private set; }

        public MixedRateReader(string ffmpegPath, string[] paths, long firstFrame)
        {
            var start = firstFrame / (double)FrameRate;
            var anchor = Math.Max(0, Math.Floor(start) - 1);
            var end = 60d;
            var filter = $"[0:v]fps=24,trim=start={start.ToString("F9", CultureInfo.InvariantCulture)}:end={end.ToString("F9", CultureInfo.InvariantCulture)},scale={SideWidth}:{HeightPixels},format=bgra[a];" +
                $"[1:v]fps=24,trim=start={start.ToString("F9", CultureInfo.InvariantCulture)}:end={end.ToString("F9", CultureInfo.InvariantCulture)},scale={SideWidth}:{HeightPixels},format=bgra[b];[a][b]hstack=inputs=2[v]";
            var info = new ProcessStartInfo(ffmpegPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-copyts", "-ss", anchor.ToString("F9", CultureInfo.InvariantCulture), "-i", paths[0],
                "-ss", anchor.ToString("F9", CultureInfo.InvariantCulture), "-i", paths[1], "-filter_complex", filter,
                "-map", "[v]", "-an", "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1" }) info.ArgumentList.Add(argument);
            process = Process.Start(info) ?? throw new InvalidOperationException("FFmpegを起動できません。");
        }

        public async Task<byte[]?> ReadAsync()
        {
            var pixels = new byte[FrameBytes];
            var received = 0;
            while (received < pixels.Length)
            {
                var count = await process.StandardOutput.BaseStream.ReadAsync(pixels.AsMemory(received));
                if (count == 0)
                {
                    if (received == 0) return null;
                    throw new EndOfStreamException("フレームの途中でFFmpeg出力が終了しました。");
                }
                received += count;
            }
            LastPixels = pixels;
            return pixels;
        }

        public void Dispose()
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            process.Dispose();
        }
    }
}
