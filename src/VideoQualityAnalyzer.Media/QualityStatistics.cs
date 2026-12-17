using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

public sealed class QualityStatistics
{
    private readonly double[] sorted;
    public VideoDescriptor Video { get; }
    public string Name => Video.Name;
    public string Group { get; }
    public QualityResult Result { get; }
    public double Rate => Result.FrameRateFor(Video);
    public double Overall => Result.Average;
    public int Count => Math.Max(Result.EvaluatedFrameCount, Result.Frames.Count);
    public int FiniteCount => sorted.Length;
    public long? MinimumFrame { get; }
    public double? MinimumSeconds => Rate > 0 ? MinimumFrame / Rate : null;
    public double? Minimum => sorted.Length == 0 ? null : sorted[0];
    public double? Maximum => sorted.Length == 0 ? null : sorted[^1];
    public double? Median => sorted.Length == 0 ? null :
        (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    public double? P01 => Percentile(1);
    public double? P05 => Percentile(5);
    public double? Deviation { get; }

    public QualityStatistics(VideoDescriptor video, string group, QualityResult result)
    {
        Video = video;
        Group = group;
        Result = result;
        // PSNR・XPSNRの完全一致など有限値のないフレームは分布から除外する。
        sorted = result.Frames.Select(f => f.Value).Where(double.IsFinite).ToArray();
        if (sorted.Length == 0) return;
        Array.Sort(sorted);
        MinimumFrame = result.Frames.Where(f => f.Value == sorted[0]).Min(f => f.Number);
        var mean = sorted.Average();
        Deviation = Math.Sqrt(sorted.Average(v => (v - mean) * (v - mean)));
    }

    public double? Percentile(int percent)
    {
        if (percent is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        return sorted.Length == 0 ? null : sorted[(int)((sorted.Length * (long)percent - 1) / 100)];
    }

    public int Below(double threshold)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (sorted[mid] < threshold) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
