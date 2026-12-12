using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

// 評価値を変更せず、描画に使う連続区間ごとの移動平均を返す。
internal static class FrameGraphSmoothing
{
    public static QualityFrame[] Average(IReadOnlyList<QualityFrame> frames, double frameRate)
    {
        if (frames.Count == 0) return [];
        if (!double.IsFinite(frameRate) || frameRate <= 0) return frames.ToArray();
        var radius = (int)Math.Clamp(Math.Round(frameRate / 2, MidpointRounding.AwayFromZero), 0, 10000);
        var output = new QualityFrame[frames.Count];
        for (var start = 0; start < frames.Count;)
        {
            var end = start + 1;
            while (end < frames.Count && frames[end].Number == frames[end - 1].Number + 1) end++;
            var sums = new double[end - start + 1];
            var counts = new int[sums.Length];
            for (var index = start; index < end; index++)
            {
                var finite = double.IsFinite(frames[index].Value);
                sums[index - start + 1] = sums[index - start] + (finite ? frames[index].Value : 0);
                counts[index - start + 1] = counts[index - start] + (finite ? 1 : 0);
            }
            for (var index = start; index < end; index++)
            {
                var first = Math.Max(start, index - radius) - start;
                var last = Math.Min(end, index + radius + 1) - start;
                var count = counts[last] - counts[first];
                output[index] = new QualityFrame(frames[index].Number,
                    count > 0 ? (sums[last] - sums[first]) / count : double.NaN);
            }
            start = end;
        }
        return output;
    }
}
