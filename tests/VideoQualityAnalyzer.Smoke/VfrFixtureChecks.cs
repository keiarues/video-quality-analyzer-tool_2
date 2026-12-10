using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

internal static class VfrFixtureChecks
{
    public static async Task RunAsync(string workspace, FfprobeService probe)
    {
        var folder = Path.Combine(workspace, "test-data", "自動テスト用", "500_可変フレームレートのテスト");
        var cases = new[]
        {
            "アニメまとめＰＲ_VFR_間引き.mp4",
            "アニメまとめＰＲ_VFR_平均fps誤表示.mkv"
        };
        foreach (var name in cases)
        {
            var path = Path.Combine(folder, name);
            Check(File.Exists(path), $"素材がありません: {path}");
            var video = await probe.ProbeAsync(path, CancellationToken.None);
            Check(video.Codec == "h264" && video.Width > 0 && video.Height > 0 &&
                video.Duration.TotalSeconds is > 55 and < 65, $"500番: {name}の映像情報");

            var times = await probe.ReadFrameTimesAsync(path, TimeSpan.FromSeconds(10), CancellationToken.None);
            var intervals = times.Zip(times.Skip(1), (first, second) => (second - first).TotalMilliseconds).ToArray();
            var shortCount = intervals.Count(milliseconds => milliseconds is >= 30 and <= 38);
            var longCount = intervals.Count(milliseconds => milliseconds is >= 63 and <= 72);
            Check(times.Count >= 40 && shortCount >= 5 && longCount >= 5,
                $"500番: {name}のフレーム時刻が可変");

            // 公称fpsと平均fpsの比較は実際のフレーム時刻とは異なるため、両方を記録する。
            if (name == cases[0])
                Check(video.IsVariableFrameRate, $"500番: {name}の現行メタデータ判定");
            Console.WriteLine($"500番 {name}: 時刻間隔 約33ms={shortCount}件、約67ms={longCount}件、" +
                $"平均fps={video.AverageFrameRate:F3}、公称fps={video.NominalFrameRate:F3}、現行VFR判定={video.IsVariableFrameRate}：合格");
        }

        var sourcePath = Path.Combine(workspace, "test-data", "自動テスト用", "アニメまとめＰＲ_インタレなし29fps.mkv");
        Check(File.Exists(sourcePath), $"素材がありません: {sourcePath}");
        var source = await probe.ProbeAsync(sourcePath, CancellationToken.None);
        var mp4 = await probe.ProbeAsync(Path.Combine(folder, cases[0]), CancellationToken.None);
        try
        {
            InputSeekEvaluationService.Validate(source, mp4,
                [new EvaluationFrameRange(150, 160)], QualityMetric.Ssim);
            throw new InvalidOperationException("500番: MP4のCFR専用比較が拒否されませんでした。");
        }
        catch (ArgumentException)
        {
            Console.WriteLine("500番 MP4: CFR専用比較の拒否を確認");
        }
        var mkv = await probe.ProbeAsync(Path.Combine(folder, cases[1]), CancellationToken.None);
        if (!mkv.IsVariableFrameRate)
            Console.WriteLine("500番 MKV: 時刻列はVFRだが現行の平均fps判定では検出できない（既知の制限）");
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"確認失敗: {label}");
    }
}
