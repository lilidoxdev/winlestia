// Banc d'intégration, lot 6 : Nouveau, raccourcis, glisser droit, lecteurs. Aucun vrai lecteur, aucune fenêtre de Windows.
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace WinlestiaFiles;

public partial class MainWindow
{
    static IEnumerable<NativeMenu.Item> Flat(IEnumerable<NativeMenu.Item?> items) =>
        items.Where(i => i != null).SelectMany(i => i!.Sub == null ? new[] { i } : Flat(i.Sub).Prepend(i));

    // Ouvre un menu au banc et rend le choix voulu ; le modèle vu est renvoyé.
    async Task<List<NativeMenu.Item>> WithMenu(Action open, Func<List<NativeMenu.Item>, uint> choose)
    {
        List<NativeMenu.Item>? seen = null;
        NativeMenu.Probe = items =>
        {
            seen = Flat(items).ToList();
            return choose(seen);
        };
        try
        {
            open();
            await Until(() => seen != null);
        }
        finally { NativeMenu.Probe = null; }
        return seen ?? new();
    }

    async Task Integ6A()
    {
        string dir = await OpenFixture("lot6a", "source.txt", "autre.txt", "cible\\", "cible\\deja.txt");
        string At(string n) => Path.Combine(dir, n);
        string target = At("cible");
        var wizard = NewItems.ShortcutWizard;
        NewItems.ShortcutWizard = _ => true;
        var pick = ShortcutOps.PickFolder;
        var ask = AskRightDrop;
        FileOps.Quiet = true;
        try
        {
            await NewItems.LoadAsync();
            var menu = await WithMenu(() => Fire(ShowNewMenuAsync), _ => 0);
            Check("(6a) menu Nouveau : dossier en tête, raccourci, documents", menu.Count > 2 && menu[0].Id == CxNewFolder
                && NewItems.Cached.Any(m => m.Kind == NewItemKind.Shortcut)
                && NewItems.Cached.Any(m => m.Extension == ".txt"), string.Join(",", menu.Select(m => m.Text)));
            int text = NewItems.Cached.ToList().FindIndex(m => m.Extension == ".txt");
            if (text >= 0)
            {
                int before = Directory.GetFiles(dir).Length;
                await RunContext(CxNewBase + (uint)text, Array.Empty<FileItem>(), true);
                string? made = Directory.GetFiles(dir).FirstOrDefault(p => Path.GetFileName(p) is not ("source.txt" or "autre.txt"));
                Check("(6a) document créé et son nom proposé", made != null && Directory.GetFiles(dir).Length == before + 1
                    && renaming?.FullPath == made, renaming?.Name ?? "rien");
                CancelRename();
                await UndoAsync();
                Check("(6a) Ctrl+Z retire le document", made != null && !File.Exists(made));
            }

            // raccourcis
            var one = new[] { At("source.txt") };
            Mark(ActivePane, "source.txt");
            var made1 = await MakeLinksAsync(one, Target());
            string link = At(ShortcutOps.LinkName(one[0]));
            Check("(6a) raccourci créé", File.Exists(link) && File.Exists(one[0]), made1?.Error ?? link);
            Check("(6a) raccourci visible et sélectionné", Selection().Any(i => i.FullPath == link));
            await UndoAsync();
            Check("(6a) annulation : le raccourci seul disparaît", !File.Exists(link) && File.Exists(one[0]));

            // Copier vers / Déplacer vers
            ShortcutOps.PickFolder = (_, _, _) => null;
            await SendToFolderAsync(one, true, Target());
            Check("(6a) choix annulé : rien ne bouge", File.Exists(one[0]) && !File.Exists(Path.Combine(target, "source.txt")));
            ShortcutOps.PickFolder = (_, _, _) => target;
            await SendToFolderAsync(one, false, Target());
            Check("(6a) copier vers", File.Exists(one[0]) && File.Exists(Path.Combine(target, "source.txt")));
            await SendToFolderAsync(new[] { At("autre.txt") }, true, Target());
            Check("(6a) déplacer vers", !File.Exists(At("autre.txt")) && File.Exists(Path.Combine(target, "autre.txt")));
            await UndoAsync();
            Check("(6a) déplacement annulé", File.Exists(At("autre.txt")));
            ShortcutOps.PickFolder = (_, _, _) => Path.Combine(target, "deja.txt", "..");
            var wrong = await SendToFolderAsync(new[] { target }, true, Target());
            Check("(6a) déplacer un dossier dans lui-même est refusé", wrong?.Error != null
                && File.Exists(Path.Combine(target, "deja.txt")), wrong?.Error ?? "aucune erreur");

            // effets du glisser
            var files = new[] { At("source.txt") };
            Check("(6a) Alt = lien", DecideEffect(files, target, MK_ALT, 7) == DROPEFFECT_LINK);
            Check("(6a) Ctrl+Maj = lien", DecideEffect(files, target, MK_CONTROL | MK_SHIFT, 7) == DROPEFFECT_LINK);
            Check("(6a) lien refusé par la source : aucun déplacement", DecideEffect(files, target, MK_ALT, 3) == 0);
            Check("(6a) lien permis dans le même dossier", DecideEffect(files, dir, MK_ALT, 7) == DROPEFFECT_LINK);

            // glisser droit réel, par la cible OLE de la fenêtre
            Active.Reload();
            await WaitLoaded();
            UpdateLayout();
            using var items = ShellItems.Of(new List<string> { target });
            var raw = items!.DataObject(Hwnd);
            var data = (ComIDataObject)Marshal.GetObjectForIUnknown(raw);
            Marshal.Release(raw);
            var p = list.PointToScreen(new Point(list.ActualWidth / 2, list.ActualHeight * .8));
            var spot = new NPoint((int)p.X, (int)p.Y);
            string? asked = null;
            AskRightDrop = (_, f, folder, _) => { asked = Path.GetFileName(f[0]) + ">" + folder; return DropChoice.Cancel; };
            int hover = DndEnter(data, MK_RBUTTON, spot, 7);
            int answer = DndDrop(data, 0, spot, 7);
            Check("(6a) glisser droit : accepté, puis rien d'annoncé à la source", hover != 0 && answer == 0, hover + "/" + answer);
            await LastDrop;
            Check("(6a) le menu est demandé", asked != null, asked ?? "non");
            Check("(6a) annuler ne touche à rien", Directory.Exists(target) && Directory.GetFileSystemEntries(dir).Length == 3,
                string.Join(",", Directory.GetFileSystemEntries(dir).Select(Path.GetFileName)));
            AskRightDrop = (_, _, _, _) => DropChoice.Link;
            DndEnter(data, MK_RBUTTON, spot, 7);
            DndDrop(data, 0, spot, 7);
            await LastDrop;
            Check("(6a) choisir le raccourci ne déplace rien", Directory.Exists(target) && File.Exists(At(ShortcutOps.LinkName(target))));
            DndEnter(data, 1, spot, 7);
            Check("(6a) le bouton gauche suivant n'hérite pas du droit", !dndRight);
            DndLeave();
        }
        finally
        {
            NewItems.ShortcutWizard = wizard;
            ShortcutOps.PickFolder = pick;
            AskRightDrop = ask;
            FileOps.Quiet = false;
        }
    }

