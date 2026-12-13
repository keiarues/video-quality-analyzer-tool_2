using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

// 異解像度・異fpsのワイプとヒートマップを、通常画面に接続する前に検証する。
public sealed class MixedComparisonTestWindow : Window
{
    private readonly bool automatic;
    private readonly bool longVerification;
    private readonly string[] paths;
    private readonly DispatcherTimer timer = new();
    private readonly Stopwatch playbackClock = new();
    private readonly HashSet<long> compositionFrames = [];
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock conditions = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Image preview = new() { Stretch = Stretch.Uniform };
    private readonly Image nativeLeft = new() { Stretch = Stretch.Uniform };
    private readonly Image nativeRight = new() { Stretch = Stretch.Uniform };
    private readonly Slider boundary = new() { Minimum = 0, Maximum = 100, Value = 50, Width = 180 };
    private readonly ComboBox mode = new() { Width = 160 };
    private readonly TextBox frameBox = new() { Width = 75, Text = "0" };
    private FrameReader? reader;
    private WriteableBitmap? bitmap;
    private byte[]? sourcePixels;
    private int width;
    private int height;
    private double frameRate;
    private int leftWidth;
    private int leftHeight;
    private int rightWidth;
    private int rightHeight;
    private double leftFrameRate;
    private double rightFrameRate;
    private double leftStartTime;
    private double rightStartTime;
    private long limit;
    private long frameNumber = -1;
    private long playbackStartFrame;
    private bool busy;
    private bool observeComposition;

