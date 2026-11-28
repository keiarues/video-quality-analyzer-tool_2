using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal sealed class EncodingTestWindow : Window
{
    private readonly bool automatic;
    private readonly bool fieldMode;
    private readonly bool saveMode;
    private readonly string? initialEncoder;
    private readonly EncodingTestService? service;
    private readonly TextBox input = new();
    private readonly TextBox output = new();
    private readonly TextBox fps = new() { Text = "30000/1001" };
    private readonly ComboBox encoder = new();
    private readonly ComboBox deinterlace = new();
    private readonly ComboBox parity = new();
    private readonly CheckBox temporary = new() { Content = "今回だけ使用（一時ファイル）", IsChecked = true };
    private readonly TextBlock inputInfo = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button start = new() { Content = "比較用基準と比較動画を生成" };
    private readonly Button cancel = new() { Content = "中断", IsEnabled = false };
    private readonly Button chooseInput = new() { Content = "入力を選択" };
    private readonly Button chooseOutput = new() { Content = "保存先を選択" };
    private CancellationTokenSource? operation;
    private readonly List<string> temporaryDirectories = [];
    private bool closeRequested;

    internal EncodingTestWindow(bool automatic, string? initialInput, bool fieldMode, bool saveMode, string? initialEncoder)
    {
        this.automatic = automatic;
        this.fieldMode = fieldMode;
        this.saveMode = saveMode;
        this.initialEncoder = initialEncoder;
        Title = "動画エンコード専用テスト画面";
        Width = 780; Height = 590; MinWidth = 650; MinHeight = 490;
        Style = (Style)FindResource(typeof(Window));
        var ffmpeg = FfmpegSettings.ActivePath;
        if (!string.IsNullOrWhiteSpace(ffmpeg)) service = new EncodingTestService(ffmpeg);

        var root = new StackPanel { Margin = new Thickness(UiTheme.Space16) };
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(new TextBlock { Text = "インタレースTSから比較用動画を生成", Style = (Style)FindResource("UiTitleStyle") });
        root.Children.Add(new TextBlock
        {
            Text = "同じ解除済み基準から選択コーデックの動画を作ります。現在は映像のみ、Matroska出力の試験です。",
            TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("UiSmallTextStyle"),
            Margin = new Thickness(0, 0, 0, UiTheme.Space12)
        });
        AddLabel(root, "入力動画（TSなど）");
        root.Children.Add(Row(input, chooseInput));
        root.Children.Add(inputInfo);
        AddLabel(root, "インタレース解除");
        deinterlace.ItemsSource = new[] { "解除しない", "1入力フレーム→1フレーム", "1フィールド→1フレーム" };
        deinterlace.SelectedIndex = 1;
        parity.ItemsSource = new[] { "自動", "TFF", "BFF" };
        parity.SelectedIndex = 0;
        root.Children.Add(Row(deinterlace, parity));
        AddLabel(root, "出力fps（例: 30000/1001、60000/1001）");
        root.Children.Add(fps);
        AddLabel(root, "映像エンコーダー（代表的な候補から選択）");
        root.Children.Add(encoder);
        root.Children.Add(new TextBlock
        {
            Text = "試験用設定：FFV1は可逆、ProResは標準品質、それ以外は4 Mb/s・yuv420pです。QSV/NVENCは一覧にあってもGPUやドライバーによって使用できない場合があります。",
            TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("UiSmallTextStyle")
        });
        root.Children.Add(temporary);
        AddLabel(root, "比較動画の保存先（保存モード）");
        root.Children.Add(Row(output, chooseOutput));
        root.Children.Add(Row(start, cancel));
        root.Children.Add(status);

        foreach (var control in new Control[] { input, output, fps, encoder, deinterlace, parity,
                     temporary, start, cancel, chooseInput, chooseOutput }) UiTheme.ApplyStandardSizing(control);
        input.Text = initialInput ?? "";
        chooseInput.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = "動画ファイル|*.ts;*.m2ts;*.mkv;*.mp4;*.mov;*.avi|すべてのファイル|*.*" };
            if (dialog.ShowDialog(this) == true) { input.Text = dialog.FileName; await InspectInputAsync(); }
        };
        chooseOutput.Click += (_, _) =>
        {
            var dialog = new SaveFileDialog { Filter = "Matroska動画|*.mkv", DefaultExt = ".mkv",
                FileName = Path.GetFileNameWithoutExtension(input.Text) + "_比較.mkv" };
            if (dialog.ShowDialog(this) == true) { output.Text = dialog.FileName; temporary.IsChecked = false; }
        };
        temporary.Checked += (_, _) => UpdateOutputState();
        temporary.Unchecked += (_, _) => UpdateOutputState();
        cancel.Click += (_, _) => operation?.Cancel();
        start.Click += async (_, _) => await EncodeAsync();
        Closing += OnClosing;
        Loaded += async (_, _) =>
        {
            UpdateOutputState();
            await InitializeAsync();
            if (automatic) await EncodeAsync();
        };
    }

    private static void AddLabel(Panel panel, string text) => panel.Children.Add(new TextBlock
    {
        Text = text, Margin = new Thickness(0, 10, 0, 3), Style = (Style)Application.Current.FindResource("UiSectionStyle")
    });

    private static StackPanel Row(params UIElement[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        foreach (var control in controls)
        {
            if (control is FrameworkElement element)
            {
                element.Margin = new Thickness(0, 0, 8, 0);
                if (control is TextBox) element.Width = 540;
                if (control is ComboBox) element.MinWidth = 210;
            }
            row.Children.Add(control);
        }
        return row;
    }

    private async Task InitializeAsync()
    {
        if (service is null) { status.Text = "FFmpegとFFprobeを検出できません。設定画面で指定してください。"; return; }
        try
        {
            var encoders = EncodingCatalog.Available(await service.EncodersAsync(CancellationToken.None));
            encoder.DisplayMemberPath = nameof(EncodingChoice.Label);
            encoder.ItemsSource = encoders;
            var choice = encoders.FirstOrDefault(item => item.Encoder == (initialEncoder ?? "libx264"));
            if (initialEncoder is not null && choice is null)
                throw new InvalidOperationException("指定したエンコーダーは使用中のFFmpegにありません。");
            encoder.SelectedItem = choice ?? encoders.FirstOrDefault();
            status.Text = $"代表的な映像エンコーダー {encoders.Count}種類を検出しました。";
            if (!string.IsNullOrWhiteSpace(input.Text)) await InspectInputAsync();
            if (fieldMode) { deinterlace.SelectedIndex = 2; fps.Text = "60000/1001"; }
            if (saveMode && !string.IsNullOrWhiteSpace(input.Text))
            {
                output.Text = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input.Text))!, "保存比較.mkv");
                temporary.IsChecked = false;
            }
        }
        catch (Exception error) { status.Text = "FFmpegの確認に失敗しました: " + error.Message; }
    }

    private async Task InspectInputAsync()
    {
        if (service is null || !File.Exists(input.Text)) return;
        try
        {
            var info = await service.ProbeAsync(input.Text, CancellationToken.None);
            inputInfo.Text = $"{info.Width}×{info.Height} / {info.Codec} / {info.FrameRate} fps / " +
                $"フィールド順 {info.FieldOrder} / {info.PixelFormat}";
            fps.Text = info.FrameRate is "0/0" or "不明" ? "30000/1001" : info.FrameRate;
            if (info.FieldOrder is "progressive" or "unknown")
                status.Text = "フィールド順を確認してください。自動判定が不確かな素材はTFF/BFFを指定します。";
        }
        catch (Exception error) { inputInfo.Text = "入力情報を取得できません: " + error.Message; }
    }

    private void UpdateOutputState()
    {
        var save = temporary.IsChecked != true;
        output.IsEnabled = save;
        chooseOutput.IsEnabled = save;
    }

    private async Task EncodeAsync()
    {
        if (operation is not null) return;
        if (service is null || !File.Exists(input.Text) || encoder.SelectedItem is not EncodingChoice selectedEncoder)
        {
            status.Text = "入力動画、FFmpeg、エンコーダーを確認してください。";
            if (automatic) Application.Current.Shutdown(1);
            return;
        }
        var useTemporary = temporary.IsChecked == true;
        string referencePath, encodedPath;
        if (useTemporary)
        {
            var temporaryDirectory = Path.Combine(Path.GetTempPath(), "VideoQualityAnalyzer-encoding-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryDirectory);
            temporaryDirectories.Add(temporaryDirectory);
            referencePath = Path.Combine(temporaryDirectory, "基準.mkv");
            encodedPath = Path.Combine(temporaryDirectory, "比較.mkv");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(output.Text)) { status.Text = "比較動画の保存先を選択してください。"; return; }
            encodedPath = Path.GetFullPath(output.Text);
            referencePath = Path.Combine(Path.GetDirectoryName(encodedPath)!,
                Path.GetFileNameWithoutExtension(encodedPath) + "_基準.mkv");
        }
        var request = new EncodingRequest(input.Text, referencePath, encodedPath, selectedEncoder.Encoder,
            (EncodingDeinterlace)deinterlace.SelectedIndex, (EncodingParity)parity.SelectedIndex, fps.Text.Trim());
        operation = new CancellationTokenSource();
        start.IsEnabled = false; cancel.IsEnabled = true;
        chooseInput.IsEnabled = false; chooseOutput.IsEnabled = false;
        var exitCode = 0;
        try
        {
            var result = await service.EncodeAsync(request, new Progress<string>(message => status.Text = message), operation.Token);
            status.Text = $"生成完了：基準 {result.ReferenceInfo.FrameRate} fps / 比較 {result.EncodedInfo.FrameRate} fps / " +
                $"各 {result.FrameCount} フレーム。\n" +
                $"基準: {result.Reference}\n比較: {result.Encoded}";
            if (automatic) Console.WriteLine($"エンコード専用画面: 2本の復号フレーム数 {result.FrameCount}、解像度・fpsが一致");
        }
        catch (OperationCanceledException)
        {
            status.Text = "エンコードを中断しました。未完成の出力を削除しました。";
            if (automatic) Console.Error.WriteLine(status.Text);
            exitCode = 1;
        }
        catch (Exception error)
        {
            status.Text = "エンコードに失敗しました: " + error.Message;
            if (automatic) Console.Error.WriteLine(status.Text);
            exitCode = 1;
        }
        finally
        {
            operation.Dispose(); operation = null;
            start.IsEnabled = true; cancel.IsEnabled = false;
            chooseInput.IsEnabled = true;
            UpdateOutputState();
            if (closeRequested) Close();
        }
        if (automatic) Application.Current.Shutdown(exitCode);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (operation is not null)
        {
            e.Cancel = true;
            closeRequested = true;
            operation.Cancel();
            return;
        }
        foreach (var directory in temporaryDirectories)
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
