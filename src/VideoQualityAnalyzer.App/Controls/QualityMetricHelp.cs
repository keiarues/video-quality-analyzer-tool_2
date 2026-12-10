using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal static class QualityMetricHelp
{
    public static string GetText(QualityMetric metric) => metric switch
    {
        QualityMetric.Vmaf => "VMAF：複数の特徴から、人が感じる映像品質を推定する指標です。一般に0～100で、大きいほど元動画に近い品質と評価します。libvmaf対応のFFmpegが必要です。",
        QualityMetric.Ssim => "SSIM：元動画と比較動画の明るさ・コントラスト・構造の類似度を評価します。1に近いほど似ています。",
        QualityMetric.Psnr => "PSNR：元動画との画素の誤差を、dB（デシベル）で表します。大きいほど誤差が小さいことを示します。完全一致による無限大は現在の平均集計から除外します。",
        QualityMetric.Xpsnr => "XPSNR：見え方を考慮した画素誤差をdBで表します。フレームごとはY・U・Vの有限値の最小値を表示し、その算術平均を集計します。完全一致の無限大は除外します。",
        QualityMetric.MsSsim => "MS-SSIM：複数の縮尺で構造の類似度を評価します。1に近いほど似ています。libvmaf対応のFFmpegが必要です。",
        _ => throw new ArgumentException("評価指標が不正です。")
    };
}
