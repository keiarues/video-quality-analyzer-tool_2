using System.Diagnostics;
using System.Globalization;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

// 同条件は元番号、異解像度・異fpsのCFR素材は共通時刻と表示格子で対応付けて連続取得する。
// 再生時計と画面提示は呼び出し側が管理する。
public sealed class StreamingFramePairReader : IAsyncDisposable
{
    private readonly Process? leftProcess;
    private readonly Process? rightProcess;
    private readonly Process? normalizedProcess;
    private readonly int frameBytes;
    private long nextFrameNumber;

    private StreamingFramePairReader(Process leftProcess, Process rightProcess,
        VideoDescriptor descriptor, long firstFrameNumber)
    {
        this.leftProcess = leftProcess;
        this.rightProcess = rightProcess;
        Descriptor = descriptor;
        frameBytes = checked(descriptor.Width * descriptor.Height * 4);
        nextFrameNumber = firstFrameNumber;
    }

    private StreamingFramePairReader(Process normalizedProcess, VideoDescriptor descriptor, long firstFrameNumber)
    {
        this.normalizedProcess = normalizedProcess;
        Descriptor = descriptor;
        frameBytes = checked(descriptor.Width * descriptor.Height * 4);
        nextFrameNumber = firstFrameNumber;
    }

    public VideoDescriptor Descriptor { get; }
    public double DecoderCpuSeconds => normalizedProcess is not null ? normalizedProcess.TotalProcessorTime.TotalSeconds :
        leftProcess!.TotalProcessorTime.TotalSeconds + rightProcess!.TotalProcessorTime.TotalSeconds;
    public long DecoderPeakWorkingSetBytes => normalizedProcess is not null ? normalizedProcess.PeakWorkingSet64 :
        leftProcess!.PeakWorkingSet64 + rightProcess!.PeakWorkingSet64;

    public static async Task<StreamingFramePairReader> OpenAsync(string ffmpegPath, string ffprobePath,
        string leftPath, string rightPath, long firstFrameNumber, CancellationToken token)
    {
        if (firstFrameNumber < 0) throw new ArgumentOutOfRangeException(nameof(firstFrameNumber));
        var probe = new FfprobeService(ffprobePath);
        var leftTask = probe.ProbeAsync(leftPath, token);
        var rightTask = probe.ProbeAsync(rightPath, token);
        await Task.WhenAll(leftTask, rightTask);
        var left = await leftTask;
        var right = await rightTask;
        if (left.AverageFrameRate <= 0 || right.AverageFrameRate <= 0 ||
            left.IsVariableFrameRate || right.IsVariableFrameRate)
            throw new InvalidDataException("再生比較には固定フレームレートの動画を選んでください。");
        if (left.Width != right.Width || left.Height != right.Height ||
            Math.Abs(left.AverageFrameRate - right.AverageFrameRate) >= 0.001)
        {
            var displayWidth = left.Width * left.PixelAspectRatio;
            if (!double.IsFinite(displayWidth) || displayWidth < 2 || displayWidth > 16384)
                throw new InvalidDataException("元動画の表示幅を取得できません。");
            var targetWidth = 640;
            var targetHeight = Math.Max(2, (int)Math.Round(left.Height * targetWidth / displayWidth / 2) * 2);
            if (targetHeight > 640)
            {
                targetHeight = 640;
                targetWidth = Math.Max(2, (int)Math.Round(displayWidth * targetHeight / left.Height / 2) * 2);
            }
            var fps = Math.Min(left.AverageFrameRate, right.AverageFrameRate);
            var normalized = left with { Width = targetWidth, Height = targetHeight,
                AverageFrameRate = fps, NominalFrameRate = fps, PixelAspectRatio = 1 };
            var leftStart = await TryStartTimeAsync(probe, leftPath, token);
            var rightStart = await TryStartTimeAsync(probe, rightPath, token);
            return new StreamingFramePairReader(StartNormalized(ffmpegPath, leftPath, rightPath,
                targetWidth, targetHeight, fps, firstFrameNumber, leftStart, rightStart), normalized, firstFrameNumber);
        }

        var leftProcess = Start(ffmpegPath, leftPath, firstFrameNumber, left.AverageFrameRate);
        try
        {
            var rightProcess = Start(ffmpegPath, rightPath, firstFrameNumber, right.AverageFrameRate);
            return new StreamingFramePairReader(leftProcess, rightProcess, left, firstFrameNumber);
        }
        catch
        {
            Stop(leftProcess);
            throw;
        }
    }

