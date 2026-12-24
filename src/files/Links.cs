// Vrais liens (jonction, lien symbolique, point de montage) ou simples marques de réanalyse : les dossiers de OneDrive en portent une
// et se parcourent comme les autres. Toute autre marque, connue ou non, ferme le dossier. Seule l'étiquette, rangée dans l'entrée du
// dossier parent, est lue : rien n'est ouvert ni téléchargé.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinlestiaFiles;

internal static class Links
{
    const uint NameSurrogate = 0x20000000;   // l'étiquette désigne un autre emplacement (IsReparseTagNameSurrogate)
    const uint Cloud = 0x9000001A, CloudMask = 0xFFFF0FFF;

    // Remplacé dans les tests. Reçoit un chemin exact.
    internal static Func<string, uint> TagOf = ReadTag;

    internal static bool IsLink(FileSystemInfo entry) => IsLink(entry.FullName, entry.Attributes);

    // Dossier : tout ce qui porte une marque autre que celle de OneDrive ou d'un service semblable (IO_REPARSE_TAG_CLOUD et ses variantes)
    // ne se parcourt pas. Fichier : seulement ce qui désigne un autre emplacement.
    // Étiquette illisible : IOException, l'appelant ne sait pas ce que contient ce dossier.
    internal static bool IsLink(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) == 0)
            return false;
        uint tag = TagOf(Exact(path));
        return (attributes & FileAttributes.Directory) != 0 ? (tag & CloudMask) != Cloud : (tag & NameSurrogate) != 0;
    }

    internal static bool Closed(FileSystemInfo entry) => Closed(entry.FullName, entry.Attributes);

    // Pour qui peut se passer de ce dossier : illisible, il n'est pas parcouru non plus.
    internal static bool Closed(string path, FileAttributes attributes)
    {
        try
        {
            return IsLink(path, attributes);
        }
        catch (IOException) { return true; }
    }

    // Sans ce préfixe, Windows retire le point ou l'espace qui termine un nom et vise le voisin : `x.` devient `x`. Un parcours part donc
    // d'un chemin exact, que ses sous-dossiers gardent.
    internal static string Exact(string path)
    {
        if (path.Length == 0 || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return path;
        path = path.Replace('/', '\\');
        // Avec le préfixe, plus rien n'est interprété : les chemins relatifs doivent l'être avant.
        if (!Path.IsPathFullyQualified(path) || path.IndexOf(@"\\", 1, StringComparison.Ordinal) > 0
            || path.Split('\\').Any(part => part is "." or ".."))
            path = Path.GetFullPath(path);
        path = Path.TrimEndingDirectorySeparator(path);
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    // Nom fautif d'un chemin que Windows confondrait avec un autre (un composant finit par un point ou une espace) ; null = sans danger.
    // Ni les racines, ni « . » et « .. », ni les emplacements du shell (shell:, ::{…}) n'en sont.
    internal static string? Ambiguous(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.StartsWith("::", StringComparison.Ordinal)
            || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return null;
        path = path.Replace('/', '\\');
        int root = path.StartsWith(@"\\", StringComparison.Ordinal) ? 2 : 0;   // serveur et partage
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            path = path[8..];
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            (path, root) = (path[4..], 0);
        else
            path = path[root..];
        return path.Split('\\').Skip(root).FirstOrDefault(part => part.Length > 0 && part is not ("." or "..") && part[^1] is '.' or ' ');
    }

    // Dernier recours, pour le code qui écrit sans pouvoir expliquer : l'appelant a déjà refusé avec un message.
    internal static void Demand(string path)
    {
        if (Ambiguous(path) is { } name)
            throw new IOException("ambiguous name: " + name);
    }

    static uint ReadTag(string path)
    {
        string name = Exact(path);
        using var find = FindFirstFileExW(name, 1 /* FindExInfoBasic */, out var data, 0, IntPtr.Zero, 0);
        if (find.IsInvalid)
            throw new IOException("reparse tag", Marshal.GetHRForLastWin32Error());
        return (data.Attributes & (uint)FileAttributes.ReparsePoint) != 0 ? data.Tag : 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct FindData
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint SizeHigh, SizeLow, Tag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string Short;
    }

    sealed class FindHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public FindHandle() : base(true) { }
        protected override bool ReleaseHandle() => FindClose(handle);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern FindHandle FindFirstFileExW(string name, int level, out FindData data, int search, IntPtr filter, int flags);
    [DllImport("kernel32.dll")]
    static extern bool FindClose(IntPtr find);
}
