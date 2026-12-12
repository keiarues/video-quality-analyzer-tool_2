using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.Tests;

[TestClass]
public sealed class QualityEvaluationTests
{
    [TestMethod]
    public void CsvEscapesNamesAndLeavesUnevaluatedMetricsBlank()
    {
        var video = new VideoQualityAnalyzer.Core.VideoDescriptor("id", "a,b.mkv", 64, 64,
            "ffv1", 30, 30, TimeSpan.FromSeconds(1), false, 30, 1);
        var results = new Dictionary<(string, QualityMetric), QualityResult>
        {
            [("id", QualityMetric.Ssim)] = new(QualityMetric.Ssim, 0.5, [new QualityFrame(3, 0.5)])
        };
        var item = new QualityCsvItem(video, "検証");
        StringAssert.Contains(QualityCsvExporter.Summary(video, [item], results), "\"a,b.mkv\"");
        StringAssert.Contains(QualityCsvExporter.Summary(video, [item], results), ",,0.5,");
        StringAssert.Contains(QualityCsvExporter.Frames(video, [item], results), "SSIM,3,0.10000000000000001,0.5");
    }

    [TestMethod]
    public void SsimUsesAllAndZeroBasedFrameNumbers()
    {
        var result = QualityEvaluationService.ParseStats(QualityMetric.Ssim,
            "n:1 Y:0.1 All:0.9 (10)\nn:2 Y:0.2 All:0.7 (5)");
        Assert.AreEqual(0.8, result.Average, 0.000001);
        Assert.AreEqual(0L, result.Frames[0].Number);
    }

    [TestMethod]
    public void PsnrUsesFfmpegOverallScoreIncludingPerfectFrames()
    {
        var result = QualityEvaluationService.ParseStats(QualityMetric.Psnr,
            "n:1 psnr_avg:inf\nn:2 psnr_avg:30.0\nn:3 psnr_avg:40.0",
            "[Parsed_psnr_0] PSNR y:31.0 u:38.0 v:39.0 average:34.3570 min:30.0 max:inf");
        Assert.AreEqual(34.3570, result.Average);
        Assert.HasCount(2, result.Frames);
        Assert.AreEqual(3, result.EvaluatedFrameCount);
        var video = new VideoQualityAnalyzer.Core.VideoDescriptor("id", "test.mkv", 64, 64,
            "ffv1", 30, 30, TimeSpan.FromSeconds(1), false, 30, 1);
        var selected = result with { Selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 0, 1) };
        var csv = QualityCsvExporter.Summary(video, [new QualityCsvItem(video, "")],
            new Dictionary<(string, QualityMetric), QualityResult> { [(video.Id, QualityMetric.Psnr)] = selected });
        StringAssert.Contains(csv, $"{selected.Selection.Description}（評価対象のみの集計）\",3,");
    }

    [TestMethod]
    public void PerfectMatchKeepsInfiniteOverallScores()
    {
        var psnr = QualityEvaluationService.ParseStats(QualityMetric.Psnr, "n:1 psnr_avg:inf",
            "[Parsed_psnr_0] PSNR y:inf u:inf v:inf average:inf min:inf max:inf");
        var xpsnr = QualityMetricFilter.ParseXpsnr("n:1 XPSNR y:inf XPSNR u:inf XPSNR v:inf\n" +
            "XPSNR average, 1 frames y:inf u:inf v:inf (minimum: inf)");
        Assert.IsTrue(double.IsPositiveInfinity(psnr.Average));
        Assert.IsTrue(double.IsPositiveInfinity(xpsnr.Average));
        Assert.HasCount(0, psnr.Frames);
        Assert.HasCount(0, xpsnr.Frames);
        Assert.AreEqual(1, psnr.EvaluatedFrameCount);
        Assert.AreEqual(1, xpsnr.EvaluatedFrameCount);
        var video = new VideoQualityAnalyzer.Core.VideoDescriptor("id", "test.mkv", 64, 64,
            "ffv1", 30, 30, TimeSpan.FromSeconds(1), false, 30, 1);
        var csv = QualityCsvExporter.Summary(video, [new QualityCsvItem(video, "")],
            new Dictionary<(string, QualityMetric), QualityResult> { [(video.Id, QualityMetric.Psnr)] = psnr });
        StringAssert.Contains(csv, ",inf,");
    }

    [TestMethod]
    public void MissingNativeOverallScoresAreRejected()
    {
        Assert.ThrowsExactly<InvalidDataException>(() =>
            QualityEvaluationService.ParseStats(QualityMetric.Psnr, "n:1 psnr_avg:30.0"));
        Assert.ThrowsExactly<InvalidDataException>(() =>
            QualityMetricFilter.ParseXpsnr("n:1 XPSNR y:30.0 XPSNR u:32.0 XPSNR v:33.0"));
    }

    [TestMethod]
    public void VmafUsesPooledMean()
    {
        var result = QualityEvaluationService.ParseVmaf("""
            {"frames":[{"frameNum":0,"metrics":{"vmaf":80}},{"frameNum":1,"metrics":{"vmaf":90}}],
             "pooled_metrics":{"vmaf":{"mean":84.5}}}
            """);
        Assert.AreEqual(84.5, result.Average);
        Assert.HasCount(2, result.Frames);
    }

    [TestMethod]
    public void XpsnrUsesLowestFiniteColorPlaneAndReferenceFirst()
    {
        var result = QualityMetricFilter.ParseXpsnr("""
            n:    1  XPSNR y: 32.5  XPSNR u: inf  XPSNR v: 38.0
            n:    2  XPSNR y: 35.0  XPSNR u: 40.0  XPSNR v: 34.0
            n:    3  XPSNR y: inf  XPSNR u: inf  XPSNR v: inf
            XPSNR average, 3 frames  y: 31.7500  u: 39.0000  v: 34.5000  (minimum: 31.7500)
            """);
        Assert.AreEqual(31.75, result.Average);
        Assert.AreEqual(3, result.EvaluatedFrameCount);
        CollectionAssert.AreEqual(new long[] { 0, 1 }, result.Frames.Select(frame => frame.Number).ToArray());
        Assert.AreEqual("[ref][dist]", QualityMetricFilter.Inputs(QualityMetric.Xpsnr));
    }
}