    public async Task<(ComparisonFrame Left, ComparisonFrame Right)?> ReadNextAsync(CancellationToken token)
    {
        if (normalizedProcess is not null)
        {
            using var normalizedRegistration = token.Register(() => StopProcess(normalizedProcess));
            var combined = new byte[checked(frameBytes * 2)];
            if (!await ReadFrameAsync(normalizedProcess, combined, token)) return null;
            var normalizedLeft = new byte[frameBytes];
            var normalizedRight = new byte[frameBytes];
            var rowBytes = Descriptor.Width * 4;
            for (var row = 0; row < Descriptor.Height; row++)
            {
                combined.AsSpan(row * rowBytes * 2, rowBytes).CopyTo(normalizedLeft.AsSpan(row * rowBytes));
                combined.AsSpan(row * rowBytes * 2 + rowBytes, rowBytes).CopyTo(normalizedRight.AsSpan(row * rowBytes));
            }
            var normalizedNumber = nextFrameNumber++;
            return (new ComparisonFrame(Descriptor.Width, Descriptor.Height, normalizedNumber, normalizedLeft),
                new ComparisonFrame(Descriptor.Width, Descriptor.Height, normalizedNumber, normalizedRight));
        }
        using var registration = token.Register(() => { StopProcess(leftProcess!); StopProcess(rightProcess!); });
        var leftPixels = new byte[frameBytes];
        var rightPixels = new byte[frameBytes];
        var leftTask = ReadFrameAsync(leftProcess!, leftPixels, token);
        var rightTask = ReadFrameAsync(rightProcess!, rightPixels, token);
        await Task.WhenAll(leftTask, rightTask);
        if (!await leftTask || !await rightTask) return null;
        var number = nextFrameNumber++;
        return (new ComparisonFrame(Descriptor.Width, Descriptor.Height, number, leftPixels),
            new ComparisonFrame(Descriptor.Width, Descriptor.Height, number, rightPixels));
    }

    private static async Task<bool> ReadFrameAsync(Process process, byte[] pixels, CancellationToken token)
    {
        var stream = process.StandardOutput.BaseStream;
        var first = await stream.ReadAsync(pixels.AsMemory(0, 1), token);
        if (first == 0)
        {
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0)
                throw new InvalidDataException($"連続復号に失敗しました（終了コード {process.ExitCode}）。");
            return false;
        }
        await stream.ReadExactlyAsync(pixels.AsMemory(1), token);
        return true;
    }

    private static Process Start(string ffmpegPath, string path, long firstFrameNumber, double frameRate)
    {
        var info = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        var arguments = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        if (firstFrameNumber > 0)
        {
            // 入力側の正確なシークで対象時刻より前を捨て、同じ元フレーム番号から連続復号する。
            arguments.Add("-ss");
            arguments.Add((firstFrameNumber / frameRate).ToString("F9", CultureInfo.InvariantCulture));
        }
        arguments.AddRange(["-i", path, "-map", "0:v:0", "-an", "-sn", "-dn",
            "-fps_mode", "passthrough", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"]);
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        var process = Process.Start(info) ?? throw new InvalidOperationException("FFmpegを起動できませんでした。");
        _ = process.StandardError.ReadToEndAsync();
        return process;
    }

    private static async Task<double> TryStartTimeAsync(FfprobeService probe, string path, CancellationToken token)
    {
        try { return (await probe.ReadVideoStartTimeAsync(path, token)).TotalSeconds; }
        catch (InvalidDataException) { return double.NaN; }
    }

    private static Process StartNormalized(string ffmpegPath, string leftPath, string rightPath,
        int width, int height, double fps, long firstFrameNumber, double leftStart, double rightStart)
    {
        var targetSeconds = firstFrameNumber / fps;
        var seek = targetSeconds >= 5 && double.IsFinite(leftStart) && double.IsFinite(rightStart);
        var anchor = Math.Max(0, Math.Floor(targetSeconds) - 2);
        var fpsText = fps.ToString("R", CultureInfo.InvariantCulture);
        var leftPts = seek ? $"PTS-{leftStart.ToString("R", CultureInfo.InvariantCulture)}/TB" : "PTS-STARTPTS";
        var rightPts = seek ? $"PTS-{rightStart.ToString("R", CultureInfo.InvariantCulture)}/TB" : "PTS-STARTPTS";
        var trim = seek ? $"start={targetSeconds.ToString("F9", CultureInfo.InvariantCulture)}" :
            $"start_frame={firstFrameNumber}";
        var filter = $"[0:v:0]setpts={leftPts},fps={fpsText},scale={width}:{height}:flags=bicubic,setsar=1,format=bgra[a];" +
            $"[1:v:0]setpts={rightPts},fps={fpsText},scale={width}:{height}:flags=bicubic,setsar=1,format=bgra[b];" +
            $"[a][b]hstack=inputs=2,trim={trim},setpts=PTS-STARTPTS[v]";
        var info = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        var arguments = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        if (seek) arguments.Add("-copyts");
        foreach (var path in new[] { leftPath, rightPath })
        {
            if (seek)
            {
                arguments.Add("-ss");
                arguments.Add(anchor.ToString("F9", CultureInfo.InvariantCulture));
            }
            arguments.AddRange(["-i", path]);
        }
        arguments.AddRange(["-filter_complex", filter, "-map", "[v]", "-an",
            "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1"]);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        var process = Process.Start(info) ?? throw new InvalidOperationException("FFmpegを起動できませんでした。");
        _ = process.StandardError.ReadToEndAsync();
        return process;
    }

    private static void StopProcess(Process process)
    {
        EvaluationProcess.Kill(process);
    }

    private static void Stop(Process process)
    {
        StopProcess(process);
        process.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        if (normalizedProcess is not null) Stop(normalizedProcess);
        else
        {
            Stop(leftProcess!);
            Stop(rightProcess!);
        }
        return ValueTask.CompletedTask;
    }
}
