using System.IO;
using System.Windows;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyProjectAsync()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var files = Environment.GetCommandLineArgs().Skip(1).Where(File.Exists).ToArray();
            if (files.Length != 2) throw new ArgumentException("試験用動画を2本指定してください。");
            await AddFilesAsync(files);
            await comparisonChangeTask;
            videos[1].Group = "試験";
            VideoList.SelectedItem = videos[1];
            evaluationMetrics = [QualityMetric.Ssim];
            await EvaluateMainSelectionAsync();
            if (qualityResults.Count != 1) throw new InvalidDataException(WindowStatusText.Text);
            ApplyEvaluationSelection(new(PartialEvaluationMode.TimeRange, 0, 1));
            await EvaluateMainSelectionAsync();
            if (evaluationResults.Snapshot().Length != 2) throw new InvalidDataException(WindowStatusText.Text);
            qualityGraphPanel!.SelectMetric(QualityMetric.Ssim);
            var path = Path.Combine(temp.FullName, "試験.vqap");
            string Csv(int index) => Path.Combine(temp.FullName, index + ".csv");
            await ExportQualityCsvAsync(Csv(0), false);
            await ExportQualityCsvAsync(Csv(1), true);
            if (!await ProcessProjectAsync(path, true)) throw new InvalidDataException();
            var dropped = Path.Combine(temp.FullName, "ドロップ 試験.VQAP");
            File.Copy(path, dropped);
            await AddDroppedFilesAsync([files[0], dropped]);
            await AddDroppedFilesAsync([path, dropped]);
            if (projectPath != path || videos.Count != 2 || evaluationResults.Snapshot().Length != 2)
                throw new InvalidDataException("混在ドロップでプロジェクトが変更されました。");
            await AddDroppedFilesAsync([dropped]);
            await comparisonChangeTask;
            if (projectPath != dropped || videos.Count != 2 || videos[1].Group != "試験" ||
                VideoList.SelectedItems.Count != 1 || evaluationResults.Snapshot().Length != 2 || ProjectChanged())
                throw new InvalidDataException("ドロップしたプロジェクトの復元に失敗しました。");
            evaluationResults.Clear();
            if (!await OpenProjectAsync(path) || left.Video is null || right.Video is null || isPlaying || ProjectChanged())
                throw new InvalidDataException("動画の復元に失敗しました。");
            await comparisonChangeTask;
            var data = CaptureProject();
            var missing = data.Videos.Select(v => v with { Video = v.Video with { Path = Path.Combine(temp.FullName, v.Video.Name) } }).ToArray();
            for (var i = 0; i < 2; i++)
            {
                var pair = data.Videos.ToArray();
                pair[i] = missing[i];
                ProjectFile.Save(path, data with { Videos = pair });
                if (!await OpenProjectAsync(path) || videos.Count(v => v.Missing) != 1 ||
                    EvaluationRangeButton.IsEnabled || qualityGraphPanel.FilePointCount != 1 ||
                    qualityGraphPanel.FrameSegmentCount != 1)
                    throw new InvalidDataException("片側の動画不在時の復元失敗");
            }
            ProjectFile.Save(path, data with { Videos = missing });
            if (!await OpenProjectAsync(path) || videos.Any(v => !v.Missing) || left.Video != null || right.Video != null ||
                VideoList.SelectedItems.Count != 1 || videos[1].Group != "試験" || EvaluationRangeButton.IsEnabled)
                throw new InvalidDataException("動画不在時の一覧が不正です。");
            await ExportQualityCsvAsync(Csv(2), false);
            await ExportQualityCsvAsync(Csv(3), true);
            for (var i = 0; i < 2; i++)
                if (!File.ReadAllBytes(Csv(i)).SequenceEqual(File.ReadAllBytes(Csv(i + 2))))
                    throw new InvalidDataException("CSV不一致");
            foreach (var selection in data.Results.Select(r => r.Result.Selection))
            {
                ApplyEvaluationSelection(selection);
                var result = qualityResults.Single().Value;
                if (!result.Frames.SequenceEqual(data.Results.Single(r => r.Result.Selection == selection).Result.Frames) ||
                    qualityGraphPanel.FilePointCount != 1 || qualityGraphPanel.FrameSegmentCount != 1)
                    throw new InvalidDataException("グラフ不一致");
            }
            await ProcessProjectAsync(path, true);
            if (ProjectFile.Load(path).Results.Length != 2) throw new InvalidDataException("再保存失敗");
            File.WriteAllText(path, "破損");
            try
            {
                await AddDroppedFilesAsync([path]);
                throw new InvalidOperationException("破損ファイルの受け入れ");
            }
            catch (InvalidDataException) { }
            if (ProjectChanged() || evaluationResults.Snapshot().Length != 2 || videos.Count != 2)
                throw new InvalidDataException("破損時の状態保持失敗");
        }
        finally { temp.Delete(true); }
        Application.Current.Shutdown(0);
    }
}
