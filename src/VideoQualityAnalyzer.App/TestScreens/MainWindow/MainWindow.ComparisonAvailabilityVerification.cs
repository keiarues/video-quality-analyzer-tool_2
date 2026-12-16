using System.IO;
using System.Windows;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyMainVfrAsync()
    {
        try
        {
            var candidates = videos.Where(entry => !entry.IsReference).ToArray();
            if (candidates.Length != 2 || videos.Single(entry => entry.IsReference).Descriptor.IsVariableFrameRate)
                throw new InvalidDataException("CFR基準動画とVFR比較動画2本を指定してください。");
            foreach (var candidate in candidates)
            {
                VideoList.SelectedItem = candidate;
                await comparisonChangeTask;
                if (!candidate.FrameRateText.Contains("可変") || comparisonActive ||
                    !WipeUnavailableText.Text.Contains("可変") || !HeatmapUnavailableText.Text.Contains("可変"))
                    throw new InvalidDataException("VFRの一覧表示または比較制限が不正です。");
                evaluationMetrics = [Media.QualityMetric.Ssim];
                await EvaluateMainSelectionAsync([candidate.Descriptor]);
                if (qualityResults.Count != 0 || !WindowStatusText.Text.Contains("可変"))
                    throw new InvalidDataException("VFRの評価制限が不正です。" + WindowStatusText.Text);
            }
            Console.WriteLine("主画面のVFR一覧表示・比較制限・全編評価の拒否が合格");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }

    private async Task VerifyMainMixedComparisonAsync()
    {
        try
        {
            var reference = videos.Single(entry => entry.IsReference).Descriptor;
            var candidate = videos.First(entry => !entry.IsReference &&
                (Math.Abs(entry.Descriptor.AverageFrameRate - reference.AverageFrameRate) >= 0.001 ||
                 entry.Descriptor.Width != reference.Width || entry.Descriptor.Height != reference.Height));
            VideoList.SelectedItem = candidate;
            await comparisonChangeTask;
            if (!comparisonActive || comparisonPanel is null || !comparisonPanel.IsReady ||
                InitialPreviewTabs.Visibility != Visibility.Collapsed ||
                ComparisonHost.Visibility != Visibility.Visible ||
                WipeUnavailableText.Text.Length != 0 || HeatmapUnavailableText.Text.Length != 0)
                throw new InvalidDataException("異fps動画の比較プレビューが主画面に表示されません。");
            foreach (var index in new[] { 1, 2 })
            {
                comparisonPanel.SelectMode(index);
                UpdateLayout();
                if (!comparisonPanel.IsReady)
                    throw new InvalidDataException("異fps動画のワイプまたはヒートマップが表示されません。");
                comparisonPanel.VerifyPreviewSourceDimensions(reference.Width, reference.Height,
                    candidate.Descriptor.Width, candidate.Descriptor.Height);
            }
            var images = new[] { comparisonPanel.LeftImage, comparisonPanel.RightImage, comparisonPanel.HeatmapImage };
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(comparisonPanel);
            foreach (var mode in new[] { 2, 0 })
            foreach (var (button, factor) in new[] { (PreviewZoomButtons.Scale100Button, 1d),
                (PreviewZoomButtons.Scale200Button, 2d), (PreviewZoomButtons.FitButton, 0d) })
            {
                comparisonPanel.SelectMode(mode);
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                await Task.Delay(150);
                UpdateLayout();
                var width = factor == 0 ? images[0].ActualWidth :
                    reference.Width * reference.PixelAspectRatio * factor / dpi.DpiScaleX;
                var height = factor == 0 ? images[0].ActualHeight : reference.Height * factor / dpi.DpiScaleY;
                if (width <= 0 || height <= 0 || images.Take(mode == 0 ? 2 : 3).Any(image =>
                    Math.Abs(image.ActualWidth - width) > 1 || Math.Abs(image.ActualHeight - height) > 1))
                    throw new InvalidDataException($"表示モード{mode}の寸法が左動画と一致しません（倍率 {factor}）。");
            }
            comparisonPanel.SelectMode(0);
            UpdateLayout();
            comparisonPanel.VerifyPreviewSourceDimensions(reference.Width, reference.Height,
                candidate.Descriptor.Width, candidate.Descriptor.Height);
            var commonRate = Math.Min(reference.AverageFrameRate, candidate.Descriptor.AverageFrameRate);
            if (Math.Abs(comparisonPanel.FrameRate - commonRate) > 0.001)
                throw new InvalidDataException("共通fpsが低い方の動画に一致しません。");
            ApplySeek(TimeSpan.FromSeconds(30));
            await comparisonChangeTask;
            var seekFrame = (long)Math.Round(30 * commonRate);
            if (!comparisonPanel.IsReady || comparisonPanel.CurrentFrameNumber != seekFrame)
                throw new InvalidDataException("異fps動画の30秒シークが共通フレーム番号と一致しません。");
            await comparisonPanel.VerifyCurrentPixelsAsync();
            comparisonPanel.VerifyPreviewSourceDimensions(reference.Width, reference.Height,
                candidate.Descriptor.Width, candidate.Descriptor.Height);
            UpdateFrameStatus();
            if (!LeftFrameStatus.Text.Contains("共通フレーム位置") ||
                !LeftFrameStatus.Text.Contains($"{seekFrame:N0} / ") ||
                !RightFrameStatus.Text.Contains($"{seekFrame:N0} / "))
                throw new InvalidDataException("左右の共通フレーム位置が表示されません。");
            foreach (var (index, name) in new[] { (0, "two-screen"), (1, "wipe"), (2, "heatmap") })
            {
                comparisonPanel.SelectMode(index);
                UpdateLayout();
                SaveMixedComparisonSnapshot(name);
            }
            PlayPauseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (comparisonPanel.CurrentFrameNumber < seekFrame + 5)
            {
                if (timeout.Elapsed.TotalSeconds > 10) throw new InvalidDataException("異fps動画の主画面再生が進みません。");
                await Task.Delay(20);
            }
            PlayPauseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            var paused = comparisonPanel.CurrentFrameNumber;
            await Task.Delay(150);
            if (comparisonPanel.CurrentFrameNumber != paused)
                throw new InvalidDataException("異fps動画の主画面一時停止が保持されません。");
            FrameStep_Click(this, new RoutedEventArgs());
            await comparisonChangeTask;
            if (comparisonPanel.CurrentFrameNumber != paused + 1)
                throw new InvalidDataException("異fps動画の共通1コマ送りが不正です。");
            FrameBackButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await comparisonChangeTask;
            if (comparisonPanel.CurrentFrameNumber != paused)
                throw new InvalidDataException("異fps動画の共通1コマ戻しが不正です。");
            var compatible = videos.FirstOrDefault(entry => !entry.IsReference && entry != candidate &&
                Math.Abs(entry.Descriptor.AverageFrameRate - reference.AverageFrameRate) < 0.001 &&
                entry.Descriptor.Width == reference.Width && entry.Descriptor.Height == reference.Height);
            if (compatible is not null)
            {
                PlayPauseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                var positionBeforeSwitch = CurrentPosition();
                VideoList.SelectedItem = compatible;
                await comparisonChangeTask;
                if (!comparisonActive || InitialPreviewTabs.Visibility != Visibility.Collapsed ||
                    WipeUnavailableText.Text.Length != 0 || HeatmapUnavailableText.Text.Length != 0 ||
                    comparisonPanel is null || !comparisonPanel.IsPlaying || left.Video?.Id != reference.Id ||
                    Math.Abs((CurrentPosition() - positionBeforeSwitch).TotalSeconds) > 2)
                    throw new InvalidDataException("再生中の同条件組への切り替えで時刻と左動画を維持できません。");
                VideoList.SelectedItem = candidate;
                await comparisonChangeTask;
                if (!comparisonActive || comparisonPanel is null || !comparisonPanel.IsReady ||
                    !comparisonPanel.IsPlaying || left.Video?.Id != reference.Id ||
                    WipeUnavailableText.Text.Length != 0 || HeatmapUnavailableText.Text.Length != 0)
                    throw new InvalidDataException("再生中に混在条件の組へ戻したとき比較が再開しません。");
                PlayPauseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                await comparisonPanel.VerifyCurrentPixelsAsync();
            }
            if (Environment.GetCommandLineArgs().Contains("--verify-main-mixed-benchmark"))
                await VerifyMainMixedBenchmarkAsync(comparisonPanel, commonRate);
            Console.WriteLine("主画面異fps比較: ワイプ・ヒートマップと選択切り替えを確認");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }

    private async Task VerifyMainMixedBenchmarkAsync(VideoQualityAnalyzer.GpuPreview.ComparisonPanel panel, double fps)
    {
        ApplySeek(TimeSpan.Zero);
        await comparisonChangeTask;
        panel.SelectMode(1);
        panel.BeginFrameObservation();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        PlayPauseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await Task.Delay(32000);
        PlayPauseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        clock.Stop();
        var frames = panel.EndFrameObservation();
        var first = (long)Math.Ceiling(fps * 2);
        var after = (long)Math.Ceiling(fps * 32);
        var observed = frames.Count(number => number >= first && number < after);
        var expected = after - first;
        var last = panel.CurrentFrameNumber ?? -1;
        if (last < first || observed == 0) throw new InvalidDataException("主画面の混在条件で再生が進みません。");
        if (!RightMedia.IsMuted) throw new InvalidDataException("右動画の音声が消音されていません。");
        var audioPosition = LeftMedia.Source is null ? (double?)null : LeftMedia.Position.TotalSeconds;
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../measurement-results/main-mixed-comparison-benchmark.json"));
        await File.WriteAllTextAsync(output, System.Text.Json.JsonSerializer.Serialize(new
        {
            FrameRate = fps, ElapsedSeconds = clock.Elapsed.TotalSeconds, LastFrame = last,
            CompositionObservedFrames = observed, CompositionExpectedFrames = expected,
            CompositionMissingPercent = 100d * (expected - observed) / expected,
            LeftAudioPositionSeconds = audioPosition,
            AudioVideoPositionDifferenceMilliseconds = audioPosition is null ? (double?)null :
                (audioPosition.Value - last / fps) * 1000,
            RightMuted = RightMedia.IsMuted,
            PresentedFps = "未測定"
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"主画面混在比較: WPF合成観測 {observed}/{expected}、要求時刻 {last / fps:F2}秒 / 経過 {clock.Elapsed.TotalSeconds:F2}秒");
    }

    private void SaveMixedComparisonSnapshot(string name)
    {
        var snapshot = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight,
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        snapshot.Render((System.Windows.Media.Visual)Content);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(snapshot));
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../measurement-results/main-mixed-comparison-" + name + ".png"));
        using var stream = File.Create(output);
        encoder.Save(stream);
    }
}
