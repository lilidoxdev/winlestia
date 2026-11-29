// language: C# 12, file: UserAppLauncher.cs, target: Windows 11 / .NET 8 WPF, lancement des applications de l'utilisateur via ShellExecuteEx
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PanneauxGlass;

// Les apps mono-instance (Steam -silent, Discord, Spotify...) transmettent leur état d'affichage à l'instance déjà
// résidente : SW_SHOWNORMAL (qui laisse un .lnk appliquer sa propre commande d'affichage) et un droit de premier
// plan accordé à tous les processus sont donc indispensables. Ne sert PAS aux helpers cachés de Winlestia.
internal static class UserAppLauncher
{
    internal const int ShowNormal = 1;
    const uint AsfwAny = 0xFFFFFFFF;
    const uint SeeMaskNoCloseProcess = 0x40, SeeMaskFlagNoUi = 0x400, SeeMaskUnicode = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpVerb;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpParameters;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp, lpIDList;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIcon, hProcess;
    }

    [DllImport("shell32.dll", EntryPoint = "ShellExecuteExW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool ShellExecuteEx(ref ShellExecuteInfo info);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    internal static uint Mask => SeeMaskNoCloseProcess | SeeMaskUnicode;

    internal static void Start(string file, string? arguments = null, string? directory = null, string? verb = null)
    {
        try { AllowSetForegroundWindow(AsfwAny); } catch { }
        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = Mask,
            lpVerb = string.IsNullOrEmpty(verb) ? null : verb,
            lpFile = file,
            lpParameters = string.IsNullOrEmpty(arguments) ? null : arguments,
            lpDirectory = string.IsNullOrEmpty(directory) ? null : directory,
            nShow = ShowNormal
        };
        if (!ShellExecuteEx(ref info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (info.hProcess != IntPtr.Zero)
            CloseHandle(info.hProcess);
    }
}
