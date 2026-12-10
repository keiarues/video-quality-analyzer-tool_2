using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

public enum QualityMetric { Vmaf, Ssim, Psnr, Xpsnr, MsSsim }
public enum QualityEvaluationMethod { Legacy, Full, PartialContinuous, PartialSequential }
public sealed record QualityFrame(long Number, double Value);
public sealed record QualityEvaluationTiming(TimeSpan FfmpegElapsed, TimeSpan AggregationElapsed, TimeSpan FfmpegCpuTime);
public sealed record QualityResult(QualityMetric Metric, double Average, IReadOnlyList<QualityFrame> Frames)
{
    public const int CurrentPartialVersion = 2;
    public EvaluationSelection Selection { get; init; } = EvaluationSelection.Full;
    public int PartialVersion { get; init; }
    public QualityEvaluationMethod Method { get; init; }
    public double? EvaluationFrameRate { get; init; }
    public double FrameRateFor(VideoDescriptor video) => EvaluationFrameRate is > 0 ? EvaluationFrameRate.Value : video.AverageFrameRate;
    public bool IsReusableFor(EvaluationSelection selection) => Selection == selection && (selection.IsPartial
        ? PartialVersion == CurrentPartialVersion && Method is QualityEvaluationMethod.PartialContinuous or QualityEvaluationMethod.PartialSequential
        : Method is QualityEvaluationMethod.Legacy or QualityEvaluationMethod.Full);
    public string MethodDescription => Method switch
    {
        QualityEvaluationMethod.PartialContinuous => $"部分評価v{PartialVersion}・区間シーク連続入力",
        QualityEvaluationMethod.PartialSequential => $"部分評価v{PartialVersion}・先頭復号",
        QualityEvaluationMethod.Full => "全編評価",
        _ => "旧方式"
    };
}

