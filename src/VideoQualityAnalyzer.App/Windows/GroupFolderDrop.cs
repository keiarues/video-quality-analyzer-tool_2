using System.IO;
using System.Windows;

namespace VideoQualityAnalyzer.App;

internal static class GroupFolderDrop
{
    public static bool TryGetName(IDataObject data, out string name)
    {
        name = "";
        if (!data.GetDataPresent(DataFormats.FileDrop) ||
            data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } paths ||
            !Directory.Exists(paths[0])) return false;
        name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths[0])));
        return name.Length > 0;
    }
}
