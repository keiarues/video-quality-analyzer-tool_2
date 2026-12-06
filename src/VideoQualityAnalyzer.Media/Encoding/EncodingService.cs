using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace VideoQualityAnalyzer.Media;

public enum EncodingDeinterlace { None, Yadif, Bwdif }
public enum EncodingCadence { Frame, Field }
public enum EncodingParity { Auto, Tff, Bff }
public enum EncodingRateControl { Cbr, Vbr, Quality }
public enum EncodingCutMode { Whole, Range, Periodic }

public sealed record EncodingInput(string Path, int Width, int Height, string FrameRate,
    string FieldOrder, string Codec, string PixelFormat, int StreamIndex = 0,
    string NominalFrameRate = "不明", string StartTime = "不明", string Duration = "不明",
    string BitDepth = "不明", string ColorRange = "不明", string ColorSpace = "不明",
    string ColorPrimaries = "不明", string ColorTransfer = "不明", bool HasAudio = false,
    long? VideoBitrateBps = null, long? FileBitrateBps = null,
    int AudioStreamCount = 0, string AudioDetails = "なし", int[]? AudioStreamIndices = null,
    string SampleAspectRatio = "不明");

public sealed record EncodingRequest(string Input, string EncodedOutput,
    string Encoder, EncodingDeinterlace Deinterlace, EncodingParity Parity, string? FrameRate,
    EncodingCadence Cadence = EncodingCadence.Frame, EncodingRateControl RateControl = EncodingRateControl.Vbr,
    int BitrateKbps = 4000, int Quality = 23, int VideoStreamIndex = 0,
    EncodingCutMode CutMode = EncodingCutMode.Whole, double StartSeconds = 0, double EndSeconds = 0,
    double IntervalSeconds = 15, double ClipSeconds = 3, int[]? AudioStreamIndices = null,
    bool OverwriteExisting = false, int? OutputWidth = null, int? OutputHeight = null);

public sealed record EncodingResult(string Output, EncodingInput OutputInfo, long FrameCount);

public sealed record EncodingChoice(string Label, string Encoder, string Description)
{
    public string Display => Label + " — " + Description;
}

public static class EncodingCatalog
{
    private static readonly EncodingChoice[] Candidates =
    [
        new("FFV1 / ソフトウェア", "ffv1", "画素を可逆圧縮し、比較用の基準動画に使う。"),
        new("H.264/AVC / ソフトウェア", "libx264", "幅広い機器やソフトで使われる一般的な圧縮方式。"),
        new("H.264/AVC / Intel QSV", "h264_qsv", "幅広い機器やソフトで使われる一般的な圧縮方式。"),
        new("H.264/AVC / NVIDIA NVENC", "h264_nvenc", "幅広い機器やソフトで使われる一般的な圧縮方式。"),
        new("H.265/HEVC / ソフトウェア", "libx265", "H.264より高効率な圧縮を目指す方式。"),
        new("H.265/HEVC / Intel QSV", "hevc_qsv", "H.264より高効率な圧縮を目指す方式。"),
        new("H.265/HEVC / NVIDIA NVENC", "hevc_nvenc", "H.264より高効率な圧縮を目指す方式。"),
        new("AV1 / ソフトウェア（AOM）", "libaom-av1", "高い圧縮効率を目指す比較的新しい方式。"),
        new("AV1 / ソフトウェア（SVT）", "libsvtav1", "高い圧縮効率を目指す比較的新しい方式。"),
        new("AV1 / Intel QSV", "av1_qsv", "高い圧縮効率を目指す比較的新しい方式。"),
        new("AV1 / NVIDIA NVENC", "av1_nvenc", "高い圧縮効率を目指す比較的新しい方式。"),
        new("MPEG-2 Video / ソフトウェア", "mpeg2video", "地デジTSなどで使われる従来の圧縮方式。"),
        new("MPEG-2 Video / Intel QSV", "mpeg2_qsv", "地デジTSなどで使われる従来の圧縮方式。")
    ];

    public static IReadOnlyList<EncodingChoice> Available(IReadOnlyList<string> encoders)
    {
        var names = encoders.ToHashSet(StringComparer.Ordinal);
        return Candidates.Where(choice => names.Contains(choice.Encoder)).ToArray();
    }
}

