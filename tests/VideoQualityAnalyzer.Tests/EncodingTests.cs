using System.Diagnostics;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.Tests;

[TestClass]
public sealed class EncodingTests
{
    private static EncodingRequest Request(string encoder = "libx264",
        EncodingDeinterlace deinterlace = EncodingDeinterlace.Bwdif,
        EncodingCadence cadence = EncodingCadence.Frame,
        EncodingRateControl rate = EncodingRateControl.Vbr,
        string? fps = null)
        => new(Path.Combine(Path.GetTempPath(), "source.ts"), Path.Combine(Path.GetTempPath(), "output.mkv"),
            encoder, deinterlace, EncodingParity.Tff, fps, cadence, rate, 4000, 23, 1);

    [TestMethod]
    public void DefaultNameUsesInputFolderAndSettings()
    {
        var input = Path.Combine(Path.GetTempPath(), "recording.ts");
        var actual = EncodingOutputName.Suggest(input, "libx264", EncodingRateControl.Vbr, "4000", "23", false);
        Assert.AreEqual(Path.Combine(Path.GetTempPath(), "recording_H264_4000kbps.mkv"), actual);
    }

    [TestMethod]
    public void ReferenceAndQualityChangeOnlySuggestedName()
    {
        var input = Path.Combine(Path.GetTempPath(), "recording.ts");
        var actual = EncodingOutputName.Suggest(input, "libx265", EncodingRateControl.Quality, "4000", "23", true);
        Assert.AreEqual(Path.Combine(Path.GetTempPath(), "recording_REF_H265_品質23.mkv"), actual);
    }

    [TestMethod]
    public void LosslessNameIgnoresRateSettings()
    {
        var actual = EncodingOutputName.Suggest("source.ts", "ffv1", EncodingRateControl.Quality, "bad", "bad", false);
        StringAssert.EndsWith(actual, "source_FFV1_可逆.mkv");
    }

    [TestMethod]
    public void CutModeIsAddedToSuggestedName()
    {
        var range = EncodingOutputName.Suggest("source.ts", "ffv1", EncodingRateControl.Vbr,
            "4000", "23", false, EncodingCutMode.Range);
        var periodic = EncodingOutputName.Suggest("source.ts", "libx264", EncodingRateControl.Vbr,
            "4000", "23", true, EncodingCutMode.Periodic);
        StringAssert.EndsWith(range, "source_FFV1_開始終了_可逆.mkv");
        StringAssert.EndsWith(periodic, "source_REF_H264_一定間隔_4000kbps.mkv");
    }

    [TestMethod]
    public void DeinterlaceCadenceAndOutputFpsAreIndependent()
    {
        var args = EncodingService.BuildCommand(Request(cadence: EncodingCadence.Field, fps: "30000/1001"));
        var filter = args[Array.IndexOf(args.ToArray(), "-vf") + 1];
        Assert.AreEqual("bwdif=mode=send_field:parity=tff:deint=all,fps=30000/1001", filter);
        CollectionAssert.Contains(args.ToArray(), "0:1");
        CollectionAssert.Contains(args.ToArray(), "0:a?");
        Assert.AreEqual("copy", args[Array.IndexOf(args.ToArray(), "-c:a") + 1]);
    }

    [TestMethod]
    public void ResolutionChoicesAreGroupedAndLabeled()
    {
        var choices = EncodingResolutionCatalog.Choices;
        Assert.AreEqual("変更しない", choices[0].Display);
        Assert.AreEqual("4:3", choices[1].Display);
        Assert.AreEqual("320×240（4:3）", choices[2].Display);
        Assert.AreEqual("16:9", choices[8].Display);
        Assert.AreEqual("320×180（16:9）", choices[9].Display);
        Assert.AreEqual("手入力", choices[^1].Display);
        Assert.IsTrue(choices[1].IsHeader && choices[8].IsHeader);
    }

