// Lecture et écriture d'un raccourci .lnk (IShellLinkW). À appeler sur un thread STA hors de l'interface (ShellSta.Run).
//   ShellLink.Write(fichier, cible)   crée ou remplace le .lnk ; dossier de travail = dossier de la cible.
//   ShellLink.Read(fichier)           cible enregistrée, sans jamais la chercher ni l'ouvrir ; null si elle n'a pas de chemin.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace WinlestiaFiles;

internal sealed record LinkTarget(string Path, bool IsFolder);

internal static class ShellLink
{
    static readonly Guid Clsid = new("00021401-0000-0000-C000-000000000046");
    const uint SLGP_RAWPATH = 0x4;
    const int MaxPath = 1024;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        [PreserveSig]
        int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length,
            [Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 592)] byte[] findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    static T With<T>(Func<IShellLinkW, T> use)
    {
        var link = (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(Clsid)!)!;
        try
        {
            return use(link);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    internal static void Write(string file, string target) => With(link =>
    {
        link.SetPath(target);
        if (Path.GetDirectoryName(target) is { Length: > 0 } parent && !Directory.Exists(target))
            link.SetWorkingDirectory(parent);
        ((IPersistFile)link).Save(file, true);
        return true;
    });

    internal static LinkTarget? Read(string file) => With(link =>
    {
        ((IPersistFile)link).Load(file, 0 /* STGM_READ */);
        // WIN32_FIND_DATAW (592 octets) : les attributs viennent du raccourci, pas du disque.
        var data = new byte[592];
        var path = new StringBuilder(MaxPath);
        if (link.GetPath(path, path.Capacity, data, SLGP_RAWPATH) != 0 || path.Length == 0)
            return null;
        string target = Environment.ExpandEnvironmentVariables(path.ToString());
        return new LinkTarget(target, (BitConverter.ToUInt32(data, 0) & (uint)FileAttributes.Directory) != 0);
    });
}
