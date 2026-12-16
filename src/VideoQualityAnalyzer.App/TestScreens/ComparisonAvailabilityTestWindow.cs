using System.IO;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

internal sealed class ComparisonAvailabilityTestWindow : Window
{
    private readonly TextBlock wipe = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
    private readonly TextBlock heatmap = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };

    public ComparisonAvailabilityTestWindow(bool automatic)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "比較表示の利用不可メッセージ検証";
        Width = 700;
        Height = 300;
        Content = new TabControl { Items =
        {
            new TabItem { Header = "ワイプ", Content = wipe },
            new TabItem { Header = "差分ヒートマップ", Content = heatmap }
        } };
        Loaded += (_, _) =>
        {
            if (!automatic) { Show(Video(), Video() with { NominalFrameRate = 30 }); return; }
            try
            {
                var baseVideo = Video();
                Check(baseVideo, baseVideo with { HasVariablePresentationIntervals = true }, "可変フレームレートの動画には対応していません");
                Check(null, baseVideo, "表示する動画を2本選択してください。");
                CheckAvailable(baseVideo, baseVideo with { AverageFrameRate = 30000d / 1001, NominalFrameRate = 30000d / 1001 });
                CheckAvailable(baseVideo, baseVideo with { Width = 1280, Height = 720 });
                CheckAvailable(baseVideo, baseVideo with { Width = 1280, Height = 720,
                    AverageFrameRate = 30000d / 1001, NominalFrameRate = 30000d / 1001 });
                Check(baseVideo, baseVideo with { NominalFrameRate = 30 }, "可変フレームレートの動画には対応していません");
                Check(baseVideo, baseVideo with { Width = 0, AverageFrameRate = 0, NominalFrameRate = 30 },
                    "解像度を取得できません");
                if (ComparisonAvailability.UnavailableMessage(baseVideo, baseVideo) is not null)
                    throw new InvalidDataException("比較可能な動画に警告が出ます。");
                Application.Current.Shutdown(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); Application.Current.Shutdown(1); }
        };
    }

    private static VideoDescriptor Video() => new("id", "test.mkv", 1920, 1080, "ffv1", 24, 24,
        TimeSpan.FromSeconds(3), false, 72, 1);

    private string Show(VideoDescriptor? left, VideoDescriptor? right)
    {
        var message = ComparisonAvailability.UnavailableMessage(left, right) ?? "";
        wipe.Text = heatmap.Text = message;
        return message;
    }

    private void Check(VideoDescriptor? left, VideoDescriptor? right, string expected)
    {
        var message = Show(left, right);
        if (!message.Contains(expected, StringComparison.Ordinal) || wipe.Text != heatmap.Text)
            throw new InvalidDataException("ワイプとヒートマップの理由表示が一致しません: " + message);
    }

    private void CheckAvailable(VideoDescriptor left, VideoDescriptor right)
    {
        if (Show(left, right).Length != 0) throw new InvalidDataException("異なる条件のCFR動画を比較できません。");
    }
}
