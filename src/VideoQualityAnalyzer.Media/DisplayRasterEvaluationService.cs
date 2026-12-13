using System.Diagnostics;
using System.Globalization;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

// 元動画の表示形状を共通の正方画素格子とし、両側を指標の前で同じ組数にそろえる。
public sealed class DisplayRasterEvaluationService(string executable, Action<QualityEvaluationTiming>? timing = null)
{
    public static bool RequiresNormalization(VideoDescriptor reference, VideoDescriptor candidate) =>
        reference.Width != candidate.Width || reference.Height != candidate.Height ||
        Math.Abs(reference.PixelAspectRatio - 1) > 0.000001 ||
        Math.Abs(candidate.PixelAspectRatio - 1) > 0.000001;

    public static string RasterDescription(VideoDescriptor reference, VideoDescriptor candidate)
    {
        var grid = RequiresNormalization(reference, candidate)
            ? $"表示画素 {TargetWidth(reference)}×{reference.Height}・SAR 1:1・bicubic"
            : $"記録画素 {reference.Width}×{reference.Height}・SAR 1:1";
        var referenceSar = reference.PixelAspectRatio.ToString("R", CultureInfo.InvariantCulture);
        var candidateSar = candidate.PixelAspectRatio.ToString("R", CultureInfo.InvariantCulture);
        return $"{grid}（元{reference.Width}×{reference.Height}・SAR {referenceSar}、" +
            $"比較{candidate.Width}×{candidate.Height}・SAR {candidateSar}）";
    }

    public static int TargetWidth(VideoDescriptor reference)
    {
        var width = reference.Width * reference.PixelAspectRatio;
        if (!double.IsFinite(width) || width < 2 || width > 16384)
            throw new ArgumentException("元動画の表示幅を取得できません。");
        var rounded = checked((int)Math.Round(width));
        if (rounded % 2 != 0 || reference.Height % 2 != 0)
            throw new NotSupportedException("表示画素の品質評価は偶数の解像度に対応します。");
        return rounded;
    }

    public Task<QualityResult> EvaluateAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, int frameLimit, EvaluationFrameRange? range, CancellationToken token) =>
        EvaluateCoreAsync(reference, candidate, metric, frameLimit, range is null ? null : [range], null, token);

    public Task<QualityResult> EvaluateAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, IReadOnlyList<EvaluationFrameRange>? ranges, IProgress<TimeSpan>? progress,
        CancellationToken token)
    {
        var mixed = Math.Abs(reference.AverageFrameRate - candidate.AverageFrameRate) > 0.001;
        var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
        var limit = mixed
            ? (long)Math.Ceiling(Math.Min(reference.Duration.TotalSeconds, candidate.Duration.TotalSeconds) * fps - 1e-7)
            : Math.Min(EvaluationSelection.FrameCount(reference), EvaluationSelection.FrameCount(candidate));
        return EvaluateCoreAsync(reference, candidate, metric, limit, ranges, progress, token);
    }

    private async Task<QualityResult> EvaluateCoreAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, long frameLimit, IReadOnlyList<EvaluationFrameRange>? ranges,
        IProgress<TimeSpan>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (frameLimit <= 0 || ranges is { Count: 0 } || ranges is not null &&
            (ranges.Any(range => range.Start < 0 || range.End <= range.Start ||
                range.End > frameLimit || range.End - range.Start > int.MaxValue) ||
             ranges.Zip(ranges.Skip(1)).Any(pair => pair.First.End > pair.Second.Start)))
            throw new ArgumentException("評価フレーム範囲が不正です。");
        if (reference.Height <= 0 || candidate.Width <= 0 || candidate.Height <= 0 ||
            reference.IsVariableFrameRate || candidate.IsVariableFrameRate ||
            reference.AverageFrameRate <= 0 || candidate.AverageFrameRate <= 0)
            throw new ArgumentException("表示画素の品質評価はCFR動画を対象とします。");

        if (!Enum.IsDefined(metric)) throw new ArgumentException("評価指標が不正です。");
        var width = TargetWidth(reference);
        var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
        var fpsText = fps.ToString("R", CultureInfo.InvariantCulture);
        var mixed = Math.Abs(reference.AverageFrameRate - candidate.AverageFrameRate) > 0.001;
        var numbers = ranges?.SelectMany(range => Enumerable.Range(0, checked((int)(range.End - range.Start)))
            .Select(offset => range.Start + offset)).ToArray();
        var directory = Path.Combine(Path.GetTempPath(), "VideoQualityAnalyzer", "display-raster-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string Prepare()
            {
                var selection = ranges is null ? "" : ",select='" +
                    string.Join("+", ranges.Select(range => $"between(n,{range.Start},{range.End - 1})")) + "'";
                return "setpts=PTS-STARTPTS," + (mixed ? $"fps={fpsText}," : "") +
                    $"trim=end_frame={frameLimit}{selection},settb=AVTB,setpts=N/({fpsText}*TB)," +
                    $"scale={width}:{reference.Height}:flags=bicubic,setsar=1,format=yuv420p";
            }
            var preparation = Prepare();
            var filter = $"[0:v:0]{preparation}[d];[1:v:0]{preparation}[r];" +
                QualityMetricFilter.Inputs(metric, true) + QualityMetricFilter.For(metric, singleThread: true);
            var arguments = new[] { "-hide_banner", "-loglevel", metric == QualityMetric.Psnr ? "info" : "error",
                "-nostats", "-i", Path.GetFullPath(candidate.Path), "-i", Path.GetFullPath(reference.Path),
                "-filter_complex", filter, "-an", "-fps_mode", "passthrough", "-progress", "pipe:1", "-f", "null", "-" };
            var clock = Stopwatch.StartNew();
            using var process = EvaluationProcess.Start(executable, arguments, directory, "表示画素の評価用FFmpegを起動できません。");
            using var registration = token.Register(() => EvaluationProcess.Kill(process));
            var stderr = process.StandardError.ReadToEndAsync();
            try
            {
                while (await process.StandardOutput.ReadLineAsync(token) is { } line)
                    if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out var microseconds))
                        progress?.Report(TimeSpan.FromTicks(microseconds * 10));
                await process.WaitForExitAsync(token);
            }
            finally { EvaluationProcess.Kill(process); await process.WaitForExitAsync(CancellationToken.None); await stderr; }
            var output = await stderr;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"表示画素の品質評価に失敗しました（終了コード{process.ExitCode}）。");
            clock.Stop();
            var aggregation = Stopwatch.StartNew();
            var result = await QualityMetricFilter.ReadResultAsync(metric, directory, token, output);
            var expected = numbers?.LongLength ?? frameLimit;
            if (result.EvaluatedFrameCount != expected ||
                result.Frames.Any(frame => frame.Number < 0 || frame.Number >= expected))
                throw new InvalidDataException($"評価組数が一致しません（期待{expected}、実際{result.EvaluatedFrameCount}）。");
            var completed = result with
            {
                Frames = numbers is null ? result.Frames : result.Frames.Select(frame =>
                    frame with { Number = numbers[checked((int)frame.Number)] }).ToArray(),
                EvaluationFrameRate = fps,
                EvaluationRasterDescription = RasterDescription(reference, candidate),
                Method = ranges is null ? QualityEvaluationMethod.Full : QualityEvaluationMethod.PartialSequential,
                PartialVersion = ranges is null ? 0 : QualityResult.CurrentPartialVersion
            };
            aggregation.Stop();
            timing?.Invoke(new(clock.Elapsed, aggregation.Elapsed, process.TotalProcessorTime));
            return completed;
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
