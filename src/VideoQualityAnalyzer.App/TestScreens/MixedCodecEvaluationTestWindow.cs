using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public sealed class MixedCodecEvaluationTestWindow : Window
{
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };

    public MixedCodecEvaluationTestWindow(bool automatic, string[] paths)
    {
        if (paths.Length != 2) throw new ArgumentException("元動画と比較動画を2本指定してください。");
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "異fps・異コーデック品質評価検証";
        Width = 760;
        Height = 260;
        Content = new StackPanel { Margin = new Thickness(12), Children =
        {
            new TextBlock { Text = "冒頭3秒を低い方のfpsで評価し、全編・部分評価のフレーム番号を照合します。", Margin = new Thickness(0, 0, 0, 8) },
            status
        } };
        Loaded += async (_, _) =>
        {
            try
            {
                var probePath = FfprobeService.FindExecutable() ?? throw new FileNotFoundException("FFprobeが見つかりません。");
                var executable = FfmpegRgbReader.FindExecutable() ?? throw new FileNotFoundException("FFmpegが見つかりません。");
                var probe = new FfprobeService(probePath);
                var reference = (await probe.ProbeAsync(paths[0], CancellationToken.None)) with { Duration = TimeSpan.FromSeconds(3), TotalFrames = null };
                var candidate = (await probe.ProbeAsync(paths[1], CancellationToken.None)) with { Duration = TimeSpan.FromSeconds(3), TotalFrames = null };
                if (reference.Codec == candidate.Codec || Math.Abs(reference.AverageFrameRate - candidate.AverageFrameRate) < 0.001)
                    throw new InvalidDataException("異なるコーデックとfpsの組を指定してください。");
                var evaluator = new QualityEvaluationService(executable);
                var results = new Dictionary<QualityMetric, QualityResult>();
                foreach (var metric in Enum.GetValues<QualityMetric>())
                {
                    status.Text = $"{metric}を評価中...";
                    results[metric] = await evaluator.EvaluateAsync(reference, candidate, metric, null, CancellationToken.None);
                }
                var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
                var expected = (int)Math.Ceiling(3 * fps - 1e-7);
                if (results.Values.Any(result => result.EvaluationFrameRate != fps ||
                    result.Frames.Count != expected || result.Frames[^1].Number != expected - 1))
                    throw new InvalidDataException("全編評価の共通fps・フレーム数が不正です。");
                var ranges = new[] { new EvaluationFrameRange(0, 12), new EvaluationFrameRange(expected / 2, expected / 2 + 12) };
                var partial = await evaluator.EvaluatePartialAsync(reference, candidate, QualityMetric.Ssim, ranges, null, CancellationToken.None);
                var numbers = ranges.SelectMany(range => Enumerable.Range((int)range.Start, (int)(range.End - range.Start))).Select(number => (long)number).ToArray();
                if (partial.Method != QualityEvaluationMethod.PartialSequential ||
                    !partial.Frames.Select(frame => frame.Number).SequenceEqual(numbers) ||
                    partial.Frames.Any(frame => Math.Abs(frame.Value - results[QualityMetric.Ssim].Frames[(int)frame.Number].Value) > 0.000001))
                    throw new InvalidDataException("部分評価の番号・SSIM値が全編評価と一致しません。");
                var reversed = await evaluator.EvaluateAsync(candidate, reference, QualityMetric.Ssim, null, CancellationToken.None);
                if (reversed.EvaluationFrameRate != fps || reversed.Frames.Count != expected)
                    throw new InvalidDataException("左右を逆にすると低い方のfpsを選べません。");
                status.Text = $"合格：{reference.Codec} {reference.AverageFrameRate:F3} fps / {candidate.Codec} {candidate.AverageFrameRate:F3} fps\n" +
                    $"共通 {fps:F3} fps、全編{expected}組、部分{partial.Frames.Count}組。SSIM {results[QualityMetric.Ssim].Average:F6}、VMAF {results[QualityMetric.Vmaf].Average:F3}、PSNR {results[QualityMetric.Psnr].Average:F3}";
                if (!automatic) return;
                var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/frame-rate-feasibility"));
                Directory.CreateDirectory(output);
                await File.WriteAllTextAsync(Path.Combine(output, "mixed-codec-dedicated.json"), JsonSerializer.Serialize(new
                {
                    ReferenceCodec = reference.Codec, CandidateCodec = candidate.Codec, ReferenceFps = reference.AverageFrameRate,
                    CandidateFps = candidate.AverageFrameRate, EvaluationFps = fps, FullFrames = expected,
                    PartialFrames = partial.Frames.Count, ReversedFps = reversed.EvaluationFrameRate,
                    Ssim = results[QualityMetric.Ssim].Average, Vmaf = results[QualityMetric.Vmaf].Average,
                    Psnr = results[QualityMetric.Psnr].Average
                }, new JsonSerializerOptions { WriteIndented = true }));
                Application.Current.Shutdown(0);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                status.Text = error.Message;
                if (automatic) Application.Current.Shutdown(1);
            }
        };
    }
}
