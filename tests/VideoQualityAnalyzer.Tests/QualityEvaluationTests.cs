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
    public void PsnrExcludesInfinity()
    {
        var result = QualityEvaluationService.ParseStats(QualityMetric.Psnr,
            "n:1 psnr_avg:inf\nn:2 psnr_avg:30.0\nn:3 psnr_avg:40.0");
        Assert.AreEqual(35, result.Average);
        Assert.HasCount(2, result.Frames);
    }

    [TestMethod]
    public void EmptyStatisticsAreNotCompletedResults()
    {
        Assert.ThrowsExactly<InvalidDataException>(() =>
            QualityEvaluationService.ParseStats(QualityMetric.Psnr, "n:1 psnr_avg:inf"));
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
    public void MsSsimUsesItsOwnPooledMean()
    {
        var result = QualityEvaluationService.ParseLibvmaf(QualityMetric.MsSsim, """
            {"frames":[{"frameNum":0,"metrics":{"vmaf":80,"float_ms_ssim":0.8}},
                       {"frameNum":1,"metrics":{"vmaf":90,"float_ms_ssim":0.9}}],
             "pooled_metrics":{"float_ms_ssim":{"mean":0.84}}}
            """);
        Assert.AreEqual(0.84, result.Average);
        Assert.AreEqual(QualityMetric.MsSsim, result.Metric);
    }

    [TestMethod]
    public void XpsnrUsesLowestFiniteColorPlaneAndReferenceFirst()
    {
        var result = QualityMetricFilter.ParseXpsnr("""
            n:    1  XPSNR y: 32.5  XPSNR u: inf  XPSNR v: 38.0
            n:    2  XPSNR y: 35.0  XPSNR u: 40.0  XPSNR v: 34.0
            n:    3  XPSNR y: inf  XPSNR u: inf  XPSNR v: inf
            """);
        Assert.AreEqual(33.25, result.Average);
        CollectionAssert.AreEqual(new long[] { 0, 1 }, result.Frames.Select(frame => frame.Number).ToArray());
        Assert.AreEqual("[ref][dist]", QualityMetricFilter.Inputs(QualityMetric.Xpsnr));
    }
}
