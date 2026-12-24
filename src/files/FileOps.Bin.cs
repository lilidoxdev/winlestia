// Ce que la Corbeille d'un volume accepte. Au-delà de sa capacité, Windows propose une suppression définitive : une annulation n'en
// fait jamais, elle refuse avant.
using System;
using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace WinlestiaFiles;

internal static partial class FileOps
{
    // Corbeille, ou suppression définitive déjà confirmée. WANTNUKEWARNING : si la Corbeille manque ou est trop petite, Windows avertit
    // avant de supprimer définitivement, même en mode silencieux.
    internal static uint DeleteFlags(bool permanent) => permanent ? FOF_NOCONFIRMATION
        : FOF_ALLOWUNDO | FOFX_ADDUNDORECORD | FOFX_RECYCLEONDELETE | FOF_WANTNUKEWARNING;

    // Appelé pendant l'opération, sur son fil. Réglage illisible : Windows décidera, et avertira.
    static bool FitsBin(string path)
    {
        try
        {
            var root = new StringBuilder(300);
            var volume = new StringBuilder(60);
            if (!GetVolumePathNameW(path, root, root.Capacity)
                || !GetVolumeNameForVolumeMountPointW(root.ToString(), volume, volume.Capacity))
                return true;
            string name = volume.ToString();   // \\?\Volume{guid}\
            int from = name.IndexOf('{'), to = name.IndexOf('}');
            using var key = from < 0 || to < from ? null : Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + name[from..(to + 1)]);
            if (key?.GetValue("NukeOnDelete") is 1)
                return false;
            return key?.GetValue("MaxCapacity") is not int megabytes || !Exceeds(path, (long)(uint)megabytes << 20);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }

    internal static bool Exceeds(string path, long limit)
    {
        path = Links.Exact(path);
        if (!Directory.Exists(path))
            return new FileInfo(path).Length > limit;
        if (Links.Closed(new DirectoryInfo(path)))
            return false;   // seul le lien part
        long total = 0;
        var all = new EnumerationOptions { AttributesToSkip = 0, RecurseSubdirectories = true };
        var sizes = new FileSystemEnumerable<long>(path, (ref FileSystemEntry e) => e.IsDirectory ? 0 : e.Length, all)
        {
            ShouldRecursePredicate = (ref FileSystemEntry e) => !Links.Closed(e.ToFullPath(), e.Attributes)
        };
        foreach (long size in sizes)
            if ((total += size) > limit)
                return true;
        return false;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetVolumePathNameW(string path, StringBuilder root, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder name, int size);
}
