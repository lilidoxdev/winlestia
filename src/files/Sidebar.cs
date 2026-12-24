// Carte latérale : « Accès rapide » (dossiers connus) et « Lecteurs » (lecteurs). Les deux listes sont lues sur un thread du pool
// (DriveInfo.IsReady peut bloquer sur un lecteur en veille ou réseau). L'emplacement actif est une pastille secondaryContainer.
// Les entrées d'accès rapide sont la liste épinglée de l'utilisateur (QuickAccess / settings.json) : réordonner, renommer,
// désépingler, état de cible cassée. La liste "Lecteurs" est inchangée.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PanneauxGlass;

namespace WinlestiaFiles;


internal sealed partial class Sidebar
{
    // Fusionne les rafales de messages d'arrivée de lecteur en une seule vérification.
    const int RecheckDebounceMs = 500;
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags,
        IntPtr token,
        out IntPtr path);
    [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr pointer);
    static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    // Points de code Material Symbols / Segoe Fluent : dossier, fichier, avertissement.
    const string FolderMat = "\uE2C7", FolderFluent = "\uE8B7", FileMat = "\uE873", FileFluent = "\uE8A5", WarnMat = "\uE002",
        WarnFluent = "\uE7BA";

    sealed record Place(string Label, string Path, string Material, string Fluent);
    sealed record Drive(string Root, string Label, long Free, long Total);
    sealed class Entry
    {
        internal string Path = ""; internal Border Pill = null!; internal TextBlock Icon = null!; internal TextBlock Text = null!;
        internal bool Hot, Active, Drop;
        internal Border Accent = null!; internal string Name = "";
        internal Grid Row = null!; internal StackPanel Texts = null!; internal bool Quick; internal TargetKind Kind;
        internal TextBlock? WarnIcon, FileIcon; internal TextBlock BaseIcon = null!;
    }

    readonly Action<string, bool> go;
    readonly Action<string>? openFile;
    readonly StackPanel host = new() { Margin = new Thickness(0, 4, 2, 4) };
    // Repli en icônes : la largeur est tenue par la fenêtre, le contenu par SetCollapsed.
    readonly Button toggle;
    internal bool Collapsed;
    internal Action? ToggleRequested, ExpandRequested;
    Border? recycle;
    readonly StackPanel quickHost = new();
    readonly StackPanel drivesHost = new();
    // Crochet de test : remplace DriveInfo.GetDrives() (Root, Label, Free, Total).
    internal static Func<List<(string Root, string Label, long Free, long Total)>>? DriveSource;
    // Clic droit sur un lecteur / l'entrée Ce PC, et "la liste des lecteurs a été reconstruite" (la page Ce PC se redessine).
    internal Action<string>? DriveMenu, ShellMenu;
    internal event Action? DrivesChanged;
    internal int DrivesRebuilt;
    readonly List<Entry> entries = new();
    readonly Dictionary<string, Place> known = new(StringComparer.OrdinalIgnoreCase);
    readonly TaskCompletionSource ready = new();
    Entry? active;
    string current = "";
    int generation;
    long lastCheck;
    System.Windows.Threading.DispatcherTimer? recheckTimer;
    internal FrameworkElement Root
    {
        get;
    }
    internal Task Ready => ready.Task;

    internal Sidebar(Action<string, bool> go, Action<string>? openFile = null)
    {
        this.go = go;
        this.openFile = openFile;
        toggle = UI.Flat(UI.Glyph("\uE700", 14), Metrics.SideRow, new CornerRadius(Metrics.SideRadius));
        toggle.Width = Metrics.SideIcon + 8;
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        toggle.Margin = new Thickness(0, 4, 0, 0);
        toggle.ToolTip = L.T("sb.collapse");
        System.Windows.Automation.AutomationProperties.SetName(toggle, L.T("sb.collapse"));
        toggle.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "FocusRing");
        toggle.Click += (_, _) => ToggleRequested?.Invoke();
        var dock = new DockPanel();
        DockPanel.SetDock(toggle, Dock.Bottom);
        dock.Children.Add(toggle);
        dock.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = host
        });
        Root = new Border { Child = dock, ClipToBounds = true };
        Load();
    }

    // Fenêtre fermée : la liste commune ne doit plus la retenir.
    internal void Release()
    {
        released = true;
        QuickAccess.Changed -= BuildQuick;
    }
    bool released;

    // Reconstruit la section d'accès rapide depuis settings.json (l'auto-test s'en sert comme "redémarrage").
    internal void ReloadQuick()
    {
        QuickAccess.InitIfNew(known.Values.Select(p => p.Path));
        BuildQuick();
    }

    async void Load()
    {
        try
        {
            var (places, drives) = await Task.Run(Gather);
            foreach (var p in places)
                known[Key(p.Path)] = p;
            // premier lancement : les dossiers affichés jusqu'ici, dans le même ordre
            QuickAccess.InitIfNew(places.Select(p => p.Path));
            host.Children.Add(homeHost);
            host.Children.Add(Header(L.T("sb.quick"), true));
            host.Children.Add(quickHost);
            BuildQuick();
            if (!released)
                QuickAccess.Changed += BuildQuick;
            host.Children.Add(drivesHost);
            BuildDrives(drives);
            BuildTree();
            Highlight(current);
            ready.TrySetResult();
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }


    // Reconstruite de zéro : arrivée / retrait d'un lecteur, changement d'étiquette ou d'espace libre.
    void BuildDrives(List<Drive> drives)
    {
        active = null;
        dropEntry = null;
        entries.RemoveAll(e => !e.Quick);
        drivesHost.Children.Clear();
        homeHost.Child = Add(Places.Home, Places.HomeLabel, null, "\ue88a", "\ue80f");
        var pc = Add(ThisPc.Path, ThisPc.Label, null, "", "");
        drivesHost.Children.Add(Header(L.T("sb.drives"), true));
        drivesHost.Children.Add(pc);
        foreach (var d in drives)
        {
            string sub = d.Total > 0 ? L.T("pc.free", Size(d.Free), Size(d.Total)) : "";
            string name = (d.Label.Length > 0 ? d.Label : L.T("drive.local")) + " (" + d.Root.TrimEnd('\\') + ")";
            double used = d.Total > 0 ? Math.Clamp(1 - (double)d.Free / d.Total, 0, 1) : -1;
            drivesHost.Children.Add(Add(d.Root, name, sub, "", "", used: used));
        }
        drivesHost.Children.Add(Add(Places.Network, Places.NetworkLabel, null, "\ue80d", "\ue968"));
        DrivesRebuilt++;
        ApplyCollapsed();
        Highlight(current);
        DrivesChanged?.Invoke();
    }

    // Arrivée / retrait d'un lecteur (WM_DEVICECHANGE) : la liste des lecteurs et l'état "introuvable" des entrées épinglées sont
    // réévalués ensemble.
    internal async Task DevicesChanged()
    {
        try
        {
            var drives = await Task.Run(GatherDrives);
            BuildDrives(drives);
            _ = RefreshTree();
            await Recheck();
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    internal List<(string Path, string Label)> DriveView() => entries.Where(e => !e.Quick && !Places.IsPage(e.Path)).Select(e => (e.Path,
        e.Text.Text)).ToList();

    readonly Border homeHost = new();

    static List<Drive> GatherDrives()
    {
        var drives = new List<Drive>();
        if (DriveSource != null)
        {
            foreach (var d in DriveSource())
                drives.Add(new Drive(d.Root, d.Label, d.Free, d.Total));
            return drives;
        }
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.IsReady)
                    drives.Add(new Drive(d.Name, d.VolumeLabel, d.AvailableFreeSpace, d.TotalSize));
                else
                    drives.Add(new Drive(d.Name, "", 0, 0));
            }
            catch { drives.Add(new Drive(d.Name, "", 0, 0)); }
        }
        return drives;
    }

    static (List<Place>, List<Drive>) Gather()
    {
        var places = new List<Place>();
        void Known(string label, string path, string material, string fluent)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                places.Add(new Place(label, path, material, fluent));
        }
        Known(L.T("sb.desktop"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "", "");
        Known(L.T("sb.documents"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "", "");
        Known(L.T("sb.downloads"), DownloadsPath(), "", "");
        Known(L.T("sb.pictures"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "", "");
        Known(L.T("sb.music"), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "", "");
        Known(L.T("sb.videos"), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "", "");
        return (places, GatherDrives());
    }

    internal static string DownloadsPath()
    {
        try
        {
            if (SHGetKnownFolderPath(Downloads, 0, IntPtr.Zero, out var pointer) != 0)
                return "";
            try
            {
                return Marshal.PtrToStringUni(pointer) ?? "";
            }
            finally { CoTaskMemFree(pointer); }
        }
        catch { return ""; }
    }

    static string Size(long bytes) => L.Gb(bytes, "0");

    static TextBlock Header(string text, bool gap)
    {
        var t = UI.Text(text, 12, UI.Label, true);
        t.Tag = gap;
        t.Margin = HeaderMargin(gap);
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    // En retrait de 16 : à l'aplomb du bord gauche des icônes (8 de marge + icône de 20 centrée dans SideIcon).
    static Thickness HeaderMargin(bool gap) => new(16, gap ? 18 : M3.Pad1, 0, M3.Pad1);

    internal void SetCollapsed(bool collapsed)
    {
        if (collapsed == Collapsed)
            return;
        Collapsed = collapsed;
        string tip = L.T(collapsed ? "sb.expand" : "sb.collapse");
        toggle.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(toggle, tip);
        ApplyCollapsed();
    }

    // Rejoué après chaque reconstruction des sections : titres masqués, lignes réduites à leur icône.
    void ApplyCollapsed()
    {
        foreach (var t in host.Children.OfType<TextBlock>().Concat(drivesHost.Children.OfType<TextBlock>()))
        {
            bool gap = t.Tag is true;
            t.Height = Collapsed ? 1 : double.NaN;
            t.Opacity = Collapsed ? 0 : 1;
            t.Margin = Collapsed ? new Thickness(0, M3.Pad3, 0, 0) : HeaderMargin(gap);
        }
        foreach (var t in quickHost.Children.OfType<TextBlock>())
            t.Visibility = Collapsed ? Visibility.Collapsed : Visibility.Visible;
        foreach (var e in entries)
        {
            Fold(e.Row, e.Texts);
            // repliée, une ligne de lecteur n'a plus que son icône
            bool drive = !Collapsed && e.Texts.Children.Count > 1;
            e.Pill.Height = drive ? Metrics.SideDriveRow : Metrics.SideRow;
            // lecteur : l'icône se cale sur le nom, pas au milieu de la ligne haute
            e.Icon.VerticalAlignment = drive ? VerticalAlignment.Top : VerticalAlignment.Center;
            e.Icon.Margin = new Thickness(0, drive ? 6 : 0, 0, 0);
            Tip(e);
        }
        FoldTree();
        if (recycle?.Child is Grid { Children.Count: > 1 } row)
            Fold(row, (FrameworkElement)row.Children[1]);
    }

    void Fold(Grid row, FrameworkElement texts)
    {
        texts.Visibility = Collapsed ? Visibility.Collapsed : Visibility.Visible;
        row.ColumnDefinitions[1].Width = Collapsed ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }

    void Tip(Entry e)
    {
        string tip = e.Kind == TargetKind.Missing ? L.T("sb.missing", e.Path) : e.Path;
        e.Pill.ToolTip = Collapsed ? e.Name + "\n" + tip : tip;
    }

    static string Key(string path) => path.TrimEnd('\\', '/');

    FrameworkElement Add(string path, string label, string? sub, string material, string fluent, bool quick = false, double used = -1)
    {
        var entry = new Entry { Path = path, Quick = quick, Name = label };
        entry.Icon = entry.BaseIcon = UI.Symbol(material, fluent, 20);
        entry.Text = UI.Text(label, M3.FontSmall, UI.White);
        entry.Text.TextTrimming = TextTrimming.CharacterEllipsis;
        var texts = entry.Texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(entry.Text);
        if (!string.IsNullOrEmpty(sub))
        {
            if (used >= 0)
                texts.Children.Add(UsageBar(used));
            var s = UI.Text(sub, 11, UI.Label);
            s.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(s);
        }
        var grid = entry.Row = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Metrics.SideIcon) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(entry.Icon);
        grid.Children.Add(texts);
        entry.Accent = new Border
        {
            Width = 3,
            Height = 18,
            CornerRadius = new CornerRadius(1.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2, 0, 0, 0),
            Background = UI.T(M3Role.Primary),
            Visibility = Visibility.Collapsed
        };
        entry.Icon.HorizontalAlignment = HorizontalAlignment.Center;
        grid.Margin = new Thickness(8, 0, 8, 0);
        var layers = new Grid();
        layers.Children.Add(grid);
        layers.Children.Add(entry.Accent);
        entry.Pill = new Border
        {
            Child = layers,
            Height = sub == null ? Metrics.SideRow : Metrics.SideDriveRow,
            CornerRadius = new CornerRadius(Metrics.SideRadius),
            SnapsToDevicePixels = true,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = path,
            Margin = new Thickness(0, 1, 0, 1)
        };
        entry.Pill.MouseEnter += (_, _) => { entry.Hot = true; Paint(entry); };
        entry.Pill.MouseLeave += (_, _) => { entry.Hot = false; Paint(entry); };
        entry.Pill.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                if (!quick)
                    go(path, false);
            }
            else if (e.ChangedButton == MouseButton.Middle && (!quick || entry.Kind is TargetKind.Folder or TargetKind.Unknown))
                go(path, true);
        };
        if (quick)
        {
            entry.Pill.MouseLeftButtonDown += (_, e) => PointerDown(entry, e);
            entry.Pill.MouseMove += (_, e) => PointerMove(entry, e);
            entry.Pill.MouseLeftButtonUp += (_, _) => PointerUp(entry);
            entry.Pill.MouseRightButtonUp += (_, e) => { ShowMenu(entry); e.Handled = true; };
        }
        else
        {
            entry.Pill.MouseRightButtonUp += (_, e) => { DriveMenu?.Invoke(path); e.Handled = true; };
        }
        entries.Add(entry);
        return entry.Pill;
    }

    // Barre d'occupation d'un lecteur ; presque plein, elle passe au rôle d'erreur.
    static FrameworkElement UsageBar(double used)
    {
        var fill = new Grid();
        fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(used, GridUnitType.Star) });
        fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - used, GridUnitType.Star) });
        fill.Children.Add(new Border
        {
            Background = UI.T(used > .9 ? M3Role.Error : M3Role.Primary),
            CornerRadius = new CornerRadius(Metrics.DriveBar / 2.0)
        });
        return new Border
        {
            Height = Metrics.DriveBar,
            CornerRadius = new CornerRadius(Metrics.DriveBar / 2.0),
            Background = UI.T(M3Role.OnSurface, 36),
            Margin = new Thickness(0, 4, 0, 3),
            Child = fill
        };
    }

    static void Paint(Entry e)
    {
        bool missing = e.Kind == TargetKind.Missing;
        e.Pill.Background = e.Drop ? UI.T(M3Role.PrimaryContainer) : e.Active ? UI.T(M3Role.PrimaryContainer) : e.Hot ? UI.Tint
            : Brushes.Transparent;
        var fg = e.Drop ? UI.T(M3Role.OnPrimaryContainer) : e.Active ? UI.T(M3Role.OnPrimaryContainer) : UI.White;
        // sélectionné : le liseré reste visible même quand le conteneur diffère à peine du panneau
        e.Accent.Visibility = e.Active && !e.Drop ? Visibility.Visible : Visibility.Collapsed;
        e.Text.Foreground = missing && !e.Active ? UI.Label : fg;
        e.Icon.Foreground = missing ? UI.T(M3Role.Error) : fg;
        e.Text.FontWeight = e.Active ? FontWeights.SemiBold : FontWeights.Normal;
        e.Text.FontStyle = missing ? FontStyles.Italic : FontStyles.Normal;
    }

    // Glisser-déposer : l'entrée sous un élément de l'arbre, et la surbrillance de dépôt. Les fichiers et les cibles cassées ne
    // sont pas des cibles de dépôt.
    internal string? PathAt(DependencyObject d)
    {
        foreach (var e in entries)
            if (ReferenceEquals(e.Pill, d))
                return e.Kind is TargetKind.File or TargetKind.Missing ? null : e.Path;
        return FolderTreeView.NodeOf(d)?.Path;
    }
    Entry? dropEntry;
    internal void SetDrop(string? path, FolderNode? node = null)
    {
        if (dropNode != null)
            dropNode.IsDrop = false;
        dropNode = node;
        if (node != null)
            node.IsDrop = true;
        if (dropEntry != null)
        {
            dropEntry.Drop = false;
            Paint(dropEntry);
            dropEntry = null;
        }
        if (path == null || node != null)
            return;
        foreach (var e in entries)
            if (e.Path == path)
            {
                dropEntry = e;
                e.Drop = true;
                Paint(e);
                break;
            }
    }

    static string Slash(string p) => p.EndsWith('\\') ? p : p + "\\";

    // Le plus long préfixe correspondant gagne : dans Documents\x la pastille Documents reste allumée, sinon le lecteur.
    internal void Highlight(string path)
    {
        current = path;
        FollowTree();
        Entry? best = null;
        int length = -1;
        string target = Slash(path);
        foreach (var e in entries)
        {
            string prefix = Slash(e.Path);
            if (target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (prefix.Length > length || (prefix.Length == length
                && e.Quick)))
            {
                best = e;
                length = prefix.Length;
            }
        }
        if (ReferenceEquals(best, active))
            return;
        if (active != null)
        {
            active.Active = false;
            Paint(active);
        }
        active = best;
        if (active != null)
        {
            active.Active = true;
            Paint(active);
        }
    }
}
