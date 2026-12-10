using System.Globalization;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

internal static class ComparisonAvailability
{
    public static string? UnavailableMessage(VideoDescriptor? left, VideoDescriptor? right)
    {
        if (left is null || right is null) return "表示する動画を2本選択してください。";
        var reasons = new List<string>();
        if (left.Width != right.Width || left.Height != right.Height)
            reasons.Add($"2本の動画の解像度が異なります（{left.Width}×{left.Height}／{right.Width}×{right.Height}）。");
        if (left.IsVariableFrameRate || right.IsVariableFrameRate)
            reasons.Add("可変フレームレートの動画には対応していません。");
        if (!double.IsFinite(left.AverageFrameRate) || !double.IsFinite(right.AverageFrameRate) ||
            left.AverageFrameRate <= 0 || right.AverageFrameRate <= 0)
            reasons.Add("2本の動画のフレームレートを取得できません。");
        else if (Math.Abs(left.AverageFrameRate - right.AverageFrameRate) >= 0.001)
            reasons.Add($"2本の動画のフレームレートが異なります（{Rate(left.AverageFrameRate)} fps／{Rate(right.AverageFrameRate)} fps）。");
        return reasons.Count == 0 ? null : "ワイプ・ヒートマップは表示できません。\n" + string.Join("\n", reasons);
    }

    private static string Rate(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
