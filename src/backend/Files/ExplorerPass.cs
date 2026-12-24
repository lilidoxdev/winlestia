// Laisser passer une ouverture volontaire de l'Explorateur : convention commune avec Winlestia Fichiers, un évènement nommé
// qui n'existe que quelques secondes. Aucun sondage : on ne le cherche qu'à l'apparition d'une fenêtre.
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PanneauxGlass;

internal static class ExplorerPass
{
    internal const string Name = @"Local\WinlestiaExplorerPass";
    internal const int HoldMs = 5000;

    internal static void Allow(string name = Name, int holdMs = HoldMs)
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            _ = Task.Delay(holdMs).ContinueWith(_ => handle.Dispose(), TaskScheduler.Default);
        }
        catch (Exception ex) { Store.Log("ExplorerPass: " + ex.Message); }
    }

    internal static bool Active(string name = Name)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var handle))
                return false;
            handle.Dispose();
            return true;
        }
        catch (Exception) { return true; }   // évènement d'un autre niveau de droits : on laisse passer
    }
}
