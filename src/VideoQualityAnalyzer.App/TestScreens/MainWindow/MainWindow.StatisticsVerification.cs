using System.IO;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyMainStatisticsAsync()
    {
        try
        {
            var candidate = videos.First(v => !v.IsReference);
            VideoList.SelectedItem = candidate;
            await comparisonChangeTask;
            ApplyEvaluationSelection(new EvaluationSelection(PartialEvaluationMode.TimeRange, 1, 2));
            evaluationMetrics = [QualityMetric.Ssim];
            await EvaluateMainSelectionAsync([candidate.Descriptor]);
            var result = qualityResults[(candidate.Descriptor.Id, QualityMetric.Ssim)];
            var expected = result.Frames.MinBy(f => f.Value)!;
            string? csv = null;
            int listed = 0;
            await ShowStatisticsAsync(window => window.ContentRendered += (_, _) =>
            {
                listed = window.Table.Items.Count;
                csv = window.Csv();
                window.Jump.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (window.IsVisible) window.Close();
            });
            if (listed != videos.Count(v => !v.IsReference) || csv == null || !csv.Contains(candidate.Descriptor.Name) || !csv.Contains("SSIM") ||
                comparisonPanel?.CurrentFrameNumber != expected.Number ||
                Math.Abs(CurrentPosition().TotalSeconds - expected.Number / result.FrameRateFor(candidate.Descriptor)) > 0.001)
                throw new InvalidDataException("統計CSVまたは最低値シークの不一致");
            await comparisonPanel.VerifyCurrentPixelsAsync();
            if (VideoList.Items.Count > 1)
            {
                var other = VideoList.Items.Cast<object>().First(item => item != candidate);
                VideoList.SelectedItems.Add(other);
                await comparisonChangeTask;
                QualityStatisticsWindow.ClickRow(VideoList, other);
                await comparisonChangeTask;
                if (VideoList.SelectedItems.Count != 1 || VideoList.SelectedItem != candidate)
                    throw new InvalidDataException("再クリックで別の比較動画まで解除されました。");
            }
            QualityStatisticsWindow.ClickRow(VideoList, candidate);
            await comparisonChangeTask;
            if (VideoList.SelectedItems.Count != 0)
                throw new InvalidDataException("比較動画の選択が残っています。");
            ReferenceList.SelectedIndex = 0;
            QualityStatisticsWindow.ClickRow(ReferenceList, ReferenceList.Items[0]);
            if (ReferenceList.SelectedItems.Count != 0 || VideoList.SelectedItems.Count != 0)
                throw new InvalidDataException("元動画の再クリック後に選択が残っています。");
            async Task VerifySelectionAsync()
            {
                int count = -1;
                await ShowStatisticsAsync(window => window.ContentRendered += (_, _) =>
                {
                    count = window.Table.SelectedItems.Count;
                    window.Close();
                });
                if (count != VideoList.SelectedItems.Count)
                    throw new InvalidDataException("詳細統計の初期選択が一致しません。");
            }
            await VerifySelectionAsync();
            VideoList.SelectAll();
            await comparisonChangeTask;
            await VerifySelectionAsync();
            QualityStatisticsWindow.VerifyEscape(VideoList);
            await comparisonChangeTask;
            ReferenceList.SelectedIndex = 0;
            QualityStatisticsWindow.VerifyEscape(ReferenceList);
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/statistics"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "mixed.csv");
            await QualityCsvExporter.SaveAsync(path, csv);
            if (!File.ReadAllBytes(path).AsSpan().StartsWith(System.Text.Encoding.UTF8.GetPreamble()) || File.ReadAllText(path) != csv)
                throw new InvalidDataException("詳細統計CSVのBOMまたは保存内容が不正です。");
            Console.WriteLine($"詳細統計の主画面：部分評価 {result.Frames.Count} 枚、最低値 #{expected.Number}、CSV・シーク・画素照合合格");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }
}