    sealed class FakeDrive : IDrivePort
    {
        internal readonly List<string> Calls = new();
        internal Action? OnEject;
        internal string Label = "CLE";
        internal EjectReply Reply = new(DriveOutcome.Done);
        public DriveFacts Read(string root) => new(root, DriveType.Removable, true, false, true, Label, "FAT32");
        public EjectReply Eject(DriveFacts drive) { OnEject?.Invoke(); Calls.Add("eject " + drive.Root); return Reply; }
        public int SetLabel(string root, string label, bool elevated) { Calls.Add("label " + label); Label = label; return 0; }
        public DriveOutcome FormatDialog(IntPtr owner, string root) { Calls.Add("format"); return DriveOutcome.Cancelled; }
        public void Launch(string systemProgram, string arguments) => Calls.Add("launch");
        public int DisconnectDialog(IntPtr owner, string local) { Calls.Add("disconnect"); return 0; }
        public int ConnectDialog(IntPtr owner, string? remote, out string? root) { root = null; return -1; }
    }

    async Task Integ6B()
    {
        string dir = await OpenFixture("lot6b", "cle\\", "cle\\photos\\", "ailleurs\\");
        string drive = Path.Combine(dir, "cle");
        var real = DriveActions.Port;
        var fake = new FakeDrive();
        DriveActions.Port = fake;
        var ask = AskText;
        try
        {
            var menu = await WithMenu(() => ShowContextMenu(null, @"Q:\"), _ => 0);
            Check("(6b) menu du lecteur", menu.Any(i => i.Id == CxDriveBase + (uint)DriveAction.Eject)
                && menu.Any(i => i.Id == CxDriveBase + (uint)DriveAction.Rename)
                && menu.All(i => i.Id != CxDelete), string.Join(",", menu.Select(m => m.Text)));

            // tous les onglets quittent le lecteur, les autres restent
            Active.Go(Path.Combine(dir, "ailleurs"));
            await WaitLoaded();
            AddTab(Path.Combine(drive, "photos"));
            await WaitLoaded();
            AddTab(drive);
            await WaitLoaded();
            LeaveDrive(drive);
            var where = AllTabs.Select(t => t.Location).Where(l => l.Length > 0).ToList();
            Check("(6b) onglets du lecteur ramenés à Ce PC", where.Count(ThisPc.Is) >= 2
                && !where.Any(l => l.StartsWith(drive, StringComparison.OrdinalIgnoreCase)), string.Join(" | ", where));
            Check("(6b) les autres dossiers restent ouverts", where.Any(l => l.EndsWith("ailleurs")));
            Check("(6b) le dossier n'est plus tenu", await Until(() =>
            {
                try { Directory.Move(drive, drive + "2"); Directory.Move(drive + "2", drive); return true; }
                catch (IOException) { return false; }
            }, 3000));

            var r = await RunDriveAsync(DriveAction.Eject, @"Q:\");
            Check("(6b) éjecter passe par le moteur", r is { Ok: true } && fake.Calls.Contains(@"eject Q:\"), string.Join(",", fake.Calls));
            fake.Reply = new(DriveOutcome.InUse, "Bloc-notes");
            r = await RunDriveAsync(DriveAction.Eject, @"Q:\");
            Check("(6b) lecteur occupé : dit pourquoi", r is { Ok: false } && r.Message.Contains("Bloc-notes"), r?.Message ?? "");
            AskText = (_, _, _, _) => null;
            await RunDriveAsync(DriveAction.Rename, @"Q:\");
            Check("(6b) renommage annulé", !fake.Calls.Any(c => c.StartsWith("label")));
            AskText = (_, _, old, error) => old == "CLE" && error("a/b") != null && error("PHOTOS") == null ? "PHOTOS" : null;
            await RunDriveAsync(DriveAction.Rename, @"Q:\");
            Check("(6b) lecteur renommé", fake.Calls.Contains("label PHOTOS"), string.Join(",", fake.Calls));
            while (tabs.Count > 1)
                CloseTab(activeView);
        }
        finally
        {
            DriveActions.Port = real;
            AskText = ask;
        }
    }
}
#endif
