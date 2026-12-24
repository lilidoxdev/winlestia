// Banc d'intégration, relecture : menu natif sur plusieurs dossiers, suppression depuis l'arbre quand la Corbeille est ouverte,
// annulation incertaine, et rien qui survive à la fermeture d'un onglet, d'un volet ou d'une fenêtre.
#if WINLESTIA_SELFTEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;

namespace WinlestiaFiles;

public partial class MainWindow
{
    const int LifeCycles = 30;

    async Task Integ9()
    {
        string dir = await OpenFixture("lot9", "a.txt", "un\\", "deux\\", "arbre\\");
        string At(string n) => Path.Combine(dir, n);
        File.WriteAllText(At(@"un\premier.txt"), "1");
        File.WriteAllText(At(@"deux\second.txt"), "2");
        var spread = new List<FileItem> { PathItem(At(@"un\premier.txt")), PathItem(At(@"deux\second.txt")), PathItem(At("a.txt")) };

        // résultats d'une recherche, trois dossiers : Windows n'offre aucun menu commun, on prévient au lieu d'en ouvrir un partiel
        Toast("-");
        using (var s = BuildMenu(spread, false, false))
            Check("(9a) plusieurs dossiers : prévenu, aucun menu partiel", s == null
                && toastText?.Text == L.T("cx.menu.unavailable"), toastText?.Text);
        using (var items = ShellItems.Of(spread.Select(i => i.FullPath).ToList()))
        {
            var data = items?.ManagedDataObject(Hwnd);
            var paths = data == null ? Array.Empty<string>() : new DataObject(data).GetData(DataFormats.FileDrop) as string[]
                ?? Array.Empty<string>();
            Check("(9a) les données portent les trois fichiers",
                paths.OrderBy(p => p).SequenceEqual(spread.Select(i => i.FullPath).OrderBy(p => p)),
                string.Join("|", paths));
            if (data != null)
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(data);
        }
        var gone = new List<FileItem> { spread[0], PathItem(At(@"un\disparu.txt")) };
        Toast("-");
        using (var s = BuildMenu(gone, false, false))
            Check("(9a) sélection incomplète : prévenu, aucun menu", s == null
                && toastText?.Text == L.T("cx.menu.unavailable"), toastText?.Text);

        // annulation dont l'état n'est pas vérifiable : la question décide, et un refus garde l'entrée
        FileOps.Quiet = FileOps.NoBin = true;
        string asked = "";
        try
        {
            UnsureProbe = name =>
            {
                asked = name;
                return false;
            };
            Check("(9b) sans confirmation, rien n'est annulé", !AskUnsure("dossier") && asked == "dossier", asked);
        }
        finally { UnsureProbe = null; }

        // Corbeille ouverte, « Supprimer » sur un dossier de l'arbre : il est supprimé comme ailleurs, sans question définitive
        Active.Go(VirtualFolders.RecycleId);
        await WaitLoaded();
        Check("(9c) la Corbeille est l'onglet actif", InRecycle);
        using (var s = BuildMenu(new List<FileItem> { PathItem(At("arbre")) }, false, false, true))
        {
            uint del = s!.Menu.Enumerate(false).First(v => v.verb == "delete").id;
            await ExecuteMenuCommand(s, del, default, false).WaitAsync(TimeSpan.FromSeconds(15));
            Check("(9c) le dossier de l'arbre est bien supprimé", !Directory.Exists(At("arbre")));
        }
        Active.Go(dir);
        await WaitLoaded();
        await Lifetimes(dir, At);
    }

    static int Listeners(Type type, string name) =>
        (type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(
        null) as Delegate)?.GetInvocationList().Length ?? 0;

    static string AllListeners() => string.Join(" ", new[]
    {
        (typeof(FileOps), "Idle"), (typeof(FileOps), "Starting"), (typeof(FolderIcons), "PaletteChanged"), (typeof(QuickAccess), "Changed")
    }.Select(e => $"{e.Item1.Name}.{e.Item2}={Listeners(e.Item1, e.Item2)}"));

