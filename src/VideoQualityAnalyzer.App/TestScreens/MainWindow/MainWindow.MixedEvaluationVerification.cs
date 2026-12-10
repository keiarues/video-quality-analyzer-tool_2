using System.Globalization;
using System.IO;
using System.Windows;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyMainMixedEvaluationAsync()
    {
        try
        {
            var reference = videos.Single(entry => entry.IsReference).Descriptor;
            var candidate = videos.Single(entry => !entry.IsReference);
            if (reference.Codec == candidate.Descriptor.Codec ||
                Math.Abs(reference.AverageFrameRate - candidate.Descriptor.AverageFrameRate) < 0.001)
                throw new InvalidDataException("異なるコーデックとfpsの2本を登録してください。");
            VideoList.SelectedItem = candidate;
            await comparisonChangeTask;
            var selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 0, 3);
            ApplyEvaluationSelection(selection);
            evaluationMetrics = [QualityMetric.Ssim];
            evaluationTask = EvaluateMainSelectionAsync([candidate.Descriptor]);
            await evaluationTask;
            var key = (candidate.Descriptor.Id, QualityMetric.Ssim);
            var result = qualityResults[key];
            var fps = Math.Min(reference.AverageFrameRate, candidate.Descriptor.AverageFrameRate);
            var expected = (int)Math.Ceiling(3 * fps - 1e-7);
            if (result.EvaluationFrameRate != fps || result.Frames.Count != expected ||
                result.Frames[0].Number != 0 || result.Frames[^1].Number != expected - 1 ||
                result.Method != QualityEvaluationMethod.PartialSequential ||
                result.Selection != evaluationResults.Selection || candidate.SsimAverage != result.Average)
                throw new InvalidDataException("主画面の異fps評価結果が一覧へ反映されません。");
            qualityGraphPanel!.SelectMetric(QualityMetric.Ssim);
            if (qualityGraphPanel.FilePointCount != 1 || qualityGraphPanel.FrameSegmentCount != 1)
                throw new InvalidDataException("異fps評価結果がグラフへ反映されません。");
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../../measurement-results/frame-rate-feasibility"));
            Directory.CreateDirectory(directory);
            var csvPath = Path.Combine(directory, "main-mixed-frames.csv");
            await ExportQualityCsvAsync(csvPath, true);
            var csv = await File.ReadAllTextAsync(csvPath);
            var expectedTime = (3 / fps).ToString("R", CultureInfo.InvariantCulture);
            if (!csv.Contains($"SSIM,3,{expectedTime},", StringComparison.Ordinal) ||
                !csv.Contains(result.MethodDescription, StringComparison.Ordinal))
                throw new InvalidDataException("フレームCSVの時刻または評価方式が共通fpsと一致しません。");
            Console.WriteLine($"主画面異fps評価: {reference.Codec} / {candidate.Descriptor.Codec}、共通{fps:F3}fps、{expected}組、一覧・グラフ・CSV合格");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }
}
