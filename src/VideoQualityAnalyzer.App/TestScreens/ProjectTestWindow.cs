using System.IO;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal sealed class ProjectTestWindow : Window
{
    public ProjectTestWindow(bool auto)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "プロジェクト保存・復元試験";
        Width = 560;
        Height = 240;
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
        var run = new Button { Content = "保存・復元と動画不在時のCSVを検証" };
        Content = new StackPanel { Margin = new Thickness(20), Children = { run, status } };
        run.Click += (_, _) =>
        {
            try
            {
                Verify();
                status.Text = "成功。全編・部分評価、動画不在、パス競合、CSVを確認しました。";
                if (auto) Application.Current.Shutdown(0);
            }
            catch (Exception error)
            {
                status.Text = error.ToString();
                if (auto) throw;
            }
        };
        if (auto) ContentRendered += (_, _) => run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal static ProjectData Sample(string folder)
    {
        VideoDescriptor Video(string id) => new(id, Path.Combine(folder, id + ".mp4"), 320, 180,
            "h264", 30, 30, TimeSpan.FromSeconds(2), false, 60, 1);
        var full = new QualityResult(QualityMetric.Psnr, double.PositiveInfinity,
            [new(0, double.PositiveInfinity), new(1, 43.5)]) { EvaluatedFrameCount = 2, Method = QualityEvaluationMethod.Full };
        var partial = new QualityResult(QualityMetric.Ssim, .95, [new(30, .95)])
        {
            Selection = new(PartialEvaluationMode.TimeRange, 1, 2), EvaluatedFrameCount = 1,
            Method = QualityEvaluationMethod.PartialContinuous, PartialVersion = QualityResult.CurrentPartialVersion
        };
        return new("元", [new(Video("元"), ""), new(Video("比較 A"), "グループ1")],
            [new("比較 A", full), new("比較 A", partial)], partial.Selection, [QualityMetric.Ssim], ["比較 A"]);
    }

    private static void Verify()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var source = root.CreateSubdirectory("元").FullName;
            var destination = root.CreateSubdirectory("移動").FullName;
            var path = Path.Combine(source, "評価.vqap");
            var original = Sample(source);
            var store = new EvaluationResultStore();
            string Csv(ProjectData data)
            {
                store.Restore(data);
                var reference = data.Videos[0].Video;
                QualityCsvItem[] items = [new(data.Videos[1].Video, data.Videos[1].Group)];
                return QualityCsvExporter.Frames(reference, items, store.Results) +
                    QualityCsvExporter.Summary(reference, items, store.Results);
            }
            ProjectFile.Save(path, original);
            var restored = ProjectFile.Load(path);
            if (restored.Videos.Any(v => !v.Missing) || Csv(original) != Csv(restored)) throw new InvalidDataException("CSV不一致");
            store.Switch(EvaluationSelection.Full);
            if (!double.IsPositiveInfinity(store.Results.Single().Value.Average) || store.Snapshot().Length != 2)
                throw new InvalidDataException("評価条件不一致");
            var copy = Path.Combine(destination, "評価.vqap");
            File.Copy(path, copy);
            File.WriteAllText(Path.Combine(destination, "元.mp4"), "");
            if (ProjectFile.Load(copy).Videos[0].Missing) throw new InvalidDataException("相対パス不一致");
            File.WriteAllText(original.Videos[0].Video.Path, "");
            if (!ProjectFile.Load(copy).Videos[0].Missing) throw new InvalidDataException("競合の見落とし");
        }
        finally { root.Delete(true); }
    }
}
