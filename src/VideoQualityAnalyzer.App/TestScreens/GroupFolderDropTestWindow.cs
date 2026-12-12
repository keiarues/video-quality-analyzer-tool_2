using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace VideoQualityAnalyzer.App;

// グループ名へのフォルダドロップ判定を、本画面へ組み込む前に検証する。
internal sealed class GroupFolderDropTestWindow : Window
{
    public GroupFolderDropTestWindow(bool automatic)
    {
        Style = (Style)FindResource(typeof(Window));
        Title = "グループ名フォルダドロップテスト";
        Width = 440;
        Height = 180;
        var name = new ComboBox { IsEditable = true, Margin = new Thickness(16) };
        Content = name;
        if (!automatic) return;
        Loaded += (_, _) =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "グループ名ドロップ検証-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { folder });
                if (!GroupFolderDrop.TryGetName(data, out var groupName) ||
                    groupName != Path.GetFileName(folder))
                    throw new InvalidOperationException("フォルダ名の取得に失敗しました。");
                name.Text = groupName;
                if (name.Text != groupName ||
                    GroupFolderDrop.TryGetName(new DataObject(DataFormats.FileDrop, new[] { folder, folder }), out _) ||
                    GroupFolderDrop.TryGetName(new DataObject(DataFormats.FileDrop, new[] { Path.Combine(folder, "file.txt") }), out _))
                    throw new InvalidOperationException("グループ名へのドロップ判定が不正です。");
                Application.Current.Shutdown(0);
            }
            finally
            {
                Directory.Delete(folder);
            }
        };
    }
}
