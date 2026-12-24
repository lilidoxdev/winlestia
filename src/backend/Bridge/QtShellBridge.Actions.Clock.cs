// language: C# 12, file: QtShellBridge.Actions.Clock.cs, target: Windows 11 / .NET 8, actions du pont : date et heure de Windows
using System;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;

namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    Lazy<WindowsClockService>? clockService;

    // L'évènement « clock » invite le client à relire l'état (settings.clock).
    WindowsClockService Clock => (clockService ?? InitClock()).Value;

    Lazy<WindowsClockService> InitClock()
    {
        var created = new Lazy<WindowsClockService>(() => new WindowsClockService(() => { if (!disposed) Send("clock"); }));
        return Interlocked.CompareExchange(ref clockService, created, null) ?? created;
    }

    internal object ClockSnapshot() => Clock.Snapshot();

    [BridgeAction("clockRefresh")]
    void OnClockRefresh(BridgeCall c) => Clock.Refresh();

    // Champ manquant, non entier, drapeau non booléen ou date impossible : échec renvoyé, rien n'est lancé (donc aucune invite UAC).
    [BridgeAction("clockSet")]
    void OnClockSet(BridgeCall c)
    {
        if (WindowsClockRules.Request(c.Args) is { } request)
            Clock.Set(request.Local, request.KeepOffset);
        else
            Clock.Refuse();
    }

    [BridgeAction("clockAuto")]
    void OnClockAuto(BridgeCall c)
    {
        if (c.Args.TryGetProperty("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False)
            Clock.SetAuto(on.GetBoolean());
        else
            Clock.Refuse();
    }

    // Cible figée : le client ne choisit rien.
    [BridgeAction("clockSettings")]
    void OnClockSettings(BridgeCall c)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:dateandtime") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { Store.Log("Réglages date et heure: " + ex.Message); }
    }
}
