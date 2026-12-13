using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

internal static class EvaluationStartWarning
{
    public static string? Message(VideoDescriptor reference, IEnumerable<VideoDescriptor> candidates)
    {
        var videos = candidates.ToArray();
        var fpsCount = videos.Count(video => Math.Abs(reference.AverageFrameRate - video.AverageFrameRate) > 0.001);
        var rasterCount = videos.Count(video => reference.Width != video.Width || reference.Height != video.Height ||
            Math.Abs(reference.PixelAspectRatio - video.PixelAspectRatio) > 0.000001);
        if (fpsCount == 0 && rasterCount == 0) return null;
        var lines = new List<string> { "元動画と評価条件が異なる動画があります。", "" };
        if (fpsCount > 0)
            lines.Add($"フレームレートが異なる動画（{fpsCount}本）は、低い方のfpsに合わせて評価します。");
        if (rasterCount > 0)
            lines.Add($"解像度や画素の縦横比が異なる動画（{rasterCount}本）は、元動画と同じ表示サイズに伸縮して評価します。");
        return string.Join(Environment.NewLine, lines);
    }
}
