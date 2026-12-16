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

            Check(video.HasVariablePresentationIntervals && video.IsVariableFrameRate, $"500番: {name}の表示時刻判定");
            Console.WriteLine($"500番 {name}: 時刻間隔 約33ms={shortCount}件、約67ms={longCount}件、" +
                $"平均fps={video.AverageFrameRate:F3}、公称fps={video.NominalFrameRate:F3}、現行VFR判定={video.IsVariableFrameRate}：合格");
        }

        var sourcePath = Path.Combine(workspace, "test-data", "自動テスト用", "アニメまとめＰＲ_インタレなし29fps.mkv");
        Check(File.Exists(sourcePath), $"素材がありません: {sourcePath}");
        var source = await probe.ProbeAsync(sourcePath, CancellationToken.None);
        Check(!source.IsVariableFrameRate, "29.97fpsのCFR判定");
        var root = Path.GetDirectoryName(sourcePath)!;
        var controls = new[] { "アニメまとめＰＲ_インタレなし24fps.mkv", "アニメまとめＰＲ_インタレなし59fps.mkv",
            "500_比較再生と品質評価/攻殻機動隊_icq28.mp4", "500_比較再生と品質評価/攻殻機動隊_ av1 --qvbr 32 --vpp-yadif.mkv" };
        foreach (var control in controls)
        {
            var video = await probe.ProbeAsync(Path.Combine(root, control), CancellationToken.None);
            Check(!video.IsVariableFrameRate, $"CFRの誤検出: {control}");
        }
        Console.WriteLine("CFR対照5本の固定判定を確認");
        foreach (var name in cases)
        {
            var candidate = await probe.ProbeAsync(Path.Combine(folder, name), CancellationToken.None);
            try
            {
                InputSeekEvaluationService.Validate(source, candidate,
                    [new EvaluationFrameRange(150, 160)], QualityMetric.Ssim);
                throw new InvalidOperationException("CFR専用比較が拒否されませんでした。");
            }
            catch (ArgumentException)
            {
                Console.WriteLine($"500番 {name}: CFR専用比較の拒否を確認");
            }
        }
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"確認失敗: {label}");
    }
}
