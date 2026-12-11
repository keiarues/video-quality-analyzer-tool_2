using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public sealed class EvaluationSettingsWindow : Window
{
    private readonly PartialEvaluationSettingsControl ranges = new();
    private readonly Button start = new() { Content = "実行", IsDefault = true,
        Height = UiTheme.ActionButtonHeight, MinWidth = 96 };
    private readonly Button cancel = new() { Content = "キャンセル", IsCancel = true,
        Height = UiTheme.ActionButtonHeight, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
    private readonly QualityMetricSelectionControl metricCards = new();
    private readonly ScrollViewer contentScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Border targetSummaryFrame = new() { Margin = new Thickness(0, 8, 0, 0),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8) };
    private readonly TextBlock targetSummaryHeader = new();
    private readonly TextBlock[] targetSummaryRows = Enumerable.Range(0, 5).Select(_ => new TextBlock
        { Height = 20, TextTrimming = System.Windows.TextTrimming.CharacterEllipsis }).ToArray();
    private readonly VideoDescriptor[] selectedVideos;
    public EvaluationSelection Selection { get; private set; }
    public QualityMetric[] SelectedMetrics => metricCards.SelectedMetrics;
    public VideoDescriptor[] SelectedVideos => selectedVideos;
    internal string TargetSummaryText => string.Join("\n", new[] { targetSummaryHeader.Text }
        .Concat(targetSummaryRows.Select(row => row.Text).Where(text => !string.IsNullOrEmpty(text))));
    internal double TargetSummaryHeight => targetSummaryFrame.ActualHeight;
    internal double BottomUnusedHeight => Math.Max(0, contentScroll.ActualHeight -
        ((FrameworkElement)contentScroll.Content).ActualHeight);

    public EvaluationSettingsWindow(VideoDescriptor reference, EvaluationSelection selection, IEnumerable<QualityMetric>? selectedMetrics = null,
        IEnumerable<VideoDescriptor>? comparisonVideos = null)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "品質評価の設定"; Width = 1060; Height = 862; MinWidth = 850; MinHeight = 540;
        Selection = selection;
        selectedVideos = (comparisonVideos ?? []).ToArray();
        var root = new DockPanel { Margin = new Thickness(16), Background = (System.Windows.Media.Brush)FindResource("BackgroundBrush") }; Content = root;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        UiTheme.ApplyStandardSizing(start);
        UiTheme.ApplyStandardSizing(cancel);
        DockPanel.SetDock(actions, Dock.Bottom); root.Children.Add(actions);
        cancel.BorderBrush = UiTheme.ControlBorder;
        actions.Children.Add(cancel);
        start.BorderBrush = UiTheme.ControlBorder;
        actions.Children.Add(start);
        var panel = new StackPanel();
        contentScroll.Content = panel; root.Children.Add(contentScroll);
        panel.Children.Add(new TextBlock { Text = $"元動画：{reference.Name}", TextWrapping = TextWrapping.Wrap });
        var summaryContent = new StackPanel();
        targetSummaryFrame.BorderBrush = (System.Windows.Media.Brush)FindResource("UiPanelBorderBrush");
        targetSummaryHeader.Style = (Style)FindResource("UiSectionStyle");
        targetSummaryHeader.Text = $"評価対象の動画: 全{selectedVideos.Length}ファイル";
        summaryContent.Children.Add(targetSummaryHeader);
        var displayedNames = selectedVideos.Length > targetSummaryRows.Length
            ? selectedVideos.Take(targetSummaryRows.Length - 1).Select(video => video.Name).Append("…").ToArray()
            : selectedVideos.Select(video => video.Name).ToArray();
        if (displayedNames.Length == 0) displayedNames = ["未選択"];
        for (var index = 0; index < targetSummaryRows.Length; index++)
        {
            targetSummaryRows[index].Text = index < displayedNames.Length ? displayedNames[index] : "";
            targetSummaryRows[index].ToolTip = index < selectedVideos.Length && displayedNames[index] != "…"
                ? displayedNames[index] : null;
            summaryContent.Children.Add(targetSummaryRows[index]);
        }
        targetSummaryFrame.Child = summaryContent;
        panel.Children.Add(targetSummaryFrame);
        panel.Children.Add(SectionDivider());
        panel.Children.Add(new TextBlock { Text = "評価範囲の設定", Style = (Style)FindResource("UiSectionStyle"), Margin = new Thickness(4, 0, 4, 0) });
        panel.Children.Add(ranges);
        panel.Children.Add(SectionDivider());
        panel.Children.Add(new TextBlock { Text = "評価指標", Style = (Style)FindResource("UiSectionStyle"), Margin = new Thickness(4, 0, 4, 8) });
        metricCards.SetSelectedMetrics(selectedMetrics ?? [QualityMetric.Ssim]);
        panel.Children.Add(metricCards);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Warning, Margin = new Thickness(4) };
        panel.Children.Add(error);
        ranges.SetReference(reference); ranges.SetComparisonVideos(selectedVideos); ranges.SetSelection(selection);
        start.Click += (_, _) =>
        {
            try
            {
                if (SelectedVideos.Length == 0) throw new InvalidOperationException("評価対象動画を1つ以上選択してください。");
                if (SelectedMetrics.Length == 0) throw new InvalidOperationException("評価指標を1つ以上選択してください。");
                Selection = ranges.GetSelection();
                DialogResult = true;
            }
            catch (Exception exception) { error.Text = exception.Message; }
        };
    }

    private Border SectionDivider() => new()
    {
        Height = 1,
        Background = (System.Windows.Media.Brush)FindResource("UiSeparatorBrush"),
        Margin = new Thickness(4, 8, 4, 6)
    };

    internal void ApplyForVerification(EvaluationSelection selection, QualityMetric[]? selectedMetrics = null)
    {
        ranges.SetSelection(selection);
        if (selectedMetrics is not null)
            metricCards.SetSelectedMetrics(selectedMetrics);
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal void PreviewSelectionForVerification(EvaluationSelection selection) => ranges.SetSelection(selection);

    internal void VerifyStableRangeLayout()
    {
        UpdateLayout();
        var sections = ((StackPanel)contentScroll.Content).Children;
        if (sections[2] is not Border { Height: 1 } ||
            sections[3] is not TextBlock { Text: "評価範囲の設定" } ||
            !ReferenceEquals(sections[4], ranges) ||
            sections[5] is not Border { Height: 1 } ||
            sections[6] is not TextBlock { Text: "評価指標" } ||
            !ReferenceEquals(sections[7], metricCards))
            throw new InvalidOperationException("評価範囲・評価指標の見出しと区切り線が不正です。");
        var cancelRight = cancel.TranslatePoint(new Point(cancel.ActualWidth, 0), this).X;
        var startLeft = start.TranslatePoint(new Point(), this).X;
        if (startLeft - cancelRight < 7 ||
            Math.Abs(start.ActualHeight - cancel.ActualHeight) > 0.5 ||
            start.ActualHeight < UiTheme.ControlMinHeight - 0.5)
            throw new InvalidOperationException("評価設定の実行・キャンセルボタンの配置が不正です。");
        var initialPosition = metricCards.TranslatePoint(new Point(), this).Y;
        var initialHeight = ActualHeight;
        if (Math.Abs(metricCards.CardHeight - ranges.CardHeight) > 1)
            throw new InvalidOperationException($"評価指標と評価範囲のカード高さが異なります。指標={metricCards.CardHeight}、範囲={ranges.CardHeight}");
        foreach (var selection in new[]
        {
            EvaluationSelection.Full,
            new EvaluationSelection(PartialEvaluationMode.TimeRange, 0.5, 1.5),
            new EvaluationSelection(PartialEvaluationMode.Periodic, PeriodSeconds: 1, LengthSeconds: 0.25),
            new EvaluationSelection(PartialEvaluationMode.Uniform, LengthSeconds: 0.25, Count: 2),
            EvaluationSelection.Full
        })
        {
            ranges.SetSelection(selection); UpdateLayout();
            if (ranges.videoDuration.Visibility != (selection.IsPartial ? Visibility.Visible : Visibility.Hidden) ||
                !ranges.videoDuration.Text.Contains("動画の長さ："))
                throw new InvalidOperationException("時間範囲指定の動画時間表示が不正です。");
            if (Math.Abs(metricCards.TranslatePoint(new Point(), this).Y - initialPosition) > 0.5 || ActualHeight != initialHeight ||
                contentScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible || contentScroll.ScrollableHeight > 0.5)
                throw new InvalidOperationException($"範囲切り替えで設定欄の高さ・画面配置・スクロール状態が変わりました。位置差={metricCards.TranslatePoint(new Point(), this).Y - initialPosition:0.##}、スクロール量={contentScroll.ScrollableHeight:0.##}");
            if (selection.Mode is { } mode)
            {
                var pairs = ranges.modeInputs[mode].Children.OfType<StackPanel>().ToArray();
                if (pairs.Length != 2 || pairs.Any(pair => pair.Children.Count != 2 ||
                    pair.Children[0] is not TextBlock || pair.Children[1] is not TextBox) ||
                    pairs[1].TranslatePoint(new Point(), ranges.modeInputs[mode]).X -
                    pairs[0].TranslatePoint(new Point(pairs[0].ActualWidth, 0), ranges.modeInputs[mode]).X < 12)
                    throw new InvalidOperationException("入力項目の組と間隔が不正です。");
            }
        }
        ranges.SetSelection(Selection); UpdateLayout();
    }
}
