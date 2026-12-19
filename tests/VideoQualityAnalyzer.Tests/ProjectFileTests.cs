using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.Tests;

[TestClass]
public sealed class ProjectFileTests
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string FileName => Path.Combine(root.FullName, "保存.vqap");

    [TestCleanup]
    public void Cleanup() => root.Delete(true);

    [TestMethod]
    public void DefaultNameUsesReferenceStem()
    {
        Assert.AreEqual("VQA-Project_夜景 4K.v2.vqap",
            ProjectFile.DefaultFileName(Path.Combine(root.FullName, "夜景 4K.v2.mp4")));
        Assert.AreEqual("VQA-Project.vqap", ProjectFile.DefaultFileName(null));
    }

    private ProjectData Sample()
    {
        VideoDescriptor Video(string id) => new(id, Path.Combine(root.FullName, id + ".mp4"), 640, 360, "av1",
            30, 30, TimeSpan.FromSeconds(5), false, 150, 1);
        var result = new QualityResult(QualityMetric.Psnr, double.PositiveInfinity, [new(0, double.PositiveInfinity)])
            { EvaluatedFrameCount = 1, Method = QualityEvaluationMethod.Full };
        return new("A", [new(Video("A"), ""), new(Video("B"), "比較"), new(Video("C"), "")],
            [new("B", result)], EvaluationSelection.Full, [QualityMetric.Psnr], ["B"]);
    }

    [TestMethod]
    public void RetainsConflictingPathsOnResave()
    {
        var data = Sample();
        ProjectFile.Save(FileName, data);
        var folder = root.CreateSubdirectory("移動");
        var copy = Path.Combine(folder.FullName, "コピー.vqap");
        File.Copy(FileName, copy);
        File.WriteAllText(data.Videos[0].Video.Path, "");
        File.WriteAllText(Path.Combine(folder.FullName, "A.mp4"), "");
        File.WriteAllText(data.Videos[1].Video.Path, "");
        File.WriteAllText(Path.Combine(folder.FullName, "C.mp4"), "");
        var loaded = ProjectFile.Load(copy);
        Assert.IsTrue(loaded.Videos[0].Missing);
        Assert.IsFalse(loaded.Videos[1].Missing);
        Assert.AreEqual(Path.Combine(folder.FullName, "C.mp4"), loaded.Videos[2].Video.Path);
        ProjectFile.Save(copy, loaded);
        Assert.IsTrue(ProjectFile.Load(copy).Videos[0].Missing);
    }

    [TestMethod]
    public void RejectsDuplicateResultWithoutReplacingSavedProject()
    {
        var data = Sample();
        ProjectFile.Save(FileName, data);
        Assert.ThrowsExactly<InvalidDataException>(() =>
            ProjectFile.Save(FileName, data with { Results = [data.Results[0], data.Results[0]] }));
        var restored = ProjectFile.Load(FileName);
        Assert.HasCount(1, restored.Results);
        Assert.AreEqual(double.PositiveInfinity, restored.Results[0].Result.Frames.Single().Value);
    }

    [TestMethod]
    public void CorruptArchiveIsRejected()
    {
        File.WriteAllText(FileName, "破損したデータ");
        Assert.ThrowsExactly<InvalidDataException>(() => ProjectFile.Load(FileName));
    }

    [TestMethod]
    public void NoSearchOutsideRecordedPaths()
    {
        var data = Sample();
        File.WriteAllText(Path.Combine(root.CreateSubdirectory("別フォルダー").FullName, "A.mp4"), "");
        ProjectFile.Save(FileName, data with { Results = [] });
        var loaded = ProjectFile.Load(FileName);
        Assert.IsTrue(loaded.Videos.All(v => v.Missing));
        Assert.IsEmpty(loaded.Results);
        Assert.AreEqual("比較", loaded.Videos[1].Group);
    }
}
