// C# 12 / RecycleActions.cs / Windows 11. Seuls les dépôts explicites de fichiers locaux utilisent l'opération de corbeille de Windows.
using System;
using System.Linq;
using System.Collections.Specialized;
using System.IO.Compression;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualBasic.FileIO;
namespace PanneauxGlass;

internal static class RecycleActions
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr owner, string? root, uint flags);
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct QueryInfo
    {
        public uint Size; public long Bytes; public long Items;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref QueryInfo info);
    // Flags à 0 : la confirmation, la progression et le son natifs de Windows restent actifs (pas de SHERB_NOCONFIRMATION).
    internal static void Empty()
    {
        int result = SHEmptyRecycleBin(IntPtr.Zero, null, 0);
        if (result < 0)
            Marshal.ThrowExceptionForHR(result);
        Refresh();
    }
    // Ouvre la Corbeille : Winlestia Fichiers quand il est le gestionnaire par défaut, sinon l'Explorateur.
    internal static void Open()
        => FilesRouting.OpenOrElse("shell:RecycleBinFolder", false, () => System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(PanneauxGlass.SystemExe.Explorer, "shell:RecycleBinFolder")
            {
                UseShellExecute = false
            })?.Dispose());
    // Corbeille non vide ? Jamais d'appel bloquant ici : valeur en cache,
    // rafraîchie en arrière-plan (au plus une requête) quand elle a plus de 10 s.
    static volatile bool full; static long checkedAt; static int refreshing;
    internal static void Invalidate() => Refresh();
    internal static bool IsFull()
    {
        long stamp = Interlocked.Read(ref checkedAt);
        if (stamp == 0 || Environment.TickCount64 - stamp >= 10000)
            Refresh();
        return full;
    }
    static void Refresh()
    {
        if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0)
            return;
        _ = Task.Run(() =>
        {
            try
            {
                var info = new QueryInfo { Size = (uint)Marshal.SizeOf<QueryInfo>() };
                full = SHQueryRecycleBin(null, ref info) >= 0 && info.Items > 0;
            }
            catch { full = false; }
            Interlocked.Exchange(ref checkedAt, Math.Max(1, Environment.TickCount64));
            Volatile.Write(ref refreshing, 0);
        });
    }
    internal static string[] Existing(string[] paths) => paths.Where(Path.IsPathFullyQualified).Select(Path.GetFullPath).Where(p
        => File.Exists(p) || Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    internal static void ClipboardFiles(string[] paths)
    {
        var values = new StringCollection();
        values.AddRange(Existing(paths));
        if (values.Count > 0)
            System.Windows.Clipboard.SetFileDropList(values);
    }
    internal static string? ChooseZip(string[] paths)
    {
        var valid = Existing(paths);
        if (valid.Length == 0)
            return null;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Créer une archive ZIP",
            Filter = "Archive ZIP|*.zip",
            DefaultExt = ".zip",
            FileName = "Winlestia-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip",
            InitialDirectory = Path.GetDirectoryName(valid[0])
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
    // Faux si des liens ou des jonctions ont été laissés de côté : l'archive est faite, sans eux.
    internal static bool Zip(string[] paths, string destination)
    {
        WinlestiaFiles.Links.Demand(destination);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string[] own = { WinlestiaFiles.Links.Exact(destination), WinlestiaFiles.Links.Exact(temporary) };
        bool whole = true;
        try
        {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                var names = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Add(string path, string name)
                {
                    if (own.Contains(path, StringComparer.OrdinalIgnoreCase))
                        return;
                    var attributes = File.GetAttributes(path);
                    if (WinlestiaFiles.Links.IsLink(path, attributes))
                    {
                        whole = false;   // jamais ce qu'il désigne (contenu d'ailleurs, boucles)
                        return;
                    }
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        archive.CreateEntry(name + "/");
                        foreach (var child in Directory.EnumerateFileSystemEntries(path))
                            Add(child, name + "/" + Path.GetFileName(child));
                    }
                    else
                        archive.CreateEntryFromFile(path, name, CompressionLevel.Fastest);
                }
                foreach (var path in Existing(paths))
                {
                    string original = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
                    if (string.IsNullOrEmpty(original))
                        original = "Volume";
                    string name = original;
                    int n = 2;
                    while (!names.Add(name))
                        name = Path.GetFileNameWithoutExtension(original) + " (" + n++ + ")" + Path.GetExtension(original);
                    Add(WinlestiaFiles.Links.Exact(path), name);
                }
            }
            File.Move(temporary, destination, true);
            return whole;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    // `x.` : Windows viserait son voisin `x`. Un seul nom de ce genre et rien n'est fait ; la phrase à montrer, ou null.
    internal static string? Ambiguous(string[] paths) => paths.Select(WinlestiaFiles.Links.Ambiguous).FirstOrDefault(n => n != null)
        is { } name ? string.Format(TrayStrings.Get("ambiguousName"), name, name.TrimEnd('.', ' ') is { Length: > 0 } meant ? meant : ".")
        : null;
    // Remplacé dans les tests : rien ne part dans la vraie Corbeille.
    internal static Action<string> ToBin = SendToBin;
    static void SendToBin(string path)
    {
        if (Directory.Exists(path))
            FileSystem.DeleteDirectory(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
        else
            FileSystem.DeleteFile(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
    }
    internal static int Recycle(string[] paths)
    {
        if (Ambiguous(paths) != null)
            return 0;
        int done = 0;
        foreach (string value in paths)
        {
            string path = Path.GetFullPath(value);
            if (!Path.IsPathFullyQualified(value) || !File.Exists(path) && !Directory.Exists(path))
                continue;
            ToBin(path);
            if (!File.Exists(path) && !Directory.Exists(path))
                done++;
        }
        if (done > 0)
            Invalidate();
        return done;
    }
}
