// C# 12 / QtDockActions.cs / Windows 11. État du dock et actions de bureau validées.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    object[] runningApps = Array.Empty<object>();
    // CPU / mémoire par entrée du dock : clé d'état séparée pour ne pas changer taskbarApps à chaque sondage.
    Dictionary<string, object> taskbarStats = new();
    readonly DockOrder dockOrder = new();
    // Bulle d'aperçu des fenêtres (DockPreviewPopup.cs) : hwnd/titre par id d'élément du dock, rafraîchis à chaque RefreshDockApps.
    readonly DockPreviewHost dockPreview = new(); readonly Dictionary<string, PreviewWindow[]> dockWindows = new();
    // Listes de raccourcis natives par id d'élément du dock (mêmes indices que le modèle envoyé à QML) ; rafraîchies avec le dock.
    // Remplacé d'un bloc (jamais modifié en place) : la lecture par jumpItem ne croise donc jamais un remplissage en cours.
    Dictionary<string, JumpCategory[]> dockJump = new();
    void DockPreviewOpen(JsonElement args)
    {
        string id = Text(args, "id");
        double dpr = Number(args, "dpr") > 0 ? Number(args, "dpr") : 1, x = Number(args, "x"), y = Number(args, "y"), cx = Number(args,
            "cx"), cy = Number(args, "cy");
        bool light = LightRendering;
        dispatcher.BeginInvoke((Action)(() =>
        {
            if (disposed || !owner.TaskbarEnabled || !dockWindows.TryGetValue(id, out var list) || list.Length == 0)
            {
                dockPreview.Close();
                return;
            }
            // pixels physiques ; le centre de l'icône et le haut du dock sont des décalages depuis le curseur en px logiques *
            // devicePixelRatio (sûr par moniteur)
            Native.GetCursorPos(out var cursor);
            dockPreview.Open(id, list, (int)Math.Round(cursor.X + (x - cx) * dpr), (int)Math.Round(cursor.Y + (y - cy) * dpr), light);
        }));
    }
    void DockPreviewEnd(JsonElement args)
    {
        bool now = Flag(args, "now");
        dispatcher.BeginInvoke((Action)(() => { if (now) dockPreview.Close(); else dockPreview.Retire(150); }));
    }
    // Événements de fenêtres du dock (voir DockEventHook) : posés une seule fois, au premier rafraîchissement utile.
    DockEventHook? dockEvents; bool dockEventsTried, dockEventsDirty;
    DockEventHook? TryDockEvents()
    {
        dockEventsTried = true;
        try
        {
            var hook = new DockEventHook(dispatcher, () =>
            {
                dockEventsDirty = true;
                nextTasks = DateTime.MinValue;
            }, () => owner.TaskbarEnabled && (active || dockVisible), IsShellPid, TrayMenuEvent, ExplorerRedirect.OnShown);
            if (hook.Active)
                return hook;
            hook.Dispose();
        }
        catch (Exception ex) { Store.Log("Événements du dock: " + ex.GetType().Name + ": " + ex.Message); }
        return null;
    }
    // « Fichiers par défaut » : le hook doit exister même dock masqué, et Win+E suivre l'option.
    void SyncFilesRouting() => dispatcher.BeginInvoke((Action)(() =>
    {
        if (Store.State.FilesDefaultHandler)
            dockEvents ??= dockEventsTried ? null : TryDockEvents();
        owner.SyncWindowsKey();
    }));
    // Menu natif d'une icône de notification : surveillé seulement après un clic droit (TrayAction) ; fin = compteur +1 (état envoyé).
    volatile bool trayMenuWatching, trayMenuActive;
    int trayMenuEnds;
    void TrayMenuEvent(uint kind)
    {
        if (!trayMenuWatching)
            return;
        var (watching, active, ended) = DockRules.MenuStep(true, trayMenuActive, kind);
        trayMenuWatching = watching;
        trayMenuActive = active;
        if (ended)
            trayMenuEnds++;
        nextTasks = DateTime.MinValue;
    }
    bool IsShellPid(uint pid) => pid != 0 && ShellRoots().Contains((int)pid);
    // Premier plan « application » : si le dock (processus du shell) a pris le focus au clic, la dernière fenêtre d'application mémorisée.
    long AppForeground()
    {
        var current = Native.GetForegroundWindow();
        GetWindowThreadProcessId(current, out uint pid);
        return DockRules.EffectiveForeground(current.ToInt64(), IsShellPid(pid), dockEvents?.LastApp ?? 0);
    }
    void SyncDockPreview()
    {
        if (!dockPreview.IsOpen)
            return;
        if (dockWindows.TryGetValue(dockPreview.OwnerId, out var list) && list.Length > 0)
            dockPreview.Update(list);
        else
            dockPreview.Close();
    }
    [DllImport("user32.dll", SetLastError = true)] static extern bool PostMessageW(IntPtr window, uint message, IntPtr wp, IntPtr lp);
    static bool SamePath(string a, string b) => !string.IsNullOrWhiteSpace(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static bool CanStop(string path) => File.Exists(path) && !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)
        + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && !SamePath(path, Environment.ProcessPath ?? "")
        && !StopPolicy.IsDenied(path);
    // Processus propres au shell (backend, frontend et leurs descendants) : jamais comptés ni arrêtés.
    int[] ShellRoots() => new[] { Environment.ProcessId, System.Threading.Volatile.Read(ref frontend)?.Id
        ?? 0, (int)System.Threading.Volatile.Read(ref frontendWindowPid) };
    // Dernières mesures par exécutable ; renouvelées seulement par runningRefresh (la fenêtre « Applications » ouverte).
    Dictionary<string, ProcessUsageSampler.Usage> usageByPath = new(StringComparer.OrdinalIgnoreCase);
    readonly ProcessUsageSampler sampler = new(); readonly Dictionary<string, string> backgroundNames =
        new(StringComparer.OrdinalIgnoreCase);
    (double Cpu, int Memory, int Count) UsageOf(string path) => usageByPath.TryGetValue(path, out var u)
        ? (Math.Round(u.Cpu, 1), (int)Math.Round(u.MemoryBytes / 1048576.0), u.Count) : (0, 0, 0);
    // Un programme vu en fenêtre (portable compris) rejoint l'espace et les préférences : il apparaît dans les catégories et la recherche,
    // sans polling supplémentaire (le passage suit le rafraîchissement du dock).
    void IndexLaunchedApps(IEnumerable<TaskbarNative.AppWindow> windows)
    {
        var seen = windows.Where(w => w.RealPath.Length > 0).Select(w => (w.RealPath, w.DisplayName)).Distinct().ToArray();
        if (seen.Length == 0)
            return;
        var added = CatalogueRules.LaunchedEntries(Store.Entries, seen, Store.State.Hidden.ToHashSet(),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.ProcessPath ?? "");
        if (added.Count == 0)
            return;
        Store.State.Custom.AddRange(added);
        Store.Entries.AddRange(added);
        Store.Save();
    }
    void RefreshDockApps()
    {
        // Nom historique conservé pour compatibilité (ancien préfixe de titre des fenêtres Qt ; le préfixe actuel est « Winlestia · »,
        // défini dans les fichiers QML).
        var windows = TaskbarNative.Applications().Where(w => !w.Title.Contains("Caelestia") && !w.Title.StartsWith("Panneaux ·",
            StringComparison.Ordinal) && !w.Title.StartsWith("Winlestia ·", StringComparison.Ordinal)).ToArray();
        IndexLaunchedApps(windows);
        dockEvents?.Retain(windows.Select(w => w.Handle.ToInt64()));
        long appForeground = AppForeground();
        var livePseudo = new HashSet<string>();
        var result = new List<object>();
        var running = new List<object>();
        var stats = new Dictionary<string, object>();
        var pinnedEntries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        dockEntries.Clear();
        dockWindows.Clear();
        var jumpNext = new Dictionary<string, JumpCategory[]>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Les fenêtres à arguments distinctifs (profil, PWA) forment leur propre groupe : clé « chemin|arguments ».
        var byKey = windows.GroupBy(w => DockRules.GroupKey(CatalogueWatchRules.WindowGroupKey(w.Path, w.Handle.ToInt64()), w.Args),
            StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        // Ordre d'apparition (pas le z-order d'EnumWindows, qui remontait l'app au premier plan en tête de liste).
        var groups = new List<KeyValuePair<string, TaskbarNative.AppWindow[]>>();
        foreach (string key in dockOrder.Sort(byKey.Keys))
            groups.Add(new(key, byKey[key]));
        var entries = Store.Entries.Where(e => !string.IsNullOrEmpty(e.Target)).ToArray();
        object Value(Entry entry, TaskbarNative.AppWindow[] matches, bool pinned, bool background = false)
        {
            string path = TaskbarNative.LaunchPath(entry.Target);
            dockEntries[entry.Id] = entry;
            if (CatalogueWatchRules.IsPseudoPath(path))
            {
                livePseudo.Add(entry.Id);
                LoadWindowIcon(entry, matches.FirstOrDefault()?.Handle ?? IntPtr.Zero);
            }
            else
                LoadIcon(entry);
            dockWindows[entry.Id] = matches.Select(w => new PreviewWindow(w.Handle.ToInt64(), w.Title)).ToArray();
            var usage = UsageOf(path);
            stats[entry.Id] = new
            {
                cpu = usage.Cpu,
                mem = usage.Memory
            };
            string aumid = matches.Select(w => w.Aumid).FirstOrDefault(a => a.Length > 0) ?? "";
            var jump = JumpListReader.For(aumid, path);
            if (jump.Length > 0)
                jumpNext[entry.Id] = jump;
            return new
            {
                id = entry.Id,
                name = entry.Name,
                path,
                hwnd = matches.FirstOrDefault()?.Handle.ToInt64() ?? 0,
                pinned,
                favorite = Store.State.Favorites.Contains(entry.Id),
                background,
                trayKey = TrayHost.Current?.KeyFor(path) ?? "",
                canStop = CanStop(path),
                canElevate = DockRules.CanElevate(path, File.Exists(path)),
                attention = matches.Any(w => dockEvents?.IsFlashing(w.Handle.ToInt64()) == true),
                count = matches.Length,
                active = matches.Any(w => w.Handle.ToInt64() == appForeground),
                windows = matches.Select(w => new { hwnd = w.Handle.ToInt64(), title = w.Title }).ToArray(),
                procs = usage.Count,
                jump = jump.Select((c, ci) => new
                {
                    name = c.Name,
                    kind = c.Kind,
                    items = c.Items.Select((it, ii) => new { i = ii, title = it.Title, sep = it.Separator }).ToArray()
                }).ToArray()
            };
        }
        bool pinsChanged = false;
        for (int i = 0; i < Store.State.TaskbarPins.Count; i++)
        {
            string old = Store.State.TaskbarPins[i];
            var source = entries.FirstOrDefault(e => e.Id == old) ?? Store.State.Custom.FirstOrDefault(e => e.Id == old);
            if (source == null && File.Exists(old))
                source = new()
                {
                    Id = old,
                    Name = Path.GetFileNameWithoutExtension(old),
                    Target = old,
                    IconPath = old
                };
            if (source == null)
                continue;
            var stable = PersistDockEntry(source);
            if (old != stable.Id)
            {
                Store.State.TaskbarPins[i] = stable.Id;
                pinsChanged = true;
            }
        }
        if (pinsChanged)
            Store.Save();
        entries = Store.Entries.Where(e => !string.IsNullOrEmpty(e.Target)).ToArray();
        var pinList = Store.State.TaskbarPins.Take(24).Select(id => entries.FirstOrDefault(x => x.Id == id)).OfType<Entry>().ToArray();
        string Stem(string name) => Store.Fold(name).Replace(" ", "");
        var pinPaths = new HashSet<string>(pinList.Select(p => TaskbarNative.LaunchPath(p.Target)), StringComparer.OrdinalIgnoreCase);
        var pinKeys = new HashSet<string>(pinList.Where(p => p.Arguments.Length > 0).Select(p => DockRules.GroupKey(
            TaskbarNative.LaunchPath(p.Target), p.Arguments)), StringComparer.OrdinalIgnoreCase);
        foreach (string id in Store.State.TaskbarPins.Take(24))
        {
            var e = entries.FirstOrDefault(e => e.Id == id);
            if (e == null && File.Exists(id))
                e = new()
                {
                    Id = id,
                    Name = Path.GetFileNameWithoutExtension(id),
                    Target = id,
                    IconPath = id
                };
            if (e == null)
                continue;
            string path = TaskbarNative.LaunchPath(e.Target);
            string pinKey = DockRules.GroupKey(path, e.Arguments);
            if (!seen.Add(pinKey))
                continue;
            // Épingle à arguments : ses fenêtres exactes. Sans arguments : toutes celles du chemin que aucune autre épingle ne réclame.
            var direct = e.Arguments.Length > 0 ? byKey.GetValueOrDefault(pinKey) ?? Array.Empty<TaskbarNative.AppWindow>()
                : byKey.Where(p => string.Equals(DockRules.SplitKey(p.Key).Path, path, StringComparison.OrdinalIgnoreCase)
                    && !pinKeys.Contains(p.Key)).SelectMany(p => p.Value).ToArray();
            string pinStem = Stem(e.Name);
            int sharing = pinList.Count(p => Stem(p.Name) == pinStem);
            var matches = direct.Length > 0 ? direct : windows.Where(w => DockRules.FallbackAllowed(w.Aumid,
                CatalogueWatchRules.IsPseudoPath(w.Path), Stem(Path.GetFileNameWithoutExtension(w.Path)), pinStem, sharing,
                pinPaths.Contains(w.Path))).ToArray();
            pinnedEntries[pinKey] = e;
            foreach (var match in matches)
            {
                string matchKey = DockRules.GroupKey(match.Path, match.Args);
                seen.Add(matchKey);
                pinnedEntries[matchKey] = e;
            }
            result.Add(Value(e, matches, true));
        }
        foreach (var group in groups)
        {
            var (groupPath, groupArgs) = DockRules.SplitKey(group.Key);
            var e = pinnedEntries.GetValueOrDefault(group.Key) ?? entries.FirstOrDefault(e => SamePath(e.Target, groupPath)
                && e.Arguments == groupArgs) ?? new Entry
                {
                    Id = "task:" + group.Key,
                    Name = CatalogueWatchRules.IsPseudoPath(groupPath) || groupPath.StartsWith("shell:",
                StringComparison.OrdinalIgnoreCase) ? group.Value[0].Title : group.Value[0].DisplayName.Length > 0
                ? group.Value[0].DisplayName : Path.GetFileNameWithoutExtension(groupPath),
                    Target = groupPath,
                    Arguments = groupArgs,
                    IconPath = groupPath
                };
            bool pinned = Store.State.TaskbarPins.Contains(e.Id) || Store.State.TaskbarPins.Contains(group.Key);
            var value = Value(e, group.Value, pinned);
            running.Add(value);
            if (seen.Add(group.Key))
                result.Add(value);
        }
        foreach (var e in backgroundEntries)
        {
            if (byKey.ContainsKey(e.Target) || !seen.Add(e.Target))
                continue;
            running.Add(Value(e, Array.Empty<TaskbarNative.AppWindow>(), Store.State.TaskbarPins.Contains(e.Id), true));
        }
        tasks = result.Take(48).ToArray();
        runningApps = running.ToArray();
        taskbarStats = stats;
        System.Threading.Volatile.Write(ref dockJump, jumpNext);
        ForgetWindowIcons(livePseudo);
        SyncDockPreview();
    }
    // Vue d'ensemble : l'id d'entrée du dock (nécessaire à dockApp) et l'icône viennent de dockWindows ; si une fenêtre y manque
    // (dock masqué, liste périmée), le dock est rafraîchi une fois. Thread UI.
    OverviewItem[] OverviewItems(List<OverviewRaw> raw, ISet<uint> shellPids)
    {
        if (disposed)
            return Array.Empty<OverviewItem>();
        OverviewItem[] Build()
        {
            var owners = new Dictionary<long, string>();
            foreach (var pair in dockWindows)
                foreach (var w in pair.Value)
                    owners.TryAdd(w.Hwnd, pair.Key);
            return WindowOverview.Project(raw, shellPids, w =>
            {
                string id = owners.GetValueOrDefault(w.Hwnd, "");
                return (id.Length > 0 && dockEntries.TryGetValue(id, out var entry) ? entry.Name : "", id, id);
            });
        }
        // Jamais de RefreshDockApps ici : le sondage tourne toutes les 1,5 s. Sans entrée de dock, la fenêtre garde son nom de fichier.
        var items = Build();
        return items;
    }
    Entry[] backgroundEntries = Array.Empty<Entry>(); bool scanningBackground; DateTime backgroundAt;
    // Un seul balayage à la fois : le cache de noms n'est touché que par ce thread de travail.
    string BackgroundName(string path)
    {
        if (!backgroundNames.TryGetValue(path, out string? name))
        {
            name = FileVersionInfo.GetVersionInfo(path).FileDescription;
            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileNameWithoutExtension(path);
            backgroundNames[path] = name;
        }
        return name;
    }
    void RefreshBackgroundApps()
    {
        trayStale = true;
        if (scanningBackground || DateTime.UtcNow < backgroundAt)
            return;
        scanningBackground = true;
        // Plancher d'une seconde : le frontend relance toutes les 2 s tant que la fenêtre est ouverte.
        backgroundAt = DateTime.UtcNow.AddSeconds(1);
        var known = Store.Entries.ToArray();
        var roots = ShellRoots();
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            var result = new List<Entry>();
            List<ProcessUsageSampler.Usage> usages;
            try
            {
                usages = sampler.Sample(roots);
            }
            catch (Exception)
            {
                usages = new();
            }
            foreach (var usage in usages)
                try
                {
                    string path = usage.Path;
                    if (!CanStop(path))
                        continue;
                    result.Add(known.FirstOrDefault(e => SamePath(e.Target, path)) ?? new Entry
                    {
                        Id = "background:" + path,
                        Name = BackgroundName(path),
                        Target = path,
                        IconPath = path
                    });
                }
                catch (Exception)
                {
                    // Fichier inaccessible : ignoré.
                }
            dispatcher.BeginInvoke((Action)(() =>
            {
                scanningBackground = false;
                if (!disposed)
                {
                    backgroundEntries = result.ToArray();
                    usageByPath = usages.ToDictionary(u => u.Path, u => u, StringComparer.OrdinalIgnoreCase);
                    nextTasks = DateTime.MinValue;
                }
            }));
        });
    }
    // Fenêtres à pseudo-chemin : l'icône vient de la fenêtre elle-même (WM_GETICON avec délai, puis l'icône de classe), jamais d'un
    // fichier.
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message,
        IntPtr wp, IntPtr lp, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtrW(IntPtr window, int index);
    readonly Dictionary<string, int> windowIconTries = new();
    string WindowIconFile(string id) => Path.Combine(cache, "icons", "win-"
        + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id)))[..24] + ".png");
    // Appelé à chaque rafraîchissement du dock : une fenêtre disparue perd son compteur d'essais, son entrée dans la table d'icônes
    // et son PNG.
    void ForgetWindowIcons(HashSet<string> live)
    {
        foreach (string id in windowIconTries.Keys.Where(k => !live.Contains(k)).ToArray())
        {
            windowIconTries.Remove(id);
            requested.Remove(id);
            icons.Remove(id);
            Safe.Try(() => File.Delete(WindowIconFile(id)));
        }
    }
    void LoadWindowIcon(Entry entry, IntPtr window)
    {
        if (window == IntPtr.Zero || !requested.Add(entry.Id))
            return;
        int tries = windowIconTries.GetValueOrDefault(entry.Id) + 1;
        windowIconTries[entry.Id] = tries;
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                IntPtr icon = IntPtr.Zero;
                try
                {
                    SendMessageTimeoutW(window, 0x007F, new IntPtr(2), IntPtr.Zero, 0x2, 100, out icon);
                    if (icon == IntPtr.Zero)
                        SendMessageTimeoutW(window, 0x007F, new IntPtr(1), IntPtr.Zero, 0x2, 100, out icon);
                }
                catch { icon = IntPtr.Zero; }
                if (icon == IntPtr.Zero)
                    icon = GetClassLongPtrW(window, -34);
                if (icon == IntPtr.Zero)
                    icon = GetClassLongPtrW(window, -14);
                if (icon == IntPtr.Zero)
                    throw new InvalidOperationException("no window icon");
                var bitmap = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon, System.Windows.Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                string file = WindowIconFile(entry.Id);
                SaveImage(bitmap, file);
                dispatcher.BeginInvoke((Action)(() =>
                {
                    if (disposed)
                        return;
                    if (windowIconTries.ContainsKey(entry.Id))
                    {
                        icons[entry.Id] = file;
                        iconRevision++;
                    }
                    else
                    {
                        Safe.Try(() => File.Delete(file));
                    }
                }));
            }
            catch { dispatcher.BeginInvoke((Action)(() => { if (tries < 3) requested.Remove(entry.Id); })); }
        });
    }
    Entry PersistDockEntry(Entry entry)
    {
        // Applis Store : on épingle l'AUMID (shell:AppsFolder\...), pas le dossier versionné qui disparaît à la mise à jour.
        entry = PackagedApps.Canonical(entry, Store.Entries) ?? entry;
        var saved = Store.State.Custom.FirstOrDefault(e => e.Id.StartsWith("dock:")
            && DockRules.SameLaunch(e.Target, e.Arguments, entry.Target,
            entry.Arguments));
        if (saved != null)
            return saved;
        saved = new()
        {
            Id = DockRules.PinId(entry.Target, entry.Arguments),
            Name = entry.Name,
            Target = entry.Target,
            Arguments = entry.Arguments,
            IconPath = entry.IconPath,
            Section = "Applications",
            Category = "Applications"
        };
        Store.State.Custom.Add(saved);
        Store.Entries.Add(saved);
        return saved;
    }
    string? DockAction(JsonElement args)
    {
        string id = Text(args, "id"), action = Text(args, "action");
        long handle = (long)Number(args, "hwnd");
        if (!dockEntries.TryGetValue(id, out var entry))
        {
            entry = Store.Entries.FirstOrDefault(e => e.Id == id);
            if (entry == null)
                return "Cette application n’est plus disponible.";
        }
        string path = TaskbarNative.LaunchPath(entry.Target);
        // Fenêtres telles que le dock les affiche (identité, arguments, épingles) ; à défaut, par chemin.
        var shown = dockWindows.TryGetValue(entry.Id, out var listed) ? listed.Select(w => w.Hwnd).ToHashSet() : null;
        var matches = TaskbarNative.Applications().Where(w => shown != null ? shown.Contains(w.Handle.ToInt64())
            : SamePath(w.Path, path)).ToArray();
        var selected = matches.FirstOrDefault(w => w.Handle.ToInt64() == handle) ?? matches.FirstOrDefault();
        // Une fenêtre dont le programme est illisible (élevé) a un pseudo-chemin : on peut l'activer ou la fermer, jamais la lancer,
        // l'épingler ni la révéler.
        if (CatalogueWatchRules.IsPseudoPath(path) && action is "open" or "admin" or "pin" or "favorite" or "reveal" or "stop")
            return "Cette fenêtre n’a pas de programme lançable.";
        switch (action)
        {
            case "reorder":
                int from = Store.State.TaskbarPins.IndexOf(id), to = (int)Number(args, "index");
                if (from >= 0)
                {
                    Store.State.TaskbarPins.RemoveAt(from);
                    Store.State.TaskbarPins.Insert(Math.Clamp(to, 0, Store.State.TaskbarPins.Count), id);
                    Store.Save();
                }
                break;
            case "open":
                owner.Launch(entry);
                break;
            case "admin":
                // Une cible shell (application empaquetée) ne s'élève pas : on l'explique au lieu d'échouer en silence.
                if (!DockRules.CanElevate(path, File.Exists(path)))
                    return "Cette application ne peut pas être lancée en administrateur.";
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas", Arguments = entry.Arguments });
                break;
            case "click":
                // Comme la barre Windows : lancer sans fenêtre, réduire l'unique fenêtre active, sinon activer / passer à la suivante.
                long front = AppForeground();
                var (kind, target) = DockRules.Click(matches.Select(w => w.Handle.ToInt64()).ToArray(), front,
                    front != 0 && TaskbarNative.IsIconic(new IntPtr(front)));
                if (kind == DockRules.ClickKind.Launch)
                    owner.Launch(entry);
                else if (kind == DockRules.ClickKind.Minimize)
                    TaskbarNative.ShowWindow(new IntPtr(target), 6);
                else
                {
                    if (TaskbarNative.IsIconic(new IntPtr(target)))
                        TaskbarNative.ShowWindow(new IntPtr(target), 9);
                    ForegroundHelper.Bring(new IntPtr(target));
                }
                break;
            case "sysmenu":
                if (selected != null)
                    dockEvents?.ShowSystemMenu(selected.Handle);
                break;
            case "activate":
                if (selected != null)
                {
                    if (TaskbarNative.IsIconic(selected.Handle))
                        TaskbarNative.ShowWindow(selected.Handle, 9);
                    ForegroundHelper.Bring(selected.Handle);
                }
                break;
            case "minimize":
                if (selected != null)
                    TaskbarNative.ShowWindow(selected.Handle, 6);
                break;
            case "maximize":
                if (selected != null)
                    TaskbarNative.ShowWindow(selected.Handle, 3);
                break;
            case "close":
                if (selected != null && !PostMessageW(selected.Handle, 0x10, IntPtr.Zero, IntPtr.Zero))
                    return "Windows a refusé la fermeture de cette fenêtre.";
                break;
            case "closeAll":
                foreach (var window in matches)
                    if (!PostMessageW(window.Handle, 0x10, IntPtr.Zero, IntPtr.Zero))
                        return "Certaines fenêtres n’ont pas pu être fermées.";
                break;
            case "pin":
                var pin = PersistDockEntry(entry);
                bool wasPinned = Store.State.TaskbarPins.Contains(pin.Id) || Store.State.TaskbarPins.Contains(entry.Id)
                    || Store.State.TaskbarPins.Contains(entry.Target);
                Store.State.TaskbarPins.Remove(pin.Id);
                Store.State.TaskbarPins.Remove(entry.Id);
                Store.State.TaskbarPins.Remove(entry.Target);
                if (!wasPinned)
                    Store.State.TaskbarPins.Add(pin.Id);
                Store.Save();
                break;
            case "favorite":
                var favorite = PersistDockEntry(entry);
                if (!Store.State.Favorites.Remove(favorite.Id))
                {
                    Store.State.Favorites.Add(favorite.Id);
                    if (!Store.State.TaskbarPins.Contains(favorite.Id))
                        Store.State.TaskbarPins.Add(favorite.Id);
                }
                Store.Save();
                break;
            case "jumpItem":
                // L'élément est relu dans le cache du backend : QML ne fournit que des indices, jamais un chemin.
                int category = (int)Number(args, "c"), index = (int)Number(args, "i");
                string expected = Text(args, "title");
                if (!System.Threading.Volatile.Read(ref dockJump).TryGetValue(entry.Id, out var jump) || category < 0
                    || category >= jump.Length || index < 0
                    || index >= jump[category].Items.Length || jump[category].Items[index] is not { Separator: false } item)
                    return "Cet élément n’est plus disponible.";
                // La liste a changé depuis l'affichage du menu : on n'ouvre pas un autre élément.
                if (!string.Equals(item.Title, expected, StringComparison.Ordinal))
                    return null;
                try
                {
                    string file = item.Target.Length > 0 ? item.Target : item.Arguments;
                    UserAppLauncher.Start(file, item.Target.Length > 0 ? item.Arguments : null, item.Directory);
                }
                catch (Exception)
                {
                    return "Impossible d’ouvrir cet élément.";
                }
                break;
            case "reveal":
                owner.Reveal(entry);
                break;
            case "trayMenu":
                if (!Native.GetCursorPos(out var cursor) || TrayHost.Current?.ShowMenu(path, cursor.X, cursor.Y) != true)
                    return "Cette application n’a pas d’icône de notification.";
                break;
            case "stop":
                if (!Flag(args, "confirmed") || !CanStop(path))
                    return "Arrêt refusé pour ce processus.";
                int session = Process.GetCurrentProcess().SessionId;
                // Backend, frontend, descendants et ancêtres (terminal, lanceur) du shell survivent même si leur chemin correspond.
                var shellPids = ProcessUsageSampler.ProtectedPids(ShellRoots());
                foreach (var p in Process.GetProcesses())
                    using (p)
                    {
                        Safe.Try(() =>
                        {
                            if (!shellPids.Contains(p.Id) && p.SessionId == session
                                && SamePath(TaskbarNative.ProcessImagePath((uint)p.Id), path))
                                p.Kill();

                        });
                    }
                backgroundEntries = backgroundEntries.Where(e => !SamePath(e.Target, path)).ToArray();
                backgroundAt = DateTime.MinValue;
                RefreshBackgroundApps();
                break;
        }
        return null;
    }
    // Fichiers déposés sur une icône : application classique par arguments, application empaquetée par activation de fichiers.
    async Task<string?> DockOpenFiles(JsonElement args)
    {
        const string refused = "Cette application ne peut pas ouvrir de fichiers de cette façon.";
        string id = Text(args, "id");
        if (!dockEntries.TryGetValue(id, out var entry) && (entry = Store.Entries.FirstOrDefault(e => e.Id == id)) == null)
            return "Cette application n’est plus disponible.";
        var raw = DockDrop.Raw(args);
        var paths = await Task.Run(() => DockDrop.Validate(raw));
        if (paths == null)
            return "Ces fichiers ne peuvent pas être ouverts.";
        string target = (PackagedApps.Canonical(entry, Store.Entries) ?? entry).Target;
        if (target.StartsWith(PackagedApps.ShellPrefix, StringComparison.OrdinalIgnoreCase) && target.Contains('!'))
        {
            string aumid = target.Substring(PackagedApps.ShellPrefix.Length);
            return await Task.Run(() => shellPort.OpenWithPackage(aumid, paths)) ? null : refused;
        }
        string exe = TaskbarNative.LaunchPath(target);
        // Entrée du menu Démarrer sans chemin (shell:AppsFolder) : le programme de sa fenêtre ouverte, s'il y en a une.
        if (LaunchRules.IsShellTarget(exe) && dockWindows.TryGetValue(entry.Id, out var listed))
        {
            var handles = listed.Select(w => w.Hwnd).ToHashSet();
            exe = TaskbarNative.Applications().FirstOrDefault(w => handles.Contains(w.Handle.ToInt64()))?.Path ?? exe;
        }
        if (!DockDrop.CanReceive(exe))
            return refused;
        const string launcher = "Ce raccourci ne sait pas recevoir de fichiers. Ouvre-les depuis l’application.";
        // Application web vue par sa seule fenêtre : le programme trouvé est le navigateur, pas l'application.
        if (target.Contains("_crx_", StringComparison.OrdinalIgnoreCase))
            return launcher;
        try
        {
            string own = entry.Arguments;
            string arguments = await Task.Run(() => (DockDrop.LinkArguments(target) + " " + own).Trim());
            if (DockDrop.DropsFiles(exe, arguments))
                return launcher;
            await Task.Run(() => shellPort.StartProcess(DockDrop.StartInfo(exe, arguments, paths)));
        }
        catch (Exception ex)
        {
            Store.Log("Dépôt sur le dock : " + ex.Message);
            return "Impossible d’ouvrir ces fichiers avec cette application.";
        }
        return null;
    }
    void DockSystem(string id, bool confirmed = false)
    {
        if (!confirmed && id is "shutdown" or "restart" or "logout" or "hibernate" or "sleep")
            return;
        string target, arguments = "";
        bool admin = false;
        switch (id)
        {
            case "shutdown":
                target = "shutdown.exe";
                arguments = "/s /t 0";
                break;
            case "restart":
                target = "shutdown.exe";
                arguments = "/r /t 0";
                break;
            case "lock":
                SystemActions.LockNow();
                return;
            case "logout":
                target = "shutdown.exe";
                arguments = "/l";
                break;
            case "hibernate":
                System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Hibernate, false, false);
                return;
            case "sleep":
                System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false);
                return;
            case "terminal":
                target = "wt.exe";
                break;
            case "terminalAdmin":
                target = "wt.exe";
                admin = true;
                break;
            case "taskmgr":
                target = "taskmgr.exe";
                break;
            case "settings":
                target = "ms-settings:";
                break;
            case "apps":
                target = "ms-settings:appsfeatures";
                break;
            case "power":
                target = "ms-settings:powersleep";
                break;
            case "system":
                target = "ms-settings:about";
                break;
            case "network":
                target = "ms-settings:network-status";
                break;
            case "devices":
                target = "devmgmt.msc";
                break;
            case "events":
                target = "eventvwr.msc";
                break;
            case "disks":
                target = "diskmgmt.msc";
                break;
            case "computer":
                target = "compmgmt.msc";
                break;
            case "explorer":
                if (!admin && FilesRouting.Usable())
                {
                    FilesDefaultHandler.Open();
                    return;
                }
                if (admin)
                    ExplorerPass.Allow();   // Explorateur demandé expressément : non intercepté
                target = SystemExe.Explorer;
                break;
            case "control":
                target = SystemExe.In32("control.exe");
                break;
            case "desktop":
                TaskbarNative.WindowsKey(0x44);
                return;
            default:
                return;
        }
        Process.Start(new ProcessStartInfo(target, arguments) { UseShellExecute = true, Verb = admin ? "runas" : "open" });
    }
}
