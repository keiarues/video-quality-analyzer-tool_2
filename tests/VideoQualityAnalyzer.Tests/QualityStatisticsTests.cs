using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.Tests;

[TestClass]
public sealed class QualityStatisticsTests
{
    private static readonly VideoDescriptor Video = new("v", "=比較,動画.mkv", 128, 128, "ffv1", 30, 30,
        TimeSpan.FromSeconds(10), false, 300, 1);

    [TestMethod]
    public void PercentilesAndThresholdUseOriginalFrames()
    {
        var frames = Enumerable.Range(1, 200).Select(i => new QualityFrame(i + 24, 201 - i)).ToArray();
        var stats = new QualityStatistics(Video, "組", new(QualityMetric.Vmaf, 99, frames) { EvaluationFrameRate = 24 });
        Assert.AreEqual(2d, stats.P01);
        Assert.AreEqual(10d, stats.P05);
        Assert.AreEqual(100.5, stats.Median);
        Assert.AreEqual(9, stats.Below(10));
        Assert.AreEqual(224L, stats.MinimumFrame);
        Assert.AreEqual(224d / 24, stats.MinimumSeconds);
        Assert.AreEqual(99d, stats.Overall);
        Assert.AreEqual(200d, frames[0].Value);
    }

    [TestMethod]
    public void StatisticsCsvUsesBothSelectedPercentilesInDisplayOrder()
    {
        var frames = Enumerable.Range(1, 100).Select(i => new QualityFrame(i, i)).ToArray();
        var stats = new QualityStatistics(Video, "", new(QualityMetric.Xpsnr, 51, frames));
        var csv = QualityCsvExporter.Statistics(Video, [stats], 35, 30, 7);
        StringAssert.Contains(csv, ",平均値,中央値,下位30%点,下位7%点,");
        StringAssert.Contains(csv, ",51,50.5,30,7,1,100,");
    }

    [TestMethod]
    public void NonFiniteAndUnevaluatedFramesStayDistinct()
    {
        var stats = new QualityStatistics(Video, "組", new(QualityMetric.Psnr, 31,
            [new(12, 30), new(13, 32), new(70, 30), new(71, 32)]) { EvaluatedFrameCount = 5, EvaluationFrameRate = 24 });
        Assert.AreEqual(1d, stats.Deviation);
        Assert.AreEqual(12L, stats.MinimumFrame);
        Assert.AreEqual(4, stats.FiniteCount);
        var csv = QualityCsvExporter.Statistics(Video, [stats], 32);
        StringAssert.Contains(csv, "'=比較,動画.mkv");
        StringAssert.Contains(csv, ",12,0.5,32,2,40,");
    }

    [TestMethod]
    public void PerfectMatchHasNoFiniteMinimum()
    {
        var stats = new QualityStatistics(Video, "", new(QualityMetric.Xpsnr, double.PositiveInfinity, []) { EvaluatedFrameCount = 10 });
        Assert.IsNull(stats.MinimumSeconds);
        Assert.IsNull(stats.Deviation);
        Assert.IsNull(stats.P01);
        Assert.AreEqual(0, stats.Below(35));
        StringAssert.Contains(QualityCsvExporter.Statistics(Video, [stats], 35), ",inf,");
    }
}