// 評価は外部FFmpegで行い、正常終了した結果だけを返す。
public sealed class QualityEvaluationService(string executable, Action<QualityEvaluationTiming>? timing = null)
{
    public async Task<QualityResult> EvaluateAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, IProgress<TimeSpan>? progress, CancellationToken token)
        => await EvaluateCoreAsync(reference, candidate, metric, progress, token);

    public async Task<QualityResult> EvaluatePartialAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, IReadOnlyList<EvaluationFrameRange> ranges, IProgress<TimeSpan>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Math.Abs(reference.AverageFrameRate - candidate.AverageFrameRate) > 0.001)
            return await new MixedFrameRateEvaluationService(executable, timing)
                .EvaluateAsync(reference, candidate, metric, ranges, progress, token);
        var probe = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(executable))!, "ffprobe.exe");
        if (!File.Exists(probe)) probe = FfprobeService.FindExecutable() ?? throw new InvalidOperationException("FFprobeが見つかりません。");
        var adapter = progress is null ? null : new EvaluationProgressAdapter(progress, reference.AverageFrameRate);
        return await new ContinuousInputEvaluationService(executable, probe, timing)
            .EvaluatePartialAsync(reference, candidate, ranges, metric, adapter, token);
    }

    private sealed class EvaluationProgressAdapter(IProgress<TimeSpan> progress, double fps) : IProgress<InputSeekProgress>
    { public void Report(InputSeekProgress value) => progress.Report(TimeSpan.FromSeconds(value.CompletedFrames / fps)); }

    private async Task<QualityResult> EvaluateCoreAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, IProgress<TimeSpan>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (reference.Width != candidate.Width || reference.Height != candidate.Height)
            throw new InvalidOperationException("評価する動画の解像度をそろえてください。");
        if (Math.Abs(reference.AverageFrameRate - candidate.AverageFrameRate) > 0.001)
            return await new MixedFrameRateEvaluationService(executable, timing)
                .EvaluateAsync(reference, candidate, metric, null, progress, token);
        var directory = Path.Combine(Path.GetTempPath(), "VideoQualityAnalyzer", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var filter = QualityMetricFilter.For(metric);
            const string selection = "setpts=PTS-STARTPTS";
            var arguments = new[] { "-hide_banner", "-loglevel", "error", "-i", Path.GetFullPath(candidate.Path),
                "-i", Path.GetFullPath(reference.Path), "-filter_complex",
                $"[0:v:0]{selection}[dist];[1:v:0]{selection}[ref];{QualityMetricFilter.Inputs(metric)}" + filter,
                "-an", "-progress", "pipe:1", "-f", "null", "-" };
            var ffmpegClock = timing is null ? null : Stopwatch.StartNew();
            using var process = EvaluationProcess.Start(executable, arguments, directory, "FFmpegを起動できません。");
            using var registration = token.Register(() => EvaluationProcess.Kill(process));
            var errors = DrainErrorsAsync(process.StandardError);
            try
            {
                while (await process.StandardOutput.ReadLineAsync(token) is { } line)
                    if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out var microseconds))
                        progress?.Report(TimeSpan.FromTicks(microseconds * 10));
                await process.WaitForExitAsync(token);
            }
            finally
            {
                EvaluationProcess.Kill(process);
                await process.WaitForExitAsync(CancellationToken.None);
                await errors;
            }
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(metric is QualityMetric.Vmaf or QualityMetric.MsSsim
                    ? "VMAF・MS-SSIM評価に失敗しました。FFmpegのlibvmaf対応と動画を確認してください。"
                    : "品質評価に失敗しました。動画とFFmpegを確認してください。");
            ffmpegClock?.Stop();
            var aggregationClock = timing is null ? null : Stopwatch.StartNew();
            void ReportTiming()
            {
                aggregationClock?.Stop();
                if (timing is not null)
                    timing(new(ffmpegClock!.Elapsed, aggregationClock!.Elapsed, process.TotalProcessorTime));
            }
            var result = await QualityMetricFilter.ReadResultAsync(metric, directory, token);
            ReportTiming();
            return result with { Method = QualityEvaluationMethod.Full };
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static async Task DrainErrorsAsync(StreamReader reader)
    {
        var buffer = new char[4096];
        while (await reader.ReadAsync(buffer) > 0) { }
    }

    public static QualityResult ParseStats(QualityMetric metric, string text)
    {
        var frames = new List<QualityFrame>();
        var key = metric switch
        {
            QualityMetric.Ssim => "All",
            QualityMetric.Psnr => "psnr_avg",
            _ => throw new ArgumentException("この指標は別のログ形式を使用します。")
        };
        foreach (var line in text.Split('\n'))
        {
            var number = Regex.Match(line, @"n:\s*(\d+)");
            var value = Regex.Match(line, key + @":\s*([^\s]+)");
            if (number.Success && value.Success && double.TryParse(value.Groups[1].Value,
                NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
                frames.Add(new QualityFrame(long.Parse(number.Groups[1].Value, CultureInfo.InvariantCulture) - 1, parsed));
        }
        if (frames.Count == 0) throw new InvalidDataException("集計可能な評価値がありません（PSNR無限大は集計対象外です）。");
        return new QualityResult(metric, frames.Average(frame => frame.Value), frames);
    }

    public static QualityResult ParseVmaf(string text) => ParseLibvmaf(QualityMetric.Vmaf, text);

    public static QualityResult ParseLibvmaf(QualityMetric metric, string text)
    {
        var key = metric switch
        {
            QualityMetric.Vmaf => "vmaf",
            QualityMetric.MsSsim => "float_ms_ssim",
            _ => throw new ArgumentException("libvmafの指標が不正です。")
        };
        using var json = JsonDocument.Parse(text);
        var frames = json.RootElement.GetProperty("frames").EnumerateArray().Select(frame =>
            new QualityFrame(frame.GetProperty("frameNum").GetInt64(),
                frame.GetProperty("metrics").GetProperty(key).GetDouble())).ToArray();
        if (frames.Length == 0) throw new InvalidDataException("評価値がありません。");
        var average = json.RootElement.TryGetProperty("pooled_metrics", out var pooled)
            ? pooled.GetProperty(key).GetProperty("mean").GetDouble() : frames.Average(frame => frame.Value);
        return new QualityResult(metric, average, frames);
    }
}
