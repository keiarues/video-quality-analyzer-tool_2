using System.Globalization;
using System.IO;

namespace VideoQualityAnalyzer.Media;

public static class EncodingInputSummary
{
    public static string Format(IReadOnlyList<EncodingInput> videos, int? selectedStreamIndex = null)
    {
        if (videos.Count == 0) return "映像ストリームが見つかりません。";
        var first = videos[0];
        var duration = double.TryParse(first.Duration, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? seconds.ToString("0.##", CultureInfo.InvariantCulture) + " 秒" : "不明";
        var audio = first.AudioStreamCount > 0 ? $"あり（{first.AudioStreamCount}ストリーム）"
            : first.HasAudio ? "あり" : "なし";
        var lines = new List<string>
        {
            "ファイル名: " + Path.GetFileName(first.Path),
            $"時間: {duration}  |  音声: {audio}"
        };
        foreach (var video in videos)
        {
            var bitrate = video.VideoBitrateBps ?? video.FileBitrateBps;
            var bitrateText = bitrate is long value
                ? $"{Math.Round(value / 1000.0, MidpointRounding.AwayFromZero).ToString("N0", CultureInfo.InvariantCulture)} kbps" +
                  (video.VideoBitrateBps is null ? "（ファイル全体）" : "")
                : "不明";
            var interlace = video.FieldOrder switch
            {
                "progressive" => "なし（プログレッシブ）",
                "unknown" or "不明" => "不明",
                _ => "あり（" + video.FieldOrder + "）"
            };
            var selected = video.StreamIndex == selectedStreamIndex ? "（選択中）" : "";
            lines.Add($"映像ストリーム: #{video.StreamIndex}{selected}  |  解像度: {video.Width}×{video.Height}" +
                $"  |  平均fps: {FormatFrameRate(video.FrameRate)}  |  コーデック: {video.Codec}" +
                $"  |  ビットレート: {bitrateText}  |  インタレース: {interlace}" +
                $"  |  音声情報: {video.AudioDetails}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static string FormatFrameRate(string rate)
    {
        var parts = rate.Split('/');
        if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], CultureInfo.InvariantCulture, out var denominator) && denominator > 0 && numerator > 0)
            return (numerator / denominator).ToString("0.###", CultureInfo.InvariantCulture) + " fps";
        return "不明";
    }
}
