using System.IO;
using System.Windows;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private async Task VerifyMainComparisonUnavailableAsync()
    {
        try
        {
            var reference = videos.Single(entry => entry.IsReference).Descriptor;
            var candidate = videos.Single(entry => !entry.IsReference &&
                Math.Abs(entry.Descriptor.AverageFrameRate - reference.AverageFrameRate) >= 0.001);
            VideoList.SelectedItem = candidate;
            await comparisonChangeTask;
            if (comparisonActive || InitialPreviewTabs.Visibility != Visibility.Visible ||
                ComparisonHost.Visibility != Visibility.Collapsed ||
                WipeUnavailableText.Text != HeatmapUnavailableText.Text ||
                !WipeUnavailableText.Text.Contains("フレームレートが異なります", StringComparison.Ordinal))
                throw new InvalidDataException("異fps動画の比較不可理由が主画面の両タブへ反映されません。");
            foreach (var index in new[] { 1, 2 })
            {
                InitialPreviewTabs.SelectedIndex = index;
                UpdateLayout();
                var message = index == 1 ? WipeUnavailableText : HeatmapUnavailableText;
                if (!message.IsVisible || message.ActualWidth <= 0 || message.ActualHeight <= 0)
                    throw new InvalidDataException("比較不可理由が選択したタブに表示されません。");
            }
            var compatible = videos.FirstOrDefault(entry => !entry.IsReference && entry != candidate &&
                Math.Abs(entry.Descriptor.AverageFrameRate - reference.AverageFrameRate) < 0.001 &&
                entry.Descriptor.Width == reference.Width && entry.Descriptor.Height == reference.Height);
            if (compatible is not null)
            {
                VideoList.SelectedItem = compatible;
                await comparisonChangeTask;
                if (!comparisonActive || InitialPreviewTabs.Visibility != Visibility.Collapsed ||
                    WipeUnavailableText.Text.Length != 0 || HeatmapUnavailableText.Text.Length != 0)
                    throw new InvalidDataException("比較可能な組への切り替えで理由表示が解除されません。");
                VideoList.SelectedItem = candidate;
                await comparisonChangeTask;
                if (comparisonActive || !WipeUnavailableText.Text.Contains("フレームレートが異なります"))
                    throw new InvalidDataException("異fpsの組へ戻したとき理由が更新されません。");
            }
            Console.WriteLine("主画面比較不可理由: ワイプ・ヒートマップの両タブで異fps理由を確認");
            Application.Current.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
    }
}
