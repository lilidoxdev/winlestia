// language: C# 12, file: ForegroundHelper.cs, target: Windows 11 / .NET 8. Activation d'une fenêtre malgré le verrou de premier plan :
// SetForegroundWindow, puis rattachement bref au thread du premier plan, puis Alt synthétique ; chaque étape est vérifiée.
using System;
using System.Runtime.InteropServices;

namespace PanneauxGlass;

internal static class ForegroundHelper
{
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
    const byte VkMenu = 0x12;

    // Vrai si la fenêtre est au premier plan à la fin.
    internal static bool Bring(IntPtr window)
    {
        if (window == IntPtr.Zero || !Native.IsWindow(window))
            return false;
        GetWindowThreadProcessId(window, out uint targetPid);
        if (targetPid != 0)
            AllowSetForegroundWindow(targetPid);
        TaskbarNative.SetForegroundWindow(window);
        if (Native.GetForegroundWindow() == window)
            return true;
        IntPtr foreground = Native.GetForegroundWindow();
        uint foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _), self = GetCurrentThreadId();
        bool attached = foregroundThread != 0 && foregroundThread != self && AttachThreadInput(self, foregroundThread, true);
        try
        {
            BringWindowToTop(window);
            TaskbarNative.SetForegroundWindow(window);
        }
        finally
        {
            if (attached)
                AttachThreadInput(self, foregroundThread, false);
        }
        if (Native.GetForegroundWindow() == window)
            return true;
        // Dernier recours : un Alt (appui + relâchement) lève le verrou de premier plan.
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(VkMenu, 0, 2, UIntPtr.Zero);
        TaskbarNative.SetForegroundWindow(window);
        return Native.GetForegroundWindow() == window;
    }
}
