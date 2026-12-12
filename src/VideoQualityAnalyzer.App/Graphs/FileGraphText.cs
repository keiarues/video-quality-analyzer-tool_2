namespace VideoQualityAnalyzer.App;

internal static class FileGraphText
{
    internal const string Title = "ビットレートと品質";
    internal const string PointGuide = "点：評価値 / kbps";

    internal static string PointValue(double average, double bitrate) => $"{average:F2} / {bitrate:N0}";
}

internal static class FileGraphPointStyle
{
    internal const double NormalDiameter = 12;
    internal const double SelectedDiameter = 24;
    internal const double SelectedStrokeThickness = 4;
}

internal readonly record struct FileGraphGroup(string Name)
{
    internal static FileGraphGroup From(string? name) => new(string.IsNullOrWhiteSpace(name) ? "" : name);

    internal bool HasName => Name.Length > 0;
}
