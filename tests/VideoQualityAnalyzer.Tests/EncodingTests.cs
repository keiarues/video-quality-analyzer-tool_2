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
    public void DeinterlaceCadenceAndOutputFpsAreIndependent()
    {
        var args = EncodingService.BuildCommand(Request(cadence: EncodingCadence.Field, fps: "30000/1001"));
        var filter = args[Array.IndexOf(args.ToArray(), "-vf") + 1];
        Assert.AreEqual("bwdif=mode=send_field:parity=tff:deint=all,fps=30000/1001", filter);
        CollectionAssert.Contains(args.ToArray(), "0:1");
        CollectionAssert.Contains(args.ToArray(), "-an");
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
}
