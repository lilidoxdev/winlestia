// language: C# 12, file: LinkService.cs, target: Windows 11 / .NET 8, chef d'orchestre de Winlestia Link (KDE Connect + LocalSend)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using PanneauxGlass.Link.KdeConnect;
using PanneauxGlass.Link.LocalSend;
namespace PanneauxGlass.Link;

internal sealed class LinkOptions
{
    internal string DataDir = "";
    internal Func<string> DeviceName = () => Environment.MachineName;
    internal Func<string> Inbox = DefaultInbox;
    internal KdeOptions Kde = new();
    internal LocalSendOptions LocalSend = new();
    internal bool WatchNetwork = true;
    // Profil réseau public / règle de pare-feu : lecture seule, remplaçable dans les tests.
    internal Func<LinkLog, LinkNetworkState> NetworkProbe = log => LinkNetwork.Probe(log);

    internal static string DefaultInbox() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Winlestia Link");
}

// Tant que `Enabled` est faux, aucune socket n'existe, aucun fichier n'est créé. Aucune minuterie de fond : la découverte
// n'émet qu'au démarrage et à chaque changement d'adresse réseau.
internal sealed class LinkService : IDisposable
{
    readonly LinkOptions options;
    readonly Action<Action> dispatch;
    readonly Action pushed;
    readonly Action<string, string> notify;
    readonly object gate = new();
    LinkContext? ctx;
    KdeConnectService? kde;
    LocalSendService? localSend;
    int generation, pending, networkPending, probing;
    bool enabled, disposed;
    LinkNetworkState network;

    // `dispatch` ramène un appel sur le fil de l'interface ; `pushed` y signale que l'état `link` a changé.
    internal LinkService(LinkOptions options, Action<Action> dispatch, Action pushed, Action<string, string> notify)
    {
        this.options = options;
        this.dispatch = dispatch;
        this.pushed = pushed;
        this.notify = notify;
    }

    internal bool Enabled { get { lock (gate) return enabled; } }

    void Changed()
    {
        if (disposed || Interlocked.Exchange(ref pending, 1) == 1)
            return;
        dispatch(() =>
        {
            Interlocked.Exchange(ref pending, 0);
            if (!disposed)
                pushed();
        });
    }

    internal void SetEnabled(bool on)
    {
        int gen;
        lock (gate)
        {
            if (disposed || enabled == on)
                return;
            enabled = on;
            gen = ++generation;
        }
        if (on)
            _ = Task.Run(() => StartCore(gen));
        else
            StopCore();
        Changed();
    }

    // Nom ou dossier de réception modifié : on relance les services pour qu'ils relisent la configuration.
    internal void Restart()
    {
        bool on;
        lock (gate)
            on = enabled;
        if (!on)
            return;
        SetEnabled(false);
        SetEnabled(true);
    }

