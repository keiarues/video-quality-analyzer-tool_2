using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace VideoQualityAnalyzer.App;

internal enum EncodingDeinterlace { None, Yadif, Bwdif }
internal enum EncodingCadence { Frame, Field }
internal enum EncodingParity { Auto, Tff, Bff }
internal enum EncodingRateControl { Cbr, Vbr, Quality }

internal sealed record EncodingInput(string Path, int Width, int Height, string FrameRate,
    string FieldOrder, string Codec, string PixelFormat, int StreamIndex = 0,
    string NominalFrameRate = "不明", string StartTime = "不明", string Duration = "不明",
    string BitDepth = "不明", string ColorRange = "不明", string ColorSpace = "不明",
    string ColorPrimaries = "不明", string ColorTransfer = "不明", bool HasAudio = false,
    long? VideoBitrateBps = null, long? FileBitrateBps = null);

internal sealed record EncodingRequest(string Input, string ReferenceOutput, string EncodedOutput,
    string Encoder, EncodingDeinterlace Deinterlace, EncodingParity Parity, string? FrameRate,
    EncodingCadence Cadence = EncodingCadence.Frame, EncodingRateControl RateControl = EncodingRateControl.Vbr,
    int BitrateKbps = 4000, int Quality = 23, int VideoStreamIndex = 0);

internal sealed record EncodingResult(string Reference, string Encoded, EncodingInput ReferenceInfo,
    EncodingInput EncodedInfo, long FrameCount);
internal sealed record EncodingCommands(IReadOnlyList<string> Reference, IReadOnlyList<string> Encoded);

internal sealed record EncodingChoice(string Label, string Encoder, string Description)
{
    public string Display => Label + " — " + Description;
}

internal static class EncodingCatalog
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

    internal static IReadOnlyList<EncodingChoice> Available(IReadOnlyList<string> encoders)
    {
        var names = encoders.ToHashSet(StringComparer.Ordinal);
        return Candidates.Where(choice => names.Contains(choice.Encoder)).ToArray();
    }
}

internal sealed class EncodingTestService(string ffmpegPath)
{
    private readonly string probePath = Path.Combine(Path.GetDirectoryName(ffmpegPath)!, "ffprobe.exe");
    internal string FfmpegPath => ffmpegPath;

    internal async Task<EncodingInput> ProbeAsync(string path, CancellationToken token)
        => (await ProbeVideosAsync(path, token)).First();

    internal async Task<IReadOnlyList<EncodingInput>> ProbeVideosAsync(string path, CancellationToken token)
    {
        var output = await CaptureAsync(probePath,
            ["-v", "error", "-show_entries",
                "stream=index,codec_type,codec_name,width,height,avg_frame_rate,r_frame_rate,start_time,field_order,pix_fmt,bits_per_raw_sample,color_range,color_space,color_primaries,color_transfer,bit_rate:format=duration,bit_rate",
                "-of", "json", path], token);
        using var json = JsonDocument.Parse(output);
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        if (!streams.Any(stream => Read(stream, "codec_type") == "video"))
            throw new InvalidDataException("映像ストリームが見つかりません。");
        var duration = json.RootElement.TryGetProperty("format", out var format) ? Read(format, "duration") : "不明";
        var fileBitrate = json.RootElement.TryGetProperty("format", out format) ? ReadBitrate(format) : null;
        var hasAudio = streams.Any(stream => Read(stream, "codec_type") == "audio");
        return streams.Where(stream => Read(stream, "codec_type") == "video").Select(stream =>
            new EncodingInput(path, stream.GetProperty("width").GetInt32(),
                stream.GetProperty("height").GetInt32(), Read(stream, "avg_frame_rate"),
                Read(stream, "field_order"), Read(stream, "codec_name"), Read(stream, "pix_fmt"),
                stream.GetProperty("index").GetInt32(), Read(stream, "r_frame_rate"),
                Read(stream, "start_time"), duration, Read(stream, "bits_per_raw_sample"),
                Read(stream, "color_range"), Read(stream, "color_space"),
                Read(stream, "color_primaries"), Read(stream, "color_transfer"), hasAudio,
                ReadBitrate(stream), fileBitrate)).ToArray();
    }

    private static string Read(JsonElement item, string name)
        => item.TryGetProperty(name, out var value) && value.ToString() is { Length: > 0 } text && text != "N/A"
            ? text : "不明";

