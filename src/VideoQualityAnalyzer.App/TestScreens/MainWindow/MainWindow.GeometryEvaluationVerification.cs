using System.IO;
using System.Windows;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyMainGeometryEvaluationAsync()
    {
        try
        {
            var reference = videos.Single(entry => entry.IsReference).Descriptor;
            var candidate = videos.Single(entry => !entry.IsReference);
            if (!DisplayRasterEvaluationService.RequiresNormalization(reference, candidate.Descriptor))
                throw new InvalidDataException("表示画素への変換が必要な2本を指定してください。");
            VideoList.SelectedItem = candidate;
            await comparisonChangeTask;
            ApplyEvaluationSelection(new EvaluationSelection(PartialEvaluationMode.TimeRange, 0, 2));
            evaluationMetrics = [QualityMetric.Ssim];
            evaluationTask = EvaluateMainSelectionAsync([candidate.Descriptor]);
            await evaluationTask;
            var key = (candidate.Descriptor.Id, QualityMetric.Ssim);
            var result = qualityResults[key];
            var description = DisplayRasterEvaluationService.RasterDescription(reference, candidate.Descriptor);
            if (result.EvaluationRasterDescription != description ||
                !result.IsReusableFor(evaluationResults.Selection, reference, candidate.Descriptor) ||
                result.EvaluatedFrameCount <= 0 || candidate.SsimAverage != result.Average)
                throw new InvalidDataException("通常画面に表示画素の評価結果が反映されません。");
            qualityGraphPanel!.SelectMetric(QualityMetric.Ssim);
            if (qualityGraphPanel.FilePointCount != 1 || qualityGraphPanel.FrameSegmentCount != 1)
                throw new InvalidDataException("表示画素の評価結果がグラフへ反映されません。");
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../../measurement-results/geometry-real"));
            Directory.CreateDirectory(directory);
            var summaryPath = Path.Combine(directory, "main-geometry-summary.csv");
            var framePath = Path.Combine(directory, "main-geometry-frames.csv");
            await ExportQualityCsvAsync(summaryPath, false);
            await ExportQualityCsvAsync(framePath, true);
            if (!(await File.ReadAllTextAsync(summaryPath)).Contains(description) ||
                !(await File.ReadAllTextAsync(framePath)).Contains(description))
                throw new InvalidDataException("通常画面のCSVに評価格子がありません。");
            var prior = result;
            evaluationTask = EvaluateMainSelectionAsync([candidate.Descriptor]);
            await evaluationTask;
            if (!ReferenceEquals(prior, qualityResults[key]))
                throw new InvalidDataException("同じ評価格子の評価結果が再利用されません。");
            Console.WriteLine($"主画面の表示画素評価：{description}、{result.EvaluatedFrameCount}組、一覧・グラフ・CSV・再利用が合格");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }
}
