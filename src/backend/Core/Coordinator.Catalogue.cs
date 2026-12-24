// language: C# 12, file: Coordinator.Catalogue.cs, target: Windows 11 / .NET 8 WPF, catalogue d'applications, balayage et mises à jour

using System;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace PanneauxGlass;

internal sealed partial class Coordinator
{
    internal void RefreshCatalogue() => catalogue.Refresh();
    internal void RefreshCatalogueIfStale() => catalogue.RefreshIfStale();
    // Rafales d'événements d'écran (branchement, changement de DPI) : un seul rafraîchissement, minuterie à coup unique arrêtée au tick.
    DispatcherTimer? displayDebounce;
    void DisplayChanged(object? sender, EventArgs e) => ScheduleDisplayRefresh();
    void ScheduleDisplayRefresh()
    {
        var app = System.Windows.Application.Current;
        if (disposed || app == null)
            return;
        app.Dispatcher.BeginInvoke((Action)(() =>
        {
            if (disposed)
                return;
            if (displayDebounce == null)
            {
                displayDebounce = new()
                {
                    Interval = TimeSpan.FromMilliseconds(250)
                };
                displayDebounce.Tick += (_, _) =>
                {
                    displayDebounce!.Stop();
                    if (disposed)
                        return;
                    taskbar?.DisplaysChanged();
                    QtShell?.DisplaysChanged();
                    if (state.Open)
                        Arrange();
                    else
                        rail.Hide();
                };
            }
            displayDebounce.Stop();
            displayDebounce.Start();
        }));
    }
}
