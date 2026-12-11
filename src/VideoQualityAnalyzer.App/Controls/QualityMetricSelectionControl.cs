using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

// 指標ごとの独立したCheckBoxをカードとして表示する。
public sealed class QualityMetricSelectionControl : UserControl
{
    private readonly Dictionary<QualityMetric, CheckBox> metrics = [];
    private readonly UniformGrid cards = new() { Columns = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock selectionText = new() { Margin = new Thickness(4, 8, 4, 4), TextWrapping = TextWrapping.Wrap };
    public QualityMetric[] SelectedMetrics => QualityMetricDisplayOrder.All.Where(metric => metrics[metric].IsChecked == true).ToArray();
    internal double CardHeight => metrics.Values.First().ActualHeight;
    internal double CardWidth => metrics.Values.First().ActualWidth;

    public QualityMetricSelectionControl()
    {
        Style = (Style)Application.Current.FindResource(typeof(UserControl));
        var panel = new StackPanel(); Content = panel;
        panel.Children.Add(new TextBlock { Text = "評価する指標を選択してください（複数選択可）。処理負荷は目安です。",
            Style = (Style)FindResource("UiSmallTextStyle"), Margin = new Thickness(4, 0, 4, 4) });
        panel.Children.Add(cards);
        foreach (var metric in QualityMetricDisplayOrder.All)
        {
            var (summary, detail, performance, workload) = metric switch
            {
                QualityMetric.Vmaf => ("見た目に近い画質を推定", "0～100／高いほど良好", "評価性能：主観画質に強い", "処理負荷：重い"),
                QualityMetric.Xpsnr => ("見え方を考慮した画素誤差", "dB／高いほど良好", "評価性能：視覚特性を考慮", "処理負荷：中程度"),
                QualityMetric.Ssim => ("明るさ・構造を比較", "1に近いほど類似", "評価性能：構造変化を反映", "処理負荷：軽い"),
                QualityMetric.Psnr => ("画素ごとの誤差を比較", "dB／高いほど良好", "評価性能：画素誤差を測定", "処理負荷：軽い"),
                _ => throw new ArgumentException("評価指標が不正です。")
            };
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap,
                Style = (Style)FindResource("UiSectionStyle"), Margin = new Thickness(0, 8, 0, 6) });
            content.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = performance, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0) });
            content.Children.Add(new TextBlock { Text = workload, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0) });
            var check = new CheckBox { Content = content, Margin = new Thickness(4),
                Foreground = (Brush)FindResource("TextBrush"), VerticalContentAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                MinHeight = UiTheme.EvaluationCardMinimumHeight,
                Template = CreateCardTemplate(QualityMetricName.Display(metric)) };
            AutomationProperties.SetName(check, QualityMetricName.Display(metric));
            AutomationProperties.SetHelpText(check, QualityMetricHelp.GetText(metric));
            check.Checked += (_, _) => RefreshSelection();
            check.Unchecked += (_, _) => RefreshSelection();
            metrics.Add(metric, check); cards.Children.Add(check);
        }
        selectionText.Style = (Style)FindResource("UiSmallTextStyle"); panel.Children.Add(selectionText);
        SetSelectedMetrics([QualityMetric.Ssim]);
    }

    public void SetSelectedMetrics(IEnumerable<QualityMetric> selectedMetrics)
    {
        var selected = selectedMetrics.ToHashSet();
        foreach (var pair in metrics) pair.Value.IsChecked = selected.Contains(pair.Key);
        RefreshSelection();
    }

    private void RefreshSelection() => selectionText.Text = SelectedMetrics.Length == 0
        ? "未選択：評価指標を1つ以上選択してください。"
        : "選択中：" + string.Join("・", SelectedMetrics.Select(QualityMetricName.Display));

    private ControlTemplate CreateCardTemplate(string title)
    {
        var border = new FrameworkElementFactory(typeof(Border)) { Name = "CardBorder" };
        border.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        border.SetValue(Border.BackgroundProperty, FindResource("PanelBrush"));
        border.SetValue(Border.BorderBrushProperty, FindResource("UiMutedBrush"));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.PaddingProperty, new Thickness(12));
        var body = new FrameworkElementFactory(typeof(StackPanel)); border.AppendChild(body);
        var heading = new FrameworkElementFactory(typeof(DockPanel)); body.AppendChild(heading);
        var box = new FrameworkElementFactory(typeof(Border)) { Name = "CheckBoxSquare" };
        box.SetValue(WidthProperty, 20d); box.SetValue(HeightProperty, 20d);
        box.SetValue(Border.BorderBrushProperty, FindResource("UiMutedBrush"));
        box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        box.SetValue(MarginProperty, new Thickness(0, 0, 10, 0));
        box.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var mark = new FrameworkElementFactory(typeof(TextBlock)) { Name = "CheckMark" };
        mark.SetValue(TextBlock.TextProperty, "✓");
        mark.SetValue(TextBlock.ForegroundProperty, FindResource("UiOnAccentBrush"));
        mark.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        mark.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        mark.SetValue(VisibilityProperty, Visibility.Hidden);
        box.AppendChild(mark); heading.AppendChild(box);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetValue(TextBlock.TextProperty, title);
        text.SetValue(TextBlock.StyleProperty, FindResource("UiSectionStyle")); heading.AppendChild(text);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content"); body.AppendChild(presenter);
        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = border };
        var active = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        active.Setters.Add(new Setter(Border.BorderBrushProperty, FindResource("UiEmphasisBrush"), "CardBorder"));
        active.Setters.Add(new Setter(Border.BorderBrushProperty, FindResource("UiEmphasisBrush"), "CheckBoxSquare"));
        active.Setters.Add(new Setter(Border.BackgroundProperty, FindResource("UiEmphasisBrush"), "CheckBoxSquare"));
        active.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "CheckMark"));
        template.Triggers.Add(active);
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, FindResource("UiWarningBrush"), "CardBorder"));
        template.Triggers.Add(focused);
        return template;
    }

    internal void VerifyMultipleSelection()
    {
        UpdateLayout();
        if (cards.Columns != 4 || cards.Children.Count != QualityMetricDisplayOrder.All.Length ||
            QualityMetricDisplayOrder.All.Where((metric, index) => !ReferenceEquals(cards.Children[index], metrics[metric])).Any())
            throw new InvalidOperationException("評価指標カードの並びまたは横一列表示が不正です。");
        if (metrics.Values.Max(check => check.ActualWidth) - metrics.Values.Min(check => check.ActualWidth) > 0.5 ||
            metrics.Values.Any(check => check.ActualWidth < cards.ActualWidth / 4 - 9))
            throw new InvalidOperationException("評価指標カードの横幅がそろっていません。");
        if (metrics.Values.Any(check => check.Content is not StackPanel content || content.Children.Count != 4 ||
            content.Children[2] is not TextBlock { Text: var performance } || !performance.StartsWith("評価性能：") ||
            content.Children[3] is not TextBlock { Text: var workload } || !workload.StartsWith("処理負荷：")))
            throw new InvalidOperationException("評価指標カードの性能・処理負荷の説明が不足しています。");
        void Toggle(QualityMetric metric) => ((IToggleProvider)new CheckBoxAutomationPeer(metrics[metric])
            .GetPattern(PatternInterface.Toggle)).Toggle();
        SetSelectedMetrics([QualityMetric.Ssim]);
        Toggle(QualityMetric.Vmaf);
        if (!SelectedMetrics.SequenceEqual([QualityMetric.Vmaf, QualityMetric.Ssim]))
            throw new InvalidOperationException("指標カードを複数選択できません。");
        Toggle(QualityMetric.Ssim); Toggle(QualityMetric.Psnr);
        if (!SelectedMetrics.SequenceEqual([QualityMetric.Vmaf, QualityMetric.Psnr]))
            throw new InvalidOperationException("1枚の切り替えが他の指標へ影響しています。");
        Toggle(QualityMetric.Vmaf); Toggle(QualityMetric.Psnr);
        if (SelectedMetrics.Length != 0) throw new InvalidOperationException("指標を解除できません。");
        SetSelectedMetrics([QualityMetric.Xpsnr, QualityMetric.Psnr]);
        if (!SelectedMetrics.SequenceEqual([QualityMetric.Xpsnr, QualityMetric.Psnr]))
            throw new InvalidOperationException("XPSNR・PSNRを選択できません。");
        SetSelectedMetrics([QualityMetric.Vmaf, QualityMetric.Ssim]);
    }
}
