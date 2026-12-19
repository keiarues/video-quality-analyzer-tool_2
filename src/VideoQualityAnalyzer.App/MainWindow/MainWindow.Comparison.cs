using System.Windows;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.GpuPreview;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private ComparisonPanel? comparisonPanel;
    private bool comparisonActive;
    private Task comparisonChangeTask = Task.CompletedTask;
    private string? comparisonLeftId;
    private string? comparisonRightId;
    private long comparisonGeneration;

    private static bool CanCompare(VideoDescriptor? left, VideoDescriptor? right) =>
        ComparisonAvailability.UnavailableMessage(left, right) is null;

    private void UpdateEmbeddedComparison(VideoDescriptor? leftVideo, VideoDescriptor? rightVideo, TimeSpan position, bool resume)
    {
        var unavailableMessage = ComparisonAvailability.UnavailableMessage(leftVideo, rightVideo);
        WipeUnavailableText.Text = HeatmapUnavailableText.Text = unavailableMessage ?? "";
        PreviewZoomControls.Visibility = Visibility.Visible;
        var wasComparisonVisible = ComparisonHost.Visibility == Visibility.Visible;
        InitialPreviewTabs.Visibility = comparisonActive || previewCollapsed ? Visibility.Collapsed : Visibility.Visible;
        ComparisonHost.Visibility = comparisonActive && !previewCollapsed ? Visibility.Visible : Visibility.Collapsed;
        LegacyPreviewGrid.Visibility = comparisonActive ? Visibility.Collapsed : Visibility.Visible;
        if (!comparisonActive)
        {
            ++comparisonGeneration;
            comparisonAudioPending = false;
            if (comparisonPanel is not null && wasComparisonVisible) InitialPreviewTabs.SelectedIndex = comparisonPanel.SelectedModeIndex;
            comparisonPanel?.Clear(position);
            comparisonLeftId = comparisonRightId = null;
            basePosition = position;
            if (resume) playbackClock.Restart(); else playbackClock.Reset();
            foreach (var slot in new[] { left, right })
                if (slot.Video is { } video && !slot.Av1.IsOpen) slot.Av1.Open(video, position, resume);
            return;
        }
        left.Av1.Close();
        right.Av1.Close();
        left.LastShownPosition = right.LastShownPosition = null;
        InitializePreviewZoomControls();
        comparisonPanel.SetVideoChoices(videos.Where(entry => !entry.Missing).Select(entry => entry.Descriptor.Path));
        if (!wasComparisonVisible) comparisonPanel.SelectMode(InitialPreviewTabs.SelectedIndex);
        if (comparisonLeftId == leftVideo!.Id && comparisonRightId == rightVideo!.Id) return;
        comparisonLeftId = leftVideo.Id;
        comparisonRightId = rightVideo!.Id;
        var generation = ++comparisonGeneration;
        comparisonChangeTask = ConfigureComparisonAsync(generation, leftVideo, rightVideo, position);
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(comparisonPanel))]
    private void InitializePreviewZoomControls()
    {
        if (comparisonPanel is null)
        {
            comparisonPanel = new ComparisonPanel(string.Empty, string.Empty, 0,
                videoPaths: videos.Select(entry => entry.Descriptor.Path), showBlur: false, embedded: true);
            comparisonPanel.AudioPosition = () => isPlaying && left.AudioReady && !comparisonAudioPending && LeftMedia.HasAudio
                ? LeftMedia.Position : null;
            comparisonPanel.EnableZoom(controls: PreviewZoomControls, buttonControls: PreviewZoomButtons);

            comparisonPanel.SourcesRequested += (leftPath, rightPath) =>
            {
                previewLeftOverride = videos.FirstOrDefault(entry => string.Equals(entry.Descriptor.Path, leftPath, StringComparison.OrdinalIgnoreCase))?.Descriptor.Id;
                previewRightOverride = videos.FirstOrDefault(entry => string.Equals(entry.Descriptor.Path, rightPath, StringComparison.OrdinalIgnoreCase))?.Descriptor.Id;
                UpdateSelection();
            };
            ComparisonHost.Content = comparisonPanel;
            comparisonPanel.SetPlaybackRanges(evaluatedPlaybackPlan?.Ranges);
            comparisonPanel.PlaybackSegmentStarting += target => { if (evaluatedPlaybackPlan is not null) PrepareComparisonAudio(target); };
            comparisonPanel.FrameShown += () => { ResumeComparisonAudio(); RequestPlaybackRefresh(); };
            comparisonPanel.PlaybackEnded += () =>
            {
                if (!comparisonActive) return;
                basePosition = comparisonPanel.Position;
                evaluatedPlaybackEnded = evaluatedPlaybackPlan is not null;
                comparisonAudioPending = false;
                isPlaying = false;
                playbackClock.Stop();
                if (left.AudioReady) LeftMedia.Pause();
                UpdateTimeDisplay();
            };
        }
    }

    private async Task ConfigureComparisonAsync(long generation, VideoDescriptor leftVideo, VideoDescriptor rightVideo, TimeSpan position)
    {
        try
        {
            if (isPlaying) PrepareComparisonAudio(position);
            await comparisonPanel!.SetSourcesAsync(leftVideo, rightVideo, position, false);
            if (!IsCurrentComparisonRequest(generation)) return;
            left.Ready = right.Ready = comparisonPanel.IsReady;
            if (isPlaying && comparisonPanel.IsReady) comparisonPanel.Play();
            UpdateTimeDisplay();
        }
        catch (Exception exception) { ReportComparisonFailure(generation, exception); }
    }

    private bool IsCurrentComparisonRequest(long generation) =>
        generation == comparisonGeneration && comparisonActive && !closing;

    private void ReportComparisonFailure(long generation, Exception exception)
    {
        if (IsCurrentComparisonRequest(generation))
            SetWindowStatus($"比較映像を準備できません: {exception.GetType().Name}");
    }
}
