using System.Globalization;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

// 異解像度の品質評価を通常画面へ組み込む前に、表示画素へそろえた値を検証する。
public sealed class DisplayRasterEvaluationExperiment(string executable)
{
    public static int TargetWidth(VideoDescriptor reference)
    {
        var width = reference.Width * reference.PixelAspectRatio;
        if (!double.IsFinite(width) || width < 2 || width > 16384)
            throw new ArgumentException("元動画の表示幅を取得できません。");
        var rounded = checked((int)Math.Round(width));
        if (rounded % 2 != 0 || reference.Height % 2 != 0)
            throw new NotSupportedException("検証画面は偶数の表示解像度に対応します。");
        return rounded;
    }

    public async Task<QualityResult> EvaluateAsync(VideoDescriptor reference, VideoDescriptor candidate,
        QualityMetric metric, int frameLimit, EvaluationFrameRange? range, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (frameLimit <= 0 || range is { Start: < 0 } || range is { End: <= 0 } ||
            range is not null && (range.End <= range.Start || range.End > frameLimit))
            throw new ArgumentException("評価フレーム範囲が不正です。");
        if (reference.Height <= 0 || candidate.Width <= 0 || candidate.Height <= 0 ||
            reference.IsVariableFrameRate || candidate.IsVariableFrameRate ||
            reference.AverageFrameRate <= 0 || candidate.AverageFrameRate <= 0)
            throw new ArgumentException("検証画面はCFRの映像を対象とします。");

        var width = TargetWidth(reference);
        var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
        var fpsText = fps.ToString("R", CultureInfo.InvariantCulture);
        var mixed = Math.Abs(reference.AverageFrameRate - candidate.AverageFrameRate) > 0.001;
        var directory = Path.Combine(Path.GetTempPath(), "VideoQualityAnalyzer", "display-raster-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string Prepare()
            {
                var selection = range is null ? "" : $",select='between(n,{range.Start},{range.End - 1})'";
                return "setpts=PTS-STARTPTS," + (mixed ? $"fps={fpsText}," : "") +
                    $"trim=end_frame={frameLimit}{selection},settb=AVTB,setpts=N/({fpsText}*TB)," +
                    $"scale={width}:{reference.Height}:flags=bicubic,setsar=1,format=yuv420p";
            }
            var preparation = Prepare();
            var filter = $"[0:v:0]{preparation}[d];[1:v:0]{preparation}[r];" +
                QualityMetricFilter.Inputs(metric, true) + QualityMetricFilter.For(metric, singleThread: true);
            var arguments = new[] { "-hide_banner", "-loglevel", metric == QualityMetric.Psnr ? "info" : "error",
                "-nostats", "-i", Path.GetFullPath(candidate.Path), "-i", Path.GetFullPath(reference.Path),
                "-filter_complex", filter, "-an", "-fps_mode", "passthrough", "-f", "null", "-" };
            using var process = EvaluationProcess.Start(executable, arguments, directory, "検証用FFmpegを起動できません。");
            using var registration = token.Register(() => EvaluationProcess.Kill(process));
            var stdout = process.StandardOutput.ReadToEndAsync(token);
            var stderr = process.StandardError.ReadToEndAsync(token);
            try { await process.WaitForExitAsync(token); }
            finally { EvaluationProcess.Kill(process); await process.WaitForExitAsync(CancellationToken.None); }
            await stdout;
            var output = await stderr;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"表示画素の品質評価に失敗しました（終了コード{process.ExitCode}）。");
            var result = await QualityMetricFilter.ReadResultAsync(metric, directory, token, output);
            var expected = range is null ? frameLimit : checked((int)(range.End - range.Start));
            if (result.EvaluatedFrameCount != expected)
                throw new InvalidDataException($"評価組数が一致しません（期待{expected}、実際{result.EvaluatedFrameCount}）。");
            return result with
            {
                Frames = range is null ? result.Frames : result.Frames.Select(frame =>
                    frame with { Number = frame.Number + range.Start }).ToArray(),
                EvaluationFrameRate = fps,
                Method = range is null ? QualityEvaluationMethod.Full : QualityEvaluationMethod.PartialSequential,
                PartialVersion = range is null ? 0 : QualityResult.CurrentPartialVersion
            };
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
