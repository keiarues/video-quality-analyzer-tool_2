using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

// 非正方画素の元動画を表示画素へ正規化し、異解像度の評価を通常画面から独立して検証する。
public sealed class DisplayRasterEvaluationTestWindow : Window
{
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };

    public DisplayRasterEvaluationTestWindow(bool automatic, string[] paths)
    {
        if (paths.Length != 2) throw new ArgumentException("元動画と比較動画を2本指定してください。");
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "異解像度・表示画素の品質評価検証";
        Width = 780;
        Height = 260;
        Content = new StackPanel { Margin = new Thickness(16), Children =
        {
            new TextBlock { Text = "元動画の表示形状で冒頭の全指標と部分区間を検証します。", Margin = new Thickness(0, 0, 0, 12) },
            status
        } };
        Loaded += async (_, _) =>
        {
            try
            {
                var probePath = FfprobeService.FindExecutable() ?? throw new FileNotFoundException("FFprobeが見つかりません。");
                var executable = FfmpegRgbReader.FindExecutable() ?? throw new FileNotFoundException("FFmpegが見つかりません。");
                var probe = new FfprobeService(probePath);
                var reference = await probe.ProbeAsync(paths[0], CancellationToken.None);
                var candidate = await probe.ProbeAsync(paths[1], CancellationToken.None);
                var targetWidth = DisplayRasterEvaluationService.TargetWidth(reference);
                var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
                var limit = Math.Min(90, (int)Math.Floor(Math.Min(reference.Duration.TotalSeconds,
                    candidate.Duration.TotalSeconds) * fps + 0.0001));
                if (limit < 12) throw new InvalidDataException("12フレーム以上の共通範囲が必要です。");
                var evaluator = new DisplayRasterEvaluationService(executable);
                var results = new Dictionary<QualityMetric, QualityResult>();
                foreach (var metric in Enum.GetValues<QualityMetric>())
                {
                    status.Text = $"{QualityMetricName.Display(metric)}を評価中…";
                    var result = await evaluator.EvaluateAsync(reference, candidate, metric, limit, null, CancellationToken.None);
                    if (result.EvaluatedFrameCount != limit || result.EvaluationFrameRate != fps ||
                        result.Frames.Count != limit || !result.Frames.Select(frame => frame.Number).SequenceEqual(
                            Enumerable.Range(0, limit).Select(number => (long)number)))
                        throw new InvalidDataException("全編のフレーム数・番号・fpsが一致しません。");
                    results[metric] = result;
                }
                var start = Math.Min(30, limit - 10);
                var partial = await evaluator.EvaluateAsync(reference, candidate, QualityMetric.Ssim, limit,
                    new(start, start + 10), CancellationToken.None);
                if (partial.EvaluatedFrameCount != 10 || partial.Frames.Count != 10 ||
                    partial.Frames.Any(frame => frame.Number < start || frame.Number >= start + 10 ||
                        Math.Abs(frame.Value - results[QualityMetric.Ssim].Frames[(int)frame.Number].Value) > 0.000001))
                    throw new InvalidDataException("部分区間のSSIMが全体の同じフレームと一致しません。");

                var production = new QualityEvaluationService(executable);
                var ranges = new EvaluationFrameRange[] { new(0, 10), new(start, start + 10) };
                var evaluated = await production.EvaluatePartialAsync(reference, candidate, QualityMetric.Ssim,
                    ranges, null, CancellationToken.None);
                var selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 0, 1);
                evaluated = evaluated with { Selection = selection };
                var expectedNumbers = ranges.SelectMany(range => Enumerable.Range((int)range.Start,
                    (int)(range.End - range.Start)).Select(number => (long)number)).ToArray();
                if (evaluated.EvaluatedFrameCount != 20 ||
                    !evaluated.Frames.Select(frame => frame.Number).SequenceEqual(expectedNumbers) ||
                    evaluated.Frames.Any(frame =>
                        Math.Abs(frame.Value - results[QualityMetric.Ssim].Frames[(int)frame.Number].Value) > 0.000001) ||
                    evaluated.EvaluationRasterDescription != DisplayRasterEvaluationService.RasterDescription(reference, candidate) ||
                    !evaluated.IsReusableFor(selection, reference, candidate))
                    throw new InvalidDataException("通常の評価APIで複数区間・格子条件が一致しません。");
                var csvResults = new Dictionary<(string VideoId, QualityMetric Metric), QualityResult>
                { [(candidate.Id, QualityMetric.Ssim)] = evaluated };
                var csvItems = new[] { new QualityCsvItem(candidate, "検証") };
                if (!QualityCsvExporter.Summary(reference, csvItems, csvResults).Contains(evaluated.EvaluationRasterDescription) ||
                    !QualityCsvExporter.Frames(reference, csvItems, csvResults).Contains(evaluated.EvaluationRasterDescription))
                    throw new InvalidDataException("CSVに評価格子がありません。");
                if (limit < 90)
                {
                    foreach (var metric in Enum.GetValues<QualityMetric>())
                    {
                        var full = await production.EvaluateAsync(reference, candidate, metric, null, CancellationToken.None);
                        if (full.EvaluatedFrameCount != limit ||
                            Math.Abs(full.Average - results[metric].Average) > 0.000001)
                            throw new InvalidDataException("通常の評価APIの全編結果が検証基準と一致しません。");
                    }
                }

                status.Text = $"合格：表示画素 {targetWidth}×{reference.Height}、共通 {fps:F3} fps、" +
                    $"全指標 {limit}組、部分区間 10組、通常APIの複数区間20組。";
                Console.WriteLine(status.Text);
                if (!automatic) return;
                var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                    "../../../../../measurement-results/geometry-real"));
                Directory.CreateDirectory(output);
                var name = $"dedicated-{reference.Width}x{reference.Height}-{candidate.Width}x{candidate.Height}-{limit}.json";
                await File.WriteAllTextAsync(Path.Combine(output, name), JsonSerializer.Serialize(new
                {
                    ReferenceWidth = reference.Width, ReferenceHeight = reference.Height,
                    ReferenceSar = reference.PixelAspectRatio, CandidateWidth = candidate.Width,
                    CandidateHeight = candidate.Height, CandidateSar = candidate.PixelAspectRatio,
                    TargetWidth = targetWidth, TargetHeight = reference.Height, EvaluationFps = fps,
                    FullFrames = limit, PartialFrames = partial.EvaluatedFrameCount,
                    Vmaf = results[QualityMetric.Vmaf].Average, Ssim = results[QualityMetric.Ssim].Average,
                    Psnr = results[QualityMetric.Psnr].Average, Xpsnr = results[QualityMetric.Xpsnr].Average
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
