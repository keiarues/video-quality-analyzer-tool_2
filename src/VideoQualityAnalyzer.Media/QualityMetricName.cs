namespace VideoQualityAnalyzer.Media;

public static class QualityMetricName
{
    public static string Display(QualityMetric metric) => metric switch
    {
        QualityMetric.Vmaf => "VMAF",
        QualityMetric.Ssim => "SSIM",
        QualityMetric.Psnr => "PSNR",
        QualityMetric.Xpsnr => "XPSNR",
        QualityMetric.MsSsim => "MS-SSIM",
        _ => throw new ArgumentException("評価指標が不正です。")
    };
}
