using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

internal static class ComparisonAvailability
{
    public static string? UnavailableMessage(VideoDescriptor? left, VideoDescriptor? right)
    {
        if (left is null || right is null) return "表示する動画を2本選択してください。";
        var reasons = new List<string>();
        if (left.Width <= 0 || left.Height <= 0 || right.Width <= 0 || right.Height <= 0)
            reasons.Add("2本の動画の解像度を取得できません。");
        if (!double.IsFinite(left.PixelAspectRatio) || !double.IsFinite(right.PixelAspectRatio) ||
            left.PixelAspectRatio <= 0 || right.PixelAspectRatio <= 0)
            reasons.Add("2本の動画の画素の縦横比を取得できません。");
        if (left.IsVariableFrameRate || right.IsVariableFrameRate)
            reasons.Add("可変フレームレートの動画には対応していません。");
        if (!double.IsFinite(left.AverageFrameRate) || !double.IsFinite(right.AverageFrameRate) ||
            left.AverageFrameRate <= 0 || right.AverageFrameRate <= 0)
            reasons.Add("2本の動画のフレームレートを取得できません。");
        return reasons.Count == 0 ? null : "ワイプ・ヒートマップは表示できません。\n" + string.Join("\n", reasons);
    }
}
