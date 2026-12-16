using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.Tests;

[TestClass]
public sealed class FrameRateDetectionTests
{
    [TestMethod]
    public void RoundedCfrAndDecodeOrderRemainStable()
    {
        var pts = Enumerable.Range(0, 100).Select(i => (long)Math.Round(i * 1001d / 30)).ToArray();
        (pts[1], pts[3]) = (pts[3], pts[1]);
        pts[^1] += 200;
        Assert.IsFalse(FfprobeService.HasVariableIntervals(pts));
        Assert.IsFalse(FfprobeService.HasVariableIntervals(pts.Where(t => t != pts[30])));
    }

    [TestMethod]
    public void RepeatedIntervalChangesAreDetected()
    {
        var pts = Enumerable.Range(0, 90).Select(i => (long)(i * 33 + i / 3 * 34));
        Assert.IsTrue(FfprobeService.HasVariableIntervals(pts));
        Assert.IsFalse(FfprobeService.HasVariableIntervals(pts.Take(8)));
    }
}
