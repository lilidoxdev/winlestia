// Contenu d'Accueil : fichiers récents de Windows, dossiers épinglés et fréquents de son accès rapide.
// (L'accès rapide de l'Explorateur est distinct de la liste épinglée de Fichiers, voir QuickAccess.cs.)
//
// Branchement (rien ne bloque le fil d'interface ; une liste vide remplace un échec ou un délai dépassé) :
//   await HomeItems.RecentAsync(20, jeton)     fichiers récents, du plus neuf au plus ancien. Checked = false : cible réseau, jamais
//                                              sondée, elle peut être absente.
//   await HomeItems.FoldersAsync(jeton)        dossiers épinglés (dans l'ordre de Windows) puis fréquents.
//   await HomeItems.PinAsync(dossier, true)    épingle (false : désépingle) par le verbe de Windows ; vrai si l'état demandé est constaté.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace WinlestiaFiles;

internal sealed record RecentFile(string Path, string Name, DateTime UsedUtc, bool Checked);
internal sealed record HomeFolder(string Path, string Name, bool Pinned);

// Accès à Windows ; remplacé dans les tests, qui ne touchent jamais au vrai accès rapide.
internal interface IHomePort
{
    string? RecentDir();
    LinkTarget? ReadLink(string file);
    bool IsNetwork(string path);
    bool Exists(string path);
    IReadOnlyList<HomeFolder> Folders();
    void SetPinned(string path, bool pinned);
}

internal static class HomeItems
{
    // Raccourcis lus au plus par demande : le dossier Recent peut en contenir des milliers.
    const int MaxLinks = 300;
    const int StateTries = 8, StatePauseMs = 200;

    internal static IHomePort Port = new WindowsHomePort();
    internal static TimeSpan Timeout = TimeSpan.FromSeconds(5);

    internal static Task<IReadOnlyList<RecentFile>> RecentAsync(int max = 20, CancellationToken cancel = default) =>
        Bounded<IReadOnlyList<RecentFile>>("HomeRecent", t => ReadRecent(max, t), Array.Empty<RecentFile>(), cancel);

    internal static Task<IReadOnlyList<HomeFolder>> FoldersAsync(CancellationToken cancel = default) =>
        Bounded<IReadOnlyList<HomeFolder>>("HomeFolders", _ => Sorted(Port.Folders()), Array.Empty<HomeFolder>(), cancel);

    internal static Task<bool> PinAsync(string folder, bool pinned, CancellationToken cancel = default) => Bounded("HomePin", t =>
    {
        bool Pinned() => Port.Folders().Any(f => f.Pinned && Same(f.Path, folder));
        // pintohome bascule sur certaines versions de Windows : ne rien demander si l'état est déjà le bon.
        if (Pinned() == pinned)
            return true;
        if (pinned && !Port.IsNetwork(folder) && !Port.Exists(folder))
            return false;
        t.ThrowIfCancellationRequested();
        Port.SetPinned(folder, pinned);
        for (int i = 0; i < StateTries; i++)
        {
            if (Pinned() == pinned)
                return true;
            t.WaitHandle.WaitOne(StatePauseMs);
            t.ThrowIfCancellationRequested();
        }
        return false;
    }, false, cancel);

    static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    static IReadOnlyList<HomeFolder> Sorted(IReadOnlyList<HomeFolder> folders) =>
        folders.DistinctBy(f => f.Path.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase).OrderBy(f => !f.Pinned).ToList();