    static async Task<int> Alive(List<WeakReference> refs)
    {
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(400);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        GC.Collect();
        return refs.Select(r => r.Target).Where(t => t != null).Distinct().Count();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetShellWindow();

    async Task Lifetimes(string dir, Func<string, string> At)
    {
        async Task Measure(string what, int allowed, Func<Task<WeakReference[]>> cycle)
        {
            for (int i = 0; i < 3; i++)
                await cycle();
            await Alive(new List<WeakReference>());
            for (int i = 0; i < LifeCycles; i++)
                await cycle();
            await Alive(new List<WeakReference>());
            var a = Snap();
            var before = HandleKinds();
            string heard = AllListeners();
            var refs = new List<WeakReference>();
            for (int i = 0; i < LifeCycles; i++)
                refs.AddRange(await cycle());
            int left = await Alive(refs);
            var b = Snap();
            string now = AllListeners();
            // Sans Explorateur sur ce bureau (banc masqué), Windows garde un handle de processus par SHChangeNotifyRegister, même hors de
            // Winlestia ; sur un bureau normal, aucun.
            int noise = GetShellWindow() == IntPtr.Zero ? HandleKinds().GetValueOrDefault("Process") - before.GetValueOrDefault("Process")
                : 0;
            T($"MEASURE (9d) {what} x{LifeCycles}: vivants {left}/{refs.Count}; handles {a.handles}->{b.handles}; gdi {a.gdi}->{b.gdi}; "
                + $"user {a.user}->{b.user}; " +
                $"threads {a.threads}->{b.threads}; Mo {a.mb:F0}->{b.mb:F0}; {heard} -> {now}");
            T("MEASURE (9d) handles par type : " + string.Join(", ",
                HandleKinds().Select(k => (k.Key, d: k.Value - before.GetValueOrDefault(k.Key)))
                .Where(k => k.d != 0).Select(k => $"{k.Key} {k.d:+0;-0}")));
            Check($"(9d) {what} : objets libérés", left <= allowed, $"{left}/{refs.Count}");
            Check($"(9d) {what} : abonnements rendus", heard == now, heard + " -> " + now);
            Check($"(9d) {what} : handles, GDI et USER stables", b.handles - a.handles - noise < LifeCycles
                && (int)b.gdi - (int)a.gdi < LifeCycles
                && (int)b.user - (
                int)a.user < LifeCycles, $"{b.handles - a.handles - noise} / {(int)b.gdi - (int)a.gdi} / {(int)b.user - (int)a.user}");
        }

        await Measure("onglet", 1, () => TabCycle(At("un")));
        await Measure("second volet", 2, () => PaneCycle());
        await Measure("aperçu", 1, () => PreviewCycle());
        await Measure("fenêtre", 1, () => WindowCycle(At("un")));
    }

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    static extern int NtQueryObject(IntPtr handle, int info, IntPtr buffer, int size, out int needed);

    // Nombre de handles du processus par type d'objet (lecture seule).
    static Dictionary<string, int> HandleKinds()
    {
        var kinds = new Dictionary<string, int>();
        IntPtr buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(4096);
        for (int h = 4; h < 0x8000; h += 4)
            if (NtQueryObject((IntPtr)h, 2, buffer, 4096, out _) == 0)
            {
                string name = System.Runtime.InteropServices.Marshal.PtrToStringUni(
                    System.Runtime.InteropServices.Marshal.ReadIntPtr(buffer, 8)) ?? "?";
                kinds[name] = kinds.GetValueOrDefault(name) + 1;
            }
        System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
        return kinds;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    async Task<WeakReference[]> TabCycle(string path)
    {
        AddTab(path);
        await WaitLoaded();
        await Task.Delay(60);
        var refs = new[] { new WeakReference(activeView), new WeakReference(Active) };
        CloseTab(activeView!, false);
        await WaitLoaded();
        return refs;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    async Task<WeakReference[]> PaneCycle()
    {
        SetDual(true);
        await WaitLoaded();
        await Task.Delay(60);
        var refs = panes.Skip(1).Where(p => p.Tab != null).Select(p => new WeakReference(p.Tab)).ToArray();
        SetDual(false);
        await Task.Delay(60);
        return refs;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    async Task<WeakReference[]> PreviewCycle()
    {
        Mark(ActivePane, "a.txt");
        TogglePreview(PreviewMode.Preview);
        await Task.Delay(250);
        TogglePreview(PreviewMode.Preview);
        await Task.Delay(60);
        return Array.Empty<WeakReference>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    async Task<WeakReference[]> WindowCycle(string path)
    {
        var w = OpenWindow(path)!;
        await w.WaitLoaded();
        w.SetDual(true);
        w.TogglePreview(PreviewMode.Preview);
        await Task.Delay(300);
        var refs = new[] { new WeakReference(w) };
        w.Close();
        FilesSettings.Update(d => d.Preview = null);
        await Task.Delay(100);
        return refs;
    }
}
#endif
