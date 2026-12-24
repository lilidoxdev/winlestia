// Banc d'intégration, lot 6 : saisie d'un nom, onglets, plusieurs fenêtres.
#if WINLESTIA_SELFTEST
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace WinlestiaFiles;

public partial class MainWindow
{
    async Task Integ6C()
    {
        string dir = await OpenFixture("lot6c", "alpha.txt", "Été long.txt", "ete court.txt", "zoo.txt", "a\\", "b\\", "c\\");
        string At(string n) => Path.Combine(dir, n);
        string Picked() => string.Join(",", Selection().Select(i => i.Name));
        list.UnselectAll();
        int clock = Environment.TickCount;
        ActivePane.TypeTo("z", clock);
        Check("(6c) une lettre sélectionne", Picked() == "zoo.txt", Picked());
        ActivePane.TypeTo("e", clock += 2000);
        ActivePane.TypeTo("t", clock += 50);
        ActivePane.TypeTo("e", clock += 50);
        ActivePane.TypeTo(" ", clock += 50);
        ActivePane.TypeTo("l", clock += 50);
        Check("(6c) nom avec espace et accent", Picked() == "Été long.txt", Picked());
        Check("(6c) taper ne filtre pas", Active.Filter.Length == 0 && filterBox.Text.Length == 0);

        // onglets
        string Order() => string.Join(",", tabs.Select(v => Path.GetFileName(v.Active.Location)));
        async Task Open(string n)
        {
            AddTab(At(n));
            await WaitLoaded();
        }
        await Open("a");
        await Open("b");
        await Open("c");
        Active.Go(At("a"));
        await WaitLoaded();
        Active.Back();
        await WaitLoaded();
        Check("(6c) ordre de départ", Order() == "lot6c,a,b,c", Order());
        MoveTab(tabs[3], 1);
        Check("(6c) réordonner", Order() == "lot6c,c,a,b" && tabStrip.Children.IndexOf(tabs[1].Pill) == 1, Order());
        CloseTab(tabs[1]);
        Check("(6c) fermer", Order() == "lot6c,a,b", Order());
        HandleKey(Key.T, ModifierKeys.Control | ModifierKeys.Shift);
        await WaitLoaded();
        Check("(6c) Ctrl+Maj+T : même place, même historique", Order() == "lot6c,c,a,b" && activeView == tabs[1] && Active.CanForward
            && !Active.CanBack, Order());
        Active.Forward();
        await WaitLoaded();
        Check("(6c) Suivant repart de l'historique rouvert", Active.Location == At("a"), Active.Location);
        DuplicateTab(tabs[3]);
        await WaitLoaded();
        Check("(6c) dupliquer à côté", Order() == "lot6c,a,a,b,b", Order());
        HandleKey(Key.D1, ModifierKeys.Control);
        Check("(6c) Ctrl+1", activeView == tabs[0]);
        HandleKey(Key.D9, ModifierKeys.Control);
        Check("(6c) Ctrl+9 : le dernier", activeView == tabs[^1]);
        await WithMenu(() => ShowTabMenu(tabs[1]), _ => TabCloseOthers);
        Check("(6c) fermer les autres", Order() == "a", Order());

        // plusieurs fenêtres
        await Open("b");
        var other = DetachTab(activeView);
        Check("(6c) détacher ouvre une fenêtre", other is { IsVisible: true } && tabs.Count == 1 && Windows().Count == 2);
        if (other == null)
            return;
        await Until(() => other.Active.State != LoadState.Loading && other.Active.Location == At("b"));
        Check("(6c) la fenêtre détachée montre le dossier", other.Active.Location == At("b") && other.tabs.Count == 1);
        Check("(6c) elle ne recouvre pas la première", other.Left != Left || other.Top != Top, $"{Left},{Top} / {other.Left},{other.Top}");
        Application.Current.MainWindow = other;
        var asked = Application.Current.MainWindow as MainWindow;
        await asked!.ShowAt(At("c"));
        Check("(6c) une demande externe va à la dernière active", other.tabs.Count == 2 && tabs.Count == 1);

        // suppression faite ici, annulée là-bas : un seul journal
        Active.Go(dir);
        await WaitLoaded();
        FileOps.Quiet = true;
        try
        {
            string extra = At("zoo2.txt");
            var made = await MakeLinksAsync(new[] { At("zoo.txt") }, Target());
            string link = At(ShortcutOps.LinkName(At("zoo.txt")));
            bool there = File.Exists(link);
            await other.UndoAsync();
            Check("(6c) Ctrl+Z commun aux fenêtres", there && !File.Exists(link) && File.Exists(At("zoo.txt")), made?.Error ?? extra);
            Check("(6c) l'autre fenêtre suit le dossier", await Until(() => Active.Find(link) == null, 8000));
        }
        finally { FileOps.Quiet = false; }

        // archive de plus de 16 Mo déposée d'une fenêtre à l'autre
        string zip = At("gros.zip");
        var noise = new byte[17 << 20];
        new Random(9).NextBytes(noise);
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        using (var s = z.CreateEntry("lourd.bin").Open())
            s.Write(noise);
        other.Active.Go(At("c"));
        await Until(() => other.Active.State != LoadState.Loading);
        other.UpdateLayout();
        var offer = ArchiveExtractor.ForDrag(zip, new[] { "lourd.bin" }, "", TimeSpan.FromSeconds(1));
        var middle = other.ActivePane.PointToScreen(new Point(other.ActivePane.ActualWidth / 2, other.ActivePane.ActualHeight * .7));
        var spot = new NPoint((int)middle.X, (int)middle.Y);
        int hover = other.DndEnter(offer.Data!, 0, spot, 7);
        other.LastDrop = Task.CompletedTask;
        int drop = other.DndDrop(offer.Data!, 0, spot, 7);
        await other.LastDrop;
        string landed = At("c\\lourd.bin");
        Check("(6c) archive déposée dans l'autre fenêtre", hover == DROPEFFECT_COPY && drop == DROPEFFECT_COPY && File.Exists(landed)
            && File.ReadAllBytes(landed).AsSpan().SequenceEqual(noise), hover + "/" + drop);

        // éjection : toutes les fenêtres quittent le lecteur
        LeaveDrive(At("c"));
        Check("(6c) libérer un lecteur vaut pour toutes les fenêtres",
            other.AllTabs.All(t => !t.Location.StartsWith(At("c"), StringComparison.OrdinalIgnoreCase)));

        other.Close();
        await Until(() => Windows().Count == 1);
        Check("(6c) fermer une fenêtre laisse l'autre vivre", !closed && IsVisible && Application.Current.MainWindow == this);
        Check("(6c) place enregistrée", File.Exists(PlacementFile));
    }
}
#endif
