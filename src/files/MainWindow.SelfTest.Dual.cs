#if WINLESTIA_SELFTEST
// WINLESTIA_FILES_SELFTEST=dual : double volet sur un dossier de fixtures (premier argument). Résultats PASS/FAIL dans selftest.log.
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    const int DualWide = 1200, DualTall = 760, DualNarrow = 660, DualBigFolder = 3000;

    async Task WaitPanes()
    {
        await WaitFor(() => panes.Where(p => p.Shown).All(p => p.Tab is { State: not LoadState.Loading }));
        await Task.Delay(PauseAnimationMs);
    }

    static bool Shows(FilePane pane, string name) => pane.Tab is { } tab && tab.Items.Any(i => i.Name == name);
    static bool Marked(FilePane pane, params string[] names) =>
        pane.List.SelectedItems.Cast<FileItem>().Select(i => i.Name).OrderBy(n => n).SequenceEqual(names.OrderBy(n => n));
    static void Mark(FilePane pane, params string[] names) =>
        pane.List.Select(pane.Tab!.Items.Where(i => names.Contains(i.Name)).ToList());

    async Task DualTest()
    {
        try { await DualSteps(); }
        catch (Exception ex)
        {
            T("FAIL exception " + ex);
            Close();
        }
    }

    async Task DualSteps()
    {
        await WaitLoaded();
        string F = Path.Combine(Fixture(), "dual"), left = Path.Combine(F, "gauche"), right = Path.Combine(F, "droite"),
            big = Path.Combine(F, "gros");
        foreach (var dir in new[] { left, right, big })
            Directory.CreateDirectory(dir);
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt", "d.txt" })
            File.WriteAllText(Path.Combine(left, name), name);
        File.WriteAllText(Path.Combine(right, "r.txt"), "r");
        for (int i = 0; i < DualBigFolder; i++)
            File.WriteAllText(Path.Combine(big, $"n{i:0000}.txt"), "");
        T("START dual " + F);
        FileOps.Quiet = true;
        Width = DualWide;
        Height = DualTall;
        Left = Top = Metrics.Gap;
        Activate();
        Active.Go(left);
        await WaitLoaded();
        void Press(Key k, ModifierKeys m = ModifierKeys.None) => HandleKey(k, m);

        // ---- 1. bascule ----
        Press(Key.F6);
        await WaitPanes();
        var p0 = panes[0];
        var p1 = panes[^1];
        Check("(1) F6 shows two panes on the same folder", panes.Count == 2 && p0.Shown && p1.Shown && p1.Tab?.Location == left
            && DualVisible);
        Check("(1) remembered", File.ReadAllText(Path.Combine(FilesSettings.Dir, "settings.json")).Contains("dualPane"));
        Check("(1) both watched, two distinct messages", p0.Watch.Id != 0 && p1.Watch.Id != 0 && p0.Watch.Id != p1.Watch.Id);
        list.Focus();
        Press(Key.Tab);
        Check("(1) Tab changes the active pane", IsActivePane(p1));
        Press(Key.Tab);
        Check("(1) Tab comes back", IsActivePane(p0));

        // ---- 2. même dossier dans les deux volets ----
        File.WriteAllText(Path.Combine(left, "externe.txt"), "");
        Check("(2) an outside change reaches both panes", await WaitFor(() => Shows(p0, "externe.txt") && Shows(p1, "externe.txt")));
        Mark(p1, "b.txt");
        await DeleteAsync(new[] { p0.Tab!.Items.First(i => i.Name == "a.txt") }, false, Target());
        Check("(2) a deletion leaves both lists", await WaitFor(() => !Shows(p0, "a.txt") && !Shows(p1, "a.txt")));
        Check("(2) the other pane keeps its selection", Marked(p1, "b.txt"));
        p1.Tab!.Go(right);
        await WaitPanes();
        Check("(2) panes navigate separately", p0.Tab!.Location == left && p1.Tab.Location == right);

        // ---- 3. l'opération reste dans son volet d'origine ----
        SelectPane(p0);
        Mark(p0, "b.txt");
        var copy = SendToOtherAsync(false);
        SelectPane(p1);
        await copy;
        Check("(3) copy to the other pane, active pane changed meanwhile", File.Exists(Path.Combine(right, "b.txt"))
            && File.Exists(Path.Combine(left, "b.txt")) && Shows(p1, "b.txt") && Marked(p1, "b.txt") && Marked(p0, "b.txt"));
        SelectPane(p0);
        Mark(p0, "c.txt");
        var move = SendToOtherAsync(true);
        SelectPane(p1);
        p0.Tab!.Go(big);
        await move;
        await WaitPanes();
        Check("(3) move, origin pane left its folder meanwhile", File.Exists(Path.Combine(right, "c.txt"))
            && !File.Exists(Path.Combine(left, "c.txt")) && Shows(p1, "c.txt") && !Shows(p0, "c.txt")
            && p0.Tab.Items.Count == DualBigFolder);
        p0.Tab.Go(left);
        await WaitPanes();
        SelectPane(p0);
        var made = NewFolderAsync(Target());
        SelectPane(p1);
        await made;
        Check("(3) new folder created in the pane that asked", Directory.GetDirectories(left).Length == 1
            && Directory.GetDirectories(right).Length == 0
            && p0.Tab.Items.Any(i => i.IsDir) && !p1.Tab.Items.Any(i => i.IsDir));
        CancelRename();
        p0.CancelRename();
        SelectPane(p1);
        await DropFilesAsync(new[] { Path.Combine(right, "r.txt") }, left, true, p0);
        Check("(3) dropped from one pane into the other", Shows(p0, "r.txt") && !Shows(p1, "r.txt") && Marked(p0, "r.txt"));
        await WaitFor(() => journal.NextUndo != null);
        await UndoAsync();
        Check("(3) undo brings it back in both lists", await WaitFor(() => !Shows(p0, "r.txt") && Shows(p1, "r.txt")));

        // même trajet par la vraie cible OLE : le vide de la liste du volet 0, avec r.txt du volet 1
        using (var si = ShellItems.Of(new[] { Path.Combine(right, "r.txt") }))
        {
            var data = si!.ManagedDataObject(Hwnd)!;
            var free = ScreenPt(p0.List, 200, p0.List.ActualHeight - 60);
            int effect = 3;
            ((IDropTarget)dropTarget!).DragEnter(data, 0, free, ref effect);
            int over = effect;
            effect = 3;
            ((IDropTarget)dropTarget!).Drop(data, 0, free, ref effect);
            await LastDrop;
            Check("(3) OLE drop over the other pane's empty area moves the file there", over == 2
                && await WaitFor(() => Shows(p0, "r.txt") && !Shows(p1, "r.txt"))
                && File.Exists(Path.Combine(left, "r.txt")), $"effect {over}");
        }
        await WaitFor(() => journal.NextUndo != null);
        await UndoAsync();
        await WaitFor(() => !Shows(p0, "r.txt") && Shows(p1, "r.txt"));

        // glisser réel, de la ligne r.txt vers le bas (vide) de l'autre liste
        Mark(p1, "r.txt");
        p1.List.UpdateLayout();
        var row = (FrameworkElement)p1.List.ItemContainerGenerator.ContainerFromItem(p1.Tab.Items.First(i => i.Name == "r.txt"));
        Topmost = true; // la fenêtre du banc seulement, le temps du geste : le poste sert pendant les essais
        await Task.Delay(PauseAnimationMs);
        string covered = await MouseDrag(ScreenPt(row, 60, row.ActualHeight / 2), ScreenPt(p0.List, 200, p0.List.ActualHeight - 60));
        if (covered.Length > 0)
            T("SKIP (3) real mouse drag from one pane to the other" + covered);
        else
            Check("(3) real mouse drag from one pane to the other", await WaitFor(() => Shows(p0, "r.txt") && !Shows(p1, "r.txt"))
                && File.Exists(Path.Combine(left, "r.txt")));
        Topmost = false;
        SelectPane(p0);
        p0.BeginRename(p0.Tab.Items.First(i => i.Name == "d.txt"));
        p0.RenameBox.Text = "d2.txt";
        SelectPane(p1);
        Check("(3) a rename is committed in its own pane when the other one is chosen", await WaitFor(() => Shows(p0, "d2.txt")
            && !Shows(p0, "d.txt"))
            && File.Exists(Path.Combine(left, "d2.txt")) && IsActivePane(p1));

        // ---- 4. fenêtre étroite puis large ----
        SelectPane(p1);
        Mark(p0, "b.txt", "d2.txt");
        var tab0 = p0.Tab!;
        Width = DualNarrow;
        await WaitFor(() => !DualVisible);
        await WaitPanes();
        Check("(4) narrow: only the active pane, still dual", Dual && p1.Shown && !p0.Shown && !p0.IsVisible && IsActivePane(p1));
        Check("(4) hidden pane: no watch, nothing attached", p0.Watch.Id == 0 && p0.Tab == null && tab0.Stale && p1.Watch.Id != 0);
        File.WriteAllText(Path.Combine(left, "pendant.txt"), "");
        await Task.Delay(PauseDebounceMs);
        Check("(4) hidden folder is not refreshed", tab0.Items.All(i => i.Name != "pendant.txt"));
        SwitchPane();
        await WaitPanes();
        Check("(4) narrow: switching shows the other one", p0.Shown && !p1.Shown && IsActivePane(p0));
        Check("(4) it is read again on return", await WaitFor(() => Shows(p0, "pendant.txt")));
        Check("(4) its selection is back", Marked(p0, "b.txt", "d2.txt"));
        await SendToOtherAsync(false);
        Check("(4) narrow: copy to the hidden pane's folder", File.Exists(Path.Combine(right, "d2.txt")) && !p1.Shown && IsActivePane(p0));
        Width = DualWide;
        await WaitFor(() => DualVisible);
        await WaitPanes();
        Check("(4) wide: both back, same folders, active kept", p0.Shown && p1.Shown && IsActivePane(p0) && p0.Tab?.Location == left
            && p1.Tab?.Location == right && p0.Watch.Id != 0 && p1.Watch.Id != 0);
        Check("(4) the copy made while hidden is listed", await WaitFor(() => Shows(p1, "d2.txt")));

        await Task.Delay(8000);
        var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        await Task.Delay(10000);
        double used = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds;
        Check("(4) idle CPU ~0 with two panes", used < 100, $"{used:F0} ms / 10 s");

        // ---- 5. fermeture pendant un chargement ----
        var gone = await CloseWhileLoading(big);
        await Task.Delay(PauseDebounceMs);
        for (int i = 0; i < 4; i++)
        {
            await Task.Delay(PauseAnimationMs);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Check("(5) closed while loading: both folders are collected", gone.All(w => !w.IsAlive),
            string.Join(",", gone.Select(w => w.IsAlive)));
        Check("(5) the remaining tab is intact", p0.Tab?.Location == left && p1.Tab?.Location == right && Shows(p0, "b.txt"));

        // ---- 6. retour à un seul volet depuis le second ----
        SelectPane(p1);
        Mark(p1, "c.txt");
        Press(Key.F6);
        await WaitPanes();
        Check("(6) one pane again, on the folder that was active", !Dual && p0.Shown && !p1.Shown && p0.Tab?.Location == right
            && Marked(p0, "c.txt"),
            $"{p0.Tab?.Location} {p0.List.SelectedItems.Count}");
        Check("(6) hidden pane released", p1.Watch.Id == 0 && p1.Tab == null);
        Press(Key.F6);
        await WaitPanes();
        Check("(6) F6 finds the other folder again", p0.Tab?.Location == right && p1.Tab?.Location == left);
        OpenInOther(big);
        await WaitPanes();
        Check("(6) open in the other pane", p1.Tab?.Location == big && p0.Tab?.Location == right && IsActivePane(p0));

        // ---- 7. colonnes ----
        Width = DualWide;
        await Task.Delay(PauseAnimationMs);
        Check("(7) names stay readable", panes.All(p => p.List.ActualWidth >= Metrics.PaneMin - Metrics.Gap),
            string.Join(",", panes.Select(p => p.List.ActualWidth)));

        Press(Key.F6);
        await WaitPanes();
        T($"DONE fails={testFails}");
        Close();
    }

    static NPoint ScreenPt(FrameworkElement on, double x, double y)
    {
        var at = on.PointToScreen(new Point(x, y));
        return new NPoint { X = (int)at.X, Y = (int)at.Y };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    async Task<WeakReference[]> CloseWhileLoading(string path)
    {
        var view = AddTab(path);
        await Task.Yield();
        SelectPane(1);
        var refs = view.Folders.Select(f => new WeakReference(f)).ToArray();
        CloseTab(view);
        return refs;
    }
}
#endif
