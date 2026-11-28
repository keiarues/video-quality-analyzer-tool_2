using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace VideoQualityAnalyzer.App;

internal enum EncodingDeinterlace { None, Frame, Field }
internal enum EncodingParity { Auto, Tff, Bff }

internal sealed record EncodingInput(string Path, int Width, int Height, string FrameRate,
    string FieldOrder, string Codec, string PixelFormat);

internal sealed record EncodingRequest(string Input, string ReferenceOutput, string EncodedOutput,
    string Encoder, EncodingDeinterlace Deinterlace, EncodingParity Parity, string FrameRate);

internal sealed record EncodingResult(string Reference, string Encoded, EncodingInput ReferenceInfo,
    EncodingInput EncodedInfo, long FrameCount);

internal sealed record EncodingChoice(string Label, string Encoder);

internal static class EncodingCatalog
{
    private static readonly EncodingChoice[] Candidates =
    [
        new("FFV1 / 可逆圧縮", "ffv1"),
        new("H.264 / ソフトウェア", "libx264"),
        new("H.264 / Intel QSV", "h264_qsv"),
        new("H.264 / NVIDIA NVENC", "h264_nvenc"),
        new("H.265 / ソフトウェア", "libx265"),
        new("H.265 / Intel QSV", "hevc_qsv"),
        new("H.265 / NVIDIA NVENC", "hevc_nvenc"),
        new("VP8 / ソフトウェア", "libvpx"),
        new("VP9 / ソフトウェア", "libvpx-vp9"),
        new("VP9 / Intel QSV", "vp9_qsv"),
        new("AV1 / ソフトウェア（AOM）", "libaom-av1"),
        new("AV1 / ソフトウェア（SVT）", "libsvtav1"),
        new("AV1 / Intel QSV", "av1_qsv"),
        new("AV1 / NVIDIA NVENC", "av1_nvenc"),
        new("MPEG-2 / ソフトウェア", "mpeg2video"),
        new("MPEG-2 / Intel QSV", "mpeg2_qsv"),
        new("MPEG-4 Part 2 / ソフトウェア", "mpeg4"),
        new("ProRes / ソフトウェア", "prores_ks")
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

    internal async Task<EncodingInput> ProbeAsync(string path, CancellationToken token)
    {
        var output = await CaptureAsync(probePath,
            ["-v", "error", "-select_streams", "v:0", "-show_entries",
                "stream=codec_name,width,height,avg_frame_rate,field_order,pix_fmt", "-of", "json", path], token);
        using var json = JsonDocument.Parse(output);
        var stream = json.RootElement.GetProperty("streams").EnumerateArray().FirstOrDefault();
        if (stream.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("映像ストリームが見つかりません。");
        string Read(string name) => stream.TryGetProperty(name, out var value) ? value.ToString() : "不明";
        return new EncodingInput(path, stream.GetProperty("width").GetInt32(),
            stream.GetProperty("height").GetInt32(), Read("avg_frame_rate"), Read("field_order"),
            Read("codec_name"), Read("pix_fmt"));
    }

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
        if (!IsValidRate(request.FrameRate)) throw new ArgumentException("fpsは正の数または分数で指定してください。");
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

        foreach (var path in paths.Skip(1)) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var referencePart = Path.Combine(Path.GetDirectoryName(paths[1])!, "." + Guid.NewGuid().ToString("N") + ".mkv");
        var encodedPart = Path.Combine(Path.GetDirectoryName(paths[2])!, "." + Guid.NewGuid().ToString("N") + ".mkv");
        var referenceMoved = false;
        try
        {
            var filter = request.Deinterlace switch
            {
                EncodingDeinterlace.None => "fps=" + request.FrameRate,
                _ => "bwdif=mode=" + (request.Deinterlace == EncodingDeinterlace.Frame ? "send_frame" : "send_field") +
                    ":parity=" + request.Parity.ToString().ToLowerInvariant() + ":deint=all,fps=" + request.FrameRate
            };
            progress?.Report("比較用基準を生成中");
            await RunEncodeAsync(["-hide_banner", "-nostdin", "-v", "error", "-progress", "pipe:1",
                "-i", paths[0], "-map", "0:v:0", "-an", "-sn", "-dn", "-vf", filter,
                "-c:v", "ffv1", "-level", "3", "-f", "matroska", referencePart], progress, token);
            progress?.Report("選択したコーデックでエンコード中");
            var encodedArguments = new List<string>
            {
                "-hide_banner", "-nostdin", "-v", "error", "-progress", "pipe:1",
                "-i", referencePart, "-map", "0:v:0", "-an", "-sn", "-dn", "-c:v", request.Encoder
            };
            if (request.Encoder == "ffv1")
                encodedArguments.AddRange(["-level", "3"]);
            else if (request.Encoder == "prores_ks")
                encodedArguments.AddRange(["-profile:v", "3", "-pix_fmt", "yuv422p10le"]);
            else
                encodedArguments.AddRange(["-b:v", "4M", "-pix_fmt", "yuv420p"]);
            encodedArguments.AddRange(["-f", "matroska", encodedPart]);
            await RunEncodeAsync(encodedArguments, progress, token);
            var reference = await ProbeAsync(referencePart, token);
            var encoded = await ProbeAsync(encodedPart, token);
            if (reference.Width != encoded.Width || reference.Height != encoded.Height ||
                reference.FrameRate != encoded.FrameRate)
                throw new InvalidDataException("生成した2本の解像度またはfpsが一致しません。");
            progress?.Report("生成した2本の全フレームを検査中");
            var referenceFrames = await CountFramesAsync(referencePart, token);
            var encodedFrames = await CountFramesAsync(encodedPart, token);
            if (referenceFrames == 0 || referenceFrames != encodedFrames)
                throw new InvalidDataException("生成した2本の復号フレーム数が一致しません。");
            File.Move(referencePart, paths[1]);
            referenceMoved = true;
            File.Move(encodedPart, paths[2]);
            return new EncodingResult(paths[1], paths[2], reference with { Path = paths[1] },
                encoded with { Path = paths[2] }, referenceFrames);
        }
        catch
        {
            if (referenceMoved) File.Delete(paths[1]);
            throw;
        }
        finally
        {
            if (File.Exists(referencePart)) File.Delete(referencePart);
            if (File.Exists(encodedPart)) File.Delete(encodedPart);
        }
    }

    private static bool IsValidRate(string text)
    {
        var parts = text.Split('/');
        return parts.Length is 1 or 2 && parts.All(part =>
            double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0);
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
