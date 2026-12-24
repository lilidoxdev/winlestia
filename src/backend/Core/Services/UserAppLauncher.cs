// language: C# 12, file: UserAppLauncher.cs, target: Windows 11 / .NET 8 WPF, lancement des applications de l'utilisateur via
// ShellExecuteEx
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace PanneauxGlass;

// Les apps mono-instance (Steam -silent, Discord, Spotify...) transmettent leur état d'affichage à l'instance déjà
// résidente : SW_SHOWNORMAL (qui laisse un .lnk appliquer sa propre commande d'affichage) et un droit de premier
// plan accordé à tous les processus sont donc indispensables. Ne sert PAS aux helpers cachés de Winlestia.
internal static class UserAppLauncher
{
    internal const int ShowNormal = 1;
    const uint AsfwAny = 0xFFFFFFFF;
    const uint SeeMaskNoCloseProcess = 0x40, SeeMaskFlagNoUi = 0x400, SeeMaskUnicode = 0x4000, SeeMaskNoAsync = 0x100;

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

    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle, out uint code);

    // Relance cachée « runas » rattachée à une fenêtre, sans boîte d'erreur du shell (refus = Win32Exception 1223) ;
    // rend le code de sortie, null si l'attente expire.
    internal static int? RunElevated(string file, string arguments, IntPtr owner, int waitMs)
    {
        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = Mask | SeeMaskFlagNoUi | SeeMaskNoAsync,
            hwnd = owner,
            lpVerb = "runas",
            lpFile = file,
            lpParameters = arguments,
            lpDirectory = System.IO.Path.GetDirectoryName(file),
            nShow = 0
        };
        if (!ShellExecuteEx(ref info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (info.hProcess == IntPtr.Zero)
            return null;
        try
        {
            uint waited = WaitForSingleObject(info.hProcess, (uint)waitMs);
            if (waited == WaitTimeout)
            {
                var ended = WhenEnded(info.hProcess);
                info.hProcess = IntPtr.Zero;   // la poignée appartient maintenant à l'attente
                throw new ElevationPendingException(ended);
            }
            return waited == 0 && GetExitCodeProcess(info.hProcess, out uint code) ? (int)code : null;
        }
        finally
        {
            if (info.hProcess != IntPtr.Zero)
                CloseHandle(info.hProcess);
        }
    }

    const uint WaitTimeout = 0x102;

    // Fin réelle du processus, sans fil bloqué ni minuteur.
    static Task<int?> WhenEnded(IntPtr process)
    {
        var done = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(process, true) };
        ThreadPool.RegisterWaitForSingleObject(handle, (_, _) =>
        {
            done.TrySetResult(GetExitCodeProcess(process, out uint code) ? (int)code : null);
            handle.Dispose();
        }, null, Timeout.Infinite, true);
        return done.Task;
    }

    // Dossier : séparateur final, sinon ShellExecute peut lancer un « dossier.exe » (ou .bat...) voisin du même nom.
    internal static string ShellTarget(string file, Func<string, bool> isDirectory) =>
        !file.EndsWith('\\') && !file.EndsWith('/') && System.IO.Path.IsPathFullyQualified(file) && isDirectory(file) ? file + "\\" : file;

    internal static void Start(string file, string? arguments = null, string? directory = null, string? verb = null)
    {
        try
        {
            AllowSetForegroundWindow(AsfwAny);
        }
        catch { }
        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf<ShellExecuteInfo>(),
            fMask = Mask,
            lpVerb = string.IsNullOrEmpty(verb) ? null : verb,
            lpFile = ShellTarget(file, System.IO.Directory.Exists),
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

// Attente expirée, processus élevé toujours en cours : son issue n'est pas connue.
internal sealed class ElevationPendingException(Task<int?> ended) : TimeoutException
{
    internal Task<int?> Ended { get; } = ended;
}
