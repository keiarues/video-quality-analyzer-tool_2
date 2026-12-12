using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public sealed partial class QualityGraphPanel
{
    private void AttachPlaybackVisuals()
    {
        playbackCanvas.Children.Add(playhead);
        playbackCanvas.Children.Add(leftPlaybackStatus);
        playbackCanvas.Children.Add(rightPlaybackStatus);
        playbackCanvas.Children.Add(playbackTimeLabel);
    }

    private void SelectVideo(string id)
    {
        selectedIds.Clear();
        selectedIds.Add(id);
        hasExplicitFrameSelection = true;
        selectVideoRequested?.Invoke(id);
        Draw();
    }

    private void Draw()
    {
        displayedVideoIds.Clear();
        FrameRawOverlayCount = 0;
        videoColors.Clear();
        timeline.Children.Clear();
        playbackOverlay.Children.Clear();
        averages.Children.Clear();
        legend.Children.Clear();
        if (metric.SelectedItem is not TabItem { Tag: QualityMetric selected }) return;
        var available = (allVideos ?? videos).Where(video =>
            playbackResults.TryGetValue((video.Id, selected), out var result) && double.IsFinite(result.Average)).ToArray();
        if (available.Length == 0)
        {
            var durations = new[] { playbackLeft, playbackRight }.OfType<VideoDescriptor>()
                .Where(video => video.Duration > TimeSpan.Zero).Select(video => video.Duration.TotalSeconds).ToArray();
            maximumTime = evaluationVideo?.Duration.TotalSeconds ?? (durations.Length > 0 ? durations.Min() : 0);
            if (maximumTime > 0) DrawAxes(timeline, PlotArea(timeline), maximumTime, 0, 1, "秒", selected);
            AttachPlaybackVisuals();
            UpdatePlayhead();
            legendController.Place();
            return;
        }
        // フレーム値とファイル全体値は変動幅が異なるため、表示対象ごとに軸を求める。
        var frameVideos = available.Where(video => showAllFrameGraphs || selectedIds.Contains(video.Id)).ToArray();
        var (min, max) = QualityGraphScale.VerticalRange(frameVideos.SelectMany(video =>
            playbackResults[(video.Id, selected)].Frames.Select(frame => frame.Value)));
        var (fileMin, fileMax) = QualityGraphScale.VerticalRange(available.Select(video => playbackResults[(video.Id, selected)].Average));
        maximumTime = available.Max(video => playbackResults[(video.Id, selected)].Frames.Max(frame => frame.Number) /
            playbackResults[(video.Id, selected)].FrameRateFor(video));
        if (available.Any(video => playbackResults[(video.Id, selected)].Selection.IsPartial))
            maximumTime = available.Max(video => video.Duration.TotalSeconds);
        if (evaluationVideo is not null) maximumTime = evaluationVideo.Duration.TotalSeconds;
        var rates = available.Select(Bitrate).ToArray();
        var maxRate = Math.Max(1, rates.Max());
        var timeArea = PlotArea(timeline);
        var fileArea = PlotArea(averages);
        DrawAxes(timeline, timeArea, maximumTime, min, max, "秒", selected);
        DrawAxes(averages, fileArea, maxRate, fileMin, fileMax, "kbps", selected);
        var previousPoints = new Dictionary<FileGraphGroup, Point>();
        var groupEnds = new Dictionary<string, (Point First, Point Last)>();
        var groupOrder = new List<string>();
        var filePoints = new List<Point>();
        var filePointRadii = new List<double>();
        var selectedFilePoints = new List<bool>();
        var valueLabels = new List<(TextBlock Label, Point Anchor)>();
        for (var index = 0; index < available.Length; index++)
        {
            var video = available[index];
            var result = playbackResults[(video.Id, selected)];
            var color = colors[index % colors.Length];
            videoColors[video.Id] = color;
            var isSelected = selectedIds.Contains(video.Id);
            var showFrame = isSelected || showAllFrameGraphs;
            if (showFrame)
            {
                var frameRate = result.FrameRateFor(video);
                if (showFrameAverage)
                {
                    if (isSelected && hasExplicitFrameSelection)
                    {
                        DrawFrameSeries(result.Frames, frameRate, color, 1, 0.18, video.Name,
                            timeArea, min, max);
                        FrameRawOverlayCount++;
                    }
                    DrawFrameSeries(FrameGraphSmoothing.Average(result.Frames, frameRate), frameRate, color,
                        isSelected ? 2.5 : 2, isSelected ? 1 : 0.28, video.Name, timeArea, min, max);
                }
                else DrawFrameSeries(result.Frames, frameRate, color, 1, isSelected ? 1 : 0.28,
                    video.Name, timeArea, min, max);
                displayedVideoIds.Add(video.Id);
            }
            var emphasizePoint = hasExplicitFrameSelection && isSelected;
            var diameter = emphasizePoint ? FileGraphPointStyle.SelectedDiameter : FileGraphPointStyle.NormalDiameter;
            var point = new Ellipse { Width = diameter, Height = diameter, Fill = color,
                Stroke = emphasizePoint ? palette.Selection : null,
                StrokeThickness = emphasizePoint ? FileGraphPointStyle.SelectedStrokeThickness : 0,
                Tag = video.Id, ToolTip = $"{video.Name}: {result.Average:F4} / {rates[index]:N0} kbps\n{result.Selection.Description}" +
                    (result.Selection.IsPartial ? "（評価対象のみの集計）" : ""), Cursor = System.Windows.Input.Cursors.Hand };
            var center = new Point(fileArea.Left + rates[index] / maxRate * fileArea.Width,
                fileArea.Top + (fileMax - result.Average) / (fileMax - fileMin) * fileArea.Height);
            Canvas.SetLeft(point, center.X - diameter / 2);
            Canvas.SetTop(point, center.Y - diameter / 2);
            filePoints.Add(center);
            filePointRadii.Add(diameter / 2);
            selectedFilePoints.Add(emphasizePoint);
            point.MouseLeftButtonDown += (_, e) => { SelectVideo(video.Id); e.Handled = true; };
            var group = FileGraphGroup.From(groups is not null && groups.TryGetValue(video.Id, out var assignedGroup)
                ? assignedGroup : null);
            if (previousPoints.TryGetValue(group, out var previous))
                averages.Children.Add(new Line { X1 = previous.X, Y1 = previous.Y,
                    X2 = center.X, Y2 = center.Y, Stroke = palette.Connection, StrokeThickness = 1,
                    IsHitTestVisible = false, Tag = group.HasName ? null : "未設定グループ接続" });
            previousPoints[group] = center;
            if (group.HasName)
            {
                if (groupEnds.TryGetValue(group.Name, out var ends)) groupEnds[group.Name] = (ends.First, center);
                else { groupOrder.Add(group.Name); groupEnds[group.Name] = (center, center); }
            }
            averages.Children.Add(point);
            var label = new TextBlock { Text = FileGraphText.PointValue(result.Average, rates[index]),
                FontSize = UiTheme.Small, Foreground = palette.Text, Background = palette.Plot,
                FontWeight = emphasizePoint ? FontWeights.Bold : FontWeights.Normal,
                MaxWidth = Math.Max(1, fileArea.Width - 4), TextTrimming = TextTrimming.CharacterEllipsis,
                IsHitTestVisible = false, Tag = "点の評価値" };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            valueLabels.Add((label, center));
            var legendItem = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 2, 10, 2),
                ToolTip = $"{video.Name} / {result.Average:F4} / {rates[index]:N0} kbps" };
            legendItem.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = color, Margin = new Thickness(0, 0, 5, 0) });
            legendItem.Children.Add(new TextBlock { Text = video.Name, FontSize = UiTheme.Small,
                Foreground = palette.Text, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis });
            legendItem.Children.Add(new TextBlock { Text = $"  {result.Average:F4} / {rates[index]:N0} kbps",
                FontSize = UiTheme.Small, Foreground = palette.Text });
            legendItem.Background = Brushes.Transparent;
            legendItem.Cursor = System.Windows.Input.Cursors.Hand;
            legendItem.MouseLeftButtonDown += (_, e) => { SelectVideo(video.Id); e.Handled = true; };
            legend.Children.Add(legendItem);
        }
        var groupLabels = new List<(TextBlock Label, Point Anchor)>();
        foreach (var group in groupOrder)
        {
            var ends = groupEnds[group];
            foreach (var anchor in ends.First == ends.Last ? new[] { ends.First } : new[] { ends.First, ends.Last })
            {
                var label = new TextBlock { Text = group, FontSize = UiTheme.Small, FontWeight = FontWeights.SemiBold,
                    Foreground = palette.Text, Background = palette.Plot, MaxWidth = Math.Max(1, fileArea.Width - 4),
                    TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false, Tag = "グループ名" };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                groupLabels.Add((label, anchor));
            }
        }
        var layout = FileGraphLabelLayout.Arrange(fileArea, filePoints,
            groupLabels.Select(item => new FileGraphLabel(item.Anchor, item.Label.DesiredSize)).ToArray(),
            valueLabels.Select(item => new FileGraphLabel(item.Anchor, item.Label.DesiredSize)).ToArray(),
            filePointRadii, selectedFilePoints);
        for (var index = 0; index < valueLabels.Count; index++)
        {
            if (layout.Values[index].IsEmpty) continue;
            Canvas.SetLeft(valueLabels[index].Label, layout.Values[index].Left);
            Canvas.SetTop(valueLabels[index].Label, layout.Values[index].Top);
            averages.Children.Add(valueLabels[index].Label);
        }
        for (var index = 0; index < groupLabels.Count; index++)
        {
            Canvas.SetLeft(groupLabels[index].Label, layout.GroupNames[index].Left);
            Canvas.SetTop(groupLabels[index].Label, layout.GroupNames[index].Top);
            averages.Children.Add(groupLabels[index].Label);
        }
        legendController.Place();
        AttachPlaybackVisuals();
        UpdatePlayhead();
    }

    private void DrawFrameSeries(IReadOnlyList<QualityFrame> frames, double frameRate, Brush color,
        double thickness, double opacity, string name, Rect area, double minimum, double maximum)
    {
        if (frameRate <= 0) return;
        Polyline? line = null;
        long? previousNumber = null;
        foreach (var frame in frames)
        {
            if (!double.IsFinite(frame.Value)) { line = null; previousNumber = null; continue; }
            if (line is null || previousNumber is { } previous && frame.Number != previous + 1)
            {
                line = new Polyline { Stroke = color, StrokeThickness = thickness, Opacity = opacity,
                    ToolTip = name };
                timeline.Children.Add(line);
            }
            line.Points.Add(new Point(area.Left + frame.Number / frameRate / Math.Max(0.001, maximumTime) * area.Width,
                area.Top + (maximum - frame.Value) / (maximum - minimum) * area.Height));
            previousNumber = frame.Number;
        }
    }
}
