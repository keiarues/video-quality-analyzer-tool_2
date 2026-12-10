using System.Diagnostics;
using System.Security.Cryptography;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

internal static class ThemedFixtureChecks
{
    public static async Task RunAsync(string workspace, FfprobeService probe, string probePath, int? theme = null)
    {
        if (theme is not (null or 100 or 200 or 300 or 400))
            throw new ArgumentException("テーマ番号は100、200、300、400のいずれかを指定してください。", nameof(theme));
        var root = Path.Combine(workspace, "test-data", "自動テスト用");
        var ffmpegPath = FfmpegRgbReader.FindExecutable() ??
            throw new FileNotFoundException("FFmpegが見つかりません。");
        var evaluator = new QualityEvaluationService(ffmpegPath);
        var frameReader = new FrameComparisonService(ffmpegPath, probePath);

        string Video(string folder, string name)
        {
            var path = Path.Combine(root, folder, name);
            Check(File.Exists(path), $"素材がありません: {folder}/{name}");
            return path;
        }

        if (theme is null or 100)
        {
            var sameFolder = "100_完全一致の動画比較";
            var identicalReference = Video(sameFolder, "0020_同一ファイル_インタレースなし_基準.mkv");
            var identicalCandidate = Video(sameFolder, "0020_同一ファイル_インタレースなし_比較.mkv");
            await using (var first = File.OpenRead(identicalReference))
            await using (var second = File.OpenRead(identicalCandidate))
            {
                var firstHash = await SHA256.HashDataAsync(first);
                var secondHash = await SHA256.HashDataAsync(second);
                Check(firstHash.AsSpan().SequenceEqual(secondHash), "100番: コピーした2本の内容一致");
            }
            var sameReference = await probe.ProbeAsync(identicalReference, CancellationToken.None);
            var sameCandidate = await probe.ProbeAsync(identicalCandidate, CancellationToken.None);
            var ssim = await evaluator.EvaluateAsync(sameReference, sameCandidate,
                QualityMetric.Ssim, null, CancellationToken.None);
            Check(ssim.Frames.Count > 0 && Math.Abs(ssim.Average - 1) < 0.000001, "100番: SSIM満点");
            var vmaf = await evaluator.EvaluateAsync(sameReference, sameCandidate,
                QualityMetric.Vmaf, null, CancellationToken.None);
            Check(vmaf.Frames.Count > 0 && double.IsFinite(vmaf.Average) &&
                vmaf.Average is >= 0 and <= 100, "100番: VMAF算出");
            try
            {
                await evaluator.EvaluateAsync(sameReference, sameCandidate,
                    QualityMetric.Psnr, null, CancellationToken.None);
                throw new InvalidOperationException("100番: 完全一致のPSNRが現行の集計対象から除外されませんでした。");
            }
            catch (InvalidDataException)
            {
                // 現行仕様では無限大のPSNRを集計しない。
            }
            Console.WriteLine($"100番: ファイル一致、SSIM={ssim.Average:F6}、VMAF={vmaf.Average:F3}、PSNRは無限大のため集計対象外");
        }

        if (theme is null or 200)
        {
            var source = await probe.ProbeAsync(Video("", "アニメまとめＰＲ_インタレなし29fps.mkv"), CancellationToken.None);
            var ranges = new[] { new EvaluationFrameRange(150, 160) };
            foreach (var (codecLabel, codecName) in new[] { ("AV1", "av1"), ("H264", "h264"), ("H265", "hevc") })
            {
                var scores = new List<(int Bitrate, double Ssim)>();
                long previousSize = 0;
                foreach (var bitrate in new[] { 500, 1000, 2000 })
                {
                    var path = Video("200_ビットレートの変化テスト",
                        $"アニメまとめＰＲ_インタレなし29fps_{codecLabel}_{bitrate}kbps.mkv");
                    var candidate = await probe.ProbeAsync(path, CancellationToken.None);
                    Check(candidate.Codec == codecName && candidate.Width == source.Width &&
                        candidate.Height == source.Height &&
                        Math.Abs(candidate.AverageFrameRate - source.AverageFrameRate) < 0.001 &&
                        !candidate.IsVariableFrameRate, $"200番: {codecLabel} {bitrate}kbpsの比較条件");
                    var size = new FileInfo(path).Length;
                    Check(size > previousSize, $"200番: {codecLabel}のファイルサイズ順");
                    previousSize = size;
                    var result = await evaluator.EvaluatePartialAsync(source, candidate,
                        QualityMetric.Ssim, ranges, null, CancellationToken.None);
                    Check(result.Frames.Count == 10 && double.IsFinite(result.Average),
                        $"200番: {codecLabel} {bitrate}kbpsのSSIM算出");
                    scores.Add((bitrate, result.Average));
                }
                Check(scores[0].Ssim < scores[1].Ssim && scores[1].Ssim < scores[2].Ssim,
                    $"200番: {codecLabel}のビットレート順にSSIMが上昇");
                Console.WriteLine($"200番 {codecLabel}: " + string.Join("、", scores.Select(x =>
                    $"{x.Bitrate}kbps={x.Ssim:F5}")));
            }
        }

        if (theme is null or 300)
        {
            var ranges = new[] { new EvaluationFrameRange(150, 160) };
            var interlaced = await probe.ProbeAsync(Video("", "アニメまとめＰＲ_基準_インタレあり.mkv"), CancellationToken.None);
            var originalRate = await probe.ProbeAsync(Video("300_インタレース比較",
                "アニメまとめＰＲ_H265_インタレ解除なし.mkv"), CancellationToken.None);
            var sameRate = await probe.ProbeAsync(Video("300_インタレース比較",
                "アニメまとめＰＲ_H265_インタレ解除_29fps.mkv"), CancellationToken.None);
            var doubleRate = await probe.ProbeAsync(Video("300_インタレース比較",
                "アニメまとめＰＲ_H265_インタレ解除_59fps.mkv"), CancellationToken.None);
            Check(await FieldOrderAsync(probePath, interlaced.Path) == "tb" &&
                await FieldOrderAsync(probePath, originalRate.Path) == "tb" &&
                await FieldOrderAsync(probePath, sameRate.Path) == "progressive" &&
                await FieldOrderAsync(probePath, doubleRate.Path) == "progressive", "300番: フィールド順");
            Check(Math.Abs(originalRate.AverageFrameRate - interlaced.AverageFrameRate) < 0.001 &&
                Math.Abs(sameRate.AverageFrameRate - interlaced.AverageFrameRate) < 0.001 &&
                Math.Abs(doubleRate.AverageFrameRate - 2 * interlaced.AverageFrameRate) < 0.001,
                "300番: 解除後のフレームレート");
            InputSeekEvaluationService.Validate(interlaced, sameRate, ranges, QualityMetric.Ssim);
            ExpectIncompatible(interlaced, doubleRate, ranges, "300番: 異なるfps");
            var interlacedScore = await evaluator.EvaluatePartialAsync(interlaced, originalRate,
                QualityMetric.Ssim, ranges, null, CancellationToken.None);
            var deinterlacedScore = await evaluator.EvaluatePartialAsync(interlaced, sameRate,
                QualityMetric.Ssim, ranges, null, CancellationToken.None);
            Check(interlacedScore.Frames.Count == 10 && double.IsFinite(interlacedScore.Average) &&
                deinterlacedScore.Frames.Count == 10 && double.IsFinite(deinterlacedScore.Average),
                "300番: インタレース前後のSSIM算出");
            Console.WriteLine($"300番: フィールド順・約2倍fps・比較条件を確認、解除なし={interlacedScore.Average:F5}、解除後={deinterlacedScore.Average:F5}");
        }

        if (theme is null or 400)
        {
            var source = await probe.ProbeAsync(Video("", "アニメまとめＰＲ_インタレなし29fps.mkv"), CancellationToken.None);
            var ranges = new[] { new EvaluationFrameRange(150, 160) };
            foreach (var (suffix, width, height) in new[]
                { ("1280-720", 1280, 720), ("1280-960", 1280, 960), ("1920-1080", 1920, 1080) })
            {
                var candidate = await probe.ProbeAsync(Video("400_解像度変更テスト",
                    $"アニメまとめＰＲ_インタレなし29fps_H265_{suffix}.mkv"), CancellationToken.None);
                Check(candidate.Width == width && candidate.Height == height &&
                    Math.Abs(candidate.AverageFrameRate - source.AverageFrameRate) < 0.001,
                    $"400番: {suffix}の映像情報");
                ExpectIncompatible(source, candidate, ranges, $"400番: {suffix}の比較不可");
                var frame = await frameReader.ReadFrameAsync(candidate.Path, 150, CancellationToken.None);
                Check(frame.Pixels.Length == width * height * 4, $"400番: {suffix}の復号");
                Console.WriteLine($"400番: {suffix}の復号と比較不可を確認");
            }
        }
    }

    private static void ExpectIncompatible(VideoDescriptor reference, VideoDescriptor candidate,
        IReadOnlyList<EvaluationFrameRange> ranges, string label)
    {
        try
        {
            InputSeekEvaluationService.Validate(reference, candidate, ranges, QualityMetric.Ssim);
            throw new InvalidOperationException($"確認失敗: {label}");
        }
        catch (ArgumentException) { }
    }

    private static async Task<string> FieldOrderAsync(string probePath, string path)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(probePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        foreach (var argument in new[] { "-v", "error", "-select_streams", "v:0",
            "-show_entries", "stream=field_order", "-of", "default=noprint_wrappers=1:nokey=1", path })
            process.StartInfo.ArgumentList.Add(argument);
        process.Start();
        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Check(process.ExitCode == 0, $"フィールド順の取得: {error}");
        return output.Trim();
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"確認失敗: {label}");
    }
}
