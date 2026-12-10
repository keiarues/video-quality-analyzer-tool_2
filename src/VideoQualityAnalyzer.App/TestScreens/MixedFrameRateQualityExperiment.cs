using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoQualityAnalyzer.App;

// 異fpsの品質値が共通時刻軸の選択でどう変わるかを専用画面だけで調べる。
internal static class MixedFrameRateQualityExperiment
{
    internal sealed record GridResult(string GridFps, int FrameCount, double SsimMean,
        int ExactSsimFrames, int FinitePsnrFrames, double? FinitePsnrMean, double VmafMean);

    public static async Task<IReadOnlyList<GridResult>> RunAsync(string ffmpegPath, string referencePath,
        string candidatePath, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var results = new List<GridResult>();
        foreach (var (tag, rate, numericRate) in new[] { ("24", "24", 24d), ("2997", "30000/1001", 30000d / 1001d) })
        {
            var files = new Dictionary<string, string>();
            foreach (var metric in new[] { "ssim", "psnr", "libvmaf" })
            {
                var fileName = $"quality-screen-{tag}-{metric}.{(metric == "libvmaf" ? "json" : "log")}";
                files[metric] = Path.Combine(outputDirectory, fileName);
                var options = metric switch
                {
                    "ssim" => $"ssim=stats_file={fileName}:shortest=1",
                    "psnr" => $"psnr=stats_file={fileName}:shortest=1",
                    _ => $"libvmaf=log_fmt=json:log_path={fileName}:shortest=1"
                };
                var filter = $"[0:v]setpts=PTS-STARTPTS,fps={rate},trim=duration=3,format=yuv420p[a];" +
                    $"[1:v]setpts=PTS-STARTPTS,fps={rate},trim=duration=3,format=yuv420p[b];[a][b]{options}";
                var info = new ProcessStartInfo(ffmpegPath)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                    WorkingDirectory = outputDirectory
                };
                foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-i", candidatePath,
                    "-i", referencePath, "-filter_complex", filter, "-an", "-f", "null", "NUL" })
                    info.ArgumentList.Add(argument);
                using var process = Process.Start(info) ?? throw new InvalidOperationException("FFmpegを起動できません。");
                var errors = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                if (process.ExitCode != 0) throw new InvalidDataException($"{metric}の計算に失敗しました: {await errors}");
            }

            var ssim = ReadValues(await File.ReadAllLinesAsync(files["ssim"]), @"All:([^\s]+)");
            var psnr = ReadValues(await File.ReadAllLinesAsync(files["psnr"]), @"psnr_avg:([^\s]+)");
            using var vmaf = JsonDocument.Parse(await File.ReadAllTextAsync(files["libvmaf"]));
            var vmafValues = vmaf.RootElement.GetProperty("frames").EnumerateArray()
                .Select(frame => frame.GetProperty("metrics").GetProperty("vmaf").GetDouble()).ToArray();
            if (ssim.Length != psnr.Length || ssim.Length != vmafValues.Length || ssim.Length == 0)
                throw new InvalidDataException("指標ごとの比較フレーム数が一致しません。");
            var finitePsnr = psnr.Where(double.IsFinite).ToArray();
            var result = new GridResult(rate, ssim.Length, ssim.Average(),
                ssim.Count(value => value == 1), finitePsnr.Length,
                finitePsnr.Length == 0 ? null : finitePsnr.Average(),
                vmaf.RootElement.GetProperty("pooled_metrics").GetProperty("vmaf").GetProperty("mean").GetDouble());
            results.Add(result);
            var csv = new StringBuilder("共通fps,共通フレーム番号,時刻秒,SSIM,PSNR,VMAF\r\n");
            for (var index = 0; index < ssim.Length; index++)
            {
                csv.Append(rate).Append(',').Append(index).Append(',')
                    .Append((index / numericRate).ToString("F6", CultureInfo.InvariantCulture)).Append(',')
                    .Append(ssim[index].ToString("F6", CultureInfo.InvariantCulture)).Append(',')
                    .Append(double.IsPositiveInfinity(psnr[index]) ? "無限大" : psnr[index].ToString("F6", CultureInfo.InvariantCulture)).Append(',')
                    .Append(vmafValues[index].ToString("F6", CultureInfo.InvariantCulture)).Append("\r\n");
            }
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, $"quality-screen-{tag}.csv"),
                csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        return results;
    }

    private static double[] ReadValues(string[] lines, string pattern) => lines.Select(line =>
    {
        var match = Regex.Match(line, pattern);
        if (!match.Success)
            throw new InvalidDataException("フレーム別指標を読み取れません。");
        if (match.Groups[1].Value.Equals("inf", StringComparison.OrdinalIgnoreCase)) return double.PositiveInfinity;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var value)) throw new InvalidDataException("フレーム別指標を読み取れません。");
        return value;
    }).ToArray();
}
