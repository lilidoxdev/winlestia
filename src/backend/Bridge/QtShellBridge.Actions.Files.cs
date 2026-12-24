// language: C# 12, file: QtShellBridge.Actions.Files.cs, target: Windows 11 / .NET 8, actions du pont : fichiers, corbeille, bureaux
// virtuels, dock et recherche de fichiers
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Devices.Radios;
namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    [BridgeAction("clipboardFiles")]
    void OnClipboardFiles(BridgeCall c)
    {
        if (c.Args.TryGetProperty("paths", out var clipPaths))
        {
            var files = clipPaths.EnumerateArray().Select(p => p.GetString() ?? "").ToArray();
            if (RecycleActions.Ambiguous(files) is { } told)
            {
                c.Notice = told;
                return;
            }
            RecycleActions.ClipboardFiles(files);
            c.Notice = "Fichiers copiés dans le presse-papiers.";
        }
    }

    [BridgeAction("zipFiles")]
    async Task OnZipFiles(BridgeCall c)
    {
        if (c.Args.TryGetProperty("paths", out var zipPaths))
        {
            var files = zipPaths.EnumerateArray().Select(p => p.GetString() ?? "").ToArray();
            if (RecycleActions.Ambiguous(files) is { } told)
            {
                c.Notice = told;
                return;
            }
            string? destination = RecycleActions.ChooseZip(files);
            if (destination != null)
            {
                bool whole = await Task.Run(() => RecycleActions.Zip(files, destination));
                c.Notice = whole ? "Archive ZIP créée." : TrayStrings.Get("zipWithoutLinks");   // déjà traduit, affiché tel quel
            }
        }
    }

    [BridgeAction("explorerPalette")]
    async Task OnExplorerPalette(BridgeCall c)
    {
        c.Notice = null;
        await Task.Run(() => shellPort.SyncExplorerPalette(Text(c.Args, "accent"), Text(c.Args, "background"), Text(c.Args, "text")));
    }

    [BridgeAction("explorerFolder")]
    void OnExplorerFolder(BridgeCall c)
    {
        string? picked = shellPort.PickFolder();
        if (picked != null && !Store.State.ExplorerFolders.Contains(picked))
        {
            Store.State.ExplorerFolders.Add(picked);
            Store.Save();
        }
    }

    [BridgeAction("explorerRestore")]
    async Task OnExplorerRestore(BridgeCall c)
    {
        Store.State.ExplorerTheme = false;
        Store.Save();
        c.Notice = await Task.Run(() => shellPort.RestoreExplorer());
    }

    [BridgeAction("explorerReport")]
    void OnExplorerReport(BridgeCall c)
    {
        owner.LaunchTarget(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                        "Winlestia",
                                        "Explorer",
                                        "last-report.txt"));
    }

    [BridgeAction("explorerOpen")]
    void OnExplorerOpen(BridgeCall c)
    {
        owner.LaunchTarget(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
    }

    [BridgeAction("emptyRecycleBin")]
    void OnEmptyRecycleBin(BridgeCall c)
    {
        // Confirmation native de Windows (aucun flag de suppression silencieuse) : l'appel peut attendre l'utilisateur, hors du fil du
        // pipe.
        _ = Task.Run(() =>
        {
            shellPort.EmptyRecycleBin();
            RecycleActions.Invalidate();
            Send("recycleEmptied");
        });
    }

    [BridgeAction("openRecycleBin")]
    void OnOpenRecycleBin(BridgeCall c)
    {
        shellPort.OpenRecycleBin();
    }

    [BridgeAction("desktopSwitch")]
    void OnDesktopSwitch(BridgeCall c)
    {
        int rel = (int)Math.Clamp(Number(c.Args, "relative"), -1, 1), to = (int)Number(c.Args, "index");
        _ = Task.Run(() => desktopPort.SwitchDesktop(to, rel));
    }

    [BridgeAction("desktopNew")]
    void OnDesktopNew(BridgeCall c)
    {
        _ = Task.Run(() => desktopPort.NewDesktop());
    }

    [BridgeAction("desktopClose")]
    void OnDesktopClose(BridgeCall c)
    {
        int at = (int)Number(c.Args, "index") - 1;
        _ = Task.Run(() => desktopPort.CloseDesktop(at));
    }

    [BridgeAction("recycleFiles")]
    void OnRecycleFiles(BridgeCall c)
    {
        if (c.Args.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Array)
        {
            var files = paths.EnumerateArray().Select(p => p.GetString() ?? "").ToArray();
            c.Notice = RecycleActions.Ambiguous(files);   // déjà traduit
            if (RecycleActions.Recycle(files) > 0)
                Send("recycled");   // retour visuel de l'icône Corbeille du dock
        }
    }

    [BridgeAction("dockApp")]
    async Task OnDockApp(BridgeCall c)
    {
        c.Notice = Text(c.Args, "action") == "openFiles" ? await DockOpenFiles(c.Args) : DockAction(c.Args);
        nextTasks = DateTime.MinValue;
    }

    [BridgeAction("trayClick")]
    void OnTrayClick(BridgeCall c)
    {
        c.Notice = TrayAction(c.Args);
    }

    [BridgeAction("trayKill")]
    void OnTrayKill(BridgeCall c)
    {
        c.Notice = TrayKill(c.Args);
    }

    [BridgeAction("dockPreview")]
    void OnDockPreview(BridgeCall c)
    {
        DockPreviewOpen(c.Args);
    }

    [BridgeAction("dockPreviewEnd")]
    void OnDockPreviewEnd(BridgeCall c)
    {
        DockPreviewEnd(c.Args);
    }

    [BridgeAction("runningRefresh")]
    void OnRunningRefresh(BridgeCall c)
    {
        RefreshBackgroundApps();
        nextTasks = DateTime.MinValue;
    }

    [BridgeAction("openFiles")]
    void OnOpenFiles(BridgeCall c)
    {
        shellPort.OpenFilesHandler();
    }

    [BridgeAction("windowList")]
    async Task OnWindowList(BridgeCall c)
    {
        c.WindowItems = await Task.Run(() => desktopPort.PaletteWindows().Take(60).ToArray());
    }

    // Vue d'ensemble : fenêtres du bureau virtuel courant, ordre Z. Activation et fermeture : overviewAct (hwnd).
    [BridgeAction("overviewWindows")]
    async Task OnOverviewWindows(BridgeCall c)
    {
        var raw = await Task.Run(WindowOverview.Read);
        var shellPids = new HashSet<uint> { (uint)Environment.ProcessId, System.Threading.Volatile.Read(ref frontendWindowPid) };
        c.WindowItems = await dispatcher.InvokeAsync(() =>
        {
            var items = OverviewItems(raw, shellPids);
            overviewHwnds = new HashSet<long>(items.Select(i => i.Hwnd));
            return items;
        });
    }

    HashSet<long> overviewHwnds = new();

    // Agit directement sur la poignée, sans passer par le dock : seulement une fenêtre de la dernière liste, encore valide.
    [BridgeAction("overviewAct")]
    void OnOverviewAct(BridgeCall c)
    {
        if (!long.TryParse(Text(c.Args, "hwnd"), out long hwnd) || !overviewHwnds.Contains(hwnd))
            return;
        c.Notice = WindowOverview.Act(hwnd, Text(c.Args, "action"));
    }

    // Paroles : le canal est strictement séquentiel, la commande ne doit donc jamais attendre le réseau. Elle répond tout de suite
    // (résultat connu, ou "loading" et recherche lancée hors du canal) ; à la fin, l'évènement `lyrics` invite le client à
    // renvoyer la commande pour lire le résultat.
    [BridgeAction("lyrics")]
    async Task OnLyrics(BridgeCall c)
    {
        string title = Text(c.Args, "title"), key = Text(c.Args, "key");
        if (!Store.State.Lyrics)
        {
            c.Lyrics = LyricsService.Payload(LyricsResult.Off, key);
            return;
        }
        string artist = Text(c.Args, "artist"), album = Text(c.Args, "album");
        double duration = Number(c.Args, "duration");
        var result = title.Length == 0
            ? LyricsResult.None
            : await Task.Run(() => LyricsService.Shared.Request(title, artist, album, duration,
                () => _ = dispatcher.BeginInvoke((Action)(() => { if (!disposed) Send("lyrics"); }))));
        c.Lyrics = LyricsService.Payload(result, key);
    }

    [BridgeAction("fileSearch")]
    void OnFileSearch(BridgeCall c)
    {
        fileSearch.Start(Text(c.Args, "term"),
                         (long)Number(c.Args, "gen"),
                         () => _ = dispatcher.BeginInvoke((Action)(() => { if (!disposed) Send("files"); })));
    }

    [BridgeAction("fileResults")]
    void OnFileResults(BridgeCall c)
    {
        c.FileItems = fileSearch.Payload();
    }

    [BridgeAction("fileCancel")]
    void OnFileCancel(BridgeCall c)
    {
        fileSearch.Cancel();
    }

    [BridgeAction("fileOpen")]
    void OnFileOpen(BridgeCall c)
    {
        if (fileSearch.TryResolve((long)Number(c.Args, "gen"), (int)Number(c.Args, "index"), out var filePath))
        {
            try
            {
                if (FileQuery.IsExecutable(filePath))
                {
                    var selectInfo = new ProcessStartInfo(SystemExe.Explorer) { UseShellExecute = false };
                    selectInfo.ArgumentList.Add("/select," + filePath.Replace("\"", ""));
                    FilesRouting.OpenOrElse(filePath, true, () => shellPort.StartProcess(selectInfo));
                }
                else
                    shellPort.StartProcess(new ProcessStartInfo(UserAppLauncher.ShellTarget(filePath, Directory.Exists))
                    {
                        UseShellExecute = true
                    });
            }
            catch { c.Notice = "Impossible d’ouvrir ce fichier."; }
        }
    }
}
