// C#12 / Minuteurs du moteur au repos : aucun sondage fréquent. Lus par réflexion pour rester lisibles sur l'ancien code.
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Threading;
using PanneauxGlass;
using Xunit;
namespace Winlestia.Tests;

public class TimersAtRestTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Private)!.GetValue(target)!;

    static void PumpFor(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var stop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        stop.Tick += (_, _) => { stop.Stop(); frame.Continue = false; };
        stop.Start();
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void ClipboardHistoryListensInsteadOfPolling() => Sta.Run(() =>
    {
        using var rig = new BridgeRig();
        rig.Prefs.ClipboardHistory = true;
        // Aucun tour de boucle : le presse-papiers de l'utilisateur n'est pas lu.
        using var clipboard = new ClipboardService();
        var running = typeof(ClipboardService).GetFields(Private).Where(f => f.FieldType == typeof(DispatcherTimer))
            .Select(f => (DispatcherTimer)f.GetValue(clipboard)!).Where(t => t.IsEnabled);
        Assert.Empty(running);
        Assert.NotNull(typeof(ClipboardService).GetField("listener", Private)?.GetValue(clipboard));
        rig.Prefs.ClipboardHistory = false;
        clipboard.ApplySettings();
        Assert.Null(typeof(ClipboardService).GetField("listener", Private)!.GetValue(clipboard));
    });

    [Fact]
    public void WorkAreaCheckIsOnlyASlowSafetyNet() => Sta.Run(() =>
    {
        using var rig = new BridgeRig();
        var frame = new ScreenFrameReservations();   // jamais Enable : la zone de travail n'est pas touchée
        Assert.True(Field<DispatcherTimer>(frame, "fullscreenCheck").Interval >= TimeSpan.FromSeconds(2));
    });

    [Fact]
    public void ExplorerTickStopsWhenBothOptionsAreOff() => Sta.Run(() =>
    {
        using var rig = new BridgeRig();
        rig.Prefs.ExplorerTheme = false;
        rig.Prefs.AccentBorders = false;
        using var explorer = new ExplorerAppearance(rig.Dir.Path);
        PumpFor(1500);
        Assert.False(Field<DispatcherTimer>(explorer, "timer").IsEnabled);
    });

    [Fact]
    public void MainTickStopsWithoutConsumerAndRestartsOnDemand() => Sta.Run(() =>
    {
        using var rig = new BridgeRig();
        var timer = Field<DispatcherTimer>(rig.Bridge, "timer");
        timer.Start();
        typeof(QtShellBridge).GetMethod("Tick", Private)!.Invoke(rig.Bridge, new object?[] { null, EventArgs.Empty });
        Assert.False(timer.IsEnabled);
        typeof(QtShellBridge).GetField("mediaVisible", Private)!.SetValue(rig.Bridge, true);
        // Le banc n'a pas de mélangeur audio : la suite d'UpdateSampling échoue, après la relance du minuteur.
        Record.Exception(() => typeof(QtShellBridge).GetMethod("UpdateSampling", Private)!.Invoke(rig.Bridge, null));
        Assert.True(timer.IsEnabled);
        timer.Stop();
    });
}
