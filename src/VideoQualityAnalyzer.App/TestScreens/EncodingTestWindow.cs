using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal sealed record EncodingFpsChoice(string Display, string? Value);

internal sealed class EncodingTestWindow : Window
{
    private readonly bool automatic;
    private readonly bool fieldMode;
    private readonly bool saveMode;
    private readonly bool yadifMode;
    private readonly bool noDeinterlaceMode;
    private readonly bool cbrMode;
    private readonly bool qualityMode;
    private readonly string? initialEncoder;
    private readonly EncodingTestService? service;
    private readonly string temporaryDirectory = Path.Combine(Path.GetTempPath(),
        "VideoQualityAnalyzer-encoding-" + Guid.NewGuid().ToString("N"));
    private readonly TextBox input = new();
    private readonly TextBox output = new();
    private readonly TextBox inputInfo = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox inputInfoLeft = new() { IsReadOnly = true, Height = 112, AcceptsReturn = true };
    private readonly TextBox inputInfoRight = new() { IsReadOnly = true, Height = 112, AcceptsReturn = true };
    private readonly TextBox command = new() { IsReadOnly = true, Height = 115, AcceptsReturn = true,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox bitrate = new() { Text = "4000", Width = 105 };
    private readonly TextBox quality = new() { Text = "23", Width = 105 };
    private readonly ComboBox videoStream = new();
    private readonly ComboBox encoder = new();
    private readonly ComboBox deinterlace = new();
    private readonly ComboBox cadence = new();
    private readonly ComboBox parity = new();
    private readonly ComboBox fps = new();
    private readonly ComboBox rateControl = new();
    private readonly TextBlock qualityHint = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock temporaryHint = new() { Text = "一時ファイルは画面を閉じると削除します。コマンドの再利用時は出力先を変更してください。",
        TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox temporary = new() { Content = "今回だけ使用（一時ファイル）", IsChecked = true };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button start = new() { Content = "比較用基準と比較動画を生成" };
    private readonly Button cancel = new() { Content = "中断", IsEnabled = false };
    private readonly Button chooseInput = new() { Content = "入力を選択" };
    private readonly Button chooseOutput = new() { Content = "保存先を選択" };
    private CancellationTokenSource? operation;
    private int inspectVersion;
    private string? inspectedPath;
    private bool closeRequested;

    private static readonly EncodingFpsChoice[] FpsChoices =
    [
        new("解除後と同じ — 解除後のfpsを保つ。", null),
        new("23.976 fps — 映画由来の60Hz系映像や配信で使われる。", "24000/1001"),
        new("24 fps — 映画の撮影・上映で使われる。", "24"),
        new("25 fps — 50Hz地域のテレビ映像で使われる。", "25"),
        new("29.97 fps — 60Hz系のテレビ放送で使われる。", "30000/1001"),
        new("30 fps — Web動画やカメラ撮影で使われる整数fps。", "30"),
        new("50 fps — 50Hz地域の動きの多い映像で使われる。", "50"),
        new("59.94 fps — 60Hz系のテレビ・スポーツ映像で使われる。", "60000/1001"),
        new("60 fps — ゲーム録画やWeb動画で使われる整数fps。", "60")
    ];

    internal EncodingTestWindow(bool automatic, string? initialInput, bool fieldMode, bool saveMode, string? initialEncoder,
        bool yadifMode = false, bool noDeinterlaceMode = false, bool cbrMode = false, bool qualityMode = false)
    {
        this.automatic = automatic;
        this.fieldMode = fieldMode;
        this.saveMode = saveMode;
        this.yadifMode = yadifMode;
        this.noDeinterlaceMode = noDeinterlaceMode;
        this.cbrMode = cbrMode;
        this.qualityMode = qualityMode;
        this.initialEncoder = initialEncoder;
        Title = "動画エンコード専用テスト画面";
        Width = 1010; Height = 840; MinWidth = 760; MinHeight = 600;
        Style = (Style)FindResource(typeof(Window));
        var ffmpeg = FfmpegSettings.ActivePath;
        if (!string.IsNullOrWhiteSpace(ffmpeg)) service = new EncodingTestService(ffmpeg);

        var root = new StackPanel { Margin = new Thickness(UiTheme.Space16) };
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(new TextBlock { Text = "インタレースTSから比較用動画を生成", Style = (Style)FindResource("UiTitleStyle") });
        root.Children.Add(new TextBlock { Text = "同じ解除済み基準から選択コーデックの動画を作ります。現在は映像のみ、Matroska出力の試験です。",
            TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("UiSmallTextStyle") });
        AddLabel(root, "入力動画（TSなど）");
        root.Children.Add(Row(input, chooseInput));
        AddLabel(root, "映像ストリーム");
        root.Children.Add(videoStream);
        AddLabel(root, "読み込んだ動画の情報");
        var information = new Grid();
        information.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        information.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        information.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        information.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumnSpan(inputInfo, 2);
        Grid.SetRow(inputInfoLeft, 1);
        Grid.SetRow(inputInfoRight, 1);
        Grid.SetColumn(inputInfoRight, 1);
        inputInfoLeft.Margin = new Thickness(0, 4, 4, 0);
        inputInfoRight.Margin = new Thickness(4, 4, 0, 0);
        information.Children.Add(inputInfo);
        information.Children.Add(inputInfoLeft);
        information.Children.Add(inputInfoRight);
        root.Children.Add(information);
        AddLabel(root, "インタレース解除方式・コマ数・フィールド順");
        deinterlace.ItemsSource = new[] { "解除しない", "YADIF", "BWDIF" };
        deinterlace.SelectedIndex = 2;
        cadence.ItemsSource = new[] { "元と同じ", "約2倍" };
        cadence.SelectedIndex = 0;
        parity.ItemsSource = new[] { "自動", "TFF", "BFF" };
        parity.SelectedIndex = 0;
        root.Children.Add(Row(deinterlace, cadence, parity));
        root.Children.Add(new TextBlock { Text = "「解除しない」の出力は現行の比較画面へ自動登録しません。フィールド情報の保持は実TSでの確認が必要です。",
            TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("UiSmallTextStyle") });
        AddLabel(root, "出力fps");
        fps.DisplayMemberPath = nameof(EncodingFpsChoice.Display);
        fps.ItemsSource = FpsChoices;
        fps.SelectedIndex = 0;
        fps.MinWidth = 700;
        root.Children.Add(fps);
        AddLabel(root, "映像エンコーダー");
        encoder.MinWidth = 700;
        root.Children.Add(encoder);
        AddLabel(root, "レート制御");
        rateControl.ItemsSource = new[] { "固定ビットレート", "可変ビットレート", "品質固定" };
        rateControl.SelectedIndex = 1;
        root.Children.Add(rateControl);
        AddLabel(root, "ビットレート（kbps）");
        root.Children.Add(bitrate);
        AddLabel(root, "品質値（整数）");
        root.Children.Add(quality);
        root.Children.Add(qualityHint);
        root.Children.Add(temporary);
        AddLabel(root, "比較動画の保存先（保存モード）");
        root.Children.Add(Row(output, chooseOutput));
        AddLabel(root, "FFmpegコマンド（選択してコピー可能）");
        root.Children.Add(command);
        root.Children.Add(temporaryHint);
        root.Children.Add(Row(start, cancel));
        root.Children.Add(status);

        foreach (var control in new Control[] { input, output, inputInfo, inputInfoLeft, inputInfoRight,
                     command, bitrate, quality,
                     videoStream, encoder, deinterlace, cadence, parity, fps, rateControl,
                     temporary, start, cancel, chooseInput, chooseOutput }) UiTheme.ApplyStandardSizing(control);
        bitrate.Width = quality.Width = 105;
        input.Text = initialInput ?? "";
        chooseInput.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = "動画ファイル|*.ts;*.m2ts;*.mkv;*.mp4;*.mov;*.avi|すべてのファイル|*.*" };
            if (dialog.ShowDialog(this) == true) { input.Text = dialog.FileName; await InspectInputAsync(); }
        };
        input.LostFocus += async (_, _) =>
        {
            if (input.Text != inspectedPath) await InspectInputAsync();
        };
        chooseOutput.Click += (_, _) =>
        {
            var dialog = new SaveFileDialog { Filter = "Matroska動画|*.mkv", DefaultExt = ".mkv",
                FileName = Path.GetFileNameWithoutExtension(input.Text) + "_比較.mkv" };
            if (dialog.ShowDialog(this) == true) { output.Text = dialog.FileName; temporary.IsChecked = false; }
        };
        videoStream.SelectionChanged += (_, _) => { ShowInputInfo(); UpdateCommand(); };
        deinterlace.SelectionChanged += (_, _) =>
        { cadence.IsEnabled = parity.IsEnabled = deinterlace.SelectedIndex != 0; UpdateFpsDescription(); UpdateCommand(); };
        cadence.SelectionChanged += (_, _) => { UpdateFpsDescription(); UpdateCommand(); };
        parity.SelectionChanged += (_, _) => UpdateCommand();
        fps.SelectionChanged += (_, _) => UpdateCommand();
        encoder.SelectionChanged += (_, _) => { UpdateRateControls(); UpdateCommand(); };
        rateControl.SelectionChanged += (_, _) => { UpdateRateControls(); UpdateCommand(); };
        bitrate.TextChanged += (_, _) => UpdateCommand();
        quality.TextChanged += (_, _) => UpdateCommand();
        input.TextChanged += (_, _) =>
        { inspectVersion++; inspectedPath = null; ShowInputInfoState("未解析"); videoStream.ItemsSource = null; UpdateFpsDescription(); UpdateCommand(); };
        output.TextChanged += (_, _) => UpdateCommand();
        temporary.Checked += (_, _) => UpdateOutputState();
        temporary.Unchecked += (_, _) => UpdateOutputState();
        cancel.Click += (_, _) => operation?.Cancel();
        start.Click += async (_, _) =>
        {
            if (input.Text != inspectedPath) await InspectInputAsync();
            await EncodeAsync();
        };
        Closing += OnClosing;
        Loaded += async (_, _) =>
        {
            UpdateOutputState();
            await InitializeAsync();
            if (automatic) await EncodeAsync();
        };
    }