    public MixedComparisonTestWindow(bool automatic, string[] files, bool longVerification = false)
    {
        if (files.Length != 2) throw new ArgumentException("元動画と比較動画を2本指定してください。");
        this.automatic = automatic;
        this.longVerification = longVerification;
        paths = files;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "異解像度・異fpsの比較表示検証";
        Width = 1050;
        Height = 740;
        var root = new DockPanel { Margin = new Thickness(12) };
        Content = root;
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(controls, Dock.Top);
        root.Children.Add(controls);
        AddButton(controls, "再生", () => { StartPlayback(); return Task.CompletedTask; });
        AddButton(controls, "一時停止", () => { PausePlayback(); return Task.CompletedTask; });
        AddButton(controls, "前の1コマ", () => StopAndShowAsync(Math.Max(0, frameNumber - 1)));
        AddButton(controls, "次の1コマ", () => StopAndShowAsync(frameNumber + 1));
        UiTheme.ApplyStandardSizing(frameBox);
        controls.Children.Add(frameBox);
        AddButton(controls, "指定位置へ", async () =>
        {
            if (long.TryParse(frameBox.Text, out var number)) await StopAndShowAsync(Math.Clamp(number, 0, limit - 1));
        });
        mode.Items.Add("ワイプ");
        mode.Items.Add("差分ヒートマップ");
        mode.SelectedIndex = 0;
        mode.Margin = new Thickness(12, 0, 8, 0);
        controls.Children.Add(mode);
        controls.Children.Add(new TextBlock { Text = "境界", VerticalAlignment = VerticalAlignment.Center });
        controls.Children.Add(boundary);
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        footer.Children.Add(conditions);
        footer.Children.Add(status);
        var previews = new Grid();
        previews.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        previews.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        previews.ColumnDefinitions.Add(new ColumnDefinition());
        previews.ColumnDefinitions.Add(new ColumnDefinition());
        nativeLeft.SetValue(Grid.RowProperty, 0);
        nativeRight.SetValue(Grid.RowProperty, 0);
        nativeRight.SetValue(Grid.ColumnProperty, 1);
        preview.SetValue(Grid.RowProperty, 1);
        preview.SetValue(Grid.ColumnSpanProperty, 2);
        previews.Children.Add(nativeLeft);
        previews.Children.Add(nativeRight);
        previews.Children.Add(preview);
        root.Children.Add(previews);
        mode.SelectionChanged += (_, _) => Render();
        boundary.ValueChanged += (_, _) => Render();
        timer.Tick += async (_, _) =>
        {
            if (busy) return;
            if (frameNumber + 1 >= limit) { PausePlayback(); return; }
            var dueFrame = playbackStartFrame + (long)Math.Floor(playbackClock.Elapsed.TotalSeconds * frameRate);
            if (dueFrame <= frameNumber) return;
            await ShowFrameAsync(frameNumber + 1, fromPlayback: true);
        };
        Loaded += async (_, _) =>
        {
            CompositionTarget.Rendering += ObserveComposition;
            try
            {
                await InitializeAsync();
                await ShowFrameAsync(0);
                if (automatic) await VerifyAsync();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                status.Text = error.Message;
                if (automatic) Application.Current.Shutdown(1);
            }
        };
        Closed += (_, _) =>
        {
            CompositionTarget.Rendering -= ObserveComposition;
            PausePlayback();
            reader?.Dispose();
        };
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

    private async Task InitializeAsync()
    {
        var probePath = FfprobeService.FindExecutable() ?? throw new FileNotFoundException("FFprobeが見つかりません。");
        var probe = new FfprobeService(probePath);
        var left = await probe.ProbeAsync(paths[0], CancellationToken.None);
        var right = await probe.ProbeAsync(paths[1], CancellationToken.None);
        if (left.IsVariableFrameRate || right.IsVariableFrameRate ||
            !double.IsFinite(left.AverageFrameRate) || !double.IsFinite(right.AverageFrameRate) ||
            left.AverageFrameRate <= 0 || right.AverageFrameRate <= 0)
            throw new NotSupportedException("この検証画面は固定フレームレートの動画を対象とします。");
        frameRate = Math.Min(left.AverageFrameRate, right.AverageFrameRate);
        leftWidth = left.Width;
        leftHeight = left.Height;
        rightWidth = right.Width;
        rightHeight = right.Height;
        leftFrameRate = left.AverageFrameRate;
        rightFrameRate = right.AverageFrameRate;
        leftStartTime = await ReadStartTimeOrUnknownAsync(probe, paths[0]);
        rightStartTime = await ReadStartTimeOrUnknownAsync(probe, paths[1]);
        limit = (long)Math.Ceiling(Math.Min(left.Duration.TotalSeconds, right.Duration.TotalSeconds) * frameRate - 1e-7);
        if (limit < 2) throw new InvalidDataException("比較可能な共通時間が不足しています。");
        var displayWidth = DisplayRasterEvaluationService.TargetWidth(left);
        width = 640;
        height = Math.Max(2, (int)Math.Round(left.Height * (double)width / displayWidth / 2) * 2);
        if (height > 640) { height = 640; width = Math.Max(2, (int)Math.Round(displayWidth * (double)height / left.Height / 2) * 2); }
        bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        preview.Source = bitmap;
        timer.Interval = TimeSpan.FromMilliseconds(10);
        conditions.Text = $"左 {left.Width}×{left.Height}・SAR {left.PixelAspectRatio:0.###}・{left.AverageFrameRate:0.###} fps / " +
            $"右 {right.Width}×{right.Height}・SAR {right.PixelAspectRatio:0.###}・{right.AverageFrameRate:0.###} fps\n" +
            $"表示格子 {width}×{height}・bicubic・左右を共通 {frameRate:0.###} fpsへ整列。音声なし。実提示fpsは未測定。";
        reader = CreateReader(0);
        await VerifyNativePreviewAsync(0);
    }

    private async Task VerifyNativePreviewAsync(long frame)
    {
        var ffmpeg = FfmpegRgbReader.FindExecutable() ?? throw new FileNotFoundException("FFmpegが見つかりません。");
        var ffprobe = FfprobeService.FindExecutable() ?? throw new FileNotFoundException("FFprobeが見つかりません。");
        await using var nativeReader = await StreamingFramePairReader.OpenAsync(ffmpeg, ffprobe,
            paths[0], paths[1], frame, CancellationToken.None);
        var pair = await nativeReader.ReadNextAsync(CancellationToken.None) ??
            throw new InvalidDataException("元解像度の左右フレームを取得できません。");
        if (pair.Left.Width != leftWidth || pair.Left.Height != leftHeight ||
            pair.Right.Width != rightWidth || pair.Right.Height != rightHeight ||
            nativeReader.ComparisonLeft?.Width != width || nativeReader.ComparisonLeft.Height != height ||
            nativeReader.ComparisonRight?.Width != width || nativeReader.ComparisonRight.Height != height)
            throw new InvalidDataException("元画像と差分計算用格子の画素数が一致しません。");
        nativeLeft.Source = BitmapSource.Create(pair.Left.Width, pair.Left.Height,
            96 / nativeReader.LeftPixelAspectRatio, 96, PixelFormats.Bgra32,
            null, pair.Left.Pixels, pair.Left.Width * 4);
        nativeRight.Source = BitmapSource.Create(pair.Right.Width, pair.Right.Height,
            96 / nativeReader.RightPixelAspectRatio, 96, PixelFormats.Bgra32,
            null, pair.Right.Pixels, pair.Right.Width * 4);
    }

    private static async Task<double> ReadStartTimeOrUnknownAsync(FfprobeService probe, string path)
    {
        try { return (await probe.ReadVideoStartTimeAsync(path, CancellationToken.None)).TotalSeconds; }
        catch (InvalidDataException) { return double.NaN; }
    }

    private FrameReader CreateReader(long start, bool fastSeek = true)
    {
        var ffmpeg = FfmpegRgbReader.FindExecutable() ?? throw new FileNotFoundException("FFmpegが見つかりません。");
        return new FrameReader(ffmpeg, paths, width, height, frameRate, start,
            leftStartTime, rightStartTime, fastSeek);
    }

    private async Task ShowFrameAsync(long target, bool fromPlayback = false)
    {
        if (busy || target < 0 || target >= limit) return;
        busy = true;
        try
        {
            if (reader is null || target != frameNumber + 1)
            {
                reader?.Dispose();
                reader = CreateReader(target);
            }
            var pixels = await reader.ReadAsync();
            if (pixels is null) { PausePlayback(); return; }
            if (fromPlayback && !timer.IsEnabled)
            {
                reader.Dispose();
                reader = null;
                return;
            }
            sourcePixels = pixels;
            frameNumber = target;
            frameBox.Text = target.ToString(CultureInfo.InvariantCulture);
            Render();
        }
        finally { busy = false; }
    }

    private async Task StopAndShowAsync(long target)
    {
        PausePlayback();
        while (busy) await Task.Delay(10);
        await ShowFrameAsync(target);
    }

    private void StartPlayback()
    {
        if (timer.IsEnabled) return;
        playbackStartFrame = frameNumber;
        playbackClock.Restart();
        timer.Start();
    }

    private void PausePlayback()
    {
        timer.Stop();
        playbackClock.Stop();
    }

    private byte[] Compose(int selectedMode, int boundaryPercent)
    {
        if (sourcePixels is null) throw new InvalidOperationException("比較フレームがありません。");
        var rowBytes = checked(width * 4);
        var half = new byte[checked(rowBytes * height)];
        var result = new byte[half.Length];
        if (selectedMode == 0)
        {
            var split = Math.Clamp((int)Math.Round(width * boundaryPercent / 100d), 0, width);
            for (var row = 0; row < height; row++)
            {
                var source = row * rowBytes * 2;
                var target = row * rowBytes;
                sourcePixels.AsSpan(source, split * 4).CopyTo(result.AsSpan(target));
                sourcePixels.AsSpan(source + rowBytes + split * 4, (width - split) * 4)
                    .CopyTo(result.AsSpan(target + split * 4));
            }
            return result;
        }
        var right = new byte[half.Length];
        for (var row = 0; row < height; row++)
        {
            sourcePixels.AsSpan(row * rowBytes * 2, rowBytes).CopyTo(half.AsSpan(row * rowBytes));
            sourcePixels.AsSpan(row * rowBytes * 2 + rowBytes, rowBytes).CopyTo(right.AsSpan(row * rowBytes));
        }
        return FrameComparisonService.CreateHeatmap(
            new ComparisonFrame(width, height, frameNumber, half),
            new ComparisonFrame(width, height, frameNumber, right)).Heatmap;
    }

    private void Render()
    {
        if (bitmap is null || sourcePixels is null || frameNumber < 0) return;
        var pixels = Compose(mode.SelectedIndex, (int)Math.Round(boundary.Value));
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        status.Text = $"共通フレーム {frameNumber} / 時刻 {frameNumber / frameRate:F3} 秒 / " +
            (mode.SelectedIndex == 0 ? $"ワイプ境界 {boundary.Value:F0}%" : "差分ヒートマップ 16倍") +
            " / 伸縮・時刻の微小な不一致は許容";
    }

    private void ObserveComposition(object? sender, EventArgs e)
    {
        if (observeComposition) compositionFrames.Add(frameNumber);
    }

    private async Task VerifyAsync()
    {
        var samples = new[] { 0L, Math.Min(limit - 1, (long)Math.Round(frameRate)), Math.Min(limit - 1, (long)Math.Round(frameRate * 2)) }
            .Distinct().ToArray();
        var averageDifferences = new List<double>();
        foreach (var sample in samples)
        {
            await ShowFrameAsync(sample);
            await VerifyNativePreviewAsync(sample);
            if (frameNumber != sample || sourcePixels is null) throw new InvalidDataException("共通フレームを取得できません。");
            foreach (var percent in new[] { 0, 35, 50, 100 })
            {
                var wipe = Compose(0, percent);
                var split = (int)Math.Round(width * percent / 100d);
                for (var row = 0; row < height; row++)
                {
                    var target = row * width * 4;
                    if (!wipe.AsSpan(target, split * 4).SequenceEqual(sourcePixels.AsSpan(row * width * 8, split * 4)) ||
                        !wipe.AsSpan(target + split * 4, (width - split) * 4).SequenceEqual(
                            sourcePixels.AsSpan(row * width * 8 + width * 4 + split * 4, (width - split) * 4)))
                        throw new InvalidDataException("ワイプの左右画素が一致しません。");
                }
            }
            var heatmap = Compose(1, 50);
            if (heatmap.Length != width * height * 4 ||
                Enumerable.Range(0, width * height).Any(pixel => heatmap[pixel * 4 + 3] != 255))
                throw new InvalidDataException("ヒートマップの画素が不正です。");
            long difference = 0;
            for (var row = 0; row < height; row++)
                for (var column = 0; column < width; column++)
                {
                    var left = (row * width * 2 + column) * 4;
                    var right = left + width * 4;
                    for (var channel = 0; channel < 3; channel++)
                        difference += Math.Abs(sourcePixels[left + channel] - sourcePixels[right + channel]);
                }
            averageDifferences.Add(difference / (double)(width * height * 3));
        }
        await ShowFrameAsync(0);
        await ShowFrameAsync(1);
        if (frameNumber != 1) throw new InvalidDataException("次の1コマへ進めません。");
        await ShowFrameAsync(0);
        if (frameNumber != 0) throw new InvalidDataException("前の1コマへ戻れません。");
        StartPlayback();
        await Task.Delay(600);
        PausePlayback();
        while (busy) await Task.Delay(10);
        if (frameNumber <= 0) throw new InvalidDataException("再生で共通フレームが進みません。");
        var pausedFrame = frameNumber;
        await Task.Delay(120);
        if (frameNumber != pausedFrame) throw new InvalidDataException("一時停止後にフレームが進みました。");
        await ShowFrameAsync(0);
        var longResult = longVerification ? await VerifyLongAsync() : null;
        await ShowFrameAsync(0);
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/mixed-comparison"));
        Directory.CreateDirectory(output);
        foreach (var selectedMode in new[] { 0, 1 })
        {
            var pixels = Compose(selectedMode, 50);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32,
                null, pixels, width * 4)));
            await using var stream = File.Create(Path.Combine(output, selectedMode == 0 ? "wipe.png" : "heatmap.png"));
            encoder.Save(stream);
        }
        await File.WriteAllTextAsync(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
        {
            LeftWidth = leftWidth, LeftHeight = leftHeight, LeftFrameRate = leftFrameRate,
            RightWidth = rightWidth, RightHeight = rightHeight, RightFrameRate = rightFrameRate,
            Width = width, Height = height, FrameRate = frameRate, SampleFrames = samples,
            MeanAbsoluteRgbDifference = averageDifferences,
            WipeBoundaries = new[] { 0, 35, 50, 100 }, HeatmapGain = 16,
            StepForwardAndBack = true, PlaybackAdvanced = true, PauseHeld = true,
            LongVerification = longResult,
            PresentedFps = "未測定"
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"異解像度・異fps比較表示検証に合格: {samples.Length}位置、ワイプ4境界、ヒートマップ、前後1コマ");
        Application.Current.Shutdown(0);
    }

    private async Task<LongVerificationResult> VerifyLongAsync()
    {
        if (limit / frameRate < 52) throw new InvalidDataException("長時間検証には52秒以上の共通区間が必要です。");
        var seekResults = new List<SeekResult>();
        foreach (var target in new[] { (long)Math.Round(frameRate * 5), (long)Math.Round(frameRate * 10),
            (long)Math.Round(frameRate * 30), (long)Math.Round(frameRate * 50) }.Distinct())
        {
            var baselineClock = Stopwatch.StartNew();
            byte[] expected;
            using (var baseline = CreateReader(target, fastSeek: false))
                expected = await baseline.ReadAsync() ?? throw new InvalidDataException("基準フレームを取得できません。");
            baselineClock.Stop();
            var seekClock = Stopwatch.StartNew();
            await ShowFrameAsync(target);
            seekClock.Stop();
            if (frameNumber != target || sourcePixels is null || !sourcePixels.AsSpan().SequenceEqual(expected))
                throw new InvalidDataException($"途中シーク後の{target}番の画素が先頭からの復号結果と一致しません。");
            seekResults.Add(new SeekResult(target, baselineClock.Elapsed.TotalMilliseconds,
                seekClock.Elapsed.TotalMilliseconds, true));
        }
        await ShowFrameAsync(0);
        var playbackClock = Stopwatch.StartNew();
        compositionFrames.Clear();
        observeComposition = true;
        StartPlayback();
        await Task.Delay(2000);
        mode.SelectedIndex = 1;
        await Task.Delay(2000);
        mode.SelectedIndex = 0;
        await Task.Delay(28000);
        PausePlayback();
        while (busy) await Task.Delay(10);
        playbackClock.Stop();
        observeComposition = false;
        if (frameNumber <= 1) throw new InvalidDataException("長時間再生でフレームが進みません。");
        var shown = frameNumber;
        await Task.Delay(120);
        if (frameNumber != shown) throw new InvalidDataException("長時間再生後の一時停止が保持されません。");
        var firstMeasured = (long)Math.Ceiling(frameRate * 2);
        var afterMeasured = (long)Math.Ceiling(frameRate * 32);
        var observed = compositionFrames.Count(number => number >= firstMeasured && number < afterMeasured);
        var expectedCount = afterMeasured - firstMeasured;
        return new LongVerificationResult(seekResults, playbackClock.Elapsed.TotalSeconds, shown,
            shown / playbackClock.Elapsed.TotalSeconds, shown / frameRate,
            playbackClock.Elapsed.TotalSeconds - shown / frameRate, observed, expectedCount,
            100d * (expectedCount - observed) / expectedCount, true);
    }

    private sealed record SeekResult(long FrameNumber, double BaselineMilliseconds,
        double InputSeekMilliseconds, bool MatchingPixels);

    private sealed record LongVerificationResult(IReadOnlyList<SeekResult> Seeks,
        double PlaybackSeconds, long AdvancedFrames, double DisplayRequestsPerSecond,
        double MediaSeconds, double PlaybackLagSeconds, int CompositionObservedFrames,
        long CompositionExpectedFrames, double CompositionMissingPercent, bool PauseHeld);

    private sealed class FrameReader : IDisposable
    {
        private readonly Process process;
        private readonly int frameBytes;

        public FrameReader(string executable, string[] paths, int width, int height, double fps, long firstFrame,
            double leftStartTime, double rightStartTime, bool fastSeek)
        {
            frameBytes = checked(width * height * 8);
            var fpsText = fps.ToString("R", CultureInfo.InvariantCulture);
            var targetSeconds = firstFrame / fps;
            var seek = fastSeek && targetSeconds >= 5 &&
                double.IsFinite(leftStartTime) && double.IsFinite(rightStartTime);
            var anchorSeconds = Math.Max(0, Math.Floor(targetSeconds) - 2);
            var leftPts = seek ? $"PTS-{leftStartTime.ToString("R", CultureInfo.InvariantCulture)}/TB" : "PTS-STARTPTS";
            var rightPts = seek ? $"PTS-{rightStartTime.ToString("R", CultureInfo.InvariantCulture)}/TB" : "PTS-STARTPTS";
            var trim = seek ? $"start={targetSeconds.ToString("F9", CultureInfo.InvariantCulture)}" : $"start_frame={firstFrame}";
            var filter = $"[0:v:0]setpts={leftPts},fps={fpsText},scale={width}:{height}:flags=bicubic,setsar=1,format=bgra[a];" +
                $"[1:v:0]setpts={rightPts},fps={fpsText},scale={width}:{height}:flags=bicubic,setsar=1,format=bgra[b];" +
                $"[a][b]hstack=inputs=2,trim={trim},setpts=PTS-STARTPTS[v]";
            var info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var arguments = new List<string> { "-hide_banner", "-loglevel", "error" };
            if (seek) arguments.Add("-copyts");
            foreach (var path in paths)
            {
                if (seek)
                {
                    arguments.Add("-ss");
                    arguments.Add(anchorSeconds.ToString("F9", CultureInfo.InvariantCulture));
                }
                arguments.Add("-i");
                arguments.Add(path);
            }
            arguments.AddRange(["-filter_complex", filter, "-map", "[v]", "-an", "-fps_mode", "passthrough",
                "-f", "rawvideo", "pipe:1"]);
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);
            process = Process.Start(info) ?? throw new InvalidOperationException("FFmpegを起動できません。");
        }

        public async Task<byte[]?> ReadAsync()
        {
            var pixels = new byte[frameBytes];
            var received = 0;
            while (received < pixels.Length)
            {
                var count = await process.StandardOutput.BaseStream.ReadAsync(pixels.AsMemory(received));
                if (count == 0)
                {
                    if (received == 0)
                    {
                        await process.WaitForExitAsync();
                        if (process.ExitCode != 0) throw new InvalidDataException("FFmpegの比較フレーム出力に失敗しました。");
                        return null;
                    }
                    throw new EndOfStreamException("比較フレームの途中で出力が終了しました。");
                }
                received += count;
            }
            return pixels;
        }

        public void Dispose()
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            process.Dispose();
        }
    }
}