    [TestMethod]
    public void ResolutionChangeAddsScaleAndSquarePixels()
    {
        var unchanged = EncodingService.BuildCommand(Request()).ToArray();
        Assert.IsFalse(string.Join(' ', unchanged).Contains("scale=", StringComparison.Ordinal));
        var changed = EncodingService.BuildCommand(Request() with
        { OutputWidth = 1920, OutputHeight = 1080 }).ToArray();
        Assert.AreEqual("bwdif=mode=send_frame:parity=tff:deint=all,scale=1920:1080,setsar=1",
            changed[Array.IndexOf(changed, "-vf") + 1]);
        var periodic = EncodingService.BuildCommand(Request() with
        { CutMode = EncodingCutMode.Range, StartSeconds = 0, EndSeconds = 1,
            OutputWidth = 640, OutputHeight = 360 }).ToArray();
        StringAssert.Contains(periodic[Array.IndexOf(periodic, "-filter_complex") + 1],
            "scale=640:360,setsar=1");
    }

    [TestMethod]
    public void InvalidResolutionIsRejected()
    {
        Assert.ThrowsExactly<ArgumentException>(() => EncodingService.BuildCommand(Request() with
        { OutputWidth = 1920 }));
        Assert.ThrowsExactly<ArgumentException>(() => EncodingService.BuildCommand(Request() with
        { OutputWidth = 1919, OutputHeight = 1080 }));
    }

    [TestMethod]
    public void NoDeinterlaceKeepsIndependentFpsFilter()
    {
        var args = EncodingService.BuildCommand(Request(deinterlace: EncodingDeinterlace.None, fps: "24"));
        Assert.AreEqual("fps=24", args[Array.IndexOf(args.ToArray(), "-vf") + 1]);
    }

    [TestMethod]
    public void RateModesMapToDifferentFfmpegOptions()
    {
        var cbr = EncodingService.BuildCommand(Request(rate: EncodingRateControl.Cbr));
        var quality = EncodingService.BuildCommand(Request(rate: EncodingRateControl.Quality));
        CollectionAssert.Contains(cbr.ToArray(), "-minrate");
        CollectionAssert.Contains(cbr.ToArray(), "-maxrate");
        CollectionAssert.Contains(quality.ToArray(), "-crf");
        CollectionAssert.DoesNotContain(quality.ToArray(), "-minrate");
    }

    [TestMethod]
    public void InvalidRateAndContainerAreRejected()
    {
        Assert.ThrowsExactly<ArgumentException>(() => EncodingService.BuildCommand(Request(fps: "0")));
        var request = Request() with { EncodedOutput = Path.Combine(Path.GetTempPath(), "output.mp4") };
        Assert.ThrowsExactly<ArgumentException>(() => EncodingService.BuildCommand(request));
    }

    [TestMethod]
    public void RangeCutUsesStartAndDuration()
    {
        var request = Request() with { CutMode = EncodingCutMode.Range, StartSeconds = 30, EndSeconds = 45 };
        var args = EncodingService.BuildCommand(request).ToArray();
        var graph = args[Array.IndexOf(args, "-filter_complex") + 1];
        StringAssert.Contains(graph, "trim=start=30:end=45");
        StringAssert.Contains(graph, "concat=n=1:v=1:a=0");
        Assert.AreEqual("aac", args[Array.IndexOf(args, "-c:a") + 1]);
    }

    [TestMethod]
    public void PeriodicCutOmitsIncompleteLastSegment()
    {
        var request = Request() with { CutMode = EncodingCutMode.Periodic, StartSeconds = 0,
            EndSeconds = 135, IntervalSeconds = 60, ClipSeconds = 10 };
        var args = EncodingService.BuildCommand(request).ToArray();
        var graph = args[Array.IndexOf(args, "-filter_complex") + 1];
        StringAssert.Contains(graph, "concat=n=3:v=1:a=0");
        Assert.AreEqual("aac", args[Array.IndexOf(args, "-c:a") + 1]);
        Assert.ThrowsExactly<ArgumentException>(() => EncodingService.BuildCommand(request with { EndSeconds = 5 }));
    }

