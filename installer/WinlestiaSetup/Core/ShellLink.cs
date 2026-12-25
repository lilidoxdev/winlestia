// Lecture et écriture des raccourcis par IShellLinkW. WScript.Shell passe par la page de codes ANSI : un chemin ou un nom
// cyrillique y échoue sur un Windows français ou anglais.
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace WinlestiaSetup;

static class ShellLink
{
    static readonly Guid Clsid = new("00021401-0000-0000-C000-000000000046");
    const uint RawPath = 0x4;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        [PreserveSig]
        int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, IntPtr findData, uint flags);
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
        try { return use(link); }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    public static void Write(string file, string target, string args, string workDir) => With(link =>
    {
        link.SetPath(target);
        link.SetArguments(args);
        link.SetWorkingDirectory(workDir);
        link.SetIconLocation(target, 0);
        ((IPersistFile)link).Save(file, true);
        return true;
    });

    /// <summary>Cible enregistrée, sans la chercher ; vide si le raccourci n'a pas de chemin.</summary>
    public static string Target(string file) => With(link =>
    {
        ((IPersistFile)link).Load(file, 0);
        var path = new StringBuilder(1024);
        return link.GetPath(path, path.Capacity, IntPtr.Zero, RawPath) == 0
            ? Environment.ExpandEnvironmentVariables(path.ToString()) : "";
    });
}
