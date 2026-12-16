using System.Globalization;
using System.Text.Json;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

public sealed class FfprobeService
{
    private readonly string probePath;

    public FfprobeService(string probePath)
    {
        this.probePath = probePath;
    }

    public static string? FindExecutable() => string.IsNullOrEmpty(FfmpegSettings.ActivePath)
        ? null : Path.Combine(Path.GetDirectoryName(FfmpegSettings.ActivePath)!, "ffprobe.exe");
    public async Task<VideoDescriptor> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        var output = await RunAsync(["-v", "error", "-read_intervals", "%+#256", "-show_entries",
            "packet=stream_index,pts:format=duration,bit_rate:stream=index,codec_type,codec_name,width,height,avg_frame_rate,r_frame_rate,duration,nb_frames,sample_aspect_ratio,bit_rate",
            "-of", "json", "-i", path], cancellationToken);
        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;
        var streams = root.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.FirstOrDefault(stream => GetString(stream, "codec_type") == "video");
        if (video.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("映像ストリームがありません。");

        var durationText = GetString(root.GetProperty("format"), "duration") ?? GetString(video, "duration");
        if (!double.TryParse(durationText, NumberStyles.Float, CultureInfo.InvariantCulture, out var durationSeconds))
            durationSeconds = 0;

        var bitrateSource = BitrateSource.Unknown;
        long? bitrate = ParseBitrate(GetString(video, "bit_rate"));
        if (bitrate is not null) bitrateSource = BitrateSource.VideoStream;
        if (bitrate is null)
        {
            bitrate = ParseBitrate(GetString(root.GetProperty("format"), "bit_rate"));
            if (bitrate is not null) bitrateSource = BitrateSource.Container;
        }
        if (bitrate is null && durationSeconds > 0)
        {
            bitrate = (long)(new FileInfo(path).Length * 8d / durationSeconds);
            if (bitrate > 0) bitrateSource = BitrateSource.FileSizeEstimate;
        }

        return new VideoDescriptor(
            Guid.NewGuid().ToString("N"),
            path,
            video.GetProperty("width").GetInt32(),
            video.GetProperty("height").GetInt32(),
            GetString(video, "codec_name") ?? "不明",
            ParseRate(GetString(video, "avg_frame_rate")),
            ParseRate(GetString(video, "r_frame_rate")),
            TimeSpan.FromSeconds(Math.Max(0, durationSeconds)),
            streams.Any(stream => GetString(stream, "codec_type") == "audio"),
            long.TryParse(GetString(video, "nb_frames"), out var totalFrames) && totalFrames > 0 ? totalFrames : null,
            ParseAspectRatio(GetString(video, "sample_aspect_ratio")), bitrate, bitrateSource)
        {
            HasVariablePresentationIntervals = root.TryGetProperty("packets", out var packets) &&
                video.TryGetProperty("index", out var index) && HasVariableIntervals(packets, index.GetInt32())
        };
    }

    private static bool HasVariableIntervals(JsonElement packets, int videoIndex)
    {
        var timestamps = new List<long>();
        foreach (var packet in packets.EnumerateArray())
        {
            if (packet.GetProperty("stream_index").GetInt32() != videoIndex) continue;
            // 欠損時刻を間引きと誤認しないよう、従来のfps判定に任せる。
            if (!packet.TryGetProperty("pts", out var pts) || !pts.TryGetInt64(out var value)) return false;
            timestamps.Add(value);
        }
        return HasVariableIntervals(timestamps);
    }

    public static bool HasVariableIntervals(IEnumerable<long> presentationTimestamps)
    {
        // 復号順と表示順が異なるBフレームを並べ直し、読み取り末尾の未完の並べ替えを除外。
        var pts = presentationTimestamps.Order().ToArray();
        if (pts.Length < 22) return false;
        var intervals = new List<double>();
        for (var i = 1; i < pts.Length - 5; i++)
        {
            var delta = (double)pts[i] - pts[i - 1];
            if (delta > 0) intervals.Add(delta);
        }
        if (intervals.Count < 16) return false;
        intervals.Sort();
        // 上下2件の外れ値と、時刻単位の丸め（1目盛）・小さな揺れを許容する。
        var tolerance = Math.Max(1, intervals[intervals.Count / 2] * 0.04);
        return intervals[^3] - intervals[2] > tolerance;
    }

    public async Task<IReadOnlyList<TimeSpan>> ReadFrameTimesAsync(string path, TimeSpan position, CancellationToken cancellationToken)
    {
        var start = Math.Max(0, position.TotalSeconds - 1);
        var interval = $"{start.ToString("F3", CultureInfo.InvariantCulture)}%+3";
        var output = await RunAsync(["-v", "error", "-select_streams", "v:0", "-show_entries",
            "frame=best_effort_timestamp_time", "-of", "csv=p=0", "-read_intervals", interval, "-i", path], cancellationToken);
        var result = new List<TimeSpan>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var value = line.Trim().Split(',')[0];
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
                result.Add(TimeSpan.FromSeconds(seconds));
        }
        result.Sort();
        return result;
    }

    public async Task<TimeSpan> ReadVideoStartTimeAsync(string path, CancellationToken cancellationToken)
    {
        var output = await RunAsync(["-v", "error", "-select_streams", "v:0", "-show_entries",
            "stream=start_time", "-of", "default=noprint_wrappers=1:nokey=1", "-i", path], cancellationToken);
        if (!double.TryParse(output.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            throw new InvalidDataException("映像の開始時刻を取得できませんでした。");
        return TimeSpan.FromSeconds(seconds);
    }

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        using var process = EvaluationProcess.Start(probePath, arguments, null, "FFprobeを起動できません。");
        using var registration = cancellationToken.Register(() => EvaluationProcess.Kill(process));
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            var output = await stdout;
            var error = await stderr;
            if (process.ExitCode != 0)
                throw new InvalidDataException($"FFprobeの処理に失敗しました（終了コード {process.ExitCode}）。{Sanitize(error)}");
            return output;
        }
        finally
        {
            EvaluationProcess.Kill(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static long? ParseBitrate(string? text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;

    private static double ParseRate(string? rate)
    {
        var parts = (rate ?? "0/1").Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator) && denominator != 0)
            return numerator / denominator;
        return 0;
    }

    private static double ParseAspectRatio(string? value)
    {
        var parts = (value ?? "").Split(':');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator) &&
            numerator > 0 && denominator > 0)
            return numerator / denominator;
        return 1;
    }

    private static string Sanitize(string message)
    {
        // FFprobeの標準エラーにはファイルパスが含まれ得るため、詳細を画面やログへ流さない。
        return string.IsNullOrWhiteSpace(message) ? string.Empty : "詳細は元ファイルを確認してください。";
    }
}