    [TestMethod]
    public void InputSummaryShowsEveryVideoStreamAndAudioDetails()
    {
        var path = Path.Combine(Path.GetTempPath(), "recording.ts");
        var first = new EncodingInput(path, 1440, 1080, "30000/1001", "tt", "mpeg2video", "yuv420p",
            StreamIndex: 0, Duration: "300", HasAudio: true, VideoBitrateBps: 8000000,
            AudioStreamCount: 1, AudioDetails: "#2 aac / 2ch / 48000 Hz");
        var second = first with { StreamIndex = 1, Width = 1920, Height = 1080, Codec = "h264" };

        var lines = EncodingInputSummary.Format([first, second], selectedStreamIndex: 1)
            .Split(Environment.NewLine);

        Assert.HasCount(3, lines);
        StringAssert.Contains(lines[0], "ファイル名: recording.ts");
        StringAssert.Contains(lines[0], "時間: 300 秒  |  音声: あり（1ストリーム）");
        StringAssert.Contains(lines[1], "映像ストリーム: #0");
        StringAssert.Contains(lines[1], "解像度: 1440×1080");
        StringAssert.Contains(lines[1], "平均fps: 29.97 fps");
        StringAssert.Contains(lines[1], "ビットレート: 8,000 kbps");
        StringAssert.Contains(lines[1], "インタレース: あり（tt）");
        StringAssert.Contains(lines[2], "映像ストリーム: #1（選択中）");
        StringAssert.Contains(lines[2], "音声情報: #2 aac / 2ch / 48000 Hz");
    }

    [TestMethod]
    public void InputSummaryShowsMissingAudioAndBitrate()
    {
        var video = new EncodingInput("silent.ts", 640, 480, "0/0", "progressive", "h264", "yuv420p");
        var summary = EncodingInputSummary.Format([video]);
        StringAssert.Contains(summary, "音声: なし");
        StringAssert.Contains(summary, "音声情報: なし");
        StringAssert.Contains(summary, "平均fps: 不明");
        StringAssert.Contains(summary, "ビットレート: 不明");
    }

