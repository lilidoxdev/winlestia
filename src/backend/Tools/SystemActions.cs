// C# 12, fichier SystemActions.cs, cible Windows 11 / .NET 8, commandes système réversibles avec confirmation explicite
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace PanneauxGlass;
// Chaque commande destructrice demande une fois, dans la même couche de verre, puis s'exécute. Rien ne touche aux fichiers de
// l'utilisateur.
internal static class SystemActions
{
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr handle, string? root, uint flags);
    internal static void Lock(Coordinator owner)
    {
        owner.CollapseImmediately();
        LockWorkStation();
    }
    internal static bool LockNow() => LockWorkStation();
    internal static void Sleep(Coordinator owner)
    {
        owner.CollapseImmediately();
        if (!SetSuspendState(false, false, false))
            owner.Message("La mise en veille n’a pas pu être déclenchée sur ce PC.");
    }
    internal static void Screenshot(Coordinator owner) => owner.LaunchWindowsShortcut(new WindowsShortcut
    {
        Name = "Capture",
        Target = "ms-screenclip:"
    });
    internal static void TaskManager(Coordinator owner)
    {
        owner.CollapseImmediately();
        TryStart(SystemExe.In32("taskmgr.exe"), "", owner);
    }
    internal static void EmptyBin(Coordinator owner)
    {
        if (!owner.Confirm(
            "Vider la corbeille ?\n\nLes fichiers qu’elle contient seront supprimés définitivement, sans passer par le Bureau."))
            return;
        int code = SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
        owner.ShowToast(code == 0 ? "Corbeille vidée" : "La corbeille est déjà vide");
    }
    internal static void Power(Coordinator owner, bool restart)
    {
        string verb = restart ? "Redémarrer" : "Éteindre";
        if (!owner.Confirm(verb + " le PC maintenant ?\n\nEnregistre ton travail avant de continuer."))
            return;
        owner.CollapseImmediately();
        TryStart(SystemExe.In32("shutdown.exe"), restart ? "/r /t 0" : "/s /t 0", owner);
    }
    internal static void Copy(Coordinator owner, string text, string label)
    {
        try
        {
            if (string.IsNullOrEmpty(text))
                return;
            Clipboard.SetText(text);
            owner.ShowToast(label + " copié");
        }
        catch (Exception ex) { owner.ShowToast("Copie impossible : " + ex.Message); }
    }
    static void TryStart(string file, string arguments, Coordinator owner)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex)
        {
            owner.Message("La commande « " + System.IO.Path.GetFileName(file) + " " + arguments
            + " » n’a pas pu être lancée.\n" + ex.Message);
        }
    }
}