    static IReadOnlyList<RecentFile> ReadRecent(int max, CancellationToken cancel)
    {
        var found = new List<RecentFile>();
        if (max <= 0 || Port.RecentDir() is not { } dir || !Directory.Exists(dir))
            return found;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in new DirectoryInfo(dir).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxLinks))
        {
            cancel.ThrowIfCancellationRequested();
            LinkTarget? target;
            try
            {
                target = Port.ReadLink(link.FullName);
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException) { continue; }
            if (target is null or { IsFolder: true } || !System.IO.Path.IsPathFullyQualified(target.Path) || !seen.Add(target.Path))
                continue;
            bool network = Port.IsNetwork(target.Path);
            if (!network && !Port.Exists(target.Path))
                continue;
            found.Add(new RecentFile(target.Path, System.IO.Path.GetFileName(target.Path), link.LastWriteTimeUtc, !network));
            if (found.Count == max)
                break;
        }
        return found;
    }

    // Le shell peut rester bloqué sur un lecteur absent : au-delà du délai, le thread est laissé à lui-même.
    static async Task<T> Bounded<T>(string name, Func<CancellationToken, T> body, T fallback, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var token = stop.Token;
        var work = ShellSta.Run(name, () => body(token));
        try
        {
            return await work.WaitAsync(Timeout, cancel);
        }
        // Le shell lève des exceptions de tout type : seule l'annulation demandée remonte.
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            Perf.Log(name + ": " + ex.Message);
            return fallback;
        }
        finally
        {
            stop.Cancel();
            _ = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}

internal sealed class WindowsHomePort : IHomePort
{
    // « Dossiers fréquents » de l'accès rapide : épinglés et fréquents, sans les fichiers récents.
    const string FrequentFolders = "shell:::{3936E9E4-D92C-4EEE-A85A-BC16D5EA0819}";

    public string? RecentDir() => Environment.GetFolderPath(Environment.SpecialFolder.Recent) is { Length: > 0 } dir ? dir : null;
    public LinkTarget? ReadLink(string file) => ShellLink.Read(file);
    public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public bool IsNetwork(string path)
    {
        if (VirtualFolders.IsUnc(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return true;
        return Path.GetPathRoot(path) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Network;
    }

    // Automation du shell (Shell.Application) : chaque objet COM est relâché à la fin.
    static T With<T>(Func<dynamic, List<object>, T> use)
    {
        var held = new List<object>();
        try
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
            held.Add(shell);
            return use(shell, held);
        }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException ex) { throw new COMException(ex.Message); }
        finally
        {
            for (int i = held.Count - 1; i >= 0; i--)
                Marshal.FinalReleaseComObject(held[i]);
        }
    }

    static T Keep<T>(List<object> held, T value)
    {
        if (value is not null && Marshal.IsComObject(value))
            held.Add(value);
        return value;
    }

    static List<(dynamic Item, HomeFolder Folder)> Read(object automation, List<object> held)
    {
        dynamic shell = automation;
        var list = new List<(dynamic, HomeFolder)>();
        dynamic? space = Keep<object?>(held, (object?)shell.NameSpace(FrequentFolders));
        if (space is null)
            return list;
        dynamic items = Keep<object>(held, (object)space.Items());
        int count = items.Count;
        for (int i = 0; i < count; i++)
        {
            object? raw = Keep<object?>(held, (object?)items.Item(i));
            if (raw is null)
                continue;
            dynamic item = raw;
            string path = item.Path ?? "";
            if (path.Length == 0 || path.StartsWith("::", StringComparison.Ordinal))
                continue;
            object? pinned = item.ExtendedProperty("System.Home.IsPinned");
            list.Add((item, new HomeFolder(path, (string)(item.Name ?? ""), pinned is true)));
        }
        return list;
    }

    public IReadOnlyList<HomeFolder> Folders() => With<IReadOnlyList<HomeFolder>>((shell, held) =>
    {
        var list = new List<HomeFolder>();
        foreach (var (_, folder) in Read((object)shell, held))
            list.Add(folder);
        return list;
    });

    public void SetPinned(string path, bool pinned) => With((shell, held) =>
    {
        if (pinned)
        {
            dynamic? folder = Keep<object?>(held, (object?)shell.NameSpace(path));
            if (folder is not null)
            {
                dynamic self = Keep<object>(held, (object)folder.Self);
                self.InvokeVerb("pintohome");
            }
            return true;
        }
        foreach (var (item, folder) in Read((object)shell, held))
        {
            if (folder.Pinned && string.Equals(folder.Path.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                item.InvokeVerb("unpinfromhome");
        }
        return true;
    });
}
