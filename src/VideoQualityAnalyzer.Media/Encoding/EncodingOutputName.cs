using System.Globalization;
using System.IO;

namespace VideoQualityAnalyzer.Media;

public static class EncodingOutputName
{
    public static string Suggest(string inputPath, string encoder, EncodingRateControl rateControl,
        string bitrate, string quality, bool useAsReference, EncodingCutMode cutMode = EncodingCutMode.Whole)
    {
        var codec = encoder switch
        {
            "libx264" or "h264_qsv" or "h264_nvenc" => "H264",
            "libx265" or "hevc_qsv" or "hevc_nvenc" => "H265",
            "libaom-av1" or "libsvtav1" or "av1_qsv" or "av1_nvenc" => "AV1",
            "mpeg2video" or "mpeg2_qsv" => "MPEG2",
            _ => "FFV1"
        };
        var rate = encoder == "ffv1" ? "可逆" : rateControl == EncodingRateControl.Quality
            ? "品質" + ParseOrUnset(quality)
            : ParseOrUnset(bitrate) + "kbps";
        var stem = Path.GetFileNameWithoutExtension(inputPath);
        var reference = useAsReference ? "_REF" : "";
        var cut = cutMode switch
        {
            EncodingCutMode.Range => "_開始終了",
            EncodingCutMode.Periodic => "_一定間隔",
            _ => ""
        };
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(inputPath))!,
            $"{stem}{reference}_{codec}{cut}_{rate}.mkv");
    }

    private static string ParseOrUnset(string value)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed.ToString(CultureInfo.InvariantCulture) : "未設定";
}
