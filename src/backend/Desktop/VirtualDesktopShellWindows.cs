// Keeps only the Winlestia Qt frontend windows on the current Windows virtual desktop.
// Uses the documented IVirtualDesktopManager API (Windows 10+ desktop apps).
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace PanneauxGlass;

internal static class VirtualDesktopShellWindows
{
    [ComImport]
    [Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
    [ClassInterface(ClassInterfaceType.None)]
    private class VirtualDesktopManagerCom { }

    [ComImport]
    [Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(
            IntPtr topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrentDesktop);
        [PreserveSig]
        int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
        [PreserveSig]
        int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("ole32.dll")]
    static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll")]
    static extern void CoUninitialize();

    internal static bool TryMoveProcessWindows(uint processId, Guid targetDesktop, out int windows)
    {
        windows = 0;
        if (processId == 0 || targetDesktop == Guid.Empty)
            return false;

        bool uninitialize = false;
        bool complete = true;
        IVirtualDesktopManager? manager = null;
        try
        {
            uint apartment = Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? 0x2u : 0u;
            int init = CoInitializeEx(IntPtr.Zero, apartment);
            if (init < 0 && init != unchecked((int)0x80010106))
                Marshal.ThrowExceptionForHR(init);
            uninitialize = init >= 0;
            var activeManager = (IVirtualDesktopManager)new VirtualDesktopManagerCom();
            manager = activeManager;

            int windowCount = 0;
            bool enumerated = EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint ownerPid);
                if (ownerPid != processId)
                    return true;
                windowCount++;
                if (activeManager.GetWindowDesktopId(window, out Guid currentDesktop) != 0)
                {
                    complete = false;
                    return true;
                }
                if (currentDesktop != targetDesktop)
                {
                    Guid destination = targetDesktop;
                    if (activeManager.MoveWindowToDesktop(window, ref destination) != 0)
                        complete = false;
                }
                return true;
            }, IntPtr.Zero);
            windows = windowCount;
            return enumerated && complete;
        }
        catch (Exception ex)
        {
            Store.Log("Virtual desktop shell sync: " + ex.GetType().Name + ": " + ex.Message);
            return false;
        }
        finally
        {
            if (manager != null && Marshal.IsComObject(manager))
                Marshal.FinalReleaseComObject(manager);
            if (uninitialize)
                CoUninitialize();
        }
    }
}
