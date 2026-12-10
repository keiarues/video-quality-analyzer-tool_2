using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VideoQualityAnalyzer.Core;

namespace VideoQualityAnalyzer.App;

internal sealed class FileWarningColorsTestWindow : Window
{
    private readonly DataGrid list = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
        RowHeight = 26, ColumnHeaderHeight = 26, EnableRowVirtualization = false,
        SelectionUnit = DataGridSelectionUnit.FullRow, Height = 180
    };
    private readonly VideoEntry[] entries;
    private readonly VideoDescriptor reference;
    private readonly bool automatic;

    public FileWarningColorsTestWindow(bool automatic)
    {
        this.automatic = automatic;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "ファイル一覧の警告色検証";
        Width = 700;
        Height = 310;
        reference = Video("基準動画.mkv", 1920, 1080, 24);
        entries =
        [
            new(Video("一致する動画.mkv", 1920, 1080, 24)),
            new(Video("fpsが異なる動画.mkv", 1920, 1080, 30000d / 1001d)),
            new(Video("解像度が異なる動画.mkv", 1280, 720, 24)),
            new(Video("両方が異なる動画.mkv", 1280, 720, 30000d / 1001d))
        ];
        foreach (var entry in entries) entry.UpdateComparisonWarning(reference);
        list.RowStyle = (Style)FindResource("UiFileWarningRowStyle");
        list.CellStyle = (Style)FindResource("UiFileWarningCellStyle");
        list.Background = (Brush)FindResource("UiListBackgroundBrush");
        list.Columns.Add(new DataGridTextColumn { Header = "ファイル名", Binding = new System.Windows.Data.Binding(nameof(VideoEntry.DisplayName)), Width = 310 });
        list.Columns.Add(new DataGridTextColumn { Header = "解像度", Binding = new System.Windows.Data.Binding(nameof(VideoEntry.Resolution)),
            Width = 150, CellStyle = (Style)FindResource("UiFileResolutionCellStyle") });
        list.Columns.Add(new DataGridTextColumn { Header = "fps", Binding = new System.Windows.Data.Binding(nameof(VideoEntry.FrameRateText)),
            Width = 120, CellStyle = (Style)FindResource("UiFileFrameRateCellStyle") });
        var root = new StackPanel { Margin = new Thickness(8) };
        root.Children.Add(new TextBlock { Text = "基準: 1920×1080 / 24 fps。行の色と異なる値のセルを確認します。", Margin = new Thickness(0, 0, 0, 8) });
        root.Children.Add(list);
        Content = root;
        list.ItemsSource = entries;
        Loaded += (_, _) =>
        {
            if (!this.automatic) return;
            Dispatcher.BeginInvoke(new Action(Verify), System.Windows.Threading.DispatcherPriority.ContextIdle);
        };
    }

    private static VideoDescriptor Video(string name, int width, int height, double fps) =>
        new(name, name, width, height, "ffv1", fps, fps, TimeSpan.FromSeconds(3), false, null, 1);

    private void Verify()
    {
        try
        {
            list.UpdateLayout();
            var rowColor = ((SolidColorBrush)FindResource("UiFileWarningRowBrush")).Color;
            var cellColor = ((SolidColorBrush)FindResource("UiFileWarningCellBrush")).Color;
            var mode = rowColor == Color.FromRgb(0xFF, 0xE2, 0xAC) ? "light" :
                rowColor == Color.FromRgb(0x50, 0x3B, 0x22) ? "dark" : throw new InvalidDataException("警告行の色が選定値と異なります。");
            if (cellColor != (mode == "light" ? Color.FromRgb(0xF5, 0xB6, 0x5D) : Color.FromRgb(0x80, 0x52, 0x1D)))
                throw new InvalidDataException("警告セルの色が選定値と異なります。");
            if (entries[0].HasWarning || !entries[1].HasFrameRateWarning || entries[1].HasResolutionWarning ||
                !entries[2].HasResolutionWarning || entries[2].HasFrameRateWarning ||
                !entries[3].HasFrameRateWarning || !entries[3].HasResolutionWarning)
                throw new InvalidDataException("不一致の判定が不正です。");
            for (var index = 1; index < entries.Length; index++)
            {
                if (Row(entries[index]).Background is not SolidColorBrush brush || brush.Color != rowColor)
                    throw new InvalidDataException($"{index}行の警告色が不正です。");
            }
            CheckCells(entries[1], rowColor, cellColor, resolutionWarning: false, frameRateWarning: true);
            CheckCells(entries[2], rowColor, cellColor, resolutionWarning: true, frameRateWarning: false);
            list.SelectedItem = entries[3];
            list.UpdateLayout();
            if (Row(entries[3]).Background is not SolidColorBrush selected || selected.Color != rowColor ||
                Row(entries[3]).BorderThickness.Left != 2)
                throw new InvalidDataException("選択中の警告行が不正です。");
            CheckCells(entries[3], rowColor, cellColor, resolutionWarning: true, frameRateWarning: true);
            foreach (var entry in entries) entry.UpdateComparisonWarning(entries[1].Descriptor);
            list.UpdateLayout();
            if (entries[1].HasWarning || !entries[0].HasFrameRateWarning || !entries[2].HasWarning ||
                entries[3].HasFrameRateWarning || !entries[3].HasResolutionWarning)
                throw new InvalidDataException("基準動画変更時の再判定が不正です。");
            var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../measurement-results/file-warning-colors"));
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, mode + ".json"), JsonSerializer.Serialize(new
            {
                Mode = mode, RowColor = rowColor.ToString(), CellColor = cellColor.ToString(),
                CheckedCases = 4, SelectedWarningVisible = true, ReferenceChangeUpdated = true
            }, new JsonSerializerOptions { WriteIndented = true }));
            Application.Current.Shutdown(0);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Application.Current.Shutdown(1);
        }
    }

    private void CheckCells(VideoEntry entry, Color rowColor, Color cellColor, bool resolutionWarning, bool frameRateWarning)
    {
        var resolution = Cell(entry, 1).Background as SolidColorBrush;
        var frameRate = Cell(entry, 2).Background as SolidColorBrush;
        if (resolutionWarning && resolution?.Color != cellColor || frameRateWarning && frameRate?.Color != cellColor)
            throw new InvalidDataException("不一致セルの強い警告色が不正です。");
        if (!resolutionWarning && resolution?.Color == cellColor || !frameRateWarning && frameRate?.Color == cellColor)
            throw new InvalidDataException("一致セルに強い警告色が適用されました。");
        if (entry == list.SelectedItem && Cell(entry, 0).Background is SolidColorBrush selectedCell && selectedCell.Color != rowColor)
            throw new InvalidDataException("選択行の通常セルが警告色ではありません。");
    }

    private DataGridRow Row(VideoEntry entry) =>
        (DataGridRow)(list.ItemContainerGenerator.ContainerFromItem(entry) ?? throw new InvalidDataException("行が生成されません。"));

    private DataGridCell Cell(VideoEntry entry, int column)
    {
        var current = list.Columns[column].GetCellContent(entry) as DependencyObject;
        while (current is not null && current is not DataGridCell) current = VisualTreeHelper.GetParent(current);
        return current as DataGridCell ?? throw new InvalidDataException("セルが生成されません。");
    }
}