public sealed class EncodingService(string ffmpegPath)
{
    private readonly string probePath = Path.Combine(Path.GetDirectoryName(ffmpegPath)!, "ffprobe.exe");
    public string FfmpegPath => ffmpegPath;

    public async Task<EncodingInput> ProbeAsync(string path, CancellationToken token)
        => (await ProbeVideosAsync(path, token)).First();

    public async Task<IReadOnlyList<EncodingInput>> ProbeVideosAsync(string path, CancellationToken token)
    {
        var output = await CaptureAsync(probePath,
            ["-v", "error", "-show_entries",
                "stream=index,codec_type,codec_name,width,height,avg_frame_rate,r_frame_rate,start_time,field_order,pix_fmt,bits_per_raw_sample,color_range,color_space,color_primaries,color_transfer,bit_rate,channels,sample_rate,sample_aspect_ratio:format=duration,bit_rate",
                "-of", "json", path], token);
        using var json = JsonDocument.Parse(output);
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        if (!streams.Any(stream => Read(stream, "codec_type") == "video"))
            throw new InvalidDataException("映像ストリームが見つかりません。");
        var duration = json.RootElement.TryGetProperty("format", out var format) ? Read(format, "duration") : "不明";
        var fileBitrate = json.RootElement.TryGetProperty("format", out format) ? ReadBitrate(format) : null;
        var audioStreams = streams.Where(stream => Read(stream, "codec_type") == "audio").ToArray();
        var audioDetails = audioStreams.Length == 0 ? "なし" : string.Join("、", audioStreams.Select(stream =>
        {
            var channels = Read(stream, "channels");
            var sampleRate = Read(stream, "sample_rate");
            return $"#{Read(stream, "index")} {Read(stream, "codec_name")}" +
                   (channels == "不明" ? "" : $" / {channels}ch") +
                   (sampleRate == "不明" ? "" : $" / {sampleRate} Hz");
        }));
        return streams.Where(stream => Read(stream, "codec_type") == "video").Select(stream =>
            new EncodingInput(path, stream.GetProperty("width").GetInt32(),
                stream.GetProperty("height").GetInt32(), Read(stream, "avg_frame_rate"),
                Read(stream, "field_order"), Read(stream, "codec_name"), Read(stream, "pix_fmt"),
                stream.GetProperty("index").GetInt32(), Read(stream, "r_frame_rate"),
                Read(stream, "start_time"), duration, Read(stream, "bits_per_raw_sample"),
                Read(stream, "color_range"), Read(stream, "color_space"),
                Read(stream, "color_primaries"), Read(stream, "color_transfer"), audioStreams.Length > 0,
                ReadBitrate(stream), fileBitrate, audioStreams.Length, audioDetails,
                audioStreams.Select(audio => audio.GetProperty("index").GetInt32()).ToArray(),
                Read(stream, "sample_aspect_ratio"))).ToArray();
    }

    private static string Read(JsonElement item, string name)
        => item.TryGetProperty(name, out var value) && value.ToString() is { Length: > 0 } text && text != "N/A"
            ? text : "不明";

