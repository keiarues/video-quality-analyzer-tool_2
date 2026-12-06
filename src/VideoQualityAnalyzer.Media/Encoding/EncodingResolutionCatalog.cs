namespace VideoQualityAnalyzer.Media;

public enum EncodingResolutionKind { Unchanged, Header, Preset, Custom }

public sealed record EncodingResolutionChoice(string Display, EncodingResolutionKind Kind,
    int? Width = null, int? Height = null)
{
    public bool IsHeader => Kind == EncodingResolutionKind.Header;
}

public static class EncodingResolutionCatalog
{
    public static IReadOnlyList<EncodingResolutionChoice> Choices { get; } =
    [
        new("変更しない", EncodingResolutionKind.Unchanged),
        new("4:3", EncodingResolutionKind.Header),
        Preset(320, 240, "4:3"),
        Preset(480, 360, "4:3"),
        Preset(640, 480, "4:3"),
        Preset(800, 600, "4:3"),
        Preset(1024, 768, "4:3"),
        Preset(1280, 960, "4:3"),
        new("16:9", EncodingResolutionKind.Header),
        Preset(320, 180, "16:9"),
        Preset(640, 360, "16:9"),
        Preset(960, 540, "16:9"),
        Preset(1280, 720, "16:9"),
        Preset(1920, 1080, "16:9"),
        Preset(2560, 1440, "16:9"),
        Preset(3840, 2160, "16:9"),
        new("手入力", EncodingResolutionKind.Custom)
    ];

    private static EncodingResolutionChoice Preset(int width, int height, string ratio)
        => new($"{width}×{height}（{ratio}）", EncodingResolutionKind.Preset, width, height);
}
