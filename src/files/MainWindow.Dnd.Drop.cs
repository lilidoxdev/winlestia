// Étape 4b : menu contextuel natif du shell (clic droit / touche Menu / Maj+F10) et glisser-déposer.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PanneauxGlass;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace WinlestiaFiles;




public sealed partial class MainWindow
{
    async Task RunDrop(string[] files, string dest, bool move, FilePane? over)
    {
        try
        {
            await DropFilesAsync(files, dest, move, over);
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    // Copie / déplacement vers un dossier ; les listes qui montrent un dossier concerné sont corrigées sur place.
    internal async Task<OpResult> DropFilesAsync(IReadOnlyList<string> files, string dest, bool move, FilePane? over = null)
    {
        var at = over?.Tab is { } shown ? new PaneTarget(over, shown, shown.Location, over.Selection()) : Target();
        var watch = WatchSet();
        watch.Add(Norm(dest));
        var result = await FileOps.Copy(Hwnd, files, dest, move, watch);
        journal.Record(result);
        ApplyResult(result, string.Equals(Norm(dest), Norm(at.Folder), StringComparison.OrdinalIgnoreCase), at);
        return result;
    }

    // Même volume -> déplacement, sinon copie ; Ctrl copie, Maj déplace, Alt ou Ctrl+Maj crée un raccourci. Rien pour les dépôts sans
    // effet (sur une source, dans soi-même, déplacement dans le même dossier).
    internal static int DecideEffect(string[] files, string dest, int key, int allowed)
    {
        if (files.Length == 0 || dest.Length == 0 || VirtualFolders.IsRecycle(dest) || ArchivePath.TrySplit(dest, out _, out _))
            return 0;
        string target = Norm(dest);
        foreach (var f in files)
        {
            string src = Norm(f);
            if (string.Equals(src, target, StringComparison.OrdinalIgnoreCase) || target.StartsWith(src + "\\",
                StringComparison.OrdinalIgnoreCase))
                return 0;
        }
        if ((key & MK_ALT) != 0 || (key & (MK_CONTROL | MK_SHIFT)) == (MK_CONTROL | MK_SHIFT))
            return allowed & DROPEFFECT_LINK;       // refusé par la source : surtout pas une copie ou un déplacement à la place
        bool sameVolume = string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(dest), StringComparison.OrdinalIgnoreCase);
        int want = (key & MK_CONTROL) != 0 ? DROPEFFECT_COPY : (key & MK_SHIFT) != 0 ? DROPEFFECT_MOVE : sameVolume ? DROPEFFECT_MOVE
            : DROPEFFECT_COPY;
        if (want == DROPEFFECT_MOVE && files.All(f => string.Equals(ParentOf(f), target, StringComparison.OrdinalIgnoreCase)))
            return 0;
        if ((allowed & want) == 0)
            want = (allowed & DROPEFFECT_COPY) != 0 ? DROPEFFECT_COPY : (allowed & DROPEFFECT_MOVE) != 0 ? DROPEFFECT_MOVE : 0;
        return want;
    }

    // Ce qui est sous le curseur : une ligne/tuile de dossier, un onglet, une entrée de la barre latérale ou (partout ailleurs sur la
    // carte de liste) le dossier courant.
    DropSpot? SpotAt(NPoint pt)
    {
        if (activeView == null)
            return null;
        var hit = InputHitTest(PointFromScreen(new Point(pt.X, pt.Y))) as DependencyObject;
        var pane = PaneOver(hit);
        for (var d = hit; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d)
            : (d is ContentElement ce ? ContentOperations.GetParent(ce) : null))
        {
            if (d is ListBoxItem { DataContext: FileItem item })
            {
                var sources = new HashSet<string>(dndFiles, StringComparer.OrdinalIgnoreCase);
                if (item.IsDir && !sources.Contains(item.FullPath))
                    return new DropSpot(item.FullPath, item, null, false, pane);
            }
            var tab = tabs.FirstOrDefault(t => ReferenceEquals(t.Pill, d));
            if (tab != null)
                return tab.Active.Location.Length > 0 ? new DropSpot(tab.Active.Location, null, tab, false) : null;
            if (sidebar.PathAt(d) is { } place)
                return new DropSpot(place, null, null, true, Node: FolderTreeView.NodeOf(d));
        }
        // La ligne d'état ne reçoit rien ; partout ailleurs le dossier du volet survolé, actif ou non.
        if (pane?.Tab is not { } cur || !pane.OverHost(hit) || cur.Location.Length == 0
            || cur.State is LoadState.Denied or LoadState.NotFound or LoadState.Failed)
            return null;
        return new DropSpot(cur.Location, null, null, false, pane);
    }

