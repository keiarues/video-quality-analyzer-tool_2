using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

public sealed class EvaluationStartWarningTestWindow : Window
{
    public EvaluationStartWarningTestWindow(bool automatic)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "品質評価の条件警告検証";
        Width = 620;
        Height = 220;
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var show = new Button { Content = "警告を表示", Margin = new Thickness(0, 12, 0, 0) };
        Content = new StackPanel { Margin = new Thickness(16), Children = { status, show } };
        var reference = new VideoDescriptor("ref", "元動画.mkv", 1440, 1080, "ffv1", 30, 30,
            TimeSpan.FromSeconds(2), false, 60, 4d / 3);
        var same = reference with { Id = "same" };
        var fps = same with { Id = "fps", AverageFrameRate = 24, NominalFrameRate = 24 };
        var size = same with { Id = "size", Width = 1280, Height = 720 };
        var pixelShape = same with { Id = "shape", PixelAspectRatio = 1 };
        var raster = size with { Id = "raster", PixelAspectRatio = 1 };
        var both = raster with { Id = "both", AverageFrameRate = 24, NominalFrameRate = 24 };
        show.Click += (_, _) => MessageBox.Show(this, EvaluationStartWarning.Message(reference, [both])!,
            "品質評価の条件", MessageBoxButton.OK, MessageBoxImage.Warning);
        Loaded += (_, _) =>
        {
            try
            {
                var noWarning = EvaluationStartWarning.Message(reference, [same]);
                var fpsOnly = EvaluationStartWarning.Message(reference, [fps]);
                var sizeOnly = EvaluationStartWarning.Message(reference, [size]);
                var shapeOnly = EvaluationStartWarning.Message(reference, [pixelShape]);
                var rasterOnly = EvaluationStartWarning.Message(reference, [raster]);
                var combined = EvaluationStartWarning.Message(reference, [same, fps, raster, both]);
                if (noWarning is not null || fpsOnly is null || sizeOnly is null ||
                    shapeOnly is null || rasterOnly is null || combined is null ||
                    !fpsOnly.Contains("低い方のfps") || fpsOnly.Contains("伸縮") ||
                    !sizeOnly.Contains("伸縮") || !shapeOnly.Contains("伸縮") ||
                    !rasterOnly.Contains("画素の縦横比") || rasterOnly.Contains("低い方のfps") ||
                    !combined.Contains("（2本）") || !combined.Contains("伸縮"))
                    throw new InvalidOperationException("条件差に応じた警告文が不正です。");
                status.Text = "合格：同条件では表示なし、異fps・異解像度／画素の縦横比・複合条件で警告文を確認しました。";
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
