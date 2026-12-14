using System.Windows;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyPreviewAudioAsync()
    {
        try
        {
            if (left.Video?.HasAudio != true) throw new InvalidOperationException("左に音声付き動画が必要です。");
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
}
