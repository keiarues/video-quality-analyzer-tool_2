using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace VideoQualityAnalyzer.App;

public partial class StatisticsGraph
{
    internal void VerifyZoom(string directory)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidDataException($"時間軸の検証失敗（{name}）表示{RangeText} 開始{start} 幅{Span}");
        }
        static bool Near(double a, double b) => Math.Abs(a - b) < 0.00001;
        void CheckRange(double left, double right)
        {
            UpdateLayout();
            var ticks = Plot.Children.OfType<TextBlock>().Select(l => l.Text).ToArray();
            Check(Near(start, left) && Near(start + Span, right) && Near(Timeline.Value, left)
                && Near(Timeline.ViewportSize, right - left) && Near(Timeline.Maximum, 60 - Span)
                && ticks.Contains($"{left:0.###}秒") && ticks.Contains($"{right:0.###}秒"), "範囲・目盛り");
        }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        double X(double ratio) => plotArea.Left + plotArea.Width * ratio;
        void Capture(string name)
        {
            UpdateLayout();
            var root = (FrameworkElement)Window.GetWindow(this).Content;
            var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(System.IO.Path.Combine(directory, $"{name}-{DisplayStyleSettings.ActivePalette}.png"));
            encoder.Save(file);
        }
        CheckRange(0, 60);
        Check(!Timeline.IsEnabled, "全体表示");
        Check(!((ComboBoxItem)RangeBox.Items[6]).IsEnabled, "動画より長い候補");
        SetDuration(0.7);
        Check(!ZoomSlider.IsEnabled && !TenSeconds.IsEnabled && Near(Span, 0.7), "1秒未満");
        var savedSeconds = seconds;
        seconds = 7200;
        Draw();
        RangeBox.SelectedIndex = 3;
        Check(Near(Span, 1200), "20分");
        Click(Minute);
        Check(Near(Span, 60), "1分");
        ZoomSlider.Value = 1;
        Timeline.Value = Timeline.Maximum;
        Check(Near(start, 7199) && Near(Span, 1), "2時間の末尾1秒");
        Click(Fit);
        seconds = savedSeconds;
        Draw();
        CheckRange(0, 60);
        cursorTime = null;
        void Input(string value)
        {
            RangeBox.Text = value;
            CommitRange(true);
        }
        Click(TenSeconds);
        CheckRange(25, 35);
        Click(Minute);
        CheckRange(0, 60);
        ZoomSlider.Value = 0.5;
        Check(Near(Span, Math.Sqrt(60)), "対数の中間位置");
        Input("40秒");
        CheckRange(10, 50);
        Input("0.5分");
        CheckRange(15, 45);
        var p = new Point(X(0.6), plotArea.Top + 2);
        BeginGesture(p);
        MoveGesture(new Point(X(0.4), p.Y));
        EndGesture(new Point(X(0.4), p.Y));
        CheckRange(21, 51);
        Check(cursorTime == null, "左右移動時の縦線");
        Wheel(60, X(0.25));
        Check(Near(Span, 30), "ホイール端数");
        Wheel(60, X(0.25));
        Check(Near(Span, 24) && Near(start + Span * 0.25, 28.5), "ポインター基準");
        Wheel(-120, X(0.25));
        CheckRange(21, 51);
        Click(Fit);
        MoveCursor(X(0.2));
        RangeBox.SelectedIndex = 8;
        CheckRange(6, 36);
        Check(Near(CursorLine.X1, X(0.2)), "縦線基準");
        ZoomSlider.Value = 1;
        Check(Near(Span, 1), "最小時間");
        Input("0");
        Input("61");
        Input("不正");
        Check(RangeBox.Text == "1秒", "入力の復元");
        Input("6");
        Timeline.Value = 0;
        CheckRange(0, 6);
        Check(Overlay.Visibility == Visibility.Collapsed && !Plot.Children.OfType<Ellipse>().Any(), "画面外の印");
        Timeline.Value = 27;
        CheckRange(27, 33);
        Timeline.Value = 54;
        CheckRange(54, 60);
        var track = (Track)Timeline.Template.FindName("PART_Track", Timeline);
        Check(Math.Abs(track.Thumb.ActualWidth / track.ActualWidth - 0.1) < 0.01, "つまみ幅");
        Timeline.Value = 21;
        var click = new Point(X(0.5), plotArea.Top + 2);
        BeginGesture(click);
        EndGesture(click);
        Check(TimeLabel.Text == "24秒" && Near(CursorLine.X1, X(0.5)), "拡大中のクリック");
        Check(Plot.Children.OfType<Ellipse>().Any(), "最低点");
        Check(Near(ZoomBar.TranslatePoint(new Point(ZoomBar.ActualWidth, 0), this).X, ActualWidth), "右揃え");
        Capture("zoom");
        var window = Window.GetWindow(this);
        var width = window.Width;
        window.Width = window.MinWidth;
        window.UpdateLayout();
        First.Text = "100";
        Second.Text = "95";
        Capture("zoom-narrow");
        First.Text = "1";
        Second.Text = "5";
        Check(ZoomSlider.ActualWidth >= 35 && Fit.TranslatePoint(new Point(Fit.ActualWidth, 0), this).X <= ActualWidth + 1,
            $"最小幅 {ActualWidth} スライダー {ZoomSlider.ActualWidth}");
        window.Width = width;
        window.UpdateLayout();
        CheckRange(21, 27);
        Click(Fit);
        CheckRange(0, 60);
    }
}
