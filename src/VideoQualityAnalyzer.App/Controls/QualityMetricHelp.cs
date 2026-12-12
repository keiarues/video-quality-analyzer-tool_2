using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal static class QualityMetricHelp
{
    public static string GetText(QualityMetric metric) => metric switch
    {
        QualityMetric.Vmaf => "VMAF：複数の特徴から、人が感じる映像品質を推定する指標です。一般に0～100で、大きいほど元動画に近い品質と評価します。",
        QualityMetric.Ssim => "SSIM：元動画と比較動画の明るさ・コントラスト・構造の類似度を評価します。1に近いほど似ています。",
        QualityMetric.Psnr => "PSNR：元動画との画素の誤差をdBで表します。全体値はFFmpegと同じく全フレームの画素誤差を平均してからdBに変換します。完全一致のみなら∞です。",
        QualityMetric.Xpsnr => "XPSNR：見え方を考慮した画素誤差をdBで表します。フレームグラフはY・U・Vの最低値、全体値はFFmpegが集計した各色成分のうち最低値を表示します。完全一致のみなら∞です。",
        _ => throw new ArgumentException("評価指標が不正です。")
    };
}