    private static long? ReadBitrate(JsonElement item)
        => long.TryParse(Read(item, "bit_rate"), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value : null;

    internal async Task<IReadOnlyList<string>> EncodersAsync(CancellationToken token)
    {
        var output = await CaptureAsync(ffmpegPath, ["-hide_banner", "-encoders"], token);
        return output.Split('\n').Select(line => line.Trim())
            .Where(line => line.Length > 8 && line[0] == 'V' && char.IsWhiteSpace(line[6]))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2)
            .Select(parts => parts[1]).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    internal async Task<EncodingResult> EncodeAsync(EncodingRequest request, IProgress<string>? progress,
        CancellationToken token)
    {
        if (!File.Exists(request.Input)) throw new FileNotFoundException("入力動画が見つかりません。", request.Input);
        var commands = BuildCommands(request);
        if (!string.Equals(Path.GetExtension(request.ReferenceOutput), ".mkv", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(request.EncodedOutput), ".mkv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("出力はMatroska（.mkv）を指定してください。");
        var paths = new[] { Path.GetFullPath(request.Input), Path.GetFullPath(request.ReferenceOutput),
            Path.GetFullPath(request.EncodedOutput) };
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
            throw new ArgumentException("入力・基準・比較動画には異なるファイルを指定してください。");
        if (paths.Skip(1).Any(File.Exists)) throw new IOException("出力先に同名ファイルがあります。");
        if (!(await EncodersAsync(token)).Contains(request.Encoder, StringComparer.Ordinal))
            throw new ArgumentException("指定された映像エンコーダーをFFmpegで使用できません。");
        if (!(await ProbeVideosAsync(request.Input, token)).Any(video => video.StreamIndex == request.VideoStreamIndex))
            throw new ArgumentException("選択した映像ストリームが見つかりません。");

        foreach (var path in paths.Skip(1)) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            progress?.Report("比較用基準を生成中");
            await RunEncodeAsync(commands.Reference, progress, token);
            progress?.Report("選択したコーデックでエンコード中");
            await RunEncodeAsync(commands.Encoded, progress, token);
            var reference = await ProbeAsync(paths[1], token);
            var encoded = await ProbeAsync(paths[2], token);
            if (reference.Width != encoded.Width || reference.Height != encoded.Height ||
                reference.FrameRate != encoded.FrameRate)
                throw new InvalidDataException("生成した2本の解像度またはfpsが一致しません。");
            progress?.Report("生成した2本の全フレームを検査中");
            var referenceFrames = await CountFramesAsync(paths[1], token);
            var encodedFrames = await CountFramesAsync(paths[2], token);
            if (referenceFrames == 0 || referenceFrames != encodedFrames)
                throw new InvalidDataException("生成した2本の復号フレーム数が一致しません。");
            return new EncodingResult(paths[1], paths[2], reference with { Path = paths[1] },
                encoded with { Path = paths[2] }, referenceFrames);
        }
        catch
        {
            if (File.Exists(paths[1])) File.Delete(paths[1]);
            if (File.Exists(paths[2])) File.Delete(paths[2]);
            throw;
        }
    }

    internal static EncodingCommands BuildCommands(EncodingRequest request)
    {
        if (!string.Equals(Path.GetExtension(request.ReferenceOutput), ".mkv", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(request.EncodedOutput), ".mkv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("出力はMatroska（.mkv）を指定してください。");
        if (new[] { request.Input, request.ReferenceOutput, request.EncodedOutput }
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3)
            throw new ArgumentException("入力・基準・比較動画には異なるファイルを指定してください。");
        if (request.FrameRate is not null && !IsValidRate(request.FrameRate))
            throw new ArgumentException("出力fpsが正しくありません。");
        if (request.VideoStreamIndex < 0) throw new ArgumentException("映像ストリーム番号が正しくありません。");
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
        var reference = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-progress", "pipe:1",
            "-i", Path.GetFullPath(request.Input), "-map", "0:" + request.VideoStreamIndex,
            "-an", "-sn", "-dn" };
        if (filterParts.Count > 0) reference.AddRange(["-vf", string.Join(',', filterParts)]);
        reference.AddRange(["-c:v", "ffv1", "-level", "3", "-f", "matroska", Path.GetFullPath(request.ReferenceOutput)]);
        var encoded = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-progress", "pipe:1",
            "-i", Path.GetFullPath(request.ReferenceOutput), "-map", "0:v:0", "-an", "-sn", "-dn",
            "-c:v", request.Encoder };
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
        encoded.AddRange(["-f", "matroska", Path.GetFullPath(request.EncodedOutput)]);
        return new EncodingCommands(reference, encoded);
    }

    internal static (int Minimum, int Maximum) QualityRange(string encoder) => encoder switch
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
        var line = error.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(line) ? "詳細なし" : "終了コードを確認してください。";
    }
}
