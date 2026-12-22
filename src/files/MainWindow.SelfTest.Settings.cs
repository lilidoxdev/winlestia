#if WINLESTIA_SELFTEST
// WINLESTIA_FILES_SELFTEST=settings : persistance de showHidden (Ctrl+H) et de startFolder, repli sur Ce PC si le dossier a disparu.
// Exige WINLESTIA_FILES_DATA_DIR sous %TEMP%.
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    async Task SettingsTest()
    {
        string tmp = Path.GetFullPath(Path.GetTempPath());
        if (!Path.GetFullPath(FilesSettings.Dir).StartsWith(tmp, StringComparison.OrdinalIgnoreCase)
            || Environment.GetEnvironmentVariable("WINLESTIA_FILES_DATA_DIR") is not { Length: > 0 })
        {
            T("ABORT data dir is not a %TEMP% folder");
            Close();
            return;
        }
        T("START settings");
        void Press(Key k, ModifierKeys m = ModifierKeys.None) => HandleKey(k, m);
        Activate();
        await WaitLoaded();
        bool before = FolderTab.ShowHidden;
        Press(Key.H, ModifierKeys.Control);
        Check("(s1) Ctrl+H toggles ShowHidden", FolderTab.ShowHidden == !before);
        FilesSettings.Reload();
        Check("(s1) showHidden persisted and read back", FilesSettings.Data.ShowHidden == !before, SettingsText());
        Press(Key.H, ModifierKeys.Control);
        FilesSettings.Reload();
        Check("(s1) toggled back is persisted", FilesSettings.Data.ShowHidden == before);

        string dir = Path.Combine(Path.GetTempPath(), "WinlestiaFilesStart_" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        FilesSettings.SaveStartFolder(dir);
        FilesSettings.Reload();
        Check("(s2) startFolder persisted", string.Equals(FilesSettings.Data.StartFolder, dir, StringComparison.OrdinalIgnoreCase)
            && SettingsText().Contains("startFolder"), SettingsText());
        Check("(s2) StartPath = startFolder when it exists", FilesSettings.StartPath() == dir, FilesSettings.StartPath());
        Safe.Try(() => Directory.Delete(dir, true));
        Check("(s2) missing startFolder falls back to This PC", FilesSettings.StartPath() == ThisPc.Path, FilesSettings.StartPath());
        FilesSettings.SaveStartFolder(null);
        FilesSettings.Reload();
        Check("(s2) cleared startFolder = This PC", FilesSettings.StartPath() == ThisPc.Path && FilesSettings.Data.StartFolder == null);
        T($"DONE fails={testFails}");
        Close();
    }
}
#endif
