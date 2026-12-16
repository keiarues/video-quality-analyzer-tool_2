using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.Tests;

[TestClass]
public sealed class PartialEvaluationTests
{
    private static VideoDescriptor Video(double duration = 125) => new("id", "test.mkv", 64, 64, "ffv1", 30, 30,
        TimeSpan.FromSeconds(duration), false, (long)(duration * 30), 1);

    [TestMethod]
    public void PlaybackUsesCommonRateInBothOrdersAndBetweenCandidates()
    {
        var reference = Video(30) with { Id = "ref" };
        var slow = reference with { Id = "24", AverageFrameRate = 24, NominalFrameRate = 24, TotalFrames = 720 };
        var fast = reference with { Id = "60", AverageFrameRate = 60, NominalFrameRate = 60, TotalFrames = 1800 };
        var selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 10, 20);
        var expected = new[] { new EvaluationFrameRange(240, 480) };
        CollectionAssert.AreEqual(expected, selection.PlaybackRanges(reference, reference, slow).ToArray());
        CollectionAssert.AreEqual(expected, selection.PlaybackRanges(reference, slow, reference).ToArray());
        CollectionAssert.AreEqual(expected, selection.PlaybackRanges(reference, fast, slow).ToArray());
    }
    [TestMethod]
    public void TimeRangeUsesOriginalFramesAndExclusiveEnd()
    {
        var ranges = PartialEvaluationPlan.Create(Video(), PartialEvaluationMode.TimeRange, 1.01, 2, 0, 0, 0);
        CollectionAssert.AreEqual(new[] { new EvaluationFrameRange(31, 60) }, ranges.ToArray());
    }

    [TestMethod]
    public void PeriodicClipsLastInterval()
    {
        var ranges = PartialEvaluationPlan.Create(Video(), PartialEvaluationMode.Periodic, 0, 0, 60, 10, 0);
        CollectionAssert.AreEqual(new[] { new EvaluationFrameRange(0, 300), new(1800, 2100), new(3600, 3750) }, ranges.ToArray());
    }

    [TestMethod]
    public void UniformIncludesBothEndsAndSingleIntervalIsCentered()
    {
        var ranges = PartialEvaluationPlan.Create(Video(100), PartialEvaluationMode.Uniform, 0, 0, 0, 10, 3);
        CollectionAssert.AreEqual(new[] { new EvaluationFrameRange(0, 300), new(1350, 1650), new(2700, 3000) }, ranges.ToArray());
        Assert.AreEqual(new EvaluationFrameRange(1350, 1650),
            PartialEvaluationPlan.Create(Video(100), PartialEvaluationMode.Uniform, 0, 0, 0, 10, 1).Single());
    }

    [TestMethod]
    public void InvalidAndOverlappingSettingsAreRejected()
    {
        Assert.ThrowsExactly<ArgumentException>(() => PartialEvaluationPlan.Create(Video(), PartialEvaluationMode.TimeRange, 10, 5, 0, 0, 0));
        Assert.ThrowsExactly<ArgumentException>(() => PartialEvaluationPlan.Create(Video(), PartialEvaluationMode.Periodic, 0, 0, 5, 10, 0));
        Assert.ThrowsExactly<ArgumentException>(() => PartialEvaluationPlan.Create(Video(), PartialEvaluationMode.Uniform, 0, 0, 0, 30, 6));
        Assert.ThrowsExactly<ArgumentException>(() => PartialEvaluationPlan.Create(Video(), PartialEvaluationMode.Periodic, 0, 0, double.NaN, 10, 0));
        Assert.ThrowsExactly<ArgumentException>(() => PartialEvaluationPlan.Create(Video() with { NominalFrameRate = 60 }, PartialEvaluationMode.TimeRange, 0, 1, 0, 0, 0));
    }

    [TestMethod]
    public void UniformUsesSharedEndWhenCandidateIsShorter()
    {
        var reference = Video(300) with { AverageFrameRate = 30000d / 1001, NominalFrameRate = 30000d / 1001, TotalFrames = null };
        var candidate = reference with { Duration = TimeSpan.FromSeconds(299.532567), TotalFrames = 8977 };
        var settings = new EvaluationSelection(PartialEvaluationMode.Uniform, LengthSeconds: 10, Count: 6);
        var original = settings.CreatePlan(reference)!;
        Assert.IsGreaterThan(candidate.TotalFrames!.Value, original[^1].End);
        var shared = settings.WithComparisonTimeline(reference, [candidate]);
        var ranges = shared.CreatePlan(reference)!;
        Assert.AreEqual(8977L, shared.FrameLimit);
        Assert.HasCount(6, ranges);
        Assert.AreEqual(8977L, ranges[^1].End);
        Assert.IsTrue(ranges.All(range => range.End <= 8977));
        StringAssert.Contains(shared.Description, "8977フレーム");
    }

    [TestMethod]
    public void MixedFrameRateUsesCommonDurationAndLowerRateForPairPlan()
    {
        var reference = Video(5);
        var candidate = Video(3) with { AverageFrameRate = 24, NominalFrameRate = 24, TotalFrames = 72 };
        var selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 0, 3)
            .WithComparisonTimeline(reference, [candidate]);
        Assert.AreEqual(90L, selection.FrameLimit);
        CollectionAssert.AreEqual(new[] { new EvaluationFrameRange(0, 90) }, selection.CreatePlan(reference)!.ToArray());
        CollectionAssert.AreEqual(new[] { new EvaluationFrameRange(0, 72) }, selection.CreatePlanForPair(reference, candidate)!.ToArray());
        var reversed = new EvaluationSelection(PartialEvaluationMode.TimeRange, 0, 3)
            .WithComparisonTimeline(candidate, [reference]);
        CollectionAssert.AreEqual(new[] { new EvaluationFrameRange(0, 72) }, reversed.CreatePlanForPair(candidate, reference)!.ToArray());
    }

    [TestMethod]
    public void MixedFrameRateCsvUsesEvaluatedRate()
    {
        var video = Video(3);
        var result = new QualityResult(QualityMetric.Ssim, 0.9, [new(3, 0.9)])
            { EvaluationFrameRate = 24 };
        var csv = QualityCsvExporter.Frames(video, [new(video, "")],
            new Dictionary<(string, QualityMetric), QualityResult> { [(video.Id, QualityMetric.Ssim)] = result });
        StringAssert.Contains(csv, "SSIM,3,0.125,0.9");
    }

    [TestMethod]
    public void CommonLimitIsPartOfResultIdentityAndRecomputedForNewTargets()
    {
        var reference = Video(300);
        var settings = new EvaluationSelection(PartialEvaluationMode.Uniform, LengthSeconds: 10, Count: 6);
        var shortVideo = Video(299);
        var shortestVideo = Video(298);
        var first = settings.WithComparisonTimeline(reference, [shortVideo]);
        var second = first.WithComparisonTimeline(reference, [shortestVideo, shortVideo]);
        Assert.AreEqual(8940L, second.FrameLimit);
        Assert.AreNotEqual(first, second);
        Assert.IsNull(first.WithComparisonTimeline(reference, [reference]).FrameLimit);
        var store = new EvaluationResultStore();
        store.Switch(first);
        store.Results[("id", QualityMetric.Ssim)] = new(QualityMetric.Ssim, 1, [new(0, 1)]) { Selection = first };
        store.Switch(second);
        Assert.IsEmpty(store.Results);
        Assert.AreEqual(EvaluationSelection.Full, EvaluationSelection.Full.WithComparisonTimeline(reference, [shortestVideo]));
    }

    [TestMethod]
    public void ConditionsKeepIndependentResultsAndReuseTheSameInstances()
    {
        var store = new EvaluationResultStore();
        var dictionary = store.Results;
        var key = ("id", QualityMetric.Ssim);
        var full = new QualityResult(QualityMetric.Ssim, 1, [new(0, 1)]);
        store.Results[key] = full;
        var selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 5, 60);
        store.Switch(selection);
        Assert.IsEmpty(store.Results);
        Assert.IsTrue(store.HasResults);
        var partial = full with { Selection = selection, PartialVersion = QualityResult.CurrentPartialVersion, Method = QualityEvaluationMethod.PartialContinuous };
        store.Results[key] = partial;
        store.Switch(EvaluationSelection.Full);
        Assert.AreSame(dictionary, store.Results);
        Assert.AreSame(full, store.Results[key]);
        store.Switch(selection);
        Assert.AreSame(partial, store.Results[key]);
        store.Switch(selection with { EndSeconds = 61 });
        Assert.IsEmpty(store.Results);
        Assert.IsTrue(store.HasResults);
    }

    [TestMethod]
    public void RemovingVideoAndClearingAlsoInvalidateInactiveConditions()
    {
        var store = new EvaluationResultStore();
        var key = ("id", QualityMetric.Ssim);
        store.Results[key] = new(QualityMetric.Ssim, 1, [new(0, 1)]);
        var partial = new EvaluationSelection(PartialEvaluationMode.Periodic, PeriodSeconds: 60, LengthSeconds: 10);
        store.Switch(partial);
        store.Results[key] = new(QualityMetric.Ssim, 1, [new(0, 1)]);
        store.RemoveVideo("id");
        store.Switch(EvaluationSelection.Full);
        Assert.IsEmpty(store.Results);
        store.Results[key] = new(QualityMetric.Ssim, 1, [new(0, 1)]);
        store.Switch(partial);
        Assert.IsEmpty(store.Results);
        store.Clear();
        Assert.IsFalse(store.HasResults);
        store.Switch(EvaluationSelection.Full);
        Assert.IsEmpty(store.Results);
    }

    [TestMethod]
    public void PartialCsvRecordsConditionAndOriginalFrameNumbers()
    {
        var video = Video();
        var selection = new EvaluationSelection(PartialEvaluationMode.TimeRange, 5, 60);
        var result = new QualityResult(QualityMetric.Ssim, 0.9, [new(150, 0.9)]) { Selection = selection };
        var results = new Dictionary<(string, QualityMetric), QualityResult> { [(video.Id, QualityMetric.Ssim)] = result };
        var summary = QualityCsvExporter.Summary(video, [new(video, "")], results);
        var frames = QualityCsvExporter.Frames(video, [new(video, "")], results);
        StringAssert.Contains(summary, "SSIM評価条件,SSIM集計フレーム数");
        StringAssert.Contains(summary, selection.Description + "（評価対象のみの集計）");
        StringAssert.Contains(frames, "評価条件");
        StringAssert.Contains(frames, "SSIM,150,5,");
        StringAssert.Contains(frames, selection.Description);
    }
}
