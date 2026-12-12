namespace VideoQualityAnalyzer.App;

internal static class FileGraphText
{
    internal const string Title = "ファイルグラフ：平均ビットレート（kbps）と平均品質（点：評価値 / kbps）";

    internal static string PointValue(double average, double bitrate) => $"{average:F2} / {bitrate:N0}";
}

internal readonly record struct FileGraphGroup(string Name)
{
    internal static FileGraphGroup From(string? name) => new(string.IsNullOrWhiteSpace(name) ? "" : name);

    internal bool HasName => Name.Length > 0;
}
