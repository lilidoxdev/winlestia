// language: C# 12, file: QtShellBridge.Pipe.cs, target: Windows 11 / .NET 8, serveur du pipe, enveloppe des requêtes et réponse
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Devices.Radios;
namespace PanneauxGlass;

internal sealed partial class QtShellBridge
{
    // Signe de vie de l'interface, lu sans verrou par le hook clavier : le client compte dans `args.ui` les réponses traitées par
    // son thread d'interface. Il interroge au plus toutes les secondes ; un compteur figé cinq secondes = interface figée.
    internal const long UiSilenceMs = 5000;
    long uiSeenAt, uiCount = -1;
    internal static bool Responsive(long seenAt, long now) => seenAt != 0 && now - seenAt < UiSilenceMs;
    internal bool InterfaceResponsive => Responsive(Interlocked.Read(ref uiSeenAt), Environment.TickCount64);
    internal void NoteInterface(long? count, long now)
    {
        // Client sans compteur : la requête elle-même vaut signe de vie.
        if (count == null || count != uiCount)
            Interlocked.Exchange(ref uiSeenAt, now == 0 ? 1 : now);
        uiCount = count ?? -1;
    }
    internal void InterfaceLost()
    {
        Interlocked.Exchange(ref uiSeenAt, 0);
        uiCount = -1;
    }

