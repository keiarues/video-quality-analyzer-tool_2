using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

internal sealed record EncodingFpsChoice(string Display, string? Value);

public partial class EncodingWindow : Window
{
    private readonly bool automatic;
    private readonly bool fieldMode;
    private readonly bool yadifMode;
    private readonly bool bwdifMode;
    private readonly bool noDeinterlaceMode;
    private readonly bool cbrMode;
    private readonly bool qualityMode;
    private readonly bool referenceMode;
    private readonly bool verifyTheme;
    private readonly string? initialEncoder;
    private readonly EncodingService? service;
    private CancellationTokenSource? operation;
    private int inspectVersion;
    private string? inspectedPath;
    private bool outputEditedByUser;
    private bool settingSuggestedOutput;
    private bool closeRequested;
    private Func<string, Task<bool>>? referenceCallback;
    private bool updatingRateControls;
    private bool updatingResolution;
    private int previousRateControlIndex = 1;
    private string previousBitrate = "4000";
    private string previousQuality = "23";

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

    public EncodingWindow() : this(false, null, false, null) { }

    internal EncodingWindow(string? initialInput, Func<string, Task<bool>> onReferenceEncoded)
        : this(false, initialInput, false, null) => referenceCallback = onReferenceEncoded;

    internal EncodingWindow(bool automatic, string? initialInput, bool fieldMode, string? initialEncoder,
        bool yadifMode = false, bool noDeinterlaceMode = false, bool cbrMode = false, bool qualityMode = false,
        bool referenceMode = false, bool bwdifMode = false, bool verifyTheme = false)
    {
        this.automatic = automatic;
        this.fieldMode = fieldMode;
        this.yadifMode = yadifMode;
        this.bwdifMode = bwdifMode;
        this.noDeinterlaceMode = noDeinterlaceMode;
        this.cbrMode = cbrMode;
        this.qualityMode = qualityMode;
        this.referenceMode = referenceMode;
        this.verifyTheme = verifyTheme;
        this.initialEncoder = initialEncoder;
        InitializeComponent();
        if (DesignerProperties.GetIsInDesignMode(this)) return;
        var ffmpeg = FfmpegSettings.ActivePath;
        if (!string.IsNullOrWhiteSpace(ffmpeg)) service = new EncodingService(ffmpeg);
        rateControl.ItemsSource = new[] { "固定ビットレート", "可変ビットレート", "品質固定" };
        rateControl.SelectedIndex = 1;
        deinterlace.ItemsSource = new[]
        {
            "解除しない — インタレースを保持して出力する。",
            "YADIF — 一般的な解除方式で、処理が比較的軽い。",
            "BWDIF — 動きのある場面でも滑らかに補間する。"
        };
        deinterlace.SelectedIndex = 1;
        cadence.ItemsSource = new[] { "元と同じ", "約2倍" };
        cadence.SelectedIndex = 0;
        parity.ItemsSource = new[] { "自動", "TFF", "BFF" };
        parity.SelectedIndex = 0;
        fps.DisplayMemberPath = nameof(EncodingFpsChoice.Display);
        fps.ItemsSource = FpsChoices;
        fps.SelectedIndex = 0;
        resolutionPreset.ItemsSource = EncodingResolutionCatalog.Choices;
        resolutionPreset.SelectedIndex = 0;
        resolutionPreset.SelectionChanged += (_, _) => { UpdateResolutionControls(); UpdateCommand(); };
        foreach (var box in new[] { resolutionWidth, resolutionHeight })
            box.TextChanged += (_, _) =>
            {
                if (updatingResolution) return;
                resolutionPreset.SelectedItem = EncodingResolutionCatalog.Choices.Last();
                UpdateCommand();
            };
        foreach (var option in new[] { cutWhole, cutRange, cutPeriodic })
        {
            option.Checked += (_, _) => { UpdateTimeControls(); UpdateSuggestedOutput(); UpdateCommand(); };
        }
        foreach (var box in new[] { rangeStart, rangeEnd, periodicStart, periodicInterval, periodicLength, periodicEnd })
            box.TextChanged += (_, _) => UpdateCommand();
        UpdateTimeControls();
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
            var dialog = new SaveFileDialog { Filter = "Matroska動画|*.mkv", DefaultExt = ".mkv", OverwritePrompt = false,
                FileName = Path.GetFileName(output.Text),
                InitialDirectory = File.Exists(input.Text) ? Path.GetDirectoryName(Path.GetFullPath(input.Text)) : null };
            if (dialog.ShowDialog(this) == true)
            {
                outputEditedByUser = true;
                output.Text = dialog.FileName;
            }
        };
        videoStream.SelectionChanged += (_, _) => { ShowInputInfo(); UpdateResolutionControls(); UpdateCommand(); };
        deinterlace.SelectionChanged += (_, _) =>
        { cadence.IsEnabled = parity.IsEnabled = deinterlace.SelectedIndex != 0; UpdateFpsDescription(); UpdateCommand(); };
        cadence.SelectionChanged += (_, _) => { UpdateFpsDescription(); UpdateCommand(); };
        parity.SelectionChanged += (_, _) => UpdateCommand();
        fps.SelectionChanged += (_, _) => UpdateCommand();
        encoder.SelectionChanged += (_, _) => { UpdateRateControls(); UpdateSuggestedOutput(); UpdateCommand(); };
        rateControl.SelectionChanged += (_, _) => { UpdateRateControls(); UpdateSuggestedOutput(); UpdateCommand(); };
        bitrate.TextChanged += (_, _) => { UpdateSuggestedOutput(); UpdateCommand(); };
        quality.TextChanged += (_, _) => { UpdateSuggestedOutput(); UpdateCommand(); };
        input.TextChanged += (_, _) =>
        { inspectVersion++; inspectedPath = null; ShowInputInfoState("未解析"); videoStream.ItemsSource = null; UpdateResolutionControls(); UpdateFpsDescription(); UpdateSuggestedOutput(); UpdateCommand(); };
        output.TextChanged += (_, _) =>
        {
            if (!settingSuggestedOutput) outputEditedByUser = true;
            UpdateCommand();
        };
        useAsReference.Checked += (_, _) => { UpdateSuggestedOutput(); UpdateCommand(); };
        useAsReference.Unchecked += (_, _) => { UpdateSuggestedOutput(); UpdateCommand(); };
        encodeAction.Click += async (_, _) =>
        {
            if (operation is not null)
            {
                encodeAction.IsEnabled = false;
                operation.Cancel();
                return;
            }
            encodeAction.IsEnabled = false;
            try
            {
                if (input.Text != inspectedPath) await InspectInputAsync();
                await EncodeAsync();
            }
            finally { encodeAction.IsEnabled = true; }
        };
        Closing += OnClosing;
        Loaded += async (_, _) =>
        {
            await InitializeAsync();
            if (verifyTheme)
            {
                try { await VerifyThemeAsync(); Application.Current.Shutdown(0); }
                catch (Exception error) { Console.Error.WriteLine(error.Message); Application.Current.Shutdown(1); }
                return;
            }
            if (automatic) encodeAction.RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        };
    }

    private async Task InitializeAsync()
    {
        if (service is null) { status.Text = "FFmpegとFFprobeを検出できません。設定画面で指定してください。"; return; }
        try
        {
            var encoders = EncodingCatalog.Available(await service.EncodersAsync(CancellationToken.None));
            encoder.DisplayMemberPath = nameof(EncodingChoice.Display);
            encoder.ItemsSource = encoders;
            var choice = encoders.FirstOrDefault(item => item.Encoder == (initialEncoder ?? "ffv1"));
            if (initialEncoder is not null && choice is null)
                throw new InvalidOperationException("指定したエンコーダーは使用中のFFmpegにありません。");
            encoder.SelectedItem = choice ?? encoders.FirstOrDefault();
            if (yadifMode) deinterlace.SelectedIndex = 1;
            if (bwdifMode) deinterlace.SelectedIndex = 2;
            if (noDeinterlaceMode) deinterlace.SelectedIndex = 0;
            if ((encoder.SelectedItem as EncodingChoice)?.Encoder != "ffv1" && cbrMode) rateControl.SelectedIndex = 0;
            if ((encoder.SelectedItem as EncodingChoice)?.Encoder != "ffv1" && qualityMode) rateControl.SelectedIndex = 2;
            if (referenceMode) useAsReference.IsChecked = true;
            if (!string.IsNullOrWhiteSpace(input.Text)) await InspectInputAsync();
            if (fieldMode) { cadence.SelectedIndex = 1; fps.SelectedIndex = 7; }
            UpdateCommand();
        }
        catch (Exception error) { status.Text = "FFmpegの確認に失敗しました: " + error.Message; }
    }

    private void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = operation is null && e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Any(File.Exists)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnPreviewDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (operation is not null || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        var path = paths.FirstOrDefault(File.Exists);
        if (path is null) { status.Text = "動画ファイルをドロップしてください。"; return; }
        input.Text = path;
        await InspectInputAsync();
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
            if (double.TryParse(videos[0].Duration, NumberStyles.Float, CultureInfo.InvariantCulture, out var duration))
            {
                var durationText = TimeSpan.FromSeconds(Math.Floor(duration)).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(rangeEnd.Text)) rangeEnd.Text = durationText;
                if (string.IsNullOrWhiteSpace(periodicEnd.Text)) periodicEnd.Text = durationText;
            }
            UpdateSuggestedOutput();
            ShowInputInfo();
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
    }

    private void ShowInputInfo()
    {
        if (videoStream.ItemsSource is not IReadOnlyList<EncodingInput> videos || videos.Count == 0) return;
        inputInfo.Text = EncodingInputSummary.Format(videos,
            (videoStream.SelectedItem as EncodingInput)?.StreamIndex);
        UpdateFpsDescription();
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
        if (updatingRateControls) return;
        var selected = encoder.SelectedItem as EncodingChoice;
        var lossless = selected?.Encoder == "ffv1";
        updatingRateControls = true;
        try
        {
            if (lossless)
            {
                if (rateControl.SelectedIndex >= 0)
                {
                    previousRateControlIndex = rateControl.SelectedIndex;
                    previousBitrate = bitrate.Text;
                    previousQuality = quality.Text;
                }
                rateControl.SelectedIndex = -1;
                bitrate.Text = "";
                quality.Text = "";
            }
            else if (selected is not null && rateControl.SelectedIndex < 0)
            {
                rateControl.SelectedIndex = previousRateControlIndex;
                bitrate.Text = previousBitrate;
                quality.Text = previousQuality;
            }
        }
        finally { updatingRateControls = false; }
        rateControl.IsEnabled = !lossless;
        bitrate.IsEnabled = !lossless && rateControl.SelectedIndex != 2;
        quality.IsEnabled = !lossless && rateControl.SelectedIndex == 2;
        if (lossless) { qualityHint.Text = "FFV1は可逆圧縮のためレート制御の指定は不要です。"; return; }
        if (selected is null) return;
        var (minimum, maximum) = EncodingService.QualityRange(selected.Encoder);
        var name = selected.Encoder switch
        {
            "mpeg2video" => "qscale",
            "libx264" or "libx265" or "libaom-av1" or "libsvtav1" => "CRF",
            _ when selected.Encoder.EndsWith("_qsv", StringComparison.Ordinal) => "global_quality",
            _ => "CQ"
        };
        qualityHint.Text = $"品質値: {name} {minimum}～{maximum}（小さいほど高画質）。ビットレートは目標値です。";
    }

    private void UpdateSuggestedOutput()
    {
        if (outputEditedByUser || !File.Exists(input.Text) || encoder.SelectedItem is not EncodingChoice selected)
            return;
        var suggested = EncodingOutputName.Suggest(input.Text, selected.Encoder,
            (EncodingRateControl)rateControl.SelectedIndex, bitrate.Text, quality.Text,
            useAsReference.IsChecked == true,
            cutRange.IsChecked == true ? EncodingCutMode.Range :
            cutPeriodic.IsChecked == true ? EncodingCutMode.Periodic : EncodingCutMode.Whole);
        settingSuggestedOutput = true;
        try { output.Text = suggested; }
        finally { settingSuggestedOutput = false; }
    }

    private void UpdateResolutionControls()
    {
        if (resolutionPreset.SelectedItem is not EncodingResolutionChoice choice ||
            choice.Kind == EncodingResolutionKind.Header) return;
        if (choice.Kind == EncodingResolutionKind.Custom) return;
        var width = choice.Kind == EncodingResolutionKind.Unchanged
            ? (videoStream.SelectedItem as EncodingInput)?.Width : choice.Width;
        var height = choice.Kind == EncodingResolutionKind.Unchanged
            ? (videoStream.SelectedItem as EncodingInput)?.Height : choice.Height;
        updatingResolution = true;
        try
        {
            resolutionWidth.Text = width?.ToString(CultureInfo.InvariantCulture) ?? "";
            resolutionHeight.Text = height?.ToString(CultureInfo.InvariantCulture) ?? "";
        }
        finally { updatingResolution = false; }
    }

    private bool TryCreateRequest(out EncodingRequest? request, out string error)
    {
        request = null; error = "";
        if (service is null || !File.Exists(input.Text) || videoStream.SelectedItem is not EncodingInput video ||
            encoder.SelectedItem is not EncodingChoice selectedEncoder)
        { error = "入力動画、映像ストリーム、FFmpeg、エンコーダーを確認してください。"; return false; }
        if (string.IsNullOrWhiteSpace(output.Text))
        { error = "エンコード動画の保存先を選択してください。"; return false; }
        string encodedPath;
        try { encodedPath = Path.GetFullPath(output.Text); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        { error = "保存先が正しくありません。"; return false; }
        var bitrateValid = int.TryParse(bitrate.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var bitrateValue);
        var qualityValid = int.TryParse(quality.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var qualityValue);
        if (!bitrateValid && selectedEncoder.Encoder != "ffv1" && rateControl.SelectedIndex != 2)
        { error = "ビットレートは正の整数で入力してください。"; return false; }
        if (!qualityValid && selectedEncoder.Encoder != "ffv1" && rateControl.SelectedIndex == 2)
        { error = "品質値は整数で入力してください。"; return false; }
        if (resolutionPreset.SelectedItem is not EncodingResolutionChoice selectedResolution ||
            selectedResolution.Kind == EncodingResolutionKind.Header)
        { error = "出力解像度を選択してください。"; return false; }
        int? outputWidth = null, outputHeight = null;
        if (selectedResolution.Kind == EncodingResolutionKind.Preset)
        { outputWidth = selectedResolution.Width; outputHeight = selectedResolution.Height; }
        else if (selectedResolution.Kind == EncodingResolutionKind.Custom)
        {
            if (!int.TryParse(resolutionWidth.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var width) ||
                !int.TryParse(resolutionHeight.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var height))
            { error = "幅と高さは整数で入力してください。"; return false; }
            outputWidth = width; outputHeight = height;
        }
        var cutMode = cutRange.IsChecked == true ? EncodingCutMode.Range :
            cutPeriodic.IsChecked == true ? EncodingCutMode.Periodic : EncodingCutMode.Whole;
        double startSeconds = 0, endSeconds = 0, intervalSeconds = 15, clipSeconds = 3;
        if (cutMode != EncodingCutMode.Whole)
        {
            var startText = cutMode == EncodingCutMode.Range ? rangeStart.Text : periodicStart.Text;
            var endText = cutMode == EncodingCutMode.Range ? rangeEnd.Text : periodicEnd.Text;
            if (!TimeSpan.TryParse(startText, CultureInfo.InvariantCulture, out var start) ||
                !TimeSpan.TryParse(endText, CultureInfo.InvariantCulture, out var end))
            { error = "開始・終了時刻を時:分:秒で入力してください。"; return false; }
            startSeconds = Math.Floor(start.TotalSeconds); endSeconds = Math.Floor(end.TotalSeconds);
            if (double.TryParse(video.Duration, NumberStyles.Float, CultureInfo.InvariantCulture, out var duration) &&
                endSeconds > duration + 0.001)
            { error = "終了時刻が動画の時間を超えています。"; return false; }
        }
        if (cutMode == EncodingCutMode.Periodic &&
            (!double.TryParse(periodicInterval.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out intervalSeconds) ||
             !double.TryParse(periodicLength.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out clipSeconds)))
        { error = "間隔と長さを秒数で入力してください。"; return false; }
        intervalSeconds = Math.Floor(intervalSeconds);
        clipSeconds = Math.Floor(clipSeconds);
        request = new EncodingRequest(input.Text, encodedPath, selectedEncoder.Encoder,
            (EncodingDeinterlace)deinterlace.SelectedIndex, (EncodingParity)parity.SelectedIndex,
            (fps.SelectedItem as EncodingFpsChoice)?.Value,
            cadence.SelectedIndex == 1 ? EncodingCadence.Field : EncodingCadence.Frame,
            (EncodingRateControl)rateControl.SelectedIndex, bitrateValue, qualityValue, video.StreamIndex,
            cutMode, startSeconds, endSeconds, intervalSeconds, clipSeconds, video.AudioStreamIndices,
            OutputWidth: outputWidth, OutputHeight: outputHeight);
        try { EncodingService.BuildCommand(request); }
        catch (Exception e) when (e is ArgumentException or PathTooLongException)
        { error = e.Message; request = null; return false; }
        return true;
    }

    private void UpdateCommand()
    {
        if (!TryCreateRequest(out var request, out var error) || request is null)
        { command.Text = "設定待ち: " + error; return; }
        command.Text = RenderCommand(service!.FfmpegPath, EncodingService.BuildCommand(request));
    }

    private void UpdateTimeControls()
    {
        foreach (var box in new[] { rangeStart, rangeEnd }) box.IsEnabled = cutRange.IsChecked == true;
        foreach (var box in new[] { periodicStart, periodicInterval, periodicLength, periodicEnd })
            box.IsEnabled = cutPeriodic.IsChecked == true;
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
        if (File.Exists(request.EncodedOutput) && !automatic)
        {
            if (MessageBox.Show(this, $"次の動画ファイルを上書きしますか？\n{request.EncodedOutput}\n上書き開始後は元のファイルを復元できません。",
                "上書き保存の確認", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            { status.Text = "上書き保存を取り消しました。"; return; }
            request = request with { OverwriteExisting = true };
        }
        operation = new CancellationTokenSource();
        encodeAction.Content = "中断";
        encodeAction.IsEnabled = true;
        SetInputsEnabled(false);
        var exitCode = 0;
        try
        {
            var result = await service!.EncodeAsync(request, new Progress<string>(message => status.Text = message), operation.Token);
            status.Text = $"生成完了：{result.OutputInfo.FrameRate} fps / {result.FrameCount} フレーム。\n出力: {result.Output}";
            if (automatic) Console.WriteLine($"エンコード専用画面: 出力 {result.FrameCount} フレーム、保存先 {result.Output}");
            if (useAsReference.IsChecked == true && referenceCallback is not null &&
                await referenceCallback(result.Output)) closeRequested = true;
        }
        catch (OperationCanceledException)
        { status.Text = request.OverwriteExisting
            ? "エンコードを中断しました。上書き先に未完成のファイルが残る場合があります。"
            : "エンコードを中断しました。未完成の出力を削除しました。"; exitCode = 1; }
        catch (Exception exception)
        { status.Text = "エンコードに失敗しました: " + exception.Message +
            (request.OverwriteExisting ? "\n上書き先に未完成のファイルが残る場合があります。" : ""); exitCode = 1; }
        finally
        {
            operation.Dispose(); operation = null;
            encodeAction.Content = "エンコード開始";
            encodeAction.IsEnabled = true;
            SetInputsEnabled(true);
            if (closeRequested) Close();
        }
        if (automatic) Application.Current.Shutdown(exitCode);
    }

    private void SetInputsEnabled(bool enabled)
    {
        foreach (var control in new Control[] { input, output, videoStream, encoder, resolutionPreset,
                     resolutionWidth, resolutionHeight, deinterlace,
                     cadence, parity, fps, rateControl, bitrate, quality, useAsReference, chooseInput, chooseOutput,
                     cutWhole, cutRange, cutPeriodic, rangeStart, rangeEnd, periodicStart, periodicInterval,
                     periodicLength, periodicEnd })
            control.IsEnabled = enabled;
        cadence.IsEnabled = enabled && deinterlace.SelectedIndex != 0;
        parity.IsEnabled = enabled && deinterlace.SelectedIndex != 0;
        if (enabled) { UpdateRateControls(); UpdateTimeControls(); }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (operation is not null)
        { e.Cancel = true; closeRequested = true; operation.Cancel(); return; }
    }
}
