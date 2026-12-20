using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using VideoQualityAnalyzer.Core;
using VideoQualityAnalyzer.Media;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private const string ProjectFilter = "動画評価プロジェクト (*.vqap)|*.vqap";
    private string? projectPath;
    private bool projectBusy;
    private bool skipProjectPrompt;
    private ProjectData? savedProject;
    private readonly Dictionary<(string, EvaluationSelection, QualityMetric), WeakReference<QualityResult>> savedResults = [];
    private Dictionary<string, string?> unresolvedPaths = [];

    private ProjectData CaptureProject() => new(referenceId,
        videos.OrderBy(v => v.RegistrationOrder).Select(v => new ProjectVideo(v.Descriptor, v.Group)
            { Missing = v.Missing, UnresolvedPath = unresolvedPaths.GetValueOrDefault(v.Descriptor.Id) }).ToArray(),
        evaluationResults.Snapshot(), evaluationResults.Selection, evaluationMetrics,
        VideoList.SelectedItems.Cast<VideoEntry>().Select(v => v.Descriptor.Id).ToArray(),
        ExistingPreview(previewLeftOverride, left.Video), ExistingPreview(previewRightOverride, right.Video), CurrentPosition(),
        activeSort, sortDescending, qualityGraphPanel?.SelectedMetric);

    private string? ExistingPreview(string? id, VideoDescriptor? current) =>
        videos.Any(v => v.Descriptor.Id == id) ? id : current?.Id;

    // 評価クリアや動画削除の後に保存済みフレーム列を保持し続けない。
    private void MarkProjectSaved(ProjectData data)
    {
        savedProject = data with { Results = [] };
        savedResults.Clear();
        foreach (var row in data.Results)
            savedResults[(row.VideoId, row.Result.Selection, row.Result.Metric)] = new(row.Result);
    }

    private bool ProjectChanged()
    {
        if (savedProject is null) return videos.Count != 0;
        var current = CaptureProject();
        return current.ReferenceId != savedProject.ReferenceId || current.Selection != savedProject.Selection ||
            current.Sort != savedProject.Sort || current.Descending != savedProject.Descending ||
            !current.Metrics.SequenceEqual(savedProject.Metrics) || !current.Videos.SequenceEqual(savedProject.Videos) ||
            current.Results.Length != savedResults.Count || current.Results.Any(row =>
                !savedResults.TryGetValue((row.VideoId, row.Result.Selection, row.Result.Metric), out var saved) ||
                !saved.TryGetTarget(out var result) || !ReferenceEquals(result, row.Result));
    }

    private bool ProjectAvailable()
    {
        if (!projectBusy && evaluationCancellation is null && pendingVideoLoads == 0) return true;
        SetWindowStatus("動画の登録・評価・ファイル処理の終了をお待ちください。");
        return false;
    }

    private async Task<bool> ConfirmProjectAsync()
    {
        if (!ProjectChanged()) return true;
        var answer = MessageBox.Show(this, "現在のプロジェクトの変更を保存しますか？\n「いいえ」で保存せずに続行します。",
            "プロジェクトの保存", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer == MessageBoxResult.No || answer == MessageBoxResult.Yes && await SaveProjectAsync(false);
    }

    private async void SaveProject_Click(object sender, RoutedEventArgs e) => await SaveProjectAsync(false);
    private async void SaveProjectAs_Click(object sender, RoutedEventArgs e) => await SaveProjectAsync(true);

    private async Task<bool> SaveProjectAsync(bool saveAs)
    {
        if (!ProjectAvailable()) return false;
        var path = projectPath;
        if (saveAs || path is null)
        {
            var dialog = new SaveFileDialog { Filter = ProjectFilter, DefaultExt = ".vqap",
                Title = "プロジェクトを保存（動画本体を含まず、フルパスを記録します）",
                FileName = Path.GetFileName(path) ?? ProjectFile.DefaultFileName(
                    videos.FirstOrDefault(v => v.Descriptor.Id == referenceId)?.Descriptor.Path) };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }
        if (!path.EndsWith(".vqap", StringComparison.OrdinalIgnoreCase))
        { SetWindowStatus("拡張子は .vqap を指定してください。"); return false; }
        return await ProcessProjectAsync(path, save: true);
    }

    private async void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        if (!ProjectAvailable()) return;
        var dialog = new OpenFileDialog { Filter = ProjectFilter };
        if (dialog.ShowDialog(this) == true) await RequestOpenProjectAsync(dialog.FileName);
    }

    private async Task RequestOpenProjectAsync(string path)
    {
        if (!closing && ProjectAvailable() && await ConfirmProjectAsync() && !closing)
            await OpenProjectAsync(path);
    }

    private Task<bool> OpenProjectAsync(string path) => ProcessProjectAsync(path, save: false);

    private async Task<bool> ProcessProjectAsync(string path, bool save)
    {
        if (!ProjectAvailable()) return false;
        projectBusy = true;
        IsEnabled = false;
        try
        {
            SetWindowStatus(save ? "プロジェクトを保存中…" : "プロジェクトを読み込み中…");
            ProjectData snapshot;
            if (save)
            {
                snapshot = CaptureProject();
                await Task.Run(() => ProjectFile.Save(path, snapshot));
            }
            else
            {
                RestoreProject(await Task.Run(() => ProjectFile.Load(path)));
                snapshot = CaptureProject();
            }
            projectPath = path;
            MarkProjectSaved(snapshot);
            var count = videos.Count(v => v.Missing);
            SetWindowStatus($"{Path.GetFileName(path)} を{(save ? "保存" : "読み込み")}ました。" +
                (count > 0 ? $" 動画ファイルなし：{count}件" : ""));
            return true;
        }
        catch (Exception error)
        {
            if (Environment.GetCommandLineArgs().Contains("--verify-main-project")) throw;
            MessageBox.Show(this, error.Message, save ? "プロジェクトの保存に失敗しました" : "プロジェクトを開けません",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally { IsEnabled = true; projectBusy = false; }
    }

    private void RestoreProject(ProjectData data)
    {
        PausePlayback();
        libraryLoads.CancelPending();
        unresolvedPaths = data.Videos.Where(v => v.Missing).ToDictionary(v => v.Video.Id, v => v.UnresolvedPath);
        seekTimer.Stop();
        ++sliderSeekGeneration;
        pendingSeekPosition = null;
        seekSliderDragging = seekSliderPointerActive = false;
        comparisonActive = false;
        SetSlot(left, null);
        SetSlot(right, null);
        UpdateEmbeddedComparison(null, null, data.Position, false);
        EvaluatedOnlyCheck.IsChecked = false;
        referenceId = data.ReferenceId;
        previousRightId = null;
        previewLeftOverride = data.LeftId;
        previewRightOverride = data.RightId;
        activeSort = data.Sort;
        sortDescending = data.Descending;
        foreach (var column in VideoList.Columns)
            column.SortDirection = column.SortMemberPath != activeSort.ToString() ? null :
                sortDescending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending;
        evaluationMetrics = data.Metrics;
        evaluationResults.Restore(data);
        WithSelectionSuppressed(() =>
        {
            videos.Clear();
            foreach (var item in data.Videos)
                videos.Add(new VideoEntry(item.Video) { IsReference = item.Video.Id == referenceId, Group = item.Group, Missing = item.Missing });
            RefreshLibraryLists();
            foreach (var entry in videos.Where(v => !v.IsReference && data.SelectedIds.Contains(v.Descriptor.Id)))
                VideoList.SelectedItems.Add(entry);
        });
        RefreshQualityValues();
        RefreshVideoOrder();
        if (data.GraphMetric is { } metric) qualityGraphPanel?.SelectMetric(metric);
        FitFileListColumnsToContents();
    }

    private void ProjectProfiles_Opened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender) return;
        ProjectProfiles.Items.Clear();
        foreach (var selection in evaluationResults.Snapshot().Select(r => r.Result.Selection).Distinct())
        {
            var item = new MenuItem { Header = selection.Description, IsChecked = selection == evaluationResults.Selection,
                IsEnabled = evaluationCancellation is null };
            item.Click += (_, _) => ApplyEvaluationSelection(selection);
            ProjectProfiles.Items.Add(item);
        }
        if (ProjectProfiles.Items.Count == 0)
            ProjectProfiles.Items.Add(new MenuItem { Header = "評価結果がありません", IsEnabled = false });
    }
}
