using System.Windows;

namespace VideoQualityAnalyzer.App;

public partial class App
{
    private bool TryOpenTestWindow(StartupEventArgs e)
    {
        var automatic = e.Args.Contains("--auto");
        string[] Files() => e.Args.Where(System.IO.File.Exists).ToArray();
        Func<Window>? createWindow = null;

        if (e.Args.Contains("--test-quality-statistics"))
            createWindow = () => QualityStatisticsWindow.Test(automatic);
        else if (e.Args.Contains("--test-group-folder-drop"))
            createWindow = () => new GroupFolderDropTestWindow(automatic);
        else if (e.Args.Contains("--test-encoding-resolution"))
            createWindow = () => new ResolutionEncodingTestWindow(automatic);
        else if (e.Args.Contains("--test-comparison-unavailable"))
            createWindow = () => new ComparisonAvailabilityTestWindow(automatic);
        else if (e.Args.Contains("--test-file-warning-colors"))
            createWindow = () => new FileWarningColorsTestWindow(automatic);
        else if (e.Args.Contains("--test-mixed-frame-rate"))
            createWindow = () => new MixedFrameRateTestWindow(automatic, Files());
        else if (e.Args.Contains("--test-mixed-comparison"))
            createWindow = () => new MixedComparisonTestWindow(automatic, Files(), e.Args.Contains("--long"));
        else if (e.Args.Contains("--test-mixed-codec-evaluation"))
            createWindow = () => new MixedCodecEvaluationTestWindow(automatic, Files());
        else if (e.Args.Contains("--test-display-raster-evaluation"))
            createWindow = () => new DisplayRasterEvaluationTestWindow(automatic, Files());
        else if (e.Args.Contains("--test-evaluation-start-warning"))
            createWindow = () => new EvaluationStartWarningTestWindow(automatic);
        else if (e.Args.Contains("--test-shortcuts"))
            createWindow = () => new ShortcutTestWindow(automatic);
        else if (e.Args.Contains("--test-encoding"))
        {
            var encoderIndex = Array.IndexOf(e.Args, "--encoder");
            var selectedEncoder = encoderIndex >= 0 && encoderIndex + 1 < e.Args.Length ? e.Args[encoderIndex + 1] : null;
            createWindow = () => new EncodingWindow(automatic, Files().FirstOrDefault(),
                e.Args.Contains("--field"), selectedEncoder,
                e.Args.Contains("--yadif"), e.Args.Contains("--no-deinterlace"),
                e.Args.Contains("--cbr"), e.Args.Contains("--quality"), e.Args.Contains("--reference"),
                e.Args.Contains("--bwdif"), e.Args.Contains("--verify-theme"));
        }
        else if (e.Args.Contains("--test-evaluation-target-summary"))
            createWindow = () => new EvaluationTargetSummaryTestWindow(automatic);
        else if (e.Args.Contains("--test-fluent-theme"))
            createWindow = () => new FluentThemeTestWindow(automatic);
        else if (e.Args.Contains("--test-dark-palette"))
            createWindow = () => new DarkPaletteTestWindow(automatic);
        else if (e.Args.Contains("--test-frame-graph-smoothing"))
            createWindow = () => new FrameGraphSmoothingTestWindow(automatic);
        else if (e.Args.Contains("--test-file-graph-groups"))
            createWindow = () => new FileGraphGroupLabelsTestWindow(automatic);
        else if (e.Args.Contains("--test-display-style"))
            createWindow = () => new DisplayStyleTestWindow(automatic);
        else if (e.Args.Contains("--test-ui-sizing"))
            createWindow = () => new UiSizingTestWindow(automatic);
        else if (e.Args.Contains("--test-ui-density"))
            createWindow = () => new UiDensityComparisonTestWindow(automatic);
        else if (e.Args.Contains("--test-evaluated-playback"))
            createWindow = () => new EvaluatedPlaybackTestWindow(Files());
        else if (e.Args.Contains("--test-production-partial"))
            createWindow = () => new InputSeekTestWindow(automatic, Files(), continuousInput: true, productionVerification: true);
        else if (e.Args.Contains("--test-continuous-input"))
            createWindow = () => new InputSeekTestWindow(automatic, Files(), continuousInput: true);
        else if (e.Args.Contains("--test-input-seek"))
            createWindow = () => new InputSeekTestWindow(automatic, Files());
        else if (e.Args.Contains("--test-metric-cards"))
            createWindow = () => new QualityMetricCardsTestWindow(automatic);
        else if (e.Args.Contains("--test-new-quality-metrics"))
            createWindow = () => new NewQualityMetricsTestWindow(automatic, Files());
        else if (e.Args.Contains("--test-partial-evaluation"))
            createWindow = () => new PartialEvaluationTestWindow(automatic, Files());
        else if (e.Args.Contains("--test-csv-export"))
            createWindow = () => new CsvExportTestWindow(automatic);
        else if (e.Args.Contains("--test-graph-image"))
        {
            var output = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory,
                "../../../../../measurement-results/graph-image"));
            createWindow = () => new GraphImageSaveWindow(automatic, output);
        }
        else if (e.Args.Contains("--test-folder-drop"))
        {
            var index = Array.IndexOf(e.Args, "--test-folder-drop");
            var folder = index + 1 < e.Args.Length ? e.Args[index + 1] : null;
            createWindow = () => new FolderDropTestWindow(folder, automatic);
        }
        else if (e.Args.Contains("--verify-ffmpeg-settings"))
            createWindow = () => new SettingsWindow(verifyDownload: true);
        else if (e.Args.Contains("--verify-settings-detection"))
            createWindow = () => new SettingsWindow(verifyDetection: true);
        else if (e.Args.Contains("--verify-display-style-settings"))
            createWindow = () => new SettingsWindow(verifyStyle: true);
        else if (e.Args.Contains("--test-ffmpeg-download"))
            createWindow = () => new FfmpegDownloadTestWindow(automatic);

        if (createWindow is null) return false;
        base.OnStartup(e);
        MainWindow = createWindow();
        MainWindow.Show();
        return true;
    }
}
