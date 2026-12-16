using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

// 無関係な方式の値を含めず、設定画面から取得した評価条件を結果の識別に使う。
public sealed record EvaluationSelection(PartialEvaluationMode? Mode = null, double StartSeconds = 0,
    double EndSeconds = 0, double PeriodSeconds = 0, double LengthSeconds = 0, int Count = 0)
{
    public static EvaluationSelection Full { get; } = new();
    public long? FrameLimit { get; init; }
    public bool IsPartial => Mode is not null;
    public static long FrameCount(VideoDescriptor video)
    {
        if (video.TotalFrames is > 0) return video.TotalFrames.Value;
        if (!double.IsFinite(video.AverageFrameRate) || video.AverageFrameRate <= 0 || video.Duration <= TimeSpan.Zero)
            throw new ArgumentException("動画の長さとフレームレートを確認してください。");
        return (long)Math.Ceiling(video.Duration.TotalSeconds * video.AverageFrameRate - 1e-7);
    }

    public EvaluationSelection WithComparisonTimeline(VideoDescriptor reference, IEnumerable<VideoDescriptor> candidates)
    {
        if (!IsPartial) return Full;
        var referenceFrames = FrameCount(reference);
        if (!double.IsFinite(reference.AverageFrameRate) || reference.AverageFrameRate <= 0)
            throw new ArgumentException("動画の長さとフレームレートを確認してください。");
        var commonFrames = candidates.Select(video =>
            {
                if (!double.IsFinite(video.AverageFrameRate) || video.AverageFrameRate <= 0)
                    throw new ArgumentException("動画の長さとフレームレートを確認してください。");
                return Math.Abs(video.AverageFrameRate - reference.AverageFrameRate) <= 0.001 ? FrameCount(video) :
                    (long)Math.Ceiling(FrameCount(video) / video.AverageFrameRate * reference.AverageFrameRate - 1e-7);
            })
            .Append(referenceFrames).Min();
        return this with { FrameLimit = commonFrames < referenceFrames ? commonFrames : null };
    }

    public IReadOnlyList<EvaluationFrameRange>? CreatePlanForPair(VideoDescriptor reference, VideoDescriptor candidate)
    {
        if (Mode is not { } mode) return null;
        if (!double.IsFinite(reference.AverageFrameRate) || !double.IsFinite(candidate.AverageFrameRate) ||
            reference.AverageFrameRate <= 0 || candidate.AverageFrameRate <= 0)
            throw new ArgumentException("動画の長さとフレームレートを確認してください。");
        var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
        var duration = Math.Min(reference.Duration.TotalSeconds, candidate.Duration.TotalSeconds);
        if (FrameLimit is { } limit) duration = Math.Min(duration, limit / reference.AverageFrameRate);
        var timeline = reference with
        {
            AverageFrameRate = fps,
            NominalFrameRate = fps,
            Duration = TimeSpan.FromSeconds(duration),
            TotalFrames = (long)Math.Ceiling(duration * fps - 1e-7)
        };
        return PartialEvaluationPlan.Create(timeline, mode, StartSeconds, EndSeconds, PeriodSeconds, LengthSeconds, Count);
    }

    public IReadOnlyList<EvaluationFrameRange>? CreatePlan(VideoDescriptor reference) => Mode is { } mode
        ? PartialEvaluationPlan.Create(FrameLimit is { } limit ? reference with
        {
            TotalFrames = limit,
            Duration = TimeSpan.FromSeconds(Math.Min(reference.Duration.TotalSeconds, limit / reference.AverageFrameRate))
        } : reference, mode, StartSeconds, EndSeconds, PeriodSeconds, LengthSeconds, Count) : null;
    public IReadOnlyList<EvaluationFrameRange> PlaybackRanges(VideoDescriptor reference, VideoDescriptor left, VideoDescriptor right)
    {
        if (!IsPartial) return [];
        var rate = Math.Min(left.AverageFrameRate, right.AverageFrameRate);
        // 比較動画同士では各評価区間を再生時刻軸へ移し、両方が評価済みの部分だけを残す。
        EvaluationFrameRange[] ConvertRanges(VideoDescriptor video)
        {
            var fps = Math.Min(reference.AverageFrameRate, video.AverageFrameRate);
            var ranges = Math.Abs(reference.AverageFrameRate - video.AverageFrameRate) > 0.001
                ? CreatePlanForPair(reference, video)! : CreatePlan(reference)!;
            long Boundary(long frame) => (long)Math.Ceiling(frame * rate / fps - 1e-7);
            return ranges.Select(r => new EvaluationFrameRange(Boundary(r.Start), Boundary(r.End)))
                .Where(r => r.Start < r.End).ToArray();
        }
        if (left.Id == reference.Id) return ConvertRanges(right);
        if (right.Id == reference.Id) return ConvertRanges(left);
        var a = ConvertRanges(left);
        var b = ConvertRanges(right);
        var common = new List<EvaluationFrameRange>();
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            var start = Math.Max(a[i].Start, b[j].Start);
            var end = Math.Min(a[i].End, b[j].End);
            if (start < end) common.Add(new(start, end));
            if (a[i].End <= b[j].End) i++;
            else j++;
        }
        return common;
    }
    public string Description => (Mode switch
    {
        PartialEvaluationMode.TimeRange => FormattableString.Invariant($"時間範囲指定：{StartSeconds:G}～{EndSeconds:G}秒"),
        PartialEvaluationMode.Periodic => FormattableString.Invariant($"周期指定：{PeriodSeconds:G}秒ごとに{LengthSeconds:G}秒"),
        PartialEvaluationMode.Uniform => FormattableString.Invariant($"均等配置：{LengthSeconds:G}秒×{Count}区間"),
        _ => "全編評価"
    }) + (FrameLimit is { } limit ? $"（共通範囲：{limit}フレーム）" : "");
}