    private static long? ReadBitrate(JsonElement item)
        => long.TryParse(Read(item, "bit_rate"), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value : null;

    public async Task<IReadOnlyList<string>> EncodersAsync(CancellationToken token)
    {
        var output = await CaptureAsync(ffmpegPath, ["-hide_banner", "-encoders"], token);
        return output.Split('\n').Select(line => line.Trim())
            .Where(line => line.Length > 8 && line[0] == 'V' && char.IsWhiteSpace(line[6]))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2)
            .Select(parts => parts[1]).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<EncodingResult> EncodeAsync(EncodingRequest request, IProgress<string>? progress,
        CancellationToken token)
    {
        if (!File.Exists(request.Input)) throw new FileNotFoundException("入力動画が見つかりません。", request.Input);
        var arguments = BuildCommand(request);
        var outputPath = Path.GetFullPath(request.EncodedOutput);
        if (File.Exists(outputPath) && !request.OverwriteExisting)
            throw new IOException("出力先に同名ファイルがあります。");
        if (!(await EncodersAsync(token)).Contains(request.Encoder, StringComparer.Ordinal))
            throw new ArgumentException("指定された映像エンコーダーをFFmpegで使用できません。");
        var inputInfo = (await ProbeVideosAsync(request.Input, token))
            .FirstOrDefault(video => video.StreamIndex == request.VideoStreamIndex)
            ?? throw new ArgumentException("選択した映像ストリームが見つかりません。");

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        try
        {
            progress?.Report("エンコード中");
            await RunEncodeAsync(arguments, progress, token);
            var encoded = await ProbeAsync(outputPath, token);
            if ((request.OutputWidth ?? inputInfo.Width) != encoded.Width ||
                (request.OutputHeight ?? inputInfo.Height) != encoded.Height)
                throw new InvalidDataException("生成した動画の解像度が指定値と一致しません。");
            if (request.OutputWidth is not null && encoded.SampleAspectRatio != "1:1")
                throw new InvalidDataException("生成した動画のSARが1:1ではありません。");
            if (inputInfo.AudioStreamCount != encoded.AudioStreamCount)
                throw new InvalidDataException("生成した動画の音声ストリーム数が入力と一致しません。");
            progress?.Report("出力動画のフレームを検査中");
            var frameCount = await CountFramesAsync(outputPath, token);
            if (frameCount == 0) throw new InvalidDataException("出力動画にフレームがありません。");
            return new EncodingResult(outputPath, encoded, frameCount);
        }
        catch
        {
            if (!request.OverwriteExisting && File.Exists(outputPath)) File.Delete(outputPath);
            throw;
        }
    }

    public static IReadOnlyList<string> BuildCommand(EncodingRequest request)
    {
        if (!string.Equals(Path.GetExtension(request.EncodedOutput), ".mkv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("出力はMatroska（.mkv）を指定してください。");
        if (string.Equals(Path.GetFullPath(request.Input), Path.GetFullPath(request.EncodedOutput), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("入力と出力には異なるファイルを指定してください。");
        if (request.FrameRate is not null && !IsValidRate(request.FrameRate))
            throw new ArgumentException("出力fpsが正しくありません。");
        if (request.VideoStreamIndex < 0) throw new ArgumentException("映像ストリーム番号が正しくありません。");
        if ((request.OutputWidth is null) != (request.OutputHeight is null) ||
            request.OutputWidth is < 2 or > 16384 || request.OutputHeight is < 2 or > 16384 ||
            (request.OutputWidth is int width && width % 2 != 0) ||
            (request.OutputHeight is int height && height % 2 != 0))
            throw new ArgumentException("出力解像度の幅と高さは2～16384の偶数で指定してください。");
        if (request.CutMode != EncodingCutMode.Whole &&
            (!double.IsFinite(request.StartSeconds) || !double.IsFinite(request.EndSeconds) ||
             request.StartSeconds < 0 || request.EndSeconds <= request.StartSeconds))
            throw new ArgumentException("切り出しの開始時刻と終了時刻を確認してください。");
        if (request.CutMode == EncodingCutMode.Periodic &&
            (!double.IsFinite(request.IntervalSeconds) || !double.IsFinite(request.ClipSeconds) ||
             request.IntervalSeconds <= 0 || request.ClipSeconds <= 0 || request.ClipSeconds > request.IntervalSeconds ||
             Math.Floor((request.EndSeconds - request.StartSeconds - request.ClipSeconds) / request.IntervalSeconds) + 1 is < 1 or > 500))
            throw new ArgumentException("繰り返しの間隔・区間の長さ・区間数を確認してください（最大500区間）。");
        if (request.Encoder != "ffv1" && request.RateControl != EncodingRateControl.Quality &&
            request.BitrateKbps is < 1 or > 1000000)
            throw new ArgumentException("ビットレートは1～1000000 kbpsの整数で指定してください。");
        if (request.Encoder != "ffv1" && request.RateControl == EncodingRateControl.Quality)
        {
            var (minimum, maximum) = QualityRange(request.Encoder);
            if (request.Quality < minimum || request.Quality > maximum)
                throw new ArgumentException($"品質値は{minimum}～{maximum}の整数で指定してください。");
        }
        var filterParts = new List<string>();
        if (request.Deinterlace != EncodingDeinterlace.None)
            filterParts.Add((request.Deinterlace == EncodingDeinterlace.Yadif ? "yadif" : "bwdif") +
                "=mode=" + (request.Cadence == EncodingCadence.Frame ? "send_frame" : "send_field") +
                ":parity=" + request.Parity.ToString().ToLowerInvariant() + ":deint=all");
        if (request.FrameRate is not null) filterParts.Add("fps=" + request.FrameRate);
        if (request.OutputWidth is int outputWidth && request.OutputHeight is int outputHeight)
            filterParts.Add($"scale={outputWidth}:{outputHeight},setsar=1");
        var encoded = new List<string> { "-hide_banner", "-nostdin",
            request.OverwriteExisting ? "-y" : "-n", "-v", "error", "-progress", "pipe:1" };
        encoded.AddRange(["-i", Path.GetFullPath(request.Input)]);
        if (request.CutMode != EncodingCutMode.Whole)
        {
            var segments = new List<(double Start, double End)>();
            if (request.CutMode == EncodingCutMode.Range)
                segments.Add((request.StartSeconds, request.EndSeconds));
            else
                for (var start = request.StartSeconds; start + request.ClipSeconds <= request.EndSeconds + 0.000001;
                     start += request.IntervalSeconds)
                    segments.Add((start, start + request.ClipSeconds));
            var graph = new List<string>();
            var videoPieces = new List<string>();
            foreach (var (segment, index) in segments.Select((value, index) => (value, index)))
            {
                var piece = $"v{index}";
                graph.Add($"[0:{request.VideoStreamIndex}]setpts=PTS-STARTPTS,trim=start={TimeText(segment.Start)}:end={TimeText(segment.End)},setpts=PTS-STARTPTS[{piece}]");
                videoPieces.Add($"[{piece}]");
            }
            graph.Add(string.Concat(videoPieces) + $"concat=n={segments.Count}:v=1:a=0[vcat]");
            graph.Add("[vcat]" + (filterParts.Count == 0 ? "null" : string.Join(',', filterParts)) + "[vout]");
            encoded.AddRange(["-map", "[vout]"]);
            foreach (var (audioIndex, audioNumber) in (request.AudioStreamIndices ?? []).Select((value, index) => (value, index)))
            {
                var pieces = new List<string>();
                foreach (var (segment, index) in segments.Select((value, index) => (value, index)))
                {
                    var piece = $"a{audioNumber}_{index}";
                    graph.Add($"[0:{audioIndex}]asetpts=PTS-STARTPTS,atrim=start={TimeText(segment.Start)}:end={TimeText(segment.End)},asetpts=PTS-STARTPTS[{piece}]");
                    pieces.Add($"[{piece}]");
                }
                graph.Add(string.Concat(pieces) + $"concat=n={segments.Count}:v=0:a=1[aout{audioNumber}]");
                encoded.AddRange(["-map", $"[aout{audioNumber}]"]);
            }
            encoded.AddRange(["-filter_complex", string.Join(';', graph), "-sn", "-dn"]);
        }
        else
        {
            encoded.AddRange(["-map", "0:" + request.VideoStreamIndex, "-map", "0:a?", "-sn", "-dn"]);
            if (filterParts.Count > 0) encoded.AddRange(["-vf", string.Join(',', filterParts)]);
        }
        encoded.AddRange(["-c:v", request.Encoder]);
        if (request.Encoder == "ffv1") encoded.AddRange(["-level", "3"]);
        else
        {
            encoded.AddRange(["-pix_fmt", "yuv420p"]);
            if (request.RateControl == EncodingRateControl.Quality)
            {
                var option = request.Encoder switch
                {
                    "libx264" or "libx265" or "libaom-av1" or "libsvtav1" => "-crf",
                    "mpeg2video" => "-q:v",
                    _ when request.Encoder.EndsWith("_qsv", StringComparison.Ordinal) => "-global_quality",
                    _ => "-cq"
                };
                encoded.AddRange([option, request.Quality.ToString(CultureInfo.InvariantCulture)]);
                if (request.Encoder == "libaom-av1" || request.Encoder.EndsWith("_nvenc", StringComparison.Ordinal))
                    encoded.AddRange(["-b:v", "0"]);
                if (request.Encoder.EndsWith("_nvenc", StringComparison.Ordinal))
                    encoded.AddRange(["-rc", "vbr"]);
            }
            else
            {
                var bitrate = request.BitrateKbps.ToString(CultureInfo.InvariantCulture) + "k";
                encoded.AddRange(["-b:v", bitrate]);
                if (request.RateControl == EncodingRateControl.Cbr)
                {
                    if (request.Encoder.EndsWith("_nvenc", StringComparison.Ordinal))
                        encoded.AddRange(["-rc", "cbr"]);
                    encoded.AddRange(["-minrate", bitrate, "-maxrate", bitrate,
                        "-bufsize", (request.BitrateKbps * 2L).ToString(CultureInfo.InvariantCulture) + "k"]);
                }
                else if (request.Encoder.EndsWith("_qsv", StringComparison.Ordinal))
                    encoded.AddRange(["-maxrate", (request.BitrateKbps * 2L).ToString(CultureInfo.InvariantCulture) + "k"]);
                else if (request.Encoder.EndsWith("_nvenc", StringComparison.Ordinal))
                    encoded.AddRange(["-rc", "vbr"]);
            }
        }
        encoded.AddRange(["-c:a", request.CutMode == EncodingCutMode.Whole ? "copy" : "aac",
            "-f", "matroska", Path.GetFullPath(request.EncodedOutput)]);
        return encoded;
    }

    private static string TimeText(double seconds) => seconds.ToString("0.######", CultureInfo.InvariantCulture);

    public static (int Minimum, int Maximum) QualityRange(string encoder) => encoder switch
    {
        "libx264" or "libx265" => (0, 51),
        "libaom-av1" or "libsvtav1" => (0, 63),
        "mpeg2video" => (1, 31),
        _ when encoder.EndsWith("_qsv", StringComparison.Ordinal) => (1, 51),
        "av1_nvenc" => (1, 63),
        _ => (1, 51)
    };

    private static bool IsValidRate(string text)
    {
        var parts = text.Split('/');
        return parts.Length is 1 or 2 && parts.All(part =>
            int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0);
    }

    private async Task<long> CountFramesAsync(string path, CancellationToken token)
    {
        var output = await CaptureAsync(probePath, ["-v", "error", "-select_streams", "v:0",
            "-count_frames", "-show_entries", "stream=nb_read_frames", "-of", "default=noprint_wrappers=1:nokey=1",
            path], token);
        if (!long.TryParse(output.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            throw new InvalidDataException("復号フレーム数を取得できませんでした。");
        return count;
    }

    private static async Task<string> CaptureAsync(string executable, IReadOnlyList<string> arguments,
        CancellationToken token)
    {
        using var process = Start(executable, arguments);
        using var registration = token.Register(() => Kill(process));
        var outputTask = process.StandardOutput.ReadToEndAsync(token);
        var errorTask = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            var output = await outputTask;
            var error = await errorTask;
            if (process.ExitCode != 0) throw new InvalidDataException("FFmpeg/FFprobeが失敗しました: " + SafeError(error));
            return output;
        }
        finally
        {
            Kill(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private async Task RunEncodeAsync(IReadOnlyList<string> arguments, IProgress<string>? progress,
        CancellationToken token)
    {
        using var process = Start(ffmpegPath, arguments);
        using var registration = token.Register(() => Kill(process));
        var errorTask = process.StandardError.ReadToEndAsync(token);
        try
        {
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                if (line.StartsWith("out_time=", StringComparison.Ordinal))
                    progress?.Report("処理位置 " + line[9..]);
            }
            await process.WaitForExitAsync(token);
            var error = await errorTask;
            if (process.ExitCode != 0) throw new InvalidDataException("エンコードに失敗しました: " + SafeError(error));
        }
        finally
        {
            Kill(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private static Process Start(string executable, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new InvalidOperationException("FFmpeg/FFprobeを起動できません。");
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }

    private static string SafeError(string error)
    {
        var lines = error.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()).Where(line => line.Length > 0).TakeLast(3).ToArray();
        return lines.Length == 0 ? "FFmpegのエラー詳細は取得できませんでした。" : string.Join(" / ", lines);
    }
}