    void SetHot(DropSpot? spot)
    {
        if (Equals(spot, dndSpot))
            return;
        var old = dndSpot;
        dndSpot = spot;
        if (old?.Item != null)
            old.Item.SetDrop(false);
        if (old?.Tab != null)
        {
            old.Tab.Drop = false;
            Paint(old.Tab);
        }
        if (old?.Side == true)
            sidebar.SetDrop(null);
        PaintPanes();       // en double volet, le volet qui recevrait le dépôt est souligné
        if (spot?.Item != null)
            spot.Item.SetDrop(true);
        if (spot?.Tab != null)
        {
            spot.Tab.Drop = true;
            Paint(spot.Tab);
        }
        if (spot?.Side == true)
            sidebar.SetDrop(spot.Path, spot.Node);
        // Survoler un autre onglet pendant 600 ms bascule dessus : minuteur ponctuel qui n'existe que pendant le survol.
        tabTimer?.Stop();
        tabTimer = null;
        if (spot?.Tab != null && spot.Tab != activeView)
        {
            var target = spot.Tab;
            var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(TabHoverMs) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (ReferenceEquals(tabTimer, timer))
                    tabTimer = null;
                if (tabs.Contains(target))
                    Activate(target);
            };
            tabTimer = timer;
            timer.Start();
        }
    }

    // ---- outgoing drag ---------------------------------------------------------------------------------------

    internal void StartDrag(FilePane from, bool right = false)
    {
        if (!IsActivePane(from) || renaming != null || (GetAsyncKeyState(right ? 0x02 : 0x01) & 0x8000) == 0)
            return;
        var at = Target();
        var paths = at.Selection.Select(i => i.FullPath).ToList();
        if (paths.Count == 0 || InRecycle)
            return;
        bool fromArchive = InArchive;
        if (fromArchive)
        {
            // Le bouton est encore enfoncé : extraction immédiate (petite sélection seulement), puis glisser en copie.
            if (ExtractForDrag(paths) is not { Count: > 0 } copies)
                return;
            paths = copies;
        }
        Mouse.Capture(null);
        if (RefuseAmbiguous(paths.ToArray()))
            return;
        int hr, effect = 0;
        using (var items = ShellItems.Of(paths))
        {
            if (items == null)
                return;
            var data = items.DataObject(Hwnd);
            if (data == IntPtr.Zero)
                return;
            try
            {
                hr = SHDoDragDrop(Hwnd, data, IntPtr.Zero,
                    fromArchive ? DROPEFFECT_COPY : DROPEFFECT_COPY | DROPEFFECT_MOVE | 4, out effect);
            }
            finally { Marshal.Release(data); }
        }
        if (hr == 0x40100 && !fromArchive)
            Fire(() => AfterDrag(paths, at));        // DRAGDROP_S_DROP
    }

    // La cible (Explorateur, autre dossier, ...) a fait le travail : tout ce qui a quitté son dossier est retiré de la liste. L'étape 5
    // (watcher) rendra cela automatique.
    async Task AfterDrag(List<string> paths, PaneTarget at)
    {
        var gone = await Task.Run(() => paths.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList());
        if (gone.Count == 0)
            return;
        var result = new OpResult();
        result.Removed.AddRange(gone);
        ApplyResult(result, false, at);
    }

    // ---- menu contextuel natif ----

    internal sealed class MenuSession : IDisposable
    {
        internal PaneTarget At = null!;   // volet et dossier visés à l'ouverture du menu
        internal ShellItems Items = null!; internal ShellMenu Menu = null!; internal List<FileItem> Sel = new(); internal bool Background;
        internal bool Outside;            // cible hors de la liste : lecteur, favori, dossier de l'arbre
        public void Dispose()
        {
            Menu.Dispose();
            Items.Dispose();
        }
    }

    // Élément pour une cible désignée par son chemin (lecteur, favori, dossier de l'arbre), jamais la sélection.
    internal static FileItem PathItem(string path)
    {
        string leaf = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        return new FileItem(leaf.Length > 0 ? leaf : path, path, !File.Exists(path), 0, default, "");
    }

    MenuSession? BuildMenu(List<FileItem> sel, bool background, bool shift, bool outside = false)
    {
        var target = Target();
        if (RefuseAmbiguous(background ? new[] { Active.Location } : sel.Select(i => i.FullPath).ToArray()))
            return null;
        ShellMenu.InitMenuTheme(Theme.Current.IsDark);
        var items = background ? ShellItems.OfFolder(Active.Location) : ShellItems.Of(sel.Select(i => i.FullPath).ToList());
        if (items == null)
            return Unavailable(null);
        if (!background && items.Count < sel.Count)
            return Unavailable(items);   // jamais un menu qui n'agirait que sur une partie de la sélection
        var menu = ShellMenu.Create(Hwnd, items, shift, !outside);
        if (menu == null)
            return Unavailable(items);
        var own = new List<(uint, string)>();
        if (!background && sel.All(i => i.IsDir))
            own.Add((OwnTab, L.T("cx.opennewtab")));
        var pinTargets = background ? new List<string> { Active.Location } : sel.Select(i => i.FullPath).ToList();
        own.Add((OwnPin, pinTargets.Count > 0 && pinTargets.All(QuickAccess.IsPinned) ? L.T("cx.unpin.short") : L.T("cx.pin")));
        own.Add((OwnPath, L.M("cx.copypath.full", "Ctrl+Shift+C")));
        own.Add((OwnExplorer, L.T("cx.openexplorer")));
        if (background)
            own.Add((OwnResetSort, L.T("sort.reset")));
        menu.Prepend(own);
        return new MenuSession { Items = items, Menu = menu, Sel = sel, Background = background, Outside = outside, At = target };
    }

    MenuSession? Unavailable(ShellItems? items)
    {
        items?.Dispose();
        Toast(L.T("cx.menu.unavailable"));
        return null;
    }

    // Menu du shell sur exactement ces éléments (vide = le fond du dossier), au pointeur.
    internal void ShowShellMenuFor(List<FileItem> sel, bool outside)
    {
        if (renaming != null || activeView == null || !outside && InVirtual)
            return;
        GetCursorPos(out var at);
        TrackShellMenu(sel, sel.Count == 0, outside, at);
    }

    void ShowShellMenu(bool keyboard, DependencyObject? source)
    {
        if (renaming != null || activeView == null || InVirtual)
            return;
        var tab = Active;
        if (tab.Location.Length == 0 || tab.State is LoadState.Denied or LoadState.NotFound or LoadState.Failed)
            return;
        bool onItem;
        if (keyboard)
            onItem = list.SelectedItems.Count > 0;
        else
        {
            onItem = source != null && ItemsControl.ContainerFromElement(list, source) is ListBoxItem;
            if (!onItem)
                list.UnselectAll();
        }
        var sel = onItem ? Selection() : new List<FileItem>();
        NPoint at;
        if (keyboard)
        {
            var box = list.SelectedItem != null ? list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as FrameworkElement
                : null;
            var p = box != null ? box.PointToScreen(new Point(Math.Min(48, box.ActualWidth / 2), box.ActualHeight / 2))
                : list.PointToScreen(new Point(48, 48));
            at = new NPoint((int)p.X, (int)p.Y);
        }
        else
            GetCursorPos(out at);
        TrackShellMenu(sel, !onItem, false, at);
    }

    void TrackShellMenu(List<FileItem> sel, bool background, bool outside, NPoint at)
    {
        // Maj ici ne fait qu'ajouter les verbes étendus ; la suppression définitive se décide au choix.
        using var session = BuildMenu(sel, background, (Keyboard.Modifiers & ModifierKeys.Shift) != 0, outside);
        if (session == null)
            return;
#if WINLESTIA_SELFTEST
        if (MenuProbe != null)
        {
            MenuProbe(session);
            return;
        }
#endif
        uint cmd = session.Menu.Track(Hwnd, at.X, at.Y);
        bool permanent = session.Menu.PermanentNow();
        if (cmd != 0)
            Fire(() => ExecuteMenuCommand(session, cmd, at, permanent));   // tout ce qui a besoin du menu s'exécute avant le premier await
    }

    // Verbes que nous traitons nous-mêmes par cohérence avec le reste de la fenêtre (renommage en ligne, suppression FileOps,
    // presse-papiers qui atténue les éléments coupés, nouveau dossier sur place) ; le reste est invoqué nativement.
    internal Task ExecuteMenuCommand(MenuSession s, uint id, NPoint at, bool shift)
    {
        var sel = s.Sel;
        if (id < ShellMenu.First)
        {
            switch (id)
            {
                case OwnTab:
                    foreach (var item in sel)
                        AddTab(item.FullPath);
                    break;
                case OwnPath:
                    CopyPaths(s.Background ? new List<FileItem>() : sel);
                    break;
                case OwnPin:
                    TogglePin(s.Background ? new List<string> { s.At.Folder } : sel.Select(i => i.FullPath).ToList());
                    break;
                case OwnResetSort:
                    ResetSort();
                    break;
                case OwnExplorer:
                    if (s.Background)
                        PathRouter.LaunchExplorer(s.At.Folder);
                    else if (sel.Count == 1 && sel[0].IsDir)
                        PathRouter.LaunchExplorer(sel[0].FullPath);
                    else
                        PathRouter.LaunchExplorer("/select," + sel[0].FullPath);
                    break;
            }
            return Task.CompletedTask;
        }
        string verb = s.Menu.Verb(id).ToLowerInvariant();
        if (!s.Background && sel.Count > 0)
        {
            switch (verb)
            {
                case "open":
                    if (sel.Count == 1)
                        Open(sel[0]);
                    else
                        foreach (var item in sel)
                            Open(item, item.IsDir);
                    return Task.CompletedTask;
                case "rename" when s.Outside:
                    return Task.CompletedTask;
                case "delete" when sel.Any(i => WindowRules.IsRoot(i.FullPath)):
                    return Task.CompletedTask;   // un lecteur ne se supprime pas
                case "rename" when sel.Count == 1:
                    var one = sel[0];
                    Dispatcher.InvokeAsync(() => BeginRename(one), DispatcherPriority.Loaded);
                    return Task.CompletedTask;
                case "delete":
                    return DeleteAsync(sel, shift, s.At, s.Outside);
                case "copy":
                    return SetClipboardAsync(sel.Select(i => i.FullPath).ToList(), false);
                case "cut":
                    return SetClipboardAsync(sel.Select(i => i.FullPath).ToList(), true);
                case "paste" when sel.Count == 1 && sel[0].IsDir:
                    return PasteAsync(sel[0].FullPath, s.At);
            }
        }
        else if (s.Background)
        {
            switch (verb)
            {
                case "paste":
                    return PasteAsync(null, s.At);
                case "newfolder":
                    return NewFolderAsync(s.At);
            }
        }
        // Le menu de Windows éjecte aussi : le lecteur doit être libre avant.
        if (s.Outside && sel.Count == 1 && WindowRules.IsRoot(sel[0].FullPath) && verb is "eject" or "disconnect" or "format")
            LeaveDrive(sel[0].FullPath);
        bool ok = s.Menu.Invoke(Hwnd, id, at.X, at.Y, shift);
        if (ok && (s.Background || verb is "link" or "createshortcut" || verb.Contains("zip") || verb.Contains("extract")
            || verb.Contains("compress")))
            return ReloadSoon();
        return Task.CompletedTask;
    }

    // « Copier le chemin d'accès » : chemins complets, un par ligne, sans guillemets ; rien de sélectionné = le dossier courant.
    internal static string PathsText(IReadOnlyList<FileItem> sel, string folder) => string.Join("\r\n", sel.Count == 0 ? new[] { folder }
        : sel.Select(i => i.FullPath));

    internal void CopyPaths(IReadOnlyList<FileItem> sel)
    {
        if (renaming != null || activeView == null)
            return;
        string text = PathsText(sel, Active.Location);
        if (text.Length == 0)
            return;
        Fire(() => Written(ClipboardAccess.WriteTextAsync(Hwnd, text)));
    }

    // Tous épinglés -> les désépingler, sinon épingler les manquants. Seule la liste d'accès rapide change.
    internal bool TogglePin(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return false;
        bool unpin = paths.All(QuickAccess.IsPinned);
        foreach (var p in paths)
        {
            if (unpin)
                QuickAccess.Unpin(p);
            else
                QuickAccess.Pin(p);
        }
        return !unpin;
    }

    // En attendant le watcher de dossier de l'étape 5 : un rafraîchissement après une commande susceptible de créer des fichiers (le
    // shell les termine en asynchrone).
    async Task ReloadSoon()
    {
        var tab = Active;
        await Task.Delay(ShellCreateMs);
        if (ReferenceEquals(tab, Active))
            tab.Reload();
    }
}
