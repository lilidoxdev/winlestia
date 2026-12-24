// MainWindow : commandes d'archive (ouvrir, copier, glisser, extraire, compresser), Corbeille en vue interne et « --select ».
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PanneauxGlass;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const uint CxExtractAll = 100, CxExtractHere = 101, CxExtractSel = 102, CxCompress = 103, CxRestore = 110, CxDeleteForever = 111,
        CxEmptyBin = 112;

    bool InArchive => activeView != null && Active.Virtual == VirtualKind.Archive;
    bool InRecycle => activeView != null && Active.Virtual == VirtualKind.Recycle;
    bool InVirtual => InArchive || InRecycle;

    // Refus d'écriture dans un emplacement virtuel, dit clairement.
    internal bool RefuseVirtual()
    {
        if (!InVirtual)
            return false;
        Toast(L.T(InArchive ? "zip.readonly" : "bin.restorefirst"));
        return true;
    }

    // ---- navigation / sélection ------------------------------------------------------------------------------

    internal void Navigate(string path)
    {
        if (!closed && activeView != null)
            Active.Go(path);
    }

    // « --select » : sélectionne et fait défiler dès que le dossier est chargé.
    internal void SelectWhenReady(string? path)
    {
        if (path == null || closed || activeView == null)
            return;
        var tab = Active;
        void Apply()
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (closed || activeView == null || Active != tab)
                    return;
                if (Places.IsPage(tab.Location))
                    return;
                if (tab.Find(path) is not { } item)
                    return;
                if (tab.Filter.Length > 0)
                    ClearFilter(true);
                list.UnselectAll();
                ActivePane.Unfold(new[] { item });
                list.Select(new[] { item });
                list.ScrollIntoView(item);
                list.Focus();
            }, DispatcherPriority.ContextIdle);
        }
        if (tab.State != LoadState.Loading)
        {
            Apply();
            return;
        }
        void Loaded(FolderTab t)
        {
            if (t.State == LoadState.Loading)
                return;
            t.Changed -= Loaded;
            Apply();
        }
        tab.Changed += Loaded;
    }

    // ---- menus -----------------------------------------------------------------------------------------------

    // Menu complet des emplacements virtuels ; null = menu ordinaire.
    List<NativeMenu.Item?>? VirtualItems(CtxKind kind, IReadOnlyList<FileItem> sel)
    {
        if (InRecycle)
        {
            var bin = new List<NativeMenu.Item?>();
            if (kind != CtxKind.Background)
            {
                bin.Add(new(CxRestore, L.T("bin.restore")));
                bin.Add(new(CxDeleteForever, L.M("bin.delete", "Delete")));
                bin.Add(null);
                bin.Add(new(CxPath, L.M("cmd.copypath", "Ctrl+Shift+C")));
            }
            else
            {
                bin.Add(new(CxEmptyBin, L.T("bin.empty"), false, Active.Total == 0));
                bin.Add(new(CxRefresh, L.M("cx.refresh", "F5")));
            }
            return bin;
        }
        if (!InArchive)
            return null;
        var items = new List<NativeMenu.Item?>();
        if (kind == CtxKind.Background)
        {
            items.Add(new(0, L.T("zip.readonly"), false, true));
            items.Add(null);
        }
        else
        {
            items.Add(new(CxOpen, L.M("cx.open", "Enter")));
            items.Add(null);
            items.Add(new(CxCopy, L.M("cmd.copy", "Ctrl+C")));
            items.Add(new(CxExtractSel, L.T("zip.extractsel")));
        }
        items.Add(new(CxExtractAll, L.T("zip.extractall")));
        items.Add(new(CxExtractHere, L.T("zip.extracthere")));
        items.Add(null);
        items.Add(new(CxPath, L.M("cmd.copypath", "Ctrl+Shift+C")));
        if (kind == CtxKind.Background)
            items.Add(new(CxRefresh, L.M("cx.refresh", "F5")));
        return items;
    }

    // Ajouts au menu ordinaire : extraire une archive, compresser une sélection.
    static void AddArchiveItems(List<NativeMenu.Item?> items, CtxKind kind, IReadOnlyList<FileItem> sel)
    {
        if (kind == CtxKind.File && ArchivePath.IsZipName(sel[0].Name))
        {
            items.Add(new(CxExtractAll, L.T("zip.extractall")));
            items.Add(new(CxExtractHere, L.T("zip.extracthere")));
        }
        items.Add(new(CxCompress, L.T("zip.compress")));
    }

    async Task RunArchiveCommand(uint id, IReadOnlyList<FileItem> sel, bool background, PaneTarget at)
    {
        switch (id)
        {
            case CxExtractAll:
            case CxExtractHere:
            case CxExtractSel:
                {
                    string source = at.Tab.Virtual == VirtualKind.Archive ? at.Folder : sel.Count == 1 ? sel[0].FullPath : "";
                    var picks = id == CxExtractSel ? sel.Select(i => i.FullPath).ToList() : null;
                    await ExtractCommand(source, picks, id == CxExtractAll, at);
                    break;
                }
            case CxCompress:
                await CompressAsync(sel.Select(i => i.FullPath).ToList(), at);
                break;
            case CxRestore:
                await RecycleAsync(sel, restore: true, at);
                break;
            case CxDeleteForever:
                await DeleteFromBinAsync(sel, at);
                break;
            case CxEmptyBin:
                var all = at.Tab.Items.ToList();
                if (ConfirmDialog.Ask(this, L.T("bin.empty"), L.T("bin.empty.ask"), L.T("bin.empty")))
                    await RecycleAsync(all, restore: false, at);
                break;
        }
    }

    // ---- Corbeille -------------------------------------------------------------------------------------------

    async Task DeleteFromBinAsync(IReadOnlyList<FileItem> sel, PaneTarget at)
    {
        if (sel.Count == 0)
            return;
        if (ConfirmDialog.Ask(this, L.T("del.perm.title"), sel.Count == 1 ? L.T("del.perm.one", sel[0].Name)
            : L.N("del.perm.many.one", "del.perm.many.many", sel.Count), L.T("del.perm.confirm")))
            await RecycleAsync(sel, restore: false, at);
    }

    async Task RecycleAsync(IReadOnlyList<FileItem> sel, bool restore, PaneTarget at)
    {
        if (sel.Count == 0)
            return;
        var wanted = new HashSet<string>(sel.Select(i => i.FullPath), StringComparer.OrdinalIgnoreCase);
        var tab = at.Tab;
        using var busy = FileOps.Busy();
        string? refused = null;
        int failed = await Task.Run(() =>
        {
            var bin = RecycleBinFiles.Current;
            int errors = 0;
            var items = bin.List().Where(i => wanted.Contains(i.DataPath)).ToList();
            refused = restore ? FileOps.Ambiguous(items.Select(i => i.OriginalPath)) : null;
            if (refused != null)
                return 0;
            foreach (var item in items)
            {
                try
                {
                    if (restore)
                        bin.Restore(item);
                    else
                        bin.Delete(item);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors++; }
            }
            return errors;
        });
        tab.Reload();
        if (refused != null)
            Toast(refused);
        else if (failed > 0)
            Toast(L.T("bin.failed", failed));
    }

    // ---- archives --------------------------------------------------------------------------------------------

    // Petit contenu : les fichiers à glisser. Gros contenu : le glisser (fichiers virtuels) a lieu ici même, et le résultat est null.
    List<string>? ExtractForDrag(List<string> paths)
    {
        if (!ArchivePath.TrySplit(paths[0], out var zip, out var first) || first.Length == 0)
            return null;
        try
        {
            var offer = ArchiveExtractor.ForDrag(zip, paths.Select(p => p.Substring(zip.Length + 1)).ToList(),
                Path.GetDirectoryName(first) ?? "", ArchiveExtractor.DragBudget);
            if (offer.Kind == DragKind.Files)
                return offer.Files;
            if (offer.Data != null)
                DragVirtual(offer.Data);
            else if (offer.Kind != DragKind.Empty)
                Toast(ArchiveUndoText.DragRefused(offer.Kind));
        }
        catch (ArchiveException ex) { Toast(ArchiveText(ex.Kind)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast(L.T("op.failed", ex.Message)); }
        return null;
    }

    void DragVirtual(ArchiveDataObject data)
    {
        // Bouton relâché pendant la lecture de l'archive : SHDoDragDrop déposerait aussitôt sous le curseur.
        if ((GetAsyncKeyState(0x01) & 0x8000) == 0)
            return;
        // Tant que la cible copie en arrière-plan, le processus résident ne doit pas être recyclé.
        IDisposable? busy = null;
        data.Operation = on => Interlocked.Exchange(ref busy, on ? FileOps.Busy() : null)?.Dispose();
        Mouse.Capture(null);
        IntPtr p = System.Runtime.InteropServices.Marshal.GetComInterfaceForObject(data,
            typeof(System.Runtime.InteropServices.ComTypes.IDataObject));
        try
        {
            SHDoDragDrop(Hwnd, p, IntPtr.Zero, DROPEFFECT_COPY, out _);
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.Release(p);
            if (!data.Busy)
                data.Close();
        }
    }

    // ---- dépôt d'un contenu d'archive dans une de nos fenêtres (format privé) --------------------------------------

    internal static ArchiveDrop? ReadArchiveDrop(System.Runtime.InteropServices.ComTypes.IDataObject data) =>
        ArchiveDataObject.ReadGlobal(data, ArchiveDataObject.Private, ArchiveDrop.MaxBytes) is { } bytes ? ArchiveDrop.Decode(bytes) : null;

    // Toujours une copie ; rien vers la Corbeille, l'intérieur d'une archive ou un emplacement qui n'est pas un dossier.
    internal static int ArchiveDropEffect(string dest, int allowed) => (allowed & DROPEFFECT_COPY) != 0 && dest.Length > 0
        && Path.IsPathFullyQualified(dest) && !VirtualFolders.IsRecycle(dest) && !ArchivePath.TrySplit(dest, out _, out _)
        ? DROPEFFECT_COPY : 0;

    // Extraction habituelle : mêmes contrôles, confirmation, conflits, progression et annulation.
    internal async Task DropArchiveAsync(ArchiveDrop drop, string dest, FilePane? over = null)
    {
        try
        {
            var at = over?.Tab is { } shown ? new PaneTarget(over, shown, shown.Location, over.Selection()) : Target();
            var made = await Extract(drop.Zip, drop.Picks, drop.Base, dest);
            if (made == null)
                return;
            var result = new OpResult();
            foreach (string path in made.Top)
                if (FileItem.Probe(path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)) is { } item)
                {
                    result.Removed.Add(path);
                    result.Added.Add(item);
                }
            ApplyResult(result, string.Equals(Norm(dest), Norm(at.Folder), StringComparison.OrdinalIgnoreCase), at);
            if (made.Rejected + made.Failed > 0)
                Toast(L.T("zip.done.partial", made.Written, made.Rejected + made.Failed));
        }
        catch (Exception ex) { App.CrashLog(ex); }
    }

    async Task OpenFromArchive(string path, bool newTab)
    {
        var at = Target();
        var made = await ExtractToTemp(path);
        if (made == null || made.Count == 0)
            return;
        string file = made[0];
        // Une archive marquée « Internet » dont la marque n'a pas pu être recopiée ne lance rien, archive imbriquée comprise.
        if (ArchivePath.TrySplit(path, out var zip, out _) && Zone.Read(zip) != null && Zone.Read(file) == null)
        {
            ArchiveMessage(L.T("zip.nozone"));
            return;
        }
        if (ArchivePath.IsZipName(file))
        {
            if (newTab)
                AddTab(file);
            else
                at.Tab.Go(file);
            return;
        }
        File.SetAttributes(file, FileAttributes.ReadOnly);       // les applications signalent ainsi la lecture seule
        Toast(L.T("zip.opencopy"));
        LaunchFile(file);
    }

    // Extrait des éléments d'une même archive (même dossier interne) dans un temporaire ; null = annulé ou échec.
    async Task<List<string>?> ExtractToTemp(params string[] paths)
    {
        if (!ArchivePath.TrySplit(paths[0], out var zip, out var first) || first.Length == 0)
            return null;
        string baseInner = Path.GetDirectoryName(first) ?? "";
        var picks = paths.Select(p => p.Substring(zip.Length + 1)).ToList();
        string folder = ArchiveTemp.NewFolder();
        var result = await Extract(zip, picks, baseInner, folder);
        if (result == null)
            ArchiveTemp.Drop(folder);
        return result?.Top;
    }

    // source = le .zip lui-même, ou un emplacement à l'intérieur.
    async Task ExtractCommand(string source, IReadOnlyList<string>? picks, bool ask, PaneTarget at)
    {
        if (!ArchivePath.TrySplit(source, out var zip, out var inner))
        {
            ArchiveMessage(L.T("zip.missing"));
            return;
        }
        string parent = Path.GetDirectoryName(zip)!;
        if (ask)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = L.T("zip.extractall"), InitialDirectory = parent };
            if (dialog.ShowDialog(this) != true)
                return;
            parent = dialog.FolderName;
        }
        if (RefuseAmbiguous(parent))
            return;
        string dest;
        try
        {
            dest = ArchiveNames.Destination(parent, zip);
        }
        catch (ArchiveException ex)
        {
            ArchiveMessage(ArchiveText(ex.Kind));
            return;
        }
        var chosen = picks?.Select(p => p.Substring(zip.Length + 1)).ToList();
        var result = await Extract(zip, chosen, chosen == null ? "" : inner, dest);
        if (result == null)
            return;
        ShowNew(dest, at);
        Toast(result.Rejected + result.Failed > 0 ? L.T("zip.done.partial", result.Written, result.Rejected + result.Failed)
            : L.T("zip.done", result.Written));
    }

    async Task<ExtractResult?> Extract(string zip, IReadOnlyList<string>? picks, string baseInner, string dest)
    {
        if (RefuseAmbiguous(dest))
            return null;
        var plan = await ArchiveWork(L.T("zip.reading"), (_, _) => ArchiveExtractor.Plan(zip, picks, baseInner));
        if (plan == null)
            return null;
        if (plan.Suspicious && !ConfirmDialog.Ask(this, L.T("zip.bomb.title"), L.T("zip.bomb", plan.Items.Count, L.Bytes(plan.Total)),
            L.T("zip.bomb.confirm")))
            return null;
        ConflictChoice? all = null;
        var journal = new ExtractJournal();
        return await ArchiveWork(L.T("zip.extracting"), (progress, token) => ArchiveExtractor.Run(plan, dest, true, path =>
        {
            if (all is { } chosen)
                return chosen;
            return Dispatcher.Invoke(() =>
            {
                var (choice, every) = AskConflict(path);
                if (every)
                    all = choice;
                return choice;
            });
        }, progress, token, journal), () => ArchiveUndoText.For(journal));
    }

    async Task CompressAsync(IReadOnlyList<string> sources, PaneTarget at)
    {
        if (sources.Count == 0 || InVirtual || Path.GetDirectoryName(sources[0]) is not { } folder || RefuseAmbiguous(folder))
            return;
        string name = sources.Count == 1 ? (Directory.Exists(sources[0]) ? Path.GetFileName(sources[0])
            : Path.GetFileNameWithoutExtension(sources[0])) : Path.GetFileName(folder.TrimEnd('\\'));
        if (string.IsNullOrEmpty(name) || name.EndsWith(':'))
            name = "Archive";
        string dest = ArchiveExtractor.Unique(Path.Combine(folder, name + ".zip"));
        var made = await ArchiveWork<string>(L.T("zip.compressing"), (progress, token) =>
        {
            ArchiveExtractor.Compress(sources, dest, progress, token);
            return dest;
        });
        if (made != null)
            ShowNew(made, at);
    }

    void ShowNew(string path, PaneTarget at)
    {
        var result = new OpResult();
        if (FileItem.Probe(path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)) is { } item)
        {
            result.Removed.Add(path);
            result.Added.Add(item);
        }
        ApplyResult(result, true, at);
    }

    // Travail hors thread UI avec progression annulable (la fenêtre n'apparaît que si cela dure) et messages clairs.
    // left : après un échec ou une annulation, ce qui n'a pas pu être remis en état (null = rien à signaler).
    async Task<T?> ArchiveWork<T>(string title, Func<IProgress<ArchiveProgress>, CancellationToken, T> work, Func<string?>? left = null)
        where T : class
    {
        using var busy = FileOps.Busy();
        using var cts = new CancellationTokenSource();
        var bar = new ProgressBar { Height = 6, Maximum = 1000, Margin = new Thickness(0, M3.Sp2, 0, M3.Sp3) };
        var detail = UI.Text("", M3.FontSmall, UI.Label);
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        var cancel = UI.Flat(L.T("cancel"), 36, new CornerRadius(M3.Small));
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        cancel.Padding = new Thickness(M3.Sp4, 0, M3.Sp4, 0);
        cancel.Click += (_, _) => cts.Cancel();
        var win = Card(title, detail, bar, cancel);
        var progress = new Progress<ArchiveProgress>(p =>
        {
            bar.Value = p.Total > 0 ? p.Done * 1000.0 / p.Total : 0;
            detail.Text = p.Name;
        });
        void Stop(object? s, EventArgs e) => cts.Cancel();
        Closed += Stop;
        try
        {
            var task = Task.Run(() => work(progress, cts.Token));
            if (await Task.WhenAny(task, Task.Delay(400)) != task && !closed && IsVisible)
                win.Show();
            return await task;
        }
        catch (OperationCanceledException)
        {
            if (left?.Invoke() is { } note)
                ArchiveMessage(L.T("zip.cancelled") + "\n\n" + note);
            else
                Toast(L.T("zip.cancelled"));
        }
        catch (ArchiveException ex) { Failed(ArchiveText(ex.Kind)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Failed(L.T("op.failed", ex.Message));
        }
        finally
        {
            Closed -= Stop;
            win.Close();
        }
        return null;

        void Failed(string text) => ArchiveMessage(left?.Invoke() is { } note ? text + "\n\n" + note : text);
    }

    internal static string ArchiveText(ArchiveError kind) => L.T(kind switch
    {
        ArchiveError.Encrypted => "zip.err.encrypted",
        ArchiveError.TooManyEntries => "zip.err.toomany",
        ArchiveError.NoSpace => "zip.err.space",
        ArchiveError.Unsafe => "zip.err.unsafe",
        _ => "zip.err.corrupt"
    });

    void ArchiveMessage(string text)
    {
        if (!closed)
            ConfirmDialog.Ask(this, L.T("zip.title"), text, "OK");
    }

    Window Card(string title, params UIElement[] body)
    {
        var stack = new StackPanel();
        stack.Children.Add(UI.Text(title, M3.FontTitle, UI.White, true));
        foreach (var e in body)
            stack.Children.Add(e);
        return new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = 440,
            ShowInTaskbar = false,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            Owner = IsVisible ? this : null,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = M3.Body,
            Content = new Border
            {
                Background = UI.T(M3Role.SurfaceHigh),
                CornerRadius = new CornerRadius(M3.Normal),
                BorderBrush = UI.Hairline,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(M3.Sp5),
                Margin = new Thickness(12),
                Child = stack
            }
        };
    }

    (ConflictChoice Choice, bool All) AskConflict(string path)
    {
        var choice = ConflictChoice.Cancel;
        var message = UI.Text(L.T("zip.conflict", Path.GetFileName(path)), M3.FontSmall, UI.Label);
        message.TextWrapping = TextWrapping.Wrap;
        message.Margin = new Thickness(0, M3.Sp2, 0, M3.Sp3);
        var every = new CheckBox { Content = L.T("zip.conflict.all"), Foreground = UI.White, Margin = new Thickness(0, 0, 0, M3.Sp3) };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var win = Card(L.T("zip.title"), message, every, buttons);
        void Add(string text, ConflictChoice value)
        {
            var b = UI.Flat(text, 36, new CornerRadius(M3.Small));
            b.Padding = new Thickness(M3.Sp3, 0, M3.Sp3, 0);
            b.Click += (_, _) => { choice = value; win.Close(); };
            buttons.Children.Add(b);
        }
        Add(L.T("zip.replace"), ConflictChoice.Replace);
        Add(L.T("zip.skip"), ConflictChoice.Skip);
        Add(L.T("zip.keepboth"), ConflictChoice.KeepBoth);
        Add(L.T("cancel"), ConflictChoice.Cancel);
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        win.ShowDialog();
        return (choice, every.IsChecked == true && choice != ConflictChoice.Cancel);
    }
}
