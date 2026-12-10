using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal static class QualityMetricDisplayOrder
{
    public static QualityMetric[] All { get; } =
        [QualityMetric.Vmaf, QualityMetric.Xpsnr, QualityMetric.MsSsim, QualityMetric.Ssim, QualityMetric.Psnr];

    public static int IndexOf(QualityMetric metric) => Array.IndexOf(All, metric);
    public static QualityMetric At(int index) => All[index];
}
