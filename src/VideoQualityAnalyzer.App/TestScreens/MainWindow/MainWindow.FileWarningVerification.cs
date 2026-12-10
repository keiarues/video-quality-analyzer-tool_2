using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

public partial class MainWindow
{
    private void VerifyMainFileWarnings()
    {
        try
        {
            static VideoEntry Entry(string name, int width, int height, double fps) =>
                new(new VideoDescriptor(name, name, width, height, "ffv1", fps, fps,
                    TimeSpan.FromSeconds(3), false, null, 1));
            var reference = Entry("基準", 1920, 1080, 24);
            var same = Entry("一致", 1920, 1080, 24);
            var fps = Entry("fps", 1920, 1080, 30000d / 1001d);
            var resolution = Entry("解像度", 1280, 720, 24);
            var both = Entry("両方", 1280, 720, 30000d / 1001d);
            foreach (var entry in new[] { reference, same, fps, resolution, both }) videos.Add(entry);
            referenceId = reference.Descriptor.Id;
            RefreshLibraryLists();
            UpdateLayout();
            if (ReferenceList.Items.Count != 1 || VideoList.Items.Count != 4 ||
                ReferenceList.Items[0] != reference || VideoList.Items.Contains(reference) ||
                same.HasWarning || !fps.HasFrameRateWarning || fps.HasResolutionWarning ||
                !resolution.HasResolutionWarning || resolution.HasFrameRateWarning ||
                !both.HasFrameRateWarning || !both.HasResolutionWarning)
                throw new InvalidOperationException("主画面の警告判定または一覧の分離が不正です。");
            if (!ReferenceEquals(VideoList.RowStyle, FindResource("UiFileWarningRowStyle")) ||
                !ReferenceEquals(VideoList.CellStyle, FindResource("UiFileWarningCellStyle")) ||
                !ReferenceEquals(VideoList.Columns.Single(column => column.SortMemberPath == "Resolution").CellStyle,
                    FindResource("UiFileResolutionCellStyle")) ||
                !ReferenceEquals(VideoList.Columns.Single(column => column.SortMemberPath == "FrameRate").CellStyle,
                    FindResource("UiFileFrameRateCellStyle")))
                throw new InvalidOperationException("比較動画一覧へ警告スタイルが適用されていません。");
            VideoList.SelectedItem = both;
            UpdateLayout();
            var row = VideoList.ItemContainerGenerator.ContainerFromItem(both) as DataGridRow
                ?? throw new InvalidOperationException("警告行が生成されません。");
            if (row.Background is not SolidColorBrush brush ||
                brush.Color != ((SolidColorBrush)FindResource("UiFileWarningRowBrush")).Color ||
                row.BorderThickness.Left != 2)
                throw new InvalidOperationException("選択中の警告行の色が不正です。");
            referenceId = fps.Descriptor.Id;
            RefreshLibraryLists();
            UpdateLayout();
            if (ReferenceList.Items[0] != fps || VideoList.Items.Contains(fps) ||
                fps.HasWarning || !reference.HasFrameRateWarning || !same.HasFrameRateWarning ||
                !resolution.HasWarning || both.HasFrameRateWarning || !both.HasResolutionWarning)
                throw new InvalidOperationException("基準変更後に警告が更新されません。");
            Console.WriteLine("主画面: fps・解像度の警告色、選択行、基準変更後の再判定が合格");
            Application.Current.Shutdown(0);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Application.Current.Shutdown(1);
        }
    }
}
