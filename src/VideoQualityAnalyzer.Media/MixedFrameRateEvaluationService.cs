using System.Diagnostics;
using System.Globalization;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

// 異fpsのCFR動画を低い方のfpsにそろえ、全編と部分評価に同じ時刻軸を使う。
public sealed class MixedFrameRateEvaluationService(string executable, Action<QualityEvaluationTiming>? timing = null)
{
    public async Task<QualityResult> EvaluateAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, IReadOnlyList<EvaluationFrameRange>? ranges, IProgress<TimeSpan>? progress,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (reference.IsVariableFrameRate || candidate.IsVariableFrameRate ||
            reference.Width <= 0 || reference.Height <= 0 ||
            reference.Width != candidate.Width || reference.Height != candidate.Height ||
            !double.IsFinite(reference.AverageFrameRate) || !double.IsFinite(candidate.AverageFrameRate) ||
            reference.AverageFrameRate <= 0 || candidate.AverageFrameRate <= 0 ||
            reference.Duration <= TimeSpan.Zero || candidate.Duration <= TimeSpan.Zero)
            throw new ArgumentException("同解像度で長さとfpsが取得できるCFR動画を指定してください。");
        var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
        var duration = Math.Min(reference.Duration.TotalSeconds, candidate.Duration.TotalSeconds);
        var limit = (long)Math.Ceiling(duration * fps - 1e-7);
        if (ranges is { Count: > 0 } && (ranges[0].Start < 0 || ranges[^1].End > limit ||
            ranges.Any(range => range.End <= range.Start) ||
            ranges.Zip(ranges.Skip(1)).Any(pair => pair.First.End > pair.Second.Start)))
            throw new ArgumentException("動画の共通範囲内で、昇順かつ重複しない評価区間を指定してください。");
        if (ranges is { Count: 0 }) throw new ArgumentException("評価区間がありません。");
        var fpsText = fps.ToString("R", CultureInfo.InvariantCulture);
        var durationText = duration.ToString("R", CultureInfo.InvariantCulture);
        var selection = ranges is null ? "" : "," + EvaluationFrameSelector.Sequential(ranges);
        var preparation = $"setpts=PTS-STARTPTS,fps={fpsText},trim=duration={durationText}" + selection +
            $",settb=AVTB,setpts=N/({fpsText}*TB)";
        var metricFilter = metric switch
        {
            QualityMetric.Vmaf => "libvmaf=log_fmt=json:log_path=metric.json:shortest=1",
            QualityMetric.Ssim => "ssim=stats_file=metric.log:shortest=1",
            QualityMetric.Psnr => "psnr=stats_file=metric.log:shortest=1",
            _ => throw new ArgumentException("評価指標が不正です。")
        };
        var directory = Path.Combine(Path.GetTempPath(), "VideoQualityAnalyzer", "mixed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var arguments = new[] { "-hide_banner", "-loglevel", "error", "-i", Path.GetFullPath(candidate.Path),
                "-i", Path.GetFullPath(reference.Path), "-filter_complex",
                $"[0:v:0]{preparation}[d];[1:v:0]{preparation}[r];[d][r]{metricFilter}",
                "-an", "-fps_mode", "passthrough", "-progress", "pipe:1", "-f", "null", "-" };
            var clock = Stopwatch.StartNew();
            using var process = EvaluationProcess.Start(executable, arguments, directory, "FFmpegを起動できません。");
            using var registration = token.Register(() => EvaluationProcess.Kill(process));
            var errors = process.StandardError.ReadToEndAsync();
            try
            {
                while (await process.StandardOutput.ReadLineAsync(token) is { } line)
                    if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out var microseconds))
                        progress?.Report(TimeSpan.FromTicks(microseconds * 10));
                await process.WaitForExitAsync(token);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("異fpsの品質評価に失敗しました: " + await errors);
            }
            finally
            {
                EvaluationProcess.Kill(process);
                await process.WaitForExitAsync(CancellationToken.None);
                await errors;
            }
            token.ThrowIfCancellationRequested();
            clock.Stop();
            var aggregation = Stopwatch.StartNew();
            var parsed = metric == QualityMetric.Vmaf
                ? QualityEvaluationService.ParseVmaf(await File.ReadAllTextAsync(Path.Combine(directory, "metric.json"), token))
                : QualityEvaluationService.ParseStats(metric, await File.ReadAllTextAsync(Path.Combine(directory, "metric.log"), token));
            long[]? numbers = null;
            if (ranges is not null)
            {
                numbers = ranges.SelectMany(range => Enumerable.Range(0, checked((int)(range.End - range.Start)))
                    .Select(offset => range.Start + offset)).ToArray();
                if (parsed.Frames.Any(frame => frame.Number < 0 || frame.Number >= numbers.Length) ||
                    metric != QualityMetric.Psnr && parsed.Frames.Count != numbers.Length)
                    throw new InvalidDataException("部分評価のフレーム数が一致しません。");
            }
            var result = parsed with
            {
                Frames = numbers is null ? parsed.Frames : parsed.Frames.Select(frame => frame with
                    { Number = numbers[checked((int)frame.Number)] }).ToArray(),
                EvaluationFrameRate = fps,
                Method = ranges is null ? QualityEvaluationMethod.Full : QualityEvaluationMethod.PartialSequential,
                PartialVersion = ranges is null ? 0 : QualityResult.CurrentPartialVersion
            };
            aggregation.Stop();
            timing?.Invoke(new(clock.Elapsed, aggregation.Elapsed, process.TotalProcessorTime));
            return result;
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