    readonly UiSilenceMonitor silence = new();
    volatile bool sessionLocked;
    void SessionSwitched(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock)
            sessionLocked = true;
        else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
            sessionLocked = false;
    }

    // Interface figée sans mourir : barre et icônes sont rendues, puis elle est relancée comme après un arrêt inattendu.
    void WatchInterface(long? processed)
    {
        if (options.IsAutomated || Volatile.Read(ref firstReply) == 0)
            return;
        var verdict = silence.Observe(processed, Environment.TickCount64, sessionLocked || IsLocked);
        switch (verdict)
        {
            case UiVerdict.Restore:
                Store.Log("Interface Qt muette depuis " + UiSilenceMonitor.SilenceMs / 1000 + " s : barre et icônes rétablies.");
                owner.SuspendTaskbar();
                owner.RestoreDesktopIcons();
                break;
            case UiVerdict.Recovered:
                Store.Log("Interface Qt de retour : pas de relance.");
                (owner as Coordinator)?.ResumeShell();
                break;
            case UiVerdict.Relaunch:
            case UiVerdict.Stop:
                frontendAbandoned = verdict == UiVerdict.Stop;
                Store.Log(frontendAbandoned ? "Interface Qt figée trop souvent : arrêt sans relance (menu de l'icône pour la relancer)."
                    : "Interface Qt toujours muette : arrêt puis relance.");
                try
                {
                    frontend?.Kill();   // Exited mène à FrontendExited, qui relance.
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    Store.Log("Arrêt de l'interface muette impossible : " + ex.Message);
                }
                break;
        }
    }

    // Attend la ligne suivante sans jamais relancer une lecture en cours ; `idle` à chaque période sans rien recevoir. Le délai
    // est annulé dès que la lecture aboutit : rien ne tourne hors d'une connexion.
    internal static async Task<string?> ReadWatched(Task<string?> read, Action idle, int periodMs, CancellationToken cancel)
    {
        while (!read.IsCompleted)
        {
            using var delay = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            await Task.WhenAny(read, Task.Delay(periodMs, delay.Token));
            delay.Cancel();
            if (!read.IsCompleted && !cancel.IsCancellationRequested)
                idle();
            else if (cancel.IsCancellationRequested)
                break;
        }
        return await read;
    }

    int firstReply; internal void Send(string value)
    {
        if (value == "palette")
            dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)owner.RefreshCatalogueIfStale);
        if (frontendWindowPid > 0
            && (value is "toggle" or "access" or "media" or "performance" or "controls" or "palette" or "settings"
                    or "clipboard" or "audio" or "microphone" or "tools"
                    or "capture" or "capture-select" or "capture-ocr" or "wallpaper-switcher"
                        or "overview" or "lock" or "dock" or "music-open"
                || value.StartsWith("workspace:") || value.StartsWith("settings:")))
            AllowSetForegroundWindow(frontendWindowPid);
        if (events.Count < 32)
            events.Enqueue((value, frontendEpoch));
        wake.Set();
    }

    // Avertit si le client parle une autre version du protocole (ou n'en annonce aucune : client ancien).
    static void CheckProtocol(JsonElement request)
    {
        int? announced = request.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Object
            && a.TryGetProperty("protocol", out var p) && p.TryGetInt32(out int v) ? v : null;
        if (announced != ProtocolVersion)
            Store.Log("Qt IPC: version de protocole différente (client " + (announced?.ToString() ?? "non annoncée")
                + ", serveur " + ProtocolVersion + ") : des commandes peuvent être ignorées.");
    }

    async Task Serve()
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                using var server =
                    new NamedPipeServerStream("PanneauxCaelestia",
                                              PipeDirection.InOut,
                                              1,
                                              PipeTransmissionMode.Byte,
                                              PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe = server;
                await server.WaitForConnectionAsync(cancellation.Token);
                using var reader = new StreamReader(server, new UTF8Encoding(false), false, 65536, true);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), 65536, true) { AutoFlush = true };
                bool versionChecked = false, heard = false;
                long? lastProcessed = null;
                while (server.IsConnected && !cancellation.IsCancellationRequested)
                {
                    // Interface entièrement bloquée : plus aucune requête, le silence s'observe pendant l'attente.
                    string? line = await ReadWatched(reader.ReadLineAsync(cancellation.Token).AsTask(), () =>
                    {
                        long? seen = lastProcessed;
                        if (heard)
                            _ = dispatcher.BeginInvoke((Action)(() => { if (!disposed) WatchInterface(seen); }));
                    }, 1000, cancellation.Token);
                    if (line == null || line.Length > 131072)
                        break;
                    using var request = JsonDocument.Parse(line);
                    var element = request.RootElement.Clone();
                    if (!versionChecked)
                    {
                        versionChecked = true;
                        CheckProtocol(element);
                    }
                    heard = true;
                    lastProcessed = element.TryGetProperty("args", out var sent) && sent.ValueKind == JsonValueKind.Object
                        && sent.TryGetProperty("ui", out var count) && count.TryGetInt64(out long value) ? value : null;
                    var operation = await dispatcher.InvokeAsync(() => Handle(element));
                    string reply = await operation;
                    await writer.WriteLineAsync(reply.AsMemory(), cancellation.Token);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { if (!disposed) Store.Log("Qt IPC: " + ex.Message); }
            finally
            {
                pipe = null;
                InterfaceLost();
                if (!disposed)
                    _ = dispatcher.BeginInvoke((Action)(() =>
                    {
                        silence.Disconnected();
                        AltTabLost();
                        lockService?.ClientLost();
                        dockPreview.Close();
                        active = false;
                        CapturingShortcut = false;
                        dismissal.SetActive(false);
                        tiler.SetEnabled(false);
                        StopSampling();
                        ReleasePeripheralsHold();
                    }));
            }
        }
    }

    static string Text(JsonElement args, string name)
        => args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    static double Number(JsonElement args, string name)
        => args.TryGetProperty(name, out var value) && value.TryGetDouble(out double number) && double.IsFinite(number) ? number : 0;

    static bool Flag(JsonElement args, string name) => args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    readonly StateDelta deltas = new();
    string? lateNotice;
    object? lateWallpaperPicker;
    async Task<string> Handle(JsonElement request)
    {
        string? notice = null;
        object? wallpaperCapture = null;
        object? bookmarksItems = null;
        object? windowItems = null;
        object? wallpaperPicker = null;
        object? fileItems = null;
        object? lyricsItems = null;
        try
        {
            string command = Text(request, "command");
            var args = request.TryGetProperty("args", out var a) ? a : default;
            long? uiProcessed = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("ui", out var ui)
                && ui.TryGetInt64(out long processed) ? processed : null;
            NoteInterface(uiProcessed, Environment.TickCount64);
            WatchInterface(uiProcessed);
            string id = args.ValueKind == JsonValueKind.Object ? Text(args, "id") : "";

            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("epoch", out _))
            {
                long epoch = (long)Number(args, "epoch");
                bool navigationChanged = epoch != frontendEpoch;
                if (navigationChanged)
                {
                    DesktopRecents.RefreshSoon();
                    dockPreview.Close();
                }
                if (Interlocked.Exchange(ref firstReply, 1) == 0)
                {
                    Store.Log("Premier affichage Qt · t+" + (int)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds
                        + " ms");
                    // Avant SetDockBar, qui lit TaskbarEnabled.
                    (owner as Coordinator)?.ShellReady();
                }
                frontendEpoch = epoch;
                frontendWindowPid = (uint)Number(args, "pid");
                bool shown = Flag(args, "visible");
                tiler.ExcludedProcess = frontendWindowPid;
                explorer.ExcludedProcess = frontendWindowPid;
                tiler.SetEnabled(Store.State.AutoTile && !options.IsAutomated);
                if (Store.State.ScreenFrame)
                    frame.Enable();
                else
                    frame.Disable(true);
                // Barre fixe du dock : espace réservé seulement si le dock remplace la barre Windows, est visible et non masqué
                // automatiquement ; sinon (ou si la barre Windows est rétablie) tout est libéré.
                bool staticBar = !Store.State.DockAutoHide && Store.State.DockVisible && owner.TaskbarEnabled;
                frame.SetDockBar(Text(args, "dockScreen"), staticBar ? Number(args, "dockBar") : 0);
                if (!shown)
                    CapturingShortcut = false;
                page = (int)Number(args, "page");
                dockVisible = Flag(args, "dock");
                controls = Flag(args, "controls");
                mixerVisible = Flag(args, "mixer");
                wifiVisible = Flag(args, "wifi");
                barsVisible = Flag(args, "bars");
                mediaVisible = Flag(args, "media");
                pillSpectrum = Flag(args, "pill");
                usageVisible = Flag(args, "usage");
                if (active != shown || navigationChanged)
                {
                    active = shown;
                    dismissal.SetActive(active);
                }
                lastReply = DateTime.UtcNow;
                wifi.SetOpen(shown && wifiVisible && !Quiet);
                UpdateSampling();
            }
            var call = new BridgeCall(args, id);
            // Les sorties déjà posées par un handler survivent à une exception, comme avant le découpage.
            string? raw = await actionTable.Run(this, command, call, Store.Log);
            notice = call.Notice;
            wallpaperCapture = call.WallpaperCapture;
            bookmarksItems = call.BookmarksItems;
            windowItems = call.WindowItems;
            wallpaperPicker = call.WallpaperPicker;
            fileItems = call.FileItems;
            lyricsItems = call.Lyrics;
            if (raw != null)
                return raw;
        }
        catch (Exception ex)
        {
            notice = ex.Message;
            Store.Log("Commande Qt: " + ex.Message);
        }
        notice ??= lateNotice;
        lateNotice = null;
        wallpaperPicker ??= lateWallpaperPicker;
        lateWallpaperPicker = null;
        var queued = events.Where(e => KeepEvent(e.name, e.epoch, frontendEpoch)).Select(e => e.name).ToArray();
        events.Clear();
        object? altTab = TakeAltTab();
        // Client qui annonce args.rev : seules les sections changées partent. Sans lui : état complet, comme avant.
        object state = State();
        long? stateRev = null;
        bool? stateDelta = null;
        string[]? stateRemoved = null;
        if (request.TryGetProperty("args", out var sentArgs) && sentArgs.ValueKind == JsonValueKind.Object
            && sentArgs.TryGetProperty("rev", out var rev) && rev.TryGetInt64(out long known))
        {
            var next = deltas.Next(JsonSerializer.SerializeToElement(state, Json), known);
            (state, stateRev, stateDelta, stateRemoved) = (next.State, next.Revision, next.Delta, next.Removed);
        }
        return JsonSerializer.Serialize(new
        {
            state,
            stateRev,
            stateDelta,
            stateRemoved,
            events = queued,
            notice,
            wallpaperCapture,
            bookmarksItems,
            windows = windowItems,
            fileResults = fileItems,
            lyrics = lyricsItems,
            wallpaperPicker,
            altTab
        }, Json);
    }
}
