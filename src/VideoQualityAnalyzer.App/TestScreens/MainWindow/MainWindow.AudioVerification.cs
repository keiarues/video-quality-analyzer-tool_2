using System.Windows;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyPreviewAudioAsync()
    {
        try
        {
            if (left.Video?.HasAudio != true) throw new InvalidOperationException("左に音声付き動画が必要です。");
            var option = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith("--sync-seconds="));
            if (option != null)
            {
                await VerifyAudioSyncAsync(int.Parse(option.Split('=')[1]));
                Application.Current.Shutdown(0);
                return;
            }
            for (var i = 0; i < 6; i++)
            {
                if (i % 3 == 0) StopPlayback();
                if (i % 3 == 2) ApplySeek(TimeSpan.FromSeconds(5));
                var target = CurrentPosition();
                Play_Click(this, new RoutedEventArgs());
                for (var wait = 0; !left.AudioReady && wait < 40; wait++) await Task.Delay(100);
                // 初回の復号・シークが終わってから、再生位置が継続して進むか確認する。
                for (var wait = 0; LeftMedia.Position <= target + TimeSpan.FromMilliseconds(100) && wait < 20; wait++)
                    await Task.Delay(100);
                var start = LeftMedia.Position;
                await Task.Delay(500);
                var end = LeftMedia.Position;
                Console.WriteLine($"試行{i + 1} 準備={left.AudioReady} 音声={LeftMedia.HasAudio} 位置={start.TotalSeconds:F3}→{end.TotalSeconds:F3}");
                if (!left.AudioReady || !LeftMedia.HasAudio || LeftMedia.IsMuted || LeftMedia.Volume <= 0 || !RightMedia.IsMuted ||
                    end - start < TimeSpan.FromMilliseconds(100))
                    throw new InvalidOperationException("左音声の再生状態が不正です。");
                PausePlayback();
            }
            Application.Current.Shutdown(0);
        }
        catch (Exception exception) { Console.Error.WriteLine(exception.Message); Application.Current.Shutdown(1); }
    }

    // MediaElementの位置と比較画像の時刻を比較。スピーカーの出力遅延は含まない。
    private async Task VerifyAudioSyncAsync(int seconds)
    {
        await comparisonChangeTask;
        if (!comparisonActive || comparisonPanel is null || seconds < 3 || CommonDuration().TotalSeconds < seconds + 2)
            throw new InvalidOperationException("指定時間を再生できる比較動画が必要です。");
        MuteCheck.IsChecked = true;
        var failed = false;
        async Task Sample(int duration)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var differences = new List<double>();
            var start = comparisonPanel.Position;
            while (clock.Elapsed.TotalSeconds < duration)
            {
                await Task.Delay(200);
                if (clock.Elapsed.TotalSeconds < 1) continue;
                if (!isPlaying || !RightMedia.IsMuted || !left.AudioReady || !LeftMedia.HasAudio)
                    throw new InvalidOperationException("再生状態または音声の準備が不正です。");
                differences.Add((LeftMedia.Position - comparisonPanel.Position).TotalMilliseconds);
                if (differences.Count % 300 == 0)
                    Console.WriteLine($"映像 {comparisonPanel.Position.TotalSeconds:F2}秒 差 {differences[^1]:F0}ms");
            }
            var sorted = differences.Select(Math.Abs).Order().ToArray();
            var p95 = sorted[(int)(sorted.Length * 0.95)];
            Console.WriteLine($"映像 {start.TotalSeconds:F2}→{comparisonPanel.Position.TotalSeconds:F2}秒 音声差 {differences.Min():F0}～{differences.Max():F0}ms 絶対差95%点 {p95:F0}ms");
            failed |= p95 > 100 || (comparisonPanel.Position - start).TotalSeconds < duration - 1;
        }
        Play_Click(this, new RoutedEventArgs());
        await Sample(seconds);
        foreach (var fraction in new[] { 0.8, 0.2, 0.6 })
        {
            ApplySeek((CommonDuration() - TimeSpan.FromSeconds(5)) * fraction);
            await comparisonChangeTask;
            await Sample(4);
        }
        PausePlayback();
        if (failed) throw new InvalidOperationException("位置差の95%点が100msを超えたか、映像の進行が遅れました。");
    }
}
