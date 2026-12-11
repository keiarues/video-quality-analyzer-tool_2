using System.IO;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

// XPSNRを本体と独立して実動画で検証する画面。
public sealed class NewQualityMetricsTestWindow : Window
{
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };

    public NewQualityMetricsTestWindow(bool automatic, string[] paths)
    {
        if (paths.Length != 2) throw new ArgumentException("元動画と比較動画を2本指定してください。");
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "XPSNR検証";
        Width = 700; Height = 230;
        Content = new StackPanel { Margin = new Thickness(16), Children =
        {
            new TextBlock { Text = "全編・部分評価とCSV出力を確認します。", Margin = new Thickness(0, 0, 0, 12) },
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
                var fps = Math.Min(reference.AverageFrameRate, candidate.AverageFrameRate);
                var evaluator = new QualityEvaluationService(executable);
                var values = new Dictionary<(string VideoId, QualityMetric Metric), QualityResult>();
                foreach (var metric in new[] { QualityMetric.Xpsnr })
                {
                    status.Text = $"{QualityMetricName.Display(metric)}を評価中…";
                    var full = await evaluator.EvaluateAsync(reference, candidate, metric, null, CancellationToken.None);
                    if (full.Frames.Count == 0 || !double.IsFinite(full.Average) ||
                        Math.Abs(reference.AverageFrameRate - candidate.AverageFrameRate) > 0.001 &&
                        Math.Abs(full.EvaluationFrameRate.GetValueOrDefault() - fps) > 0.001)
                        throw new InvalidDataException("全編評価の値が不正です。");
                    var ranges = new[] { new EvaluationFrameRange(1, 4) };
                    var partial = await evaluator.EvaluatePartialAsync(reference, candidate, metric, ranges, null, CancellationToken.None);
                    if (partial.Frames.Count != 3 || !partial.Frames.Select(frame => frame.Number).SequenceEqual([1L, 2L, 3L]))
                        throw new InvalidDataException("部分評価のフレーム番号が不正です。");
                    values[(candidate.Id, metric)] = partial with
                    {
                        Selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 1d / fps, 4d / fps)
                    };
                }
                var csv = QualityCsvExporter.Summary(reference, [new QualityCsvItem(candidate, "検証")], values);
                if (!csv.StartsWith("比較動画番号,元動画名,比較動画名,グループ,幅,高さ,fps,長さ秒,ビットレートkbps,ビットレート取得元,VMAF,SSIM,PSNR,XPSNR," +
                    "VMAF評価条件", StringComparison.Ordinal) || !csv.Contains("XPSNR評価条件"))
                    throw new InvalidDataException("CSVの新しい指標列が不正です。");
                status.Text = "合格：XPSNRの全編評価、部分評価、CSV列を確認しました。";
                Console.WriteLine(status.Text);
                if (automatic) Application.Current.Shutdown(0);
            }
            catch (Exception error)
            {
                status.Text = error.Message;
                Console.Error.WriteLine(error);
                if (automatic) Application.Current.Shutdown(1);
            }
        };
    }
}
