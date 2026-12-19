using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.Media;

public sealed record ProjectVideo(VideoDescriptor Video, string Group, string? RelativePath = null)
{
    [JsonIgnore] public bool Missing { get; init; }
    [JsonIgnore] public string? UnresolvedPath { get; init; }
}

public sealed record ProjectResult(string VideoId, QualityResult Result);
public sealed record ProjectData(string? ReferenceId, ProjectVideo[] Videos, ProjectResult[] Results,
    EvaluationSelection Selection, QualityMetric[] Metrics, string[] SelectedIds,
    string? LeftId = null, string? RightId = null, TimeSpan Position = default,
    VideoSortOrder Sort = VideoSortOrder.Registration, bool Descending = false, QualityMetric? GraphMetric = null);

public static class ProjectFile
{
    public static string DefaultFileName(string? referencePath)
    {
        var name = Path.GetFileNameWithoutExtension(referencePath);
        return string.IsNullOrWhiteSpace(name) ? "VQA-Project.vqap" : $"VQA-Project_{name}.vqap";
    }

    private sealed record Document(int Version, string? AppVersion, DateTimeOffset Saved, ProjectData Data);
    private static readonly JsonSerializerOptions Options = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        IgnoreReadOnlyProperties = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public static void Save(string path, ProjectData data)
    {
        path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(path)!;
        var temp = Path.Combine(directory, Path.GetRandomFileName());
        var videos = data.Videos.Select(item =>
        {
            // 競合した2つの参照先を再保存で1つにまとめない。
            var relative = Path.GetRelativePath(directory, item.UnresolvedPath ?? item.Video.Path);
            return item with { RelativePath = Path.IsPathRooted(relative) ? null : relative };
        }).ToArray();
        Validate(data);
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            using (var stream = zip.CreateEntry("project.json", CompressionLevel.Fastest).Open())
                JsonSerializer.Serialize(stream, new Document(1, typeof(ProjectFile).Assembly.GetName().Version?.ToString(),
                    DateTimeOffset.UtcNow, data with { Videos = videos }), Options);
            using (var zip = ZipFile.OpenRead(temp)) CheckEntry(zip);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static ZipArchiveEntry CheckEntry(ZipArchive zip)
    {
        if (zip.Entries.Count != 1 || zip.GetEntry("project.json") is not { Length: > 0 and <= 536870912 } entry)
            throw new InvalidDataException("プロジェクトの構成が不正か、展開後の容量が512MBを超えています。");
        return entry;
    }

    public static ProjectData Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stream = CheckEntry(zip).Open();
        var doc = JsonSerializer.Deserialize<Document>(stream, Options);
        if (doc is not { Version: 1 }) throw new InvalidDataException("対応していないプロジェクト形式です。");
        var data = doc.Data;
        Validate(data);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return data with { Videos = data.Videos.Select(item => Resolve(item, directory)).ToArray() };
    }

    private static ProjectVideo Resolve(ProjectVideo item, string directory)
    {
        var relative = item.RelativePath is null ? null : Path.GetFullPath(item.RelativePath, directory);
        var absolute = item.Video.Path;
        var hasRelative = File.Exists(relative);
        var hasAbsolute = File.Exists(absolute);
        if (hasRelative && (!hasAbsolute || string.Equals(relative, absolute, StringComparison.OrdinalIgnoreCase)))
            return item with { Video = item.Video with { Path = relative! } };
        return item with { Missing = !hasAbsolute || hasRelative, UnresolvedPath = relative };
    }

    private static void Validate(ProjectData data)
    {
        static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("動画情報または評価データが不正です。");
        }
        var ids = new HashSet<string>();
        Require(data.Videos.Length <= 10000 && data.Results.Length <= 100000 && Enum.IsDefined(data.Sort));
        foreach (var item in data.Videos)
        {
            var video = item.Video;
            Require(!string.IsNullOrWhiteSpace(video.Id) && ids.Add(video.Id) &&
                Path.IsPathFullyQualified(video.Path) && !Path.IsPathRooted(item.RelativePath) &&
                video.Width > 0 && video.Height > 0 && double.IsFinite(video.AverageFrameRate) &&
                video.Duration >= TimeSpan.Zero && double.IsFinite(video.PixelAspectRatio));
        }
        Require(data.ReferenceId is null ? ids.Count == 0 && data.Results.Length == 0 : ids.Contains(data.ReferenceId));
        Require((data.LeftId is null || ids.Contains(data.LeftId)) && (data.RightId is null || ids.Contains(data.RightId)));
        Require(data.SelectedIds.All(ids.Contains) && data.Metrics.Length > 0 && data.Metrics.All(Enum.IsDefined));
        Require(data.GraphMetric is null || Enum.IsDefined(data.GraphMetric.Value));
        Require(data.Position >= TimeSpan.Zero && data.Position <= data.Videos.Select(v => v.Video.Duration).DefaultIfEmpty().Max());
        var keys = new HashSet<(string, EvaluationSelection, QualityMetric)>();
        foreach (var row in data.Results)
        {
            var result = row.Result;
            Require(ids.Contains(row.VideoId) && row.VideoId != data.ReferenceId &&
                Enum.IsDefined(result.Metric) && keys.Add((row.VideoId, result.Selection, result.Metric)) &&
                Enum.IsDefined(result.Method) && result.EvaluatedFrameCount >= result.Frames.Count &&
                (result.EvaluationFrameRate is not double rate || double.IsFinite(rate) && rate > 0));
            long previous = -1;
            foreach (var frame in result.Frames)
            {
                Require(frame.Number > previous);
                previous = frame.Number;
            }
        }
        if (data.ReferenceId is not null)
        {
            var reference = data.Videos.Single(v => v.Video.Id == data.ReferenceId).Video;
            foreach (var selection in data.Results.Select(r => r.Result.Selection).Append(data.Selection).Distinct())
            {
                Require(selection.Mode is null || Enum.IsDefined(selection.Mode.Value));
                if (selection != data.Selection || data.Results.Any(r => r.Result.Selection == selection))
                    selection.CreatePlan(reference);
            }
        }
    }
}