    void StartCore(int gen)
    {
        LinkContext context;
        KdeConnectService? k = null;
        LocalSendService? l = null;
        try
        {
            context = new LinkContext(new LinkStore(Path.Combine(options.DataDir, "link")), Clean(options.DeviceName(), "Winlestia"),
                options.Inbox(), Changed, (title, body) => dispatch(() => notify(title, body)));
            context.Log.Write("service", "enabling Link (data dir " + context.Store.Dir + ", inbox " + LinkLog.Clip(context.Inbox, 120) + ")");
            try
            {
                k = new KdeConnectService(context, options.Kde);
                k.Start();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                context.Log.Error("service", "KDE Connect did NOT start", ex);
                Store.Log("Link: KDE Connect n'a pas démarré : " + ex.GetType().Name + " " + ex.Message);
                k?.Dispose();
                k = null;
            }
            try
            {
                l = new LocalSendService(context, options.LocalSend);
                l.Start();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                context.Log.Error("service", "LocalSend did NOT start", ex);
                Store.Log("Link: LocalSend n'a pas démarré : " + ex.GetType().Name + " " + ex.Message);
                l?.Dispose();
                l = null;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OpenLog().Error("service", "start impossible", ex);
            Store.Log("Link: démarrage impossible : " + ex);
            k?.Dispose();
            l?.Dispose();
            FailStart(gen);
            return;
        }
        if (k == null && l == null)
        {
            context.Log.Write("service", "no protocol started: Link turned off");
            FailStart(gen);
            return;
        }
        lock (gate)
        {
            if (disposed || !enabled || gen != generation)
            {
                context.Log.Write("service", "start superseded (disabled or restarted meanwhile): services disposed");
                k?.Dispose();
                l?.Dispose();
                return;
            }
            ctx = context;
            kde = k;
            localSend = l;
            if (options.WatchNetwork)
                NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        }
        context.Log.Write("service", "Link running (kde=" + (k != null) + " localsend=" + (l != null) + ")");
        RefreshNetwork(context);
        Changed();
    }

    // Une lecture à l'activation et une à chaque changement d'adresse : pas de minuterie, pas d'interrogation répétée.
    void RefreshNetwork(LinkContext context)
    {
        if (Interlocked.Exchange(ref probing, 1) == 1)
            return;
        _ = Task.Run(() =>
        {
            try
            {
                var state = options.NetworkProbe(context.Log);
                bool changed;
                lock (gate)
                {
                    changed = !network.Equals(state);
                    network = state;
                }
                if (changed)
                    Changed();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                context.Log.Error("network", "probe crashed", ex);
            }
            finally { Interlocked.Exchange(ref probing, 0); }
        });
    }

    // Aucun service n'a pu démarrer : la fonction repasse à « désactivée » et l'état est poussé.
    void FailStart(int gen)
    {
        lock (gate)
        {
            if (gen != generation)
                return;
            enabled = false;
        }
        Changed();
    }

    void StopCore()
    {
        KdeConnectService? k;
        LocalSendService? l;
        LinkContext? c;
        lock (gate)
        {
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            k = kde;
            l = localSend;
            c = ctx;
            kde = null;
            localSend = null;
            ctx = null;
            network = default;
        }
        c?.Log.Write("service", "Link stopped");
        k?.Dispose();
        l?.Dispose();
    }

    // Les changements d'adresse arrivent en rafale : un seul ré-annonce, après un court délai (arme unique, pas de sondage).
    void OnNetworkChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref networkPending, 1) == 1)
            return;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(1500).ConfigureAwait(false); }
            finally { Interlocked.Exchange(ref networkPending, 0); }
            KdeConnectService? k;
            LocalSendService? l;
            LinkContext? c;
            lock (gate)
            {
                k = kde;
                l = localSend;
                c = ctx;
            }
            c?.Log.Write("service", "network address changed: re-announcing");
            if (c != null)
                RefreshNetwork(c);
            k?.Announce();
            l?.NetworkChanged();
        });
    }

    static string Clean(string name, string fallback) => LinkContext.SafeName(name, fallback);

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            enabled = false;
            generation++;
        }
        StopCore();
    }

    // ---- actions ----

    internal void PairDecision(string deviceId, bool accept, bool always = false)
    {
        LinkContext? c;
        lock (gate)
            c = ctx;
        c?.Prompts.Resolve(deviceId, accept, always);
    }

    // Annule la réception en cours (carte « Annuler »).
    internal void CancelIncoming()
    {
        LocalSendService? l;
        lock (gate)
            l = localSend;
        l?.CancelIncoming();
    }

    // Ferme la carte d'une réception terminée ou en erreur.
    internal void DismissIncoming()
    {
        LinkContext? c;
        lock (gate)
            c = ctx;
        c?.Incoming.Dismiss();
    }

    internal bool RemoveTrusted(string deviceId)
    {
        LinkContext? c;
        lock (gate)
            c = ctx;
        bool removed = c?.Store.ForgetTrusted(deviceId) == true;
        if (removed)
            Changed();
        return removed;
    }

    internal void PairRequest(string deviceId)
    {
        KdeConnectService? k;
        LocalSendService? l;
        lock (gate)
        {
            k = kde;
            l = localSend;
        }
        if (k?.Find(deviceId) != null)
            Run(() => k.RequestPairAsync(deviceId));
        else
            l?.Trust(deviceId);
    }

    internal void Unpair(string deviceId)
    {
        KdeConnectService? k;
        LocalSendService? l;
        lock (gate)
        {
            k = kde;
            l = localSend;
        }
        if (k?.Find(deviceId) != null)
            Run(() => k.UnpairAsync(deviceId));
        else
            l?.Forget(deviceId);
    }

    internal void Ping(string deviceId)
    {
        KdeConnectService? k;
        lock (gate)
            k = kde;
        if (k?.Find(deviceId) != null)
            Run(() => k.PingAsync(deviceId));
    }

    internal void SendFiles(string deviceId, IReadOnlyList<string> paths)
    {
        KdeConnectService? k;
        LocalSendService? l;
        lock (gate)
        {
            k = kde;
            l = localSend;
        }
        if (k?.Find(deviceId) != null)
            Run(() => k.SendFilesAsync(deviceId, paths));
        else if (l != null)
            Run(() => l.SendFilesAsync(deviceId, paths));
    }

    LinkLog OpenLog() => new(Path.Combine(options.DataDir, "link"));

    void Run(Func<Task> work)
    {
        _ = Task.Run(async () =>
        {
            try { await work().ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                OpenLog().Error("service", "user action FAILED", ex);
                Store.Log("Link: action en échec : " + ex.GetType().Name + " " + ex.Message);
            }
        });
    }

    internal void OpenInbox()
    {
        try
        {
            string dir = options.Inbox();
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Store.Log("Link: dossier de réception : " + ex.GetType().Name);
            OpenLog().Write("service", "open inbox FAILED : " + ex.GetType().Name);
        }
    }

    // ---- état poussé vers QML (clé `link`, événement `link`) ----

    internal JsonObject Snapshot()
    {
        LinkContext? c;
        KdeConnectService? k;
        LocalSendService? l;
        bool on;
        LinkNetworkState net;
        lock (gate)
        {
            c = ctx;
            k = kde;
            l = localSend;
            on = enabled;
            net = network;
        }
        var devices = new JsonArray();
        if (k != null)
            foreach (var d in k.Snapshot())
                devices.Add(d);
        if (l != null)
            foreach (var d in l.Snapshot())
                devices.Add(d);
        return new JsonObject
        {
            ["enabled"] = on,
            ["devices"] = devices,
            ["pendingPair"] = c?.Prompts.Snapshot(),
            ["incoming"] = c?.Incoming.Snapshot(),
            ["trusted"] = new JsonArray((c?.Store.TrustedDevices ?? new Dictionary<string, string>())
                .Select(t => (JsonNode)new JsonObject { ["id"] = t.Key, ["name"] = t.Value }).ToArray()),
            ["inbox"] = c?.Inbox ?? "",
            ["network"] = new JsonObject { ["publicProfile"] = net.PublicProfile, ["firewallRule"] = net.FirewallRule },
            ["transfers"] = c?.Transfers.Snapshot() ?? new JsonArray(),
            ["lastReceived"] = c?.Transfers.LastReceived
        };
    }
}
