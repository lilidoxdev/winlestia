// language: C# 12, file: DesktopIconsService.cs, target: Windows 11 / .NET 8, masquage des icônes du Bureau et hook de réaffirmation
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Threading;

namespace PanneauxGlass;

internal interface IDesktopIconsService : IDisposable
{
    void Hide();
    void Restore();
    void OnExplorerCreated();
}

// Décisions pures du masquage : le service ne fait que les appliquer à des minuteurs.
internal static class DesktopIconsRules
{
    internal static readonly int[] Reasserts = { 3, 10 };
    // Le Bureau d'Explorer se publie après le démarrage : on retente brièvement puis on abandonne pour ne pas boucler à vie.
    internal static TimeSpan? RetryDelay(int failedAttempts)
        => failedAttempts is >= 1 and < 4 ? TimeSpan.FromSeconds(failedAttempts == 1 ? 1 : 2) : null;
    // Un hook ne s'installe ni en aperçu, ni après l'arrêt, ni si l'utilisateur a déjà repris la main sur le Bureau.
    // Icônes déjà cachées sans témoin : choix de l'utilisateur, ce n'est pas à Winlestia de les rétablir après un plantage.
    internal static bool OwnsHiding(bool alreadyHidden, bool marker) => marker || !alreadyHidden;
    // Ne réaffiche que ce que Winlestia a caché : dans cette session, ou dans une précédente (témoin).
    internal static bool Restores(bool owned, bool preview, bool marker) => owned || (!preview && marker);
    internal static bool CanGuard(bool preview, bool disposed, bool suspended) => !(preview || disposed || suspended);
}

internal sealed class DesktopIconsService : IDesktopIconsService
{
    readonly bool preview;
    // Lus par le hook depuis un autre thread.
    volatile bool managed, suspended;
    volatile bool disposed;
    bool owned;
    // Réaffirmations et nouveaux essais en attente : Restore() les annule.
    readonly List<DispatcherTimer> pending = new();
    DesktopIconsGuard? guard;
    // Tout changement du Bureau passe sous ce verrou : une réaffirmation en cours finit avant le réaffichage, et aucune ne
    // commence après. Rien sous ce verrou n'attend le fil d'interface.
    readonly object desktopGate = new();
    readonly Action<bool> desktop;
    readonly string? markerPath;
    string Marker => markerPath ?? RecoveryMarkers.Icons;
    internal DesktopIconsService(bool preview, Action<bool>? desktop = null, string? markerPath = null)
    {
        this.preview = preview;
        this.desktop = desktop ?? Native.Desktop;
        this.markerPath = markerPath;
    }
    // Appelé par le hook du Bureau, depuis un autre thread.
    internal void Reassert()
    {
        lock (desktopGate)
        {
            if (disposed || suspended)
                return;
            desktop(true);
            managed = true;
        }
    }
    // Le Bureau d'Explorer se publie après le démarrage : un appel unique arrivait trop tôt,
    // rendait la main sans erreur, et les icônes restaient visibles pour toute la session.
    public void Hide()
    {
        if (preview)
            return;
        suspended = false;
        CancelPending();
        int attempt = 0;
        void Apply()
        {
            if (disposed || suspended)
                return;
            try
            {
                lock (desktopGate)
                {
                    if (disposed || suspended)
                        return;
                    // Témoin posé avant le masquage : un plantage entre les deux reste réparable.
                    if (DesktopIconsRules.OwnsHiding(Native.DesktopHidden(), File.Exists(Marker)))
                    {
                        owned = true;
                        RecoveryMarkers.Set(Marker, true);
                    }
                    desktop(true);
                    managed = true;
                }
                if (attempt == 0)
                    Store.Log("Icônes du Bureau masquées.");
            }
            catch (Exception ex)
            {
                attempt++;
                var delay = DesktopIconsRules.RetryDelay(attempt);
                if (delay != null)
                {
                    Store.Log("Masquage du Bureau, nouvel essai: " + ex.Message);
                    var retry = new DispatcherTimer { Interval = delay.Value };
                    retry.Tick += (_, _) =>
                    {
                        retry.Stop();
                        Apply();
                    };
                    pending.Add(retry);
                    retry.Start();
                }
                else
                    Store.Log("Masquage du Bureau impossible: " + ex.Message);
            }
        }
        Apply();
        StartGuard();
        foreach (int delay in DesktopIconsRules.Reasserts)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (DesktopIconsRules.CanGuard(preview, disposed, suspended))
                    Apply();
            };
            pending.Add(timer);
            timer.Start();
        }
    }
    // Hook Explorer du Bureau : réaffirme FWF_NOICONS si un moteur de fond d'écran recrée la vue. Un seul hook, réinstallé après
    // TaskbarCreated.
    void StartGuard(bool reinstall = false)
    {
        if (!DesktopIconsRules.CanGuard(preview, disposed, suspended))
            return;
        guard ??= new DesktopIconsGuard(() => managed, Reassert, () =>
        {
            lock (desktopGate)
            {
                suspended = true;
                managed = false;
                owned = false;
                RecoveryMarkers.Set(Marker, false);
            }
        });
        if (reinstall || !guard.Installed)
            guard.Install();
    }
    // TaskbarCreated : Explorer vient de (re)démarrer, le hook est réinstallé et le Bureau réaffirmé.
    public void OnExplorerCreated()
    {
        if (suspended)
            return;
        StartGuard(true);
        guard?.Request(true);
    }
    public void Restore()
    {
        suspended = true;
        CancelPending();
        guard?.Uninstall();
        // Le témoin couvre les icônes cachées par une session précédente, quand celle-ci s'arrête avant de les avoir masquées.
        lock (desktopGate)
        {
            if (!DesktopIconsRules.Restores(owned, preview, File.Exists(Marker)))
            {
                managed = false;
                return;
            }
            try
            {
                desktop(false);
                managed = owned = false;
                RecoveryMarkers.Set(Marker, false);
                Store.Log("Icônes du Bureau rétablies.");
            }
            catch (Exception ex) { Store.Log("Rétablissement du Bureau: " + ex.Message); }
        }
    }
    public void Dispose()
    {
        disposed = true;
        CancelPending();
        guard?.Dispose();
    }
    void CancelPending()
    {
        foreach (var timer in pending)
            timer.Stop();
        pending.Clear();
    }
}
