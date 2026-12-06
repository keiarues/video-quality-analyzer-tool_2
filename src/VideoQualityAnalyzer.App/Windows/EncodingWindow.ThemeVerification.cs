using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class EncodingWindow
{
    private async Task VerifyThemeAsync()
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        UpdateLayout();
        var text = (Brush)FindResource("TextBrush");
        var inputBackground = (Brush)FindResource("UiControlBackgroundBrush");
        var readOnlyBackground = (Brush)FindResource("UiReadOnlyBackgroundBrush");
        var windowBackground = (Brush)FindResource("BackgroundBrush");
        foreach (var (name, actual, expected) in new (string, Brush, Brush)[]
        {
            ("画面背景", Background, windowBackground),
            ("入力文字", input.Foreground, text),
            ("入力背景", input.Background, inputBackground),
            ("ボタン文字", encodeAction.Foreground, text),
            ("ボタン背景", encodeAction.Background, inputBackground),
            ("切り出し文字", cutPeriodic.Foreground, text),
            ("基準動画文字", useAsReference.Foreground, text),
            ("動画情報背景", inputInfo.Background, readOnlyBackground),
            ("コマンド背景", command.Background, readOnlyBackground),
            ("動画情報文字", inputInfo.Foreground, text),
            ("コマンド文字", command.Foreground, text)
        })
        {
            if (!Equals((actual as SolidColorBrush)?.Color, (expected as SolidColorBrush)?.Color))
                throw new InvalidDataException($"{name}の配色がテーマと一致しません。");
        }
        var image = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(this);
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../../measurement-results/encoding-theme"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, DisplayStyleSettings.ActivePalette + ".png");
        var pngEncoder = new PngBitmapEncoder();
        pngEncoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        pngEncoder.Save(stream);
        resolutionPreset.IsDropDownOpen = true;
        DarkPaletteTestWindow.SavePopup(resolutionPreset,
            Path.Combine(folder, DisplayStyleSettings.ActivePalette + "-resolution-list.png"));
        if (resolutionPreset.ItemContainerGenerator.ContainerFromIndex(1) is not ComboBoxItem header || header.IsEnabled)
            throw new InvalidDataException("アスペクト比の見出しを選択できてしまいます。");
        resolutionPreset.IsDropDownOpen = false;
        if (videoStream.SelectedItem is EncodingInput source)
        {
            resolutionPreset.SelectedItem = EncodingResolutionCatalog.Choices.First(choice =>
                choice.Width == 1920 && choice.Height == 1080);
            if (resolutionWidth.Text != "1920" || resolutionHeight.Text != "1080" ||
                !command.Text.Contains("scale=1920:1080,setsar=1", StringComparison.Ordinal))
                throw new InvalidDataException("解像度プリセットがコマンドに反映されません。");
            resolutionWidth.Text = "1280";
            if (resolutionPreset.SelectedItem is not EncodingResolutionChoice
                { Kind: EncodingResolutionKind.Custom } ||
                !command.Text.Contains("scale=1280:1080,setsar=1", StringComparison.Ordinal))
                throw new InvalidDataException("幅の編集が手入力へ切り替わりません。");
            resolutionPreset.SelectedIndex = 0;
            if (resolutionWidth.Text != source.Width.ToString() ||
                resolutionHeight.Text != source.Height.ToString() ||
                command.Text.Contains("scale=", StringComparison.Ordinal))
                throw new InvalidDataException("変更しない設定が復元されません。");
        }
        Console.WriteLine("動画エンコード画面の配色を確認しました: " + path);
    }
}
