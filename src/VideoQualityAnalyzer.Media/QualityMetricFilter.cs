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
        QualityMetric.Vmaf => Libvmaf("", singleThread),
        QualityMetric.MsSsim => Libvmaf("feature=name=float_ms_ssim:", singleThread),
        QualityMetric.Ssim => "ssim=stats_file=metric.log:shortest=1",
        QualityMetric.Psnr => "psnr=stats_file=metric.log:shortest=1",
        QualityMetric.Xpsnr => "xpsnr=stats_file=metric.log:shortest=1",
        _ => throw new ArgumentException("評価指標が不正です。")
    };

    private static string Libvmaf(string feature, bool singleThread) =>
        $"libvmaf={feature}log_fmt=json:log_path=metric.json:" + (singleThread ? "n_threads=1:" : "") + "shortest=1";

    public static async Task<QualityResult> ReadResultAsync(QualityMetric metric, string directory, CancellationToken token)
    {
        if (metric is QualityMetric.Vmaf or QualityMetric.MsSsim)
            return QualityEvaluationService.ParseLibvmaf(metric,
                await File.ReadAllTextAsync(Path.Combine(directory, "metric.json"), token));
        var log = await File.ReadAllTextAsync(Path.Combine(directory, "metric.log"), token);
        return metric == QualityMetric.Xpsnr ? ParseXpsnr(log) : QualityEvaluationService.ParseStats(metric, log);
    }

    public static QualityResult ParseXpsnr(string text)
    {
        var frames = new List<QualityFrame>();
        foreach (var line in text.Split('\n'))
        {
            var number = Regex.Match(line, @"n:\s*(\d+)");
            if (!number.Success) continue;
            var values = Regex.Matches(line, @"XPSNR\s+[yuvrgb]:\s*([^\s]+)")
                .Select(match => double.TryParse(match.Groups[1].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? (double?)value : null)
                .ToArray();
            // 色成分のうち最も低い有限値を、そのフレームの代表値とする。
            if (values.Length == 3 && values.Any(value => value.HasValue))
                frames.Add(new(long.Parse(number.Groups[1].Value, CultureInfo.InvariantCulture) - 1,
                    values.Where(value => value.HasValue).Min(value => value!.Value)));
        }
        if (frames.Count == 0) throw new InvalidDataException("集計可能なXPSNR値がありません（完全一致の無限大は集計対象外です）。");
        return new(QualityMetric.Xpsnr, frames.Average(frame => frame.Value), frames);
    }
}
