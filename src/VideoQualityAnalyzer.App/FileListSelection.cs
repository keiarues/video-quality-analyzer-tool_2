using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VideoQualityAnalyzer.App;

internal static class FileListSelection
{
    public static void ClearOnEscape(object sender, KeyEventArgs e)
    {
        if (sender is not DataGrid grid || e.Key != Key.Escape) return;
        grid.UnselectAll();
        e.Handled = true;
    }

    public static void DeselectOnRepeatClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid || e.ChangedButton != MouseButton.Left ||
            Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(grid, source) is not DataGridRow { IsSelected: true } row) return;

        // Ctrl・Shiftによる選択はDataGridに任せ、通常クリックは対象の行だけ解除する。
        e.Handled = true;
        row.IsSelected = false;
    }
}