    private static void AddLabel(Panel panel, string text) => panel.Children.Add(new TextBlock
    { Text = text, Margin = new Thickness(0, 10, 0, 3), Style = (Style)Application.Current.FindResource("UiSectionStyle") });

    private static StackPanel Row(params UIElement[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        foreach (var control in controls)
        {
            if (control is FrameworkElement element)
            {
                element.Margin = new Thickness(0, 0, 8, 0);
                if (control is TextBox box && double.IsNaN(box.Width)) element.Width = 700;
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
            encoder.DisplayMemberPath = nameof(EncodingChoice.Display);
            encoder.ItemsSource = encoders;
            var choice = encoders.FirstOrDefault(item => item.Encoder == (initialEncoder ?? "libx264"));
            if (initialEncoder is not null && choice is null)
                throw new InvalidOperationException("指定したエンコーダーは使用中のFFmpegにありません。");
            encoder.SelectedItem = choice ?? encoders.FirstOrDefault();
            if (yadifMode) deinterlace.SelectedIndex = 1;
            if (noDeinterlaceMode) deinterlace.SelectedIndex = 0;
            if (cbrMode) rateControl.SelectedIndex = 0;
            if (qualityMode) rateControl.SelectedIndex = 2;
            status.Text = $"代表的な映像エンコーダー {encoders.Count}種類を検出しました。";
            if (!string.IsNullOrWhiteSpace(input.Text)) await InspectInputAsync();
            if (fieldMode) { cadence.SelectedIndex = 1; fps.SelectedIndex = 7; }
            if (saveMode && !string.IsNullOrWhiteSpace(input.Text))
            {
                output.Text = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input.Text))!, "保存比較.mkv");
                temporary.IsChecked = false;
            }
            UpdateCommand();
        }
        catch (Exception error) { status.Text = "FFmpegの確認に失敗しました: " + error.Message; }
    }

    private async Task InspectInputAsync()
    {
        var version = ++inspectVersion;
        videoStream.ItemsSource = null;
        ShowInputInfoState("解析中");
        if (service is null || !File.Exists(input.Text)) { ShowInputInfoState("入力動画が見つかりません。"); return; }
        var path = input.Text;
        try
        {
            var videos = await service.ProbeVideosAsync(path, CancellationToken.None);
            if (version != inspectVersion || path != input.Text) return;
            videoStream.DisplayMemberPath = nameof(EncodingInput.StreamIndex);
            videoStream.ItemsSource = videos;
            videoStream.SelectedIndex = 0;
            inspectedPath = path;
            ShowInputInfo();
            if (videos[0].FieldOrder == "progressive") deinterlace.SelectedIndex = 0;
            if (videos[0].FieldOrder is "progressive" or "unknown" or "不明")
                status.Text = "フィールド順を確認してください。自動判定が不確かな素材はTFF/BFFを指定します。";
        }
        catch (Exception error)
        { if (version == inspectVersion) ShowInputInfoState("入力情報を取得できません: " + error.Message); }
        UpdateCommand();
    }

    private void ShowInputInfoState(string message)
    {
        inputInfo.Text = message;
        inputInfoLeft.Text = "";
        inputInfoRight.Text = "";
    }

    private void ShowInputInfo()
    {
        if (videoStream.SelectedItem is not EncodingInput info) return;
        var bitsPerSecond = info.VideoBitrateBps ?? info.FileBitrateBps;
        var bitrateText = bitsPerSecond is long value
            ? $"{Math.Round(value / 1000.0, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture)} kbps" +
              (info.VideoBitrateBps is null ? "（ファイル全体）" : "")
            : "不明";
        var frameRateText = FormatFrameRate(info.FrameRate);
        var durationText = double.TryParse(info.Duration, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? seconds.ToString("0.##", CultureInfo.InvariantCulture) + " 秒" : "不明";
        inputInfo.Text = "ファイル名: " + Path.GetFileName(info.Path);
        inputInfoLeft.Text = $"解像度: {info.Width}×{info.Height}\nコーデック: {info.Codec}\n映像ストリーム: {info.StreamIndex}\n音声: {(info.HasAudio ? "あり" : "なし")}";
        inputInfoRight.Text = $"平均fps: {frameRateText}\nビットレート: {bitrateText}\n時間: {durationText}";
        UpdateFpsDescription();
    }

    private static string FormatFrameRate(string rate)
    {
        var parts = rate.Split('/');
        if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], CultureInfo.InvariantCulture, out var denominator) && denominator > 0 && numerator > 0)
            return (numerator / denominator).ToString("0.###", CultureInfo.InvariantCulture) + " fps";
        return "不明";
    }

    private void UpdateFpsDescription()
    {
        if (fps.ItemsSource is null) return;
        var previous = fps.SelectedItem as EncodingFpsChoice;
        var label = "解除後と同じ（不明） — 解除後のfpsを保つ。";
        if (videoStream.SelectedItem is EncodingInput info)
        {
            var parts = info.FrameRate.Split('/');
            if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var numerator) &&
                double.TryParse(parts[1], CultureInfo.InvariantCulture, out var denominator) && denominator > 0)
            {
                var multiplier = deinterlace.SelectedIndex != 0 && cadence.SelectedIndex == 1 ? 2 : 1;
                label = $"解除後と同じ（約{numerator / denominator * multiplier:0.###} fps） — 解除後のfpsを保つ。";
            }
        }
        var choices = new[] { new EncodingFpsChoice(label, null) }.Concat(FpsChoices.Skip(1)).ToArray();
        fps.ItemsSource = choices;
        fps.SelectedItem = choices.First(choice => choice.Value == previous?.Value);
    }

    private void UpdateRateControls()
    {
        var selected = encoder.SelectedItem as EncodingChoice;
        var lossless = selected?.Encoder == "ffv1";
        rateControl.IsEnabled = !lossless;
        bitrate.IsEnabled = !lossless && rateControl.SelectedIndex != 2;
        quality.IsEnabled = !lossless && rateControl.SelectedIndex == 2;
        if (lossless) { qualityHint.Text = "FFV1は可逆圧縮のためレート制御の指定は不要です。"; return; }
        if (selected is null) return;
        var (minimum, maximum) = EncodingTestService.QualityRange(selected.Encoder);
        var name = selected.Encoder switch
        {
            "mpeg2video" => "qscale",
            "libx264" or "libx265" or "libaom-av1" or "libsvtav1" => "CRF",
            _ when selected.Encoder.EndsWith("_qsv", StringComparison.Ordinal) => "global_quality",
            _ => "CQ"
        };
        qualityHint.Text = $"品質値: {name} {minimum}～{maximum}（小さいほど高画質）。ビットレートは目標値です。";
    }

    private void UpdateOutputState()
    {
        var save = temporary.IsChecked != true;
        output.IsEnabled = save;
        chooseOutput.IsEnabled = save && operation is null;
        temporaryHint.Visibility = save ? Visibility.Collapsed : Visibility.Visible;
        UpdateCommand();
    }

    private bool TryCreateRequest(out EncodingRequest? request, out string error)
    {
        request = null; error = "";
        if (service is null || !File.Exists(input.Text) || videoStream.SelectedItem is not EncodingInput video ||
            encoder.SelectedItem is not EncodingChoice selectedEncoder)
        { error = "入力動画、映像ストリーム、FFmpeg、エンコーダーを確認してください。"; return false; }
        var useTemporary = temporary.IsChecked == true;
        if (!useTemporary && string.IsNullOrWhiteSpace(output.Text))
        { error = "比較動画の保存先を選択してください。"; return false; }
        string encodedPath;
        try { encodedPath = useTemporary ? Path.Combine(temporaryDirectory, "比較.mkv") : Path.GetFullPath(output.Text); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        { error = "保存先が正しくありません。"; return false; }
        var referencePath = useTemporary ? Path.Combine(temporaryDirectory, "基準.mkv") :
            Path.Combine(Path.GetDirectoryName(encodedPath)!, Path.GetFileNameWithoutExtension(encodedPath) + "_基準.mkv");
        var bitrateValid = int.TryParse(bitrate.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var bitrateValue);
        var qualityValid = int.TryParse(quality.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var qualityValue);
        if (!bitrateValid && selectedEncoder.Encoder != "ffv1" && rateControl.SelectedIndex != 2)
        { error = "ビットレートは正の整数で入力してください。"; return false; }
        if (!qualityValid && selectedEncoder.Encoder != "ffv1" && rateControl.SelectedIndex == 2)
        { error = "品質値は整数で入力してください。"; return false; }
        request = new EncodingRequest(input.Text, referencePath, encodedPath, selectedEncoder.Encoder,
            (EncodingDeinterlace)deinterlace.SelectedIndex, (EncodingParity)parity.SelectedIndex,
            (fps.SelectedItem as EncodingFpsChoice)?.Value,
            cadence.SelectedIndex == 1 ? EncodingCadence.Field : EncodingCadence.Frame,
            (EncodingRateControl)rateControl.SelectedIndex, bitrateValue, qualityValue, video.StreamIndex);
        try { EncodingTestService.BuildCommands(request); }
        catch (Exception e) when (e is ArgumentException or PathTooLongException)
        { error = e.Message; request = null; return false; }
        return true;
    }

    private void UpdateCommand()
    {
        if (!TryCreateRequest(out var request, out var error) || request is null)
        { command.Text = "設定待ち: " + error; return; }
        var commands = EncodingTestService.BuildCommands(request);
        command.Text = RenderCommand(service!.FfmpegPath, commands.Reference) + Environment.NewLine +
            RenderCommand(service.FfmpegPath, commands.Encoded);
    }

    private static string RenderCommand(string executable, IReadOnlyList<string> arguments)
        => string.Join(" ", new[] { executable }.Concat(arguments).Select(QuoteForCmd));

    private static string QuoteForCmd(string value)
        => "\"" + value.Replace("%", "\"^%\"", StringComparison.Ordinal) + "\"";

    private async Task EncodeAsync()
    {
        if (operation is not null) return;
        if (!TryCreateRequest(out var request, out var error) || request is null)
        { status.Text = error; if (automatic) Application.Current.Shutdown(1); return; }
        operation = new CancellationTokenSource();
        start.IsEnabled = false; cancel.IsEnabled = true;
        SetInputsEnabled(false);
        var exitCode = 0;
        try
        {
            var result = await service!.EncodeAsync(request, new Progress<string>(message => status.Text = message), operation.Token);
            status.Text = $"生成完了：基準 {result.ReferenceInfo.FrameRate} fps / 比較 {result.EncodedInfo.FrameRate} fps / " +
                $"各 {result.FrameCount} フレーム。\n基準: {result.Reference}\n比較: {result.Encoded}";
            if (automatic) Console.WriteLine($"エンコード専用画面: 2本の復号フレーム数 {result.FrameCount}、解像度・fpsが一致");
        }
        catch (OperationCanceledException)
        { status.Text = "エンコードを中断しました。未完成の出力を削除しました。"; exitCode = 1; }
        catch (Exception exception)
        { status.Text = "エンコードに失敗しました: " + exception.Message; exitCode = 1; }
        finally
        {
            operation.Dispose(); operation = null;
            start.IsEnabled = true; cancel.IsEnabled = false;
            SetInputsEnabled(true);
            UpdateOutputState();
            if (closeRequested) Close();
        }
        if (automatic) Application.Current.Shutdown(exitCode);
    }

    private void SetInputsEnabled(bool enabled)
    {
        foreach (var control in new Control[] { input, output, videoStream, encoder, deinterlace,
                     cadence, parity, fps, rateControl, bitrate, quality, temporary, chooseInput, chooseOutput })
            control.IsEnabled = enabled;
        cadence.IsEnabled = enabled && deinterlace.SelectedIndex != 0;
        parity.IsEnabled = enabled && deinterlace.SelectedIndex != 0;
        if (enabled) UpdateRateControls();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (operation is not null)
        { e.Cancel = true; closeRequested = true; operation.Cancel(); return; }
        if (Directory.Exists(temporaryDirectory)) Directory.Delete(temporaryDirectory, recursive: true);
    }
}
