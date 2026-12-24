#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    // Diagnostic : quel type de cycle (menu d'élément, menu de dossier, menu de fond, entrée/sortie de glisser) fait croître le nombre
    // de threads, et revient-il.
    async Task CtxLeak()
    {
        string F = Path.GetFullPath(Active.Location);
        if (!F.StartsWith(Path.Combine(Path.GetTempPath(), "WinlestiaFilesOps"), StringComparison.OrdinalIgnoreCase))
        {
            Close();
            return;
        }
        await WaitLoaded();
        await Task.Delay(PauseMiseEnPageMs);
        string P(string n) => Path.Combine(F, n);
        var target = (IDropTarget)dropTarget!;
        var kinds = new Dictionary<string, Action>
        {
            ["item"] = () =>
            {
                using var s = ShellItems.Of(new[] { P("ctxtest.txt") });
                using var m = ShellMenu.Create(Hwnd, s!, false);
                m?.Enumerate(true);
            },
            // Notre part seule : le menu sans Enumerate, puis nos entrées ajoutées à un menu du shell.
            ["item-query"] = () =>
            {
                using var s = ShellItems.Of(new[] { P("ctxtest.txt") });
                using var m = ShellMenu.Create(Hwnd, s!, false);
            },
            ["item-own"] = () =>
            {
                using var s = ShellItems.Of(new[] { P("ctxtest.txt") });
                using var m = ShellMenu.Create(Hwnd, s!, false);
                m?.Prepend(new[] { (1u, "a"), (2u, "b") });
            },
            ["folder"] = () =>
            {
                using var s = ShellItems.Of(new[] { P("Cible") });
                using var m = ShellMenu.Create(Hwnd, s!, false);
                m?.Enumerate(true);
            },
            ["background"] = () =>
            {
                using var s = ShellItems.OfFolder(F);
                using var m = ShellMenu.Create(Hwnd, s!, false);
                m?.Enumerate(true);
            },
            ["background-nopopulate"] = () =>
            {
                using var s = ShellItems.OfFolder(F);
                using var m = ShellMenu.Create(Hwnd, s!, false);
                m?.Enumerate(false);
            },
            ["dataobject-only"] = () =>
            {
                using var s = ShellItems.Of(new[] { P("file011.txt") });
                var d = s!.ManagedDataObject(Hwnd)!;
                Marshal.FinalReleaseComObject(d);
            },
            ["dragenter"] = () =>
            {
                using var s = ShellItems.Of(new[] { P("file011.txt") });
                var d = s!.ManagedDataObject(Hwnd)!;
                int e = 3;
                target.DragEnter(d, 0, RowPt(Active.Find(P("Cible"))!), ref e);
                target.DragLeave();
                Marshal.FinalReleaseComObject(d);
            },
        };
        // Les menus enchaînés d'un type à l'autre : une extension peut recharger ses images à chaque changement de type.
        Action Chain(Action<ShellMenu?> use, params string[] which) => () =>
        {
            foreach (var w in which)
            {
                using var s = w == "fond" ? ShellItems.OfFolder(F) : ShellItems.Of(new[] { P(w) });
                using var m = ShellMenu.Create(Hwnd, s!, false);
                use(m);
            }
        };
        Action<ShellMenu?> fill = m => m?.Enumerate(true), bare = _ => { };
        kinds["chain-all"] = Chain(fill, "ctxtest.txt", "fond", "Cible");
        kinds["chain-all-query"] = Chain(bare, "ctxtest.txt", "fond", "Cible");
        kinds["chain-file-back"] = Chain(fill, "ctxtest.txt", "fond");
        kinds["chain-file-dir"] = Chain(fill, "ctxtest.txt", "Cible");
        kinds["chain-back-dir"] = Chain(fill, "fond", "Cible");
        // Images des entrées encore vivantes une fois le menu détruit et l'extension libérée, par libellé.
        var alive = new Dictionary<IntPtr, string>();
        kinds["chain-who"] = () =>
        {
            foreach (var w in new[] { "ctxtest.txt", "fond" })
            {
                var seen = new List<(IntPtr, string)>();
                using (var s = w == "fond" ? ShellItems.OfFolder(F) : ShellItems.Of(new[] { P(w) }))
                using (var m = ShellMenu.Create(Hwnd, s!, false))
                    if (m != null)
                    {
                        MenuImages(m.Handle, w + " > ", seen);
                    }
                foreach (var (bitmap, label) in seen)
                    alive[bitmap] = label;
            }
        };
        // Chaque extension du fond, créée seule, sans ShellMenu : ce qui fuit ici vient d'elle.
        foreach (var (label, clsid) in new[]
        {
            ("OneDrive", "CB3D0F55-BC2C-4C1A-85ED-23ED75B5106B"), ("New", "D969A300-E7FF-11d0-A93B-00A0C90F2719"),
            ("NvApp", "F2E8B4A1-9C7D-4F6E-B3A5-8D2C1F4E9B7A"), ("NvCpl", "3D1975AF-48C6-4f8e-A182-BE0E08FA86A9"),
            ("Sharing", "f81e9010-6ea4-11ce-a7ff-00aa003ca9f6"), ("WorkFolders", "E61BF828-5E63-4287-BEF1-60B1A4FDE0E3")
        })
            kinds["ext-" + label] = () => Safe.Try(() =>
            {
                if (SHParseDisplayName(F, IntPtr.Zero, out var pidl, 0, out _) != 0)
                    return;
                var o = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid))!)!;
                var menu = CreatePopupMenu();
                try
                {
                    int init = ((IShellExtInit)o).Initialize(pidl, IntPtr.Zero, IntPtr.Zero);
                    int query = ((IContextMenu)o).QueryContextMenu(menu, 0, 1, 0x7FFF, 0);
                    if (extSeen.Add(label))
                        T($"LEAK ext-{label}: Initialize 0x{init:X}, QueryContextMenu 0x{query:X}");
                }
                finally
                {
                    DestroyMenu(menu);
                    Marshal.FinalReleaseComObject(o);
                    Marshal.FreeCoTaskMem(pidl);
                    CoFreeUnusedLibrariesEx(0, 0);
                }
            });
        int nCycles = int.TryParse(Environment.GetEnvironmentVariable("WINLESTIA_FILES_CYCLES"), out var nc) ? nc : 20;
        var only = Environment.GetEnvironmentVariable("WINLESTIA_FILES_VARIANTS");
        foreach (var (name, cycle) in kinds)
        {
            if (!string.IsNullOrEmpty(only) && !only.Split(',').Contains(name))
                continue;
            for (int i = 0; i < 3; i++)
                cycle();
            await Task.Delay(PauseCopieMs);
            var a = Snap();
            for (int i = 0; i < nCycles; i++)
            {
                cycle();
                await Task.Delay(DndCycleGapMs);
            }
            var b = Snap();
            await Task.Delay(TimeoutLongMs);
            var c = Snap();
            T($"LEAK {name} x{nCycles}: threads {a.threads} -> {b.threads} (after 20) -> " +
                $"{c.threads} (+25 s); handles {a.handles} -> {b.handles} -> {c.handles}; " +
                $"gdi {a.gdi}->{c.gdi}; user {a.user}->{c.user}; private MB {a.mb:F1}->{b.mb:F1}->{c.mb:F1}");
        }
        foreach (var g in alive.Where(a => GetObjectType(a.Key) != 0).GroupBy(a => a.Value).OrderByDescending(g => g.Count()))
            T($"LEAK image \"{g.Key}\": {g.Count()} handles distincts encore vivants");
        T("DONE leak diag");
        Close();
    }

    // Qui garde des objets GDI, et depuis quelle étape : 10 menus de chaque sorte, sur demande (WINLESTIA_FILES_GDIWHO=56).
    readonly HashSet<string> extSeen = new();
    [ComImport, Guid("000214E8-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellExtInit
    {
        [PreserveSig] int Initialize(IntPtr folder, IntPtr data, IntPtr key);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHParseDisplayName(string name, IntPtr bc, out IntPtr pidl, uint want, out uint got);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("gdi32.dll")] static extern uint GetObjectType(IntPtr handle);
    [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW", CharSet = CharSet.Unicode)]
    static extern bool MenuImageInfo(IntPtr menu, uint item, bool byPosition, ref MenuImage info);

    [StructLayout(LayoutKind.Sequential)]
    struct MenuImage
    {
        public uint cbSize, fMask, fType, fState, wID;
        public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked, dwItemData, dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    static void MenuImages(IntPtr menu, string prefix, List<(IntPtr, string)> into)
    {
        var text = Marshal.AllocHGlobal(1024);
        try
        {
            for (uint i = 0; ; i++)
            {
                Marshal.WriteInt16(text, 0);
                var info = new MenuImage { cbSize = (uint)Marshal.SizeOf<MenuImage>(), fMask = 0x4 | 0x8 | 0x40 | 0x80,
                    dwTypeData = text, cch = 511 };
                if (!MenuImageInfo(menu, i, true, ref info))
                    return;
                string label = prefix + Marshal.PtrToStringUni(text);
                foreach (var bitmap in new[] { info.hbmpItem, info.hbmpChecked, info.hbmpUnchecked })
                    if (bitmap.ToInt64() > 12)
                        into.Add((bitmap, label));
                if (info.hSubMenu != IntPtr.Zero)
                    MenuImages(info.hSubMenu, label + " > ", into);
            }
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    async Task DragByMouse(string[] names, string folder, Func<string, string> P)
    {
        Active.Go(Active.Location);
        await WaitLoaded();
        await Task.Delay(PauseAnimationLongueMs);
        SelectNames(names);
        list.Focus();
        var from = RowPt(Active.Find(P(names[0]))!);
        var to = RowPt(Active.Find(P(folder))!);
        Activate();
        var move = MouseDrag(from, to);
        for (int i = 0; i < 150 && !(names.All(n => Directory.Exists(P(folder)) && File.Exists(Path.Combine(P(folder), n)))); i++)
            await Task.Delay(PauseTickMs);
        string covered = await move;
        await Task.Delay(PauseDebounceMs);
        try
        {
            await LastDrop;
        }
        catch (Exception)
        {
            // Auto-test : l'échec de cette étape ne doit pas masquer le verdict du test.
        }
        Check("real mouse drag of a 2-file multi-selection onto a folder row (SHDoDragDrop -> OLE -> our IDropTarget) moves both",
            names.All(n =>
            File.Exists(Path.Combine(P(folder), n)) && !File.Exists(P(n)))
            && names.All(n => Active.Find(P(n)) == null)
            && DiskMatches(),
            $"in folder: {names.Count(n => File.Exists(Path.Combine(P(folder), n)))}, "
            + $"left behind: {names.Count(n => File.Exists(P(n)))}, "
            + $"list still shows: {names.Count(n => Active.Find(P(n)) != null)}{covered}, "
            + $"foreground: {GetForegroundWindow() == Hwnd}");
    }

    // Appui, trajet et relâchement réels, en pixels d'écran. Rend "" ou la raison pour laquelle rien n'a été fait.
    Task<string> MouseDrag(NPoint from, NPoint to)
    {
        var self = Hwnd;
        return Task.Run(() =>
        {
            SetCursorPos(from.X, from.Y);
            Thread.Sleep(PauseAnimationMs);
            // Une autre fenêtre par-dessus recevrait l'appui à notre place : on n'appuie pas et on le dit.
            GetCursorPos(out var now);
            var over = GetAncestor(WindowFromPoint(now), 2);
            for (int i = 0; i < 40 && over != self; i++, over = GetAncestor(WindowFromPoint(now), 2))
                Thread.Sleep(PauseAnimationMs);
            if (over != self)
            {
                GetWindowThreadProcessId(over, out uint pid);
                var name = new System.Text.StringBuilder(80);
                GetClassName(over, name, name.Capacity);
                return $", another window is over the bench at {now.X},{now.Y} (wanted {from.X},{from.Y}) : {name}, process {pid}";
            }
            mouse_event(0x2, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(PauseAnimationMs);
            for (int i = 1; i <= 24; i++)
            {
                SetCursorPos(from.X + (to.X - from.X) * i / 24, from.Y + (to.Y - from.Y) * i / 24);
                Thread.Sleep(DndCursorStepMs);
            }
            Thread.Sleep(PauseStabilisationMs);
            mouse_event(0x4, 0, 0, 0, UIntPtr.Zero);
            return "";
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(NPoint p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int size);
}
#endif
