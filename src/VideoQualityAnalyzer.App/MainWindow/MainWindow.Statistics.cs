using System.Windows;
using VideoQualityAnalyzer.Media;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async void Statistics_Click(object sender, RoutedEventArgs e)
    {
        try { await ShowStatisticsAsync(); }
        catch (Exception error) { SetWindowStatus($"詳細統計を開けません。{error.Message}"); }
    }

    private async Task ShowStatisticsAsync(Action<QualityStatisticsWindow>? verify = null)
    {
        if (evaluationCancellation != null || !StatisticsButton.IsEnabled) return;
        var reference = videos.FirstOrDefault(v => v.IsReference)?.Descriptor;
        var registered = videos.Where(v => !v.IsReference).ToArray();
        var inputs = registered
            .SelectMany(v => QualityMetricDisplayOrder.All.Select(m =>
                (Video: v.Descriptor, v.Group, Result: qualityResults.GetValueOrDefault((v.Descriptor.Id, m)))))
            .Where(item => item.Result != null).ToArray();
        if (reference == null || registered.Length == 0)
        {
            SetWindowStatus("元動画と比較動画を登録してください。");
            return;
        }
        StatisticsButton.IsEnabled = false;
        try
        {
            var initial = qualityGraphPanel?.SelectedMetric ?? QualityMetric.Vmaf;
            var data = await Task.Run(() => inputs.Select(item =>
                new QualityStatistics(item.Video, item.Group, item.Result!)).ToArray());
            if (closing || evaluationCancellation != null || reference.Id != referenceId ||
                !registered.Select(v => v.Descriptor.Id).SequenceEqual(videos.Where(v => !v.IsReference).Select(v => v.Descriptor.Id)) ||
                data.Any(s => !ReferenceEquals(s.Result, qualityResults.GetValueOrDefault((s.Video.Id, s.Result.Metric)))))
                return;
            var selection = VideoList.SelectedItems.Cast<VideoEntry>().Select(v => v.Descriptor.Id);
            var window = new QualityStatisticsWindow(reference, data, initial, registered, selection) { Owner = this };
            verify?.Invoke(window);
            if (window.ShowDialog() != true || window.Target is not { MinimumSeconds: double seconds } target) return;
            var entry = videos.Single(v => v.Descriptor.Id == target.Video.Id);
            PausePlayback();
            VideoList.UnselectAll();
            VideoList.SelectedItem = entry;
            VideoList.ScrollIntoView(entry);
            qualityGraphPanel?.SelectMetric(target.Result.Metric);
            await comparisonChangeTask;
            if (closing || left.Video?.Id != reference.Id || right.Video?.Id != target.Video.Id) return;
            ApplySeek(TimeSpan.FromSeconds(seconds));
            await comparisonChangeTask;
        }
        finally { StatisticsButton.IsEnabled = evaluationCancellation == null; }
    }
}
