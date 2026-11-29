using System;
using System.Runtime.ExceptionServices;
using System.Threading;
namespace Winlestia.Tests;
// xUnit 2 s'exécute sur des threads MTA ; les tests de bureau (WinForms/WPF, COM du shell) exigent un thread STA, comme l'ancien
// [STAThread] Main.
internal static class Sta
{
    internal static void Run(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var t = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally
            {
                // Les tests WPF créent un Dispatcher implicite pour ce thread : on l'arrête, sans en créer un s'il n'y en a pas.
                var dispatcher = System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread);
                if (dispatcher != null && !dispatcher.HasShutdownStarted)
                    dispatcher.InvokeShutdown();
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        error?.Throw();
    }
}