    [TestMethod]
    public async Task ProbeFindsMultipleVideoStreamsAndAudioDetails()
    {
        var workspace = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var ffmpeg = Path.Combine(workspace, "tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe");
        var sample = Path.Combine(Path.GetTempPath(), "encoding-probe-" + Guid.NewGuid().ToString("N") + ".mkv");
        try
        {
            var start = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "testsrc2=size=64x64:rate=10",
                "-f", "lavfi", "-i", "color=c=blue:size=64x64:rate=10",
                "-f", "lavfi", "-i", "sine=frequency=1000:sample_rate=48000",
                "-map", "0:v", "-map", "1:v", "-map", "2:a", "-t", "0.5",
                "-c:v", "mpeg2video", "-c:a", "aac", "-f", "matroska", "-y", sample })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var errorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, await errorTask);

            var videos = await new EncodingService(ffmpeg).ProbeVideosAsync(sample, CancellationToken.None);
            Assert.HasCount(2, videos);
            Assert.AreEqual(1, videos[0].AudioStreamCount);
            Assert.AreEqual(videos[0].AudioDetails, videos[1].AudioDetails);
            StringAssert.Contains(videos[0].AudioDetails, "#2 aac / 1ch / 48000 Hz");
            StringAssert.Contains(EncodingInputSummary.Format(videos), "映像ストリーム: #1");
        }
        finally
        {
            if (File.Exists(sample)) File.Delete(sample);
        }
    }

    [TestMethod]
    public async Task PeriodicCutEncodesVideoAndAudio()
    {
        var workspace = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var ffmpeg = Path.Combine(workspace, "tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe");
        var input = Path.Combine(Path.GetTempPath(), "periodic-" + Guid.NewGuid().ToString("N") + ".mkv");
        var output = Path.ChangeExtension(input, ".output.mkv");
        try
        {
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=size=64x64:rate=10",
                "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000", "-map", "0:v", "-map", "1:a",
                "-t", "1", "-c:v", "mpeg2video", "-c:a", "aac", "-y", input }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, await errors);
            var service = new EncodingService(ffmpeg);
            var video = await service.ProbeAsync(input, CancellationToken.None);
            var request = new EncodingRequest(input, output, "ffv1", EncodingDeinterlace.None,
                EncodingParity.Auto, null, VideoStreamIndex: video.StreamIndex,
                CutMode: EncodingCutMode.Periodic, StartSeconds: 0, EndSeconds: 1,
                IntervalSeconds: 0.4, ClipSeconds: 0.2, AudioStreamIndices: video.AudioStreamIndices);
            var result = await service.EncodeAsync(request, null, CancellationToken.None);
            Assert.AreEqual(1, result.OutputInfo.AudioStreamCount);
            Assert.IsGreaterThan(0, result.FrameCount);
        }
        finally
        {
            if (File.Exists(input)) File.Delete(input);
            if (File.Exists(output)) File.Delete(output);
        }
    }

    [TestMethod]
    public async Task RangeCutEncodesTsVideoAndAudio()
    {
        var workspace = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var ffmpeg = Path.Combine(workspace, "tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe");
        var input = Path.Combine(Path.GetTempPath(), "range-" + Guid.NewGuid().ToString("N") + ".ts");
        var output = Path.ChangeExtension(input, ".output.mkv");
        try
        {
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=size=64x64:rate=10",
                "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000", "-map", "0:v", "-map", "1:a",
                "-t", "3", "-c:v", "mpeg2video", "-c:a", "mp2", "-f", "mpegts", "-y", input }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, await errors);
            var service = new EncodingService(ffmpeg);
            var video = await service.ProbeAsync(input, CancellationToken.None);
            var request = new EncodingRequest(input, output, "ffv1", EncodingDeinterlace.Yadif,
                EncodingParity.Auto, null, VideoStreamIndex: video.StreamIndex,
                CutMode: EncodingCutMode.Range, StartSeconds: 1, EndSeconds: 2,
                AudioStreamIndices: video.AudioStreamIndices);
            var result = await service.EncodeAsync(request, null, CancellationToken.None);
            Assert.AreEqual(1, result.OutputInfo.AudioStreamCount);
            Assert.IsGreaterThan(0, result.FrameCount);
        }
        finally
        {
            if (File.Exists(input)) File.Delete(input);
            if (File.Exists(output)) File.Delete(output);
        }
    }

    [TestMethod]
    public async Task ExistingOutputRequiresPermissionAndCanBeOverwrittenDirectly()
    {
        var workspace = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var ffmpeg = Path.Combine(workspace, "tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe");
        var input = Path.Combine(Path.GetTempPath(), "overwrite-" + Guid.NewGuid().ToString("N") + ".ts");
        var output = Path.ChangeExtension(input, ".mkv");
        try
        {
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi",
                "-i", "testsrc2=size=64x64:rate=10", "-t", "1", "-c:v", "mpeg2video",
                "-f", "mpegts", "-y", input }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, await errors);
            await File.WriteAllTextAsync(output, "元のファイル");
            var service = new EncodingService(ffmpeg);
            var video = await service.ProbeAsync(input, CancellationToken.None);
            var request = new EncodingRequest(input, output, "ffv1", EncodingDeinterlace.None,
                EncodingParity.Auto, null, VideoStreamIndex: video.StreamIndex);
            await Assert.ThrowsExactlyAsync<IOException>(() => service.EncodeAsync(request, null, CancellationToken.None));
            Assert.AreEqual("元のファイル", await File.ReadAllTextAsync(output));
            CollectionAssert.Contains(EncodingService.BuildCommand(request).ToArray(), "-n");
            CollectionAssert.Contains(EncodingService.BuildCommand(request with { OverwriteExisting = true }).ToArray(), "-y");
            await Assert.ThrowsExactlyAsync<InvalidDataException>(() => service.EncodeAsync(request with
            {
                CutMode = EncodingCutMode.Range, StartSeconds = 10, EndSeconds = 11,
                OverwriteExisting = true
            }, null, CancellationToken.None));
            Assert.HasCount(0, Directory.GetFiles(Path.GetDirectoryName(output)!, Path.GetFileName(output) + ".backup-*"));
            var result = await service.EncodeAsync(request with { OverwriteExisting = true }, null, CancellationToken.None);
            Assert.IsGreaterThan(0, result.FrameCount);
            Assert.AreNotEqual("元のファイル", await File.ReadAllTextAsync(output));
        }
        finally
        {
            if (File.Exists(input)) File.Delete(input);
            if (File.Exists(output)) File.Delete(output);
        }
    }
}
