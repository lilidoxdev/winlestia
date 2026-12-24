// Actions de volet : inverser la sélection, cases à cocher, extensions, terminal. Logique pure dans PaneActions.cs.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // Largeur ajoutée en tête de ligne par la case (voir SelectBox dans Styles.cs).
    internal const double CheckWidth = 24;

    internal static bool OnCheckBox(object source)
    {
        for (var node = source as DependencyObject; node is Visual; node = VisualTreeHelper.GetParent(node))
            if (node is CheckBox)
                return true;
        return false;
    }

    static Thickness ToastMargin => new(0, 0, 0, (FilesSettings.Data.HideStatus ? 0 : Metrics.StatusHeight) + PanneauxGlass.M3.Sp2);

    void ApplyItemOptions()
    {
        FileItem.HideExtensions = FilesSettings.Data.HideExtensions;
        foreach (var pane in panes)
        {
            pane.ApplyCheckBoxes();
            pane.ShowStatus(!FilesSettings.Data.HideStatus);
        }
        if (toast != null)
            toast.Margin = ToastMargin;
    }

    internal void SetCheckBoxes(bool on)
    {
        FilesSettings.SaveCheckBoxes(on);
        foreach (var pane in panes)
            pane.ApplyCheckBoxes();
    }

    internal void SetHideExtensions(bool hide)
    {
        FilesSettings.SaveHideExtensions(hide);
        foreach (var pane in panes)
            pane.CancelRename();
        FileItem.HideExtensions = hide;
        foreach (var pane in panes)
            pane.List.Items.Refresh();   // les liaisons du nom sont OneTime : conteneurs régénérés, sélection conservée
    }

    internal void InvertSelection() => ActivePane.InvertSelection();

    internal void OpenTerminal(string folder)
    {
        if (RefuseVirtual() || Places.IsPage(folder) || ArchivePath.IsInside(folder) || !Directory.Exists(folder))
            return;
        try
        {
            Process.Start(PaneActions.Terminal(folder, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.SystemDirectory, File.Exists))?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            App.LogLine("MainWindow.OpenTerminal : " + ex.GetType().Name + ": " + ex.Message);
            Toast(L.T("terminal.failed"));
        }
    }
}
