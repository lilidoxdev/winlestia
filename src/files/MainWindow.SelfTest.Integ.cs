#if WINLESTIA_SELFTEST
// WINLESTIA_FILES_SELFTEST=integ : modules reliés à la fenêtre, lot par lot, sur un dossier temporaire et hors écran (aucune
// souris réelle).
// WINLESTIA_FILES_INTEG="0,1" choisit les lots. Résultats PASS/FAIL dans selftest.log.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    internal static Action<MenuSession>? MenuProbe;
    string integRoot = "";

    async Task IntegTest()
    {
        integRoot = Path.Combine(Path.GetTempPath(), "Winlestia-integ-" + Environment.ProcessId);
        try
        {
            Directory.CreateDirectory(integRoot);
            await WaitLoaded();
            FileOps.Quiet = FileOps.NoBin = true;
            string only = Environment.GetEnvironmentVariable("WINLESTIA_FILES_INTEG") ?? "";
            foreach (var (id, step) in IntegSteps())
            {
                if (only.Length > 0 && !only.Split(',').Contains(id))
                    continue;
                T("LOT " + id);
                try { await step(); }
                catch (Exception ex) { Check("lot " + id + " sans exception", false, ex.ToString()); }
            }
        }
        catch (Exception ex) { T("FAIL exception " + ex); }
        T($"END integ fails={testFails}");
        try { Directory.Delete(integRoot, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { T("nettoyage : " + ex.Message); }
        App.Quitting = true;
        Application.Current.Shutdown();
    }

    // Contenu d'archive de plus de 16 Mo : aucun CF_HDROP, seul le format privé permet le dépôt dans l'autre volet.
    async Task IntegArchive()
    {
        Directory.CreateDirectory(Path.Combine(integRoot, "arrivee"));
        string dir = await OpenFixture("arc", "voisin.txt"), zip = Path.Combine(dir, "gros.zip");
        var noise = new byte[17 << 20];
        new Random(7).NextBytes(noise);
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        using (var s = z.CreateEntry("lourd.bin").Open())
            s.Write(noise);
        string dest = Path.Combine(integRoot, "arrivee");
        Width = 1300;
        if (!dual)
            ToggleDual();
        await Task.Delay(200);
        SelectPane(panes[0]);
        Active.Go(zip);
        await WaitLoaded();
        SelectPane(panes[1]);
        Active.Go(dest);
        await WaitLoaded();
        SelectPane(panes[0]);
        UpdateLayout();
        var offer = ArchiveExtractor.ForDrag(zip, new[] { "lourd.bin" }, "", TimeSpan.FromSeconds(1));
        Check("(arc) gros contenu : fichiers virtuels", offer.Data != null && ReadFiles(offer.Data).Length == 0, offer.Kind.ToString());
        if (offer.Data == null)
            return;
        NPoint At(FilePane pane)
        {
            var p = pane.PointToScreen(new Point(pane.ActualWidth / 2, pane.ActualHeight * .7));
            return new NPoint { X = (int)p.X, Y = (int)p.Y };
        }
        Check("(arc) refusé dans l'archive elle-même", DndEnter(offer.Data, 0, At(panes[0]), 7) == 0);
        Check("(arc) l'autre volet accepte une copie", DndOver(0, At(panes[1]), 7, false) == DROPEFFECT_COPY,
            $"{dndArchive} / {SpotAt(At(panes[1]))} / {dual} {panes.Count(p => p.IsVisible)} {panes[1].Tab?.Location} {ActualWidth}");
        LastDrop = Task.CompletedTask;
        int got = DndDrop(offer.Data, 0, At(panes[1]), 7);
        await LastDrop;
        string made = Path.Combine(dest, "lourd.bin");
        Check("(arc) déposé intact dans l'autre volet", got == DROPEFFECT_COPY && File.Exists(made)
            && File.ReadAllBytes(made).AsSpan().SequenceEqual(noise));
        Check("(arc) la liste d'arrivée le montre", await Until(() => panes[1].Tab!.Find(made) != null));
        ToggleDual();
    }

    IEnumerable<(string, Func<Task>)> IntegSteps()
    {
        yield return ("0", Integ0);
        yield return ("1", Integ1);
        yield return ("2", Integ2);
        yield return ("3", Integ3);
        yield return ("4", Integ4);
        yield return ("5", Integ5);
        yield return ("6a", Integ6A);
        yield return ("6b", Integ6B);
        yield return ("6c", Integ6C);
        yield return ("6d", Integ6D);
        yield return ("6e", Integ6E);
        yield return ("7", Integ7);
        yield return ("arc", IntegArchive);
        yield return ("8", Integ8);
        yield return ("9", Integ9);
        yield return ("10", Integ10);
    }

    // Dossier de fixtures propre à une étape, ouvert dans le volet actif.
    async Task<string> OpenFixture(string name, params string[] files)
    {
        string dir = Path.Combine(integRoot, name);
        Directory.CreateDirectory(dir);
        foreach (var f in files)
        {
            if (f.EndsWith('\\'))
                Directory.CreateDirectory(Path.Combine(dir, f));
            else
                File.WriteAllText(Path.Combine(dir, f), f);
        }
        Active.Go(dir);
        await WaitLoaded();
        await Task.Delay(PauseAnimationMs);
        return dir;
    }

    static IEnumerable<T1> Tree<T1>(DependencyObject root) where T1 : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is T1 t)
                yield return t;
            foreach (var d in Tree<T1>(c))
                yield return d;
        }
    }

    static async Task<bool> Until(Func<bool> ok, int ms = 4000)
    {
        for (int t = 0; t < ms; t += 50)
        {
            if (ok())
                return true;
            await Task.Delay(50);
        }
        return ok();
    }

    // Une seconde de silence, lisible par MediaElement.
    static byte[] Silence()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int n = 8000 * 20;
        w.Write("RIFF"u8); w.Write(36 + n); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(8000); w.Write(8000); w.Write((short)1); w.Write((short)8); w.Write("data"u8); w.Write(n);
        w.Write(Enumerable.Repeat((byte)128, n).ToArray());
        return ms.ToArray();
    }

    async Task Integ1()
    {
        string dir = await OpenFixture("lot1", "a.txt", "b.txt", "sous\\");
        foreach (var n in new[] { "son.wav", "son2.wav" })
            File.WriteAllBytes(Path.Combine(dir, n), Silence());
        Active.Reload();
        await WaitLoaded();
        Width = 1300;
        await Task.Delay(200);
        Check("(1) aperçu masqué au départ", !PreviewShown);
        HandleKey(Key.P, ModifierKeys.Alt);
        UpdateLayout();
        Check("(1) Alt+P montre l'aperçu", PreviewShown && preview!.Mode == PreviewMode.Preview
            && preview.ActualWidth >= PreviewPane.MinimumWidth);
        Mark(ActivePane, "a.txt");
        await Until(() => !preview!.IsLoading);
        Check("(1) l'aperçu suit la sélection", Tree<System.Windows.Controls.TextBlock>(preview!).Any(t => t.Text == "a.txt"));
        HandleKey(Key.P, ModifierKeys.Alt | ModifierKeys.Shift);
        Check("(1) Alt+Maj+P passe aux détails", PreviewShown && preview!.Mode == PreviewMode.Details);
        Mark(ActivePane);
        Check("(1) détails du dossier sans sélection",
            await Until(() => Tree<System.Windows.Controls.TextBox>(preview!).Any(t => t.Text == "lot1")));
        HandleKey(Key.P, ModifierKeys.Alt);
        SizePreview(400);
        UpdateLayout();
        Check("(1) largeur mémorisée", preview!.ActualWidth is > 398 and < 402
            && FilesSettings.Data.PreviewWidth == 400, $"{preview.ActualWidth}");
        Width = 760;
        await Task.Delay(200);
        Check("(1) trop étroit : masqué, le contenu garde sa place", !PreviewShown && list.ActualWidth > 300);
        Width = 1300;
        await Task.Delay(200);
        Check("(1) revient avec la largeur", PreviewShown);

        foreach (var (name, act) in new (string, Func<Task>)[]
        {
            ("suppression", () => DeleteAsync(Selection(), false)),
            ("renommage", async () => await FileOps.Rename(Hwnd, Path.Combine(dir, "son2.wav"), "autre.wav", WatchSet()))
        })
        {
            string file = name == "suppression" ? "son.wav" : "son2.wav";
            Mark(ActivePane, file);
            await Until(() => !preview!.IsLoading);
            UpdateLayout();
            var play = Tree<System.Windows.Controls.Button>(preview!).FirstOrDefault(b =>
                System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(PreviewText.T("play"), StringComparison.Ordinal));
            Check($"(1) bouton Lire ({name})", play != null);
            play?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(600);
            Check($"(1) lecture en cours ({name})", Tree<System.Windows.Controls.MediaElement>(preview!).Any());
            await act();
            Check($"(1) {name} pendant la lecture", !File.Exists(Path.Combine(dir, file)));
        }
        HandleKey(Key.P, ModifierKeys.Alt);
        Check("(1) Alt+P referme", !PreviewShown);
        Width = Metrics.DefaultWidth;
    }

    async Task Integ0()
    {
        string dir = await OpenFixture("lot0", "a.txt", "b.txt", "cible\\");
        // « Afficher plus d'options » : exactement l'élément cliqué, la sélection de la liste n'est jamais visée
        foreach (var mark in new[] { new[] { "a.txt", "b.txt" }, Array.Empty<string>() })
        {
            Mark(ActivePane, mark);
            foreach (string outside in new[] { @"C:\", Path.Combine(dir, "cible") })
            {
                MenuSession? seen = null;
                string[] verbs = Array.Empty<string>();
                MenuProbe = s =>
                {
                    seen = s;
                    verbs = s.Menu.Enumerate(false).Select(v => v.verb).ToArray();
                };
                await RunContext(CxMore, Selection(), mark.Length == 0, outside);
                Check($"(0a) menu du shell sur {outside}, {mark.Length} sélectionné(s)", seen is { Background: false, Outside: true }
                    && seen.Sel.Count == 1 && seen.Sel[0].FullPath == outside, seen == null ? "aucun menu"
                    : string.Join("|", seen.Sel.Select(i => i.FullPath)));
                Check("(0a) pas de renommage proposé hors de la liste", !verbs.Contains("rename"), string.Join(",", verbs.Take(30)));
                if (outside.Length == 3)
                    Check("(0a) un lecteur n'offre pas Supprimer", !verbs.Contains("delete"));
            }
        }
        using (var s = BuildMenu(new List<FileItem> { PathItem(Path.Combine(dir, "cible")) }, false, false, true)!)
        {
            Mark(ActivePane, "a.txt", "b.txt");
            uint del = s.Menu.Enumerate(false).First(v => v.verb == "delete").id;
            await ExecuteMenuCommand(s, del, default, false);
            Check("(0a) Supprimer touche la cible et laisse la sélection", !Directory.Exists(Path.Combine(dir, "cible"))
                && File.Exists(Path.Combine(dir, "a.txt")) && File.Exists(Path.Combine(dir, "b.txt")));
        }
        MenuProbe = null;

        // ouverture différée : la réponse vient après l'affichage réel
        string one = Path.Combine(integRoot, "un"), two = Path.Combine(integRoot, "deux");
        Directory.CreateDirectory(one);
        Directory.CreateDirectory(two);
        Task<bool>? inner = null;
        bool early = true;
        void Nested(object? s, EventArgs e)
        {
            if (inner != null)
                return;
            inner = ShowAt(two);
            early = inner.IsCompleted;
        }
        var watch = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TitleProperty, typeof(Window));
        watch.AddValueChanged(this, Nested);
        bool outer = await ShowAt(one);
        watch.RemoveValueChanged(this, Nested);
        Check("(0c) demande externe montrée", outer);
        Check("(0c) demande différée répondue après son affichage", inner != null && !early && await inner
            && Active.Location == two, Title);
        while (tabs.Count > 1)
            CloseTab(tabs[^1]);

        // marge égale sur les quatre côtés, fenêtre agrandie comprise
        var root = (FrameworkElement)frame.Children[0];
        Thickness Edges()
        {
            UpdateLayout();
            var p = root.TranslatePoint(new Point(0, 0), frame);
            return new Thickness(p.X, p.Y, frame.ActualWidth - p.X - root.ActualWidth, frame.ActualHeight - p.Y - root.ActualHeight);
        }
        Check("(marge) quatre côtés égaux", Edges() == new Thickness(Metrics.WindowPad), Edges().ToString());
        WindowState = WindowState.Maximized;
        await Task.Delay(400);
        Check("(marge) agrandie : égaux aussi", Edges() == new Thickness(Metrics.WindowPad), Edges().ToString());
        WindowRect(Hwnd, out var r);
        Check("(marge) agrandie : débordement rendu", frame.Margin.Left > 0
            || r.Left >= 0, $"{frame.Margin} fenêtre {r.Left},{r.Top},{r.Right},{r.Bottom}");
        WindowState = WindowState.Normal;
        await Task.Delay(300);
        Check("(marge) restaurée", frame.Margin == new Thickness());
    }
}
#endif
