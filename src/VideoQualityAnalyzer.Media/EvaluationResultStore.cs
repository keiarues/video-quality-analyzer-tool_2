namespace VideoQualityAnalyzer.Media;

// 表示用辞書の参照は維持し、条件の切り替え時だけ内容を入れ替える。
public sealed class EvaluationResultStore
{
    private readonly Dictionary<EvaluationSelection, Dictionary<(string VideoId, QualityMetric Metric), QualityResult>> profiles = [];
    public Dictionary<(string VideoId, QualityMetric Metric), QualityResult> Results { get; } = [];
    public EvaluationSelection Selection { get; private set; } = EvaluationSelection.Full;
    public bool HasResults => Results.Count > 0 || profiles.Values.Any(results => results.Count > 0);

    public ProjectResult[] Snapshot() => profiles.Where(pair => pair.Key != Selection)
        .Select(pair => pair.Value).Append(Results).SelectMany(results => results)
        .Select(pair => new ProjectResult(pair.Key.VideoId, pair.Value)).ToArray();

    public void Restore(ProjectData data)
    {
        Clear();
        Selection = data.Selection;
        foreach (var row in data.Results)
        {
            var selection = row.Result.Selection;
            if (selection == Selection) Results.Add((row.VideoId, row.Result.Metric), row.Result);
            else
            {
                if (!profiles.TryGetValue(selection, out var saved)) profiles.Add(selection, saved = []);
                saved.Add((row.VideoId, row.Result.Metric), row.Result);
            }
        }
    }

    public void Switch(EvaluationSelection selection)
    {
        if (selection == Selection) { RemoveStale(); return; }
        profiles[Selection] = Results.Where(pair => pair.Value.IsReusableFor(Selection)).ToDictionary(pair => pair.Key, pair => pair.Value);
        Results.Clear();
        if (profiles.TryGetValue(selection, out var saved))
            foreach (var pair in saved.Where(pair => pair.Value.IsReusableFor(selection))) Results.Add(pair.Key, pair.Value);
        Selection = selection;
    }

    private void RemoveStale()
    {
        foreach (var key in Results.Where(pair => !pair.Value.IsReusableFor(Selection)).Select(pair => pair.Key).ToArray()) Results.Remove(key);
    }

    public void Clear() { profiles.Clear(); Results.Clear(); }
    public void RemoveVideo(string videoId)
    {
        foreach (var results in profiles.Values.Append(Results))
            foreach (var key in results.Keys.Where(key => key.VideoId == videoId).ToArray()) results.Remove(key);
    }
}
