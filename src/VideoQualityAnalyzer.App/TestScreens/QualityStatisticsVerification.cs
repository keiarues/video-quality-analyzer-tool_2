using System.ComponentModel;
using System.IO;
using System.Windows;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class QualityStatisticsWindow
{
    internal static Window Test(bool automatic)
    {
        var source = new VideoDescriptor("ref", "元動画.mkv", 1280, 720, "ffv1", 30, 30, TimeSpan.FromSeconds(60), false, 1800, 1);
        var data = new List<QualityStatistics>();
        foreach (var metric in QualityMetricDisplayOrder.All)
        for (int i = 0; i < 3; i++)
        {
            var video = source with { Id = i.ToString(), Path = $"比較動画{i + 1}.mp4", AverageBitrate = 2500000 + i * 500000 };
            double Value(int n)
            {
                var score = 94 + Math.Sin(n / 15d) - i - Math.Max(0, 25 - Math.Abs(n - 720) / 3d) / (i + 1);
                return metric switch { QualityMetric.Ssim => score / 100, QualityMetric.Vmaf => score, _ => score / 2 };
            }
            var frames = Enumerable.Range(0, 1800).Select(n => new QualityFrame(n, Value(n))).ToArray();
            data.Add(new(video, "検証", new(metric, frames.Average(f => f.Value), frames)));
        }
        var window = new QualityStatisticsWindow(source, data.ToArray(), QualityMetric.Vmaf);
        var graph = window.Graph;
        if (automatic) window.ContentRendered += (_, _) =>
        {
            try
            {
                graph.ShowAll.IsChecked = true;
                graph.Smooth.IsChecked = true;
                window.UpdateLayout();
                var curves = graph.Plot.Children.OfType<System.Windows.Shapes.Path>().ToArray();
                var areas = graph.Plot.Children.OfType<System.Windows.Shapes.Rectangle>().ToArray();
                if (curves.Length != 6 || curves.Take(3).Any(c => c.Opacity >= 0.3) ||
                    curves.Last().Opacity != 1 || areas.Length != 2 || areas[0].Height >= areas[1].Height ||
                    graph.First.Text != "5" || graph.Second.Text != "10")
                    throw new InvalidDataException("全件・移動平均・下位背景の検証に失敗しました。");
                graph.First.Text = "0";
                if (graph.Plot.Children.OfType<System.Windows.Shapes.Rectangle>().Count() != 1)
                    throw new InvalidDataException("下位範囲の入力検証に失敗しました。");
                graph.First.Text = "25";
                graph.Second.SelectedItem = 30;
                if (!graph.FirstValue.Text.Contains($"{window.Selected!.Stats.Percentile(25):F2}") ||
                    !graph.SecondValue.Text.Contains($"{window.Selected.Stats.Percentile(30):F2}"))
                    throw new InvalidDataException("下位ラインの変更に失敗しました。");
                graph.First.Text = "5";
                graph.Second.SelectedItem = 10;
                window.UpdateLayout();
                var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,
                    (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                image.Render((System.Windows.Media.Visual)window.Content);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/statistics"));
                Directory.CreateDirectory(directory);
                using (var file = File.Create(Path.Combine(directory, "statistics.png"))) encoder.Save(file);
                for (int i = 0; i < 4; i++)
                {
                    window.Metric.SelectedIndex = i;
                    window.UpdateLayout();
                    if (window.Table.Items.Count != 3 || graph.Plot.Children.OfType<System.Windows.Shapes.Path>().Count() != 6 || !window.Jump.IsEnabled)
                        throw new InvalidDataException("統計一覧・グラフ・最低値位置の検証に失敗しました。");
                    window.Threshold.Text = "不正";
                    if (window.Save.IsEnabled || window.Jump.IsEnabled) throw new InvalidDataException("入力検証に失敗しました。");
                    window.Threshold.Text = "100";
                    window.Table.Items.SortDescriptions.Add(new SortDescription("Stats.Name", ListSortDirection.Descending));
                    window.Threshold.Text = "101";
                    if (window.Selected?.Below != 1800 || !window.Csv().Split('\n')[1].Contains("比較動画3.mp4"))
                        throw new InvalidDataException("しきい値・並べ替え・CSVの検証に失敗しました。");
                }
                Console.WriteLine("詳細統計の専用画面：4指標、グラフ、しきい値、並べ替え、CSV合格");
                Application.Current.Shutdown(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
        };
        return window;
    }
}
