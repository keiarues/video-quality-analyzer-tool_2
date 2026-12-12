using System.Globalization;
using System.Text.RegularExpressions;

namespace VideoQualityAnalyzer.Media;

public static class QualityMetricFilter
{
    public static string Inputs(QualityMetric metric, bool shortNames = false) => (metric, shortNames) switch
    {
        (QualityMetric.Xpsnr, true) => "[r][d]",
        (QualityMetric.Xpsnr, false) => "[ref][dist]",
        (_, true) => "[d][r]",
        _ => "[dist][ref]"
    };

    public static string For(QualityMetric metric, bool singleThread = false) => metric switch
    {
        QualityMetric.Vmaf => Libvmaf(singleThread),
        QualityMetric.Ssim => "ssim=stats_file=metric.log:shortest=1",
        QualityMetric.Psnr => "psnr=stats_file=metric.log:shortest=1",
        QualityMetric.Xpsnr => "xpsnr=stats_file=metric.log:shortest=1",
        _ => throw new ArgumentException("評価指標が不正です。")
    };

    private static string Libvmaf(bool singleThread) =>
        "libvmaf=log_fmt=json:log_path=metric.json:" + (singleThread ? "n_threads=1:" : "") + "shortest=1";

    public static async Task<QualityResult> ReadResultAsync(QualityMetric metric, string directory, CancellationToken token,
        string? ffmpegOutput = null)
    {
        if (metric == QualityMetric.Vmaf)
            return QualityEvaluationService.ParseVmaf(
                await File.ReadAllTextAsync(Path.Combine(directory, "metric.json"), token));
        var log = await File.ReadAllTextAsync(Path.Combine(directory, "metric.log"), token);
        return metric == QualityMetric.Xpsnr ? ParseXpsnr(log) : QualityEvaluationService.ParseStats(metric, log, ffmpegOutput);
    }

    public static QualityResult ParseXpsnr(string text)
    {
        var frames = new List<QualityFrame>();
        var evaluatedFrames = 0;
        foreach (var line in text.Split('\n'))
        {
            var number = Regex.Match(line, @"n:\s*(\d+)");
            if (!number.Success) continue;
            evaluatedFrames++;
            var values = Regex.Matches(line, @"XPSNR\s+[yuvrgb]:\s*([^\s]+)")
                .Select(match => double.TryParse(match.Groups[1].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? (double?)value : null)
                .ToArray();
            // 色成分のうち最も低い有限値を、そのフレームの代表値とする。
            if (values.Length == 3 && values.Any(value => value.HasValue))
                frames.Add(new(long.Parse(number.Groups[1].Value, CultureInfo.InvariantCulture) - 1,
                    values.Where(value => value.HasValue).Min(value => value!.Value)));
        }
        if (evaluatedFrames == 0) throw new InvalidDataException("XPSNRの評価フレームがありません。");
        var summary = Regex.Match(text, @"XPSNR average,\s*\d+ frames[^\r\n]*\(minimum:\s*([^\s)]+)");
        if (!summary.Success) throw new InvalidDataException("XPSNRの全体集計値を取得できません。");
        if (summary.Groups[1].Value.Equals("inf", StringComparison.OrdinalIgnoreCase))
            return new(QualityMetric.Xpsnr, double.PositiveInfinity, frames) { EvaluatedFrameCount = evaluatedFrames };
        if (!double.TryParse(summary.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var average) || !double.IsFinite(average))
            throw new InvalidDataException("XPSNRの全体集計値を取得できません。");
        return new(QualityMetric.Xpsnr, average, frames) { EvaluatedFrameCount = evaluatedFrames };
    }
}
