// Fenêtre « Paramètres » (même carte M3 que ConfirmDialog) : dossier d'ouverture et fichiers cachés. Chaque choix est enregistré
// aussitôt dans settings.json ; « fichiers cachés » est appliqué immédiatement via le rappel.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PanneauxGlass;

namespace WinlestiaFiles;

internal static class SettingsDialog
{
    // Dossier connu à enregistrer pour une valeur de startFolder ("" = Ce PC).
    internal static string Known(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    internal static void Show(Window owner, Action<bool> applyHidden)
    {
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = false,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = M3.Body
        };
        var options = new List<(string Label, string Path, Button Btn)>();
        var customBtn = UI.Flat(L.T("set.custom"), 36, new CornerRadius(M3.Small));
        void Paint()
        {
            string? cur = FilesSettings.Data.StartFolder;
            bool any = false;
            foreach (var (_, path, btn) in options)
            {
                bool on = path.Length == 0 ? string.IsNullOrWhiteSpace(cur)
                    : string.Equals((cur ?? "").TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                any |= on;
                Mark(btn, on);
            }
            Mark(customBtn, !any);
            customBtn.Content = !any && !string.IsNullOrWhiteSpace(cur) ? cur : L.T("set.custom");
            customBtn.MaxWidth = 380;
        }
        static void Mark(Button b, bool on)
        {
            b.Background = on ? UI.T(M3Role.PrimaryContainer) : System.Windows.Media.Brushes.Transparent;
            b.Foreground = on ? UI.T(M3Role.OnPrimaryContainer) : UI.White;
        }
        var choices = new StackPanel { Margin = new Thickness(0, M3.Sp2, 0, M3.Sp4) };
        void AddOption(string label, string path)
        {
            var b = UI.Flat(label, 36, new CornerRadius(M3.Small));
            b.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Click += (_, _) => { FilesSettings.SaveStartFolder(path); Paint(); };
            options.Add((label, path, b));
            choices.Children.Add(b);
        }
        AddOption(L.T("thispc"), "");
        AddOption(Places.HomeLabel, Places.Home);
        AddOption(L.T("sb.desktop"), Known(Environment.SpecialFolder.DesktopDirectory));
        AddOption(L.T("sb.documents"), Known(Environment.SpecialFolder.MyDocuments));
        string dl = Sidebar.DownloadsPath();
        if (dl.Length > 0)
            AddOption(L.T("sb.downloads"), dl);
        customBtn.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        customBtn.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = L.T("set.custom.title") };
            if (d.ShowDialog(win) == true && !string.IsNullOrEmpty(d.FolderName))
            {
                FilesSettings.SaveStartFolder(d.FolderName);
                Paint();
            }
        };
        choices.Children.Add(customBtn);

        var toggles = new StackPanel();
        void AddToggle(string label, Func<bool> get, Action<bool> set)
        {
            var b = UI.Flat("", 36, new CornerRadius(M3.Small));
            b.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            void Show()
            {
                b.Content = (get() ? "\u2611  " : "\u2610  ") + label;
                Mark(b, get());
            }
            b.Click += (_, _) => { set(!get()); Show(); };
            Show();
            toggles.Children.Add(b);
        }
        AddToggle(Words.Of("Reopen the last tabs at startup", "Rouvrir les derniers onglets au démarrage",
            "Reabrir las últimas pestañas al iniciar", "Открывать последние вкладки при запуске"),
            () => FilesSettings.Data.ReopenTabs, on => FilesSettings.Update(s => s.ReopenTabs = on));
        AddToggle(Words.Of("Open items with a single click", "Ouvrir d'un simple clic", "Abrir con un solo clic",
            "Открывать одним щелчком"),
            () => FilesSettings.Data.SingleClick, on => FilesSettings.Update(s => s.SingleClick = on));
        AddToggle(L.T("set.hidden"), () => FolderTab.ShowHidden, applyHidden);
        AddToggle(Words.Of("Show protected system files", "Afficher les fichiers protégés du système",
            "Mostrar archivos protegidos del sistema", "Показывать защищённые системные файлы"),
            () => FilesSettings.Data.ShowSystem, MainWindow.SetShowSystem);
        AddToggle(Words.Of("Show the status bar", "Afficher la barre d'état", "Mostrar la barra de estado", "Показывать строку состояния"),
            () => !FilesSettings.Data.HideStatus, MainWindow.SetStatusBar);
        Paint();

        var close = UI.Flat(L.T("set.close"), 36, new CornerRadius(M3.Small), UI.T(M3Role.SecondaryContainer));
        close.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        close.Margin = new Thickness(0, M3.Sp4, 0, 0);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => win.Close();

        var stack = new StackPanel();
        stack.Children.Add(UI.Text(L.T("cx.settings"), M3.FontTitle, UI.White, true));
        var openLabel = UI.Text(L.T("set.open"), M3.FontSmall, UI.Label);
        openLabel.Margin = new Thickness(0, M3.Sp3, 0, 0);
        stack.Children.Add(openLabel);
        stack.Children.Add(choices);
        stack.Children.Add(toggles);
        stack.Children.Add(close);
        win.Content = new Border
        {
            Background = UI.T(M3Role.SurfaceHigh),
            CornerRadius = new CornerRadius(M3.Normal),
            BorderBrush = UI.Hairline,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(M3.Sp5),
            MinWidth = 340,
            MaxWidth = 460,
            Margin = new Thickness(12),
            Child = stack
        };
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        win.ShowDialog();
    }
}
